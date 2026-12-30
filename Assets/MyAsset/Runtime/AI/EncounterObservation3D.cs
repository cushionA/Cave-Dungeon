using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Profiling;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>コーディネーターが指定する参加個体の目撃だけを固定し、観測側の陣営で分ける。</summary>
    internal sealed partial class EncounterObservation3D
    {
        private static readonly ProfilerMarker s_CaptureMarker = new("EncounterObservation3D.Capture");
        private static readonly ProfilerMarker s_LookMarker = new("EncounterObservation3D.Look");

        private readonly struct Participant
        {
            public readonly ActorRef actor;
            public readonly CharacterBelong faction;
            public readonly Scene scene;
            public readonly Scene scope;
            public readonly PhysicsScene world;
            public readonly CharacterController body;
            public readonly Vector3 bodyCenter;
            public readonly Vector3 position;
            public readonly Collider groundSurface;
            public readonly Vector3 forward;
            public readonly bool isNoisy;
            public readonly bool guarding;
            public readonly bool confused;
            public readonly float stunRemaining;
            public readonly PerceptionProfile perception;

            /// <summary>位置・胴の中心・接地面は空間情報の表から読む。射線の命中判定に使う胴のコライダーだけを物体から持つ。</summary>
            public Participant(ActorRef actor, CharacterBelong faction, Scene scene, Scene scope, PhysicsScene world, CharacterController body,
                in ActorPose3D pose, in ActorBody3D shape, Collider ground, bool isNoisy, in PerceptionProfile perception)
            {
                this.actor = actor;
                this.faction = faction;
                this.scene = scene;
                this.scope = scope;
                this.world = world;
                this.body = body;
                bodyCenter = shape.center;
                position = pose.feet;
                groundSurface = CaptureGround(ground, world);
                forward = pose.HorizontalForward;
                this.isNoisy = isNoisy;
                guarding = GameManager.Data.GetDefenseState(actor.Hash).isGuarding;
                confused = GameManager.Data.GetFlags(actor.Hash).IsConfusedEnemy;
                stunRemaining = GameManager.Data.GetStatusEffects(actor.Hash).IsActive(StatusEffectId.Stun)
                    ? GameManager.StatusEffects.Store.GetRemainingTime(actor.Hash, StatusEffectId.Stun) : 0f;
                this.perception = perception;
            }

            internal static Collider CaptureGround(Collider ground, PhysicsScene world)
            {
                if (ground == null || !ground.enabled) { return null; }
                GameObject floor = ground.gameObject;
                Scene floorScene = floor.scene;
                return floor.activeInHierarchy && floorScene.isLoaded && floorScene.GetPhysicsScene() == world ? ground : null;
            }
        }

        private readonly struct Contact
        {
            internal readonly EncounterSighting3D sighting;
            internal readonly CharacterBelong faction;
            internal readonly Scene observerScene;
            internal readonly Scene targetScene;

            internal Contact(CharacterActor3D observer, CharacterActor3D target, CharacterBelong faction, long tick)
            {
                this.faction = faction;
                observerScene = observer.gameObject.scene;
                targetScene = target.gameObject.scene;
                PhysicsScene world = targetScene.GetPhysicsScene();
                sighting = new EncounterSighting3D(observer.Actor, target.Actor, tick, target.Motor.FeetPosition,
                    target.Body.transform.TransformPoint(target.Body.center), world,
                    Participant.CaptureGround(target.Motor.Ground.Surface, world));
            }

            internal Contact(in EncounterSighting3D report, in Participant observer, in Participant target)
            {
                sighting = report;
                faction = observer.faction;
                observerScene = observer.scene;
                targetScene = target.scene;
            }
        }

        private readonly Dictionary<ActorRef, Participant> _participants = new(24);
        private readonly List<ActorRef> _activeAttackTargets = new();
        private readonly Dictionary<ActorRef, Contact> _contacts = new();
        private readonly List<ActorRef> _expired = new();
        private readonly List<(float distanceSquared, ActorRef actor)> _candidates = new(24);
        private readonly List<EncounterSighting3D> _allySightings = new(12);
        private readonly List<EncounterSighting3D> _enemySightings = new(12);
        private readonly Dictionary<ActorRef, (int start, int end)> _reportRows = new();
        private readonly List<EncounterSighting3D> _sisterSightings = new(ActionTargetSelection.MaxTargets);
        private bool _synced;

        public long Tick { get; private set; }
        internal bool HasStun { get; private set; }

        internal float StunRemaining(ActorRef target)
            => _participants.TryGetValue(target, out Participant participant) ? participant.stunRemaining : 0f;

        /// <summary>実際の接触・被弾・明示指定の時点を保存する。次の観測で参加資格を確かめて共有する。</summary>
        internal bool ReportContact(CharacterActor3D observer, CharacterActor3D target, Scene encounterScope = default)
        {
            if (observer == null || target == null || !MultiLockTargeting3D.TryGetLiveActor(observer.Actor, out CharacterActor3D source)
                || source != observer || !MultiLockTargeting3D.TryGetLiveActor(target.Actor, out CharacterActor3D other) || other != target
                || !observer.Body.enabled || !target.Body.enabled
                || (!encounterScope.IsValid() && observer.gameObject.scene != target.gameObject.scene)
                || observer.gameObject.scene.GetPhysicsScene() != target.gameObject.scene.GetPhysicsScene()) { return false; }
            CharacterBelong faction = BattleFaction(GameManager.Data.GetFlags(observer.Actor.Hash).Belong);
            CharacterBelong opponent = BattleFaction(GameManager.Data.GetFlags(target.Actor.Hash).Belong);
            if (!Opposed(faction, opponent)) { return false; }

            _contacts[target.Actor] = new Contact(observer, target, faction, Tick + 1);
            return true;
        }

        internal void Forget(ActorRef actor)
        {
            foreach (KeyValuePair<ActorRef, Contact> item in _contacts)
            {
                if (item.Value.sighting.Observer == actor || item.Key == actor) { _expired.Add(item.Key); }
            }
            RemoveExpired();
        }

        internal void ClearKnowledge()
        {
            HasStun = false;
            _contacts.Clear();
            _participants.Clear();
            _allySightings.Clear();
            _enemySightings.Clear();
            _reportRows.Clear();
            _targetIndices.Clear();
            _sisterSightings.Clear();
            Tick++;
        }

        public void Capture(IReadOnlyList<ActorRef> participants, float sightRange, LayerMask obstructionLayers,
            Scene encounterScope = default, ActorRef sister = default, int sisterSightLimit = 1)
        {
            using ProfilerMarker.AutoScope sample = s_CaptureMarker.Auto();
            Tick++;
            HasStun = false;
            _participants.Clear();
            _allySightings.Clear();
            _enemySightings.Clear();
            _reportRows.Clear();
            _targetIndices.Clear();
            _sisterSightings.Clear();
            if (participants == null || participants.Count == 0)
            {
                _contacts.Clear();
                return;
            }

            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null) { _contacts.Clear(); return; }
            if (!TryCollectParticipants(participants, encounterScope, spatial, sampleParticipants: true))
            {
                // 番号を再利用する全行同期の前に、途中まで集めた参加者を捨てる。
                HasStun = false;
                _participants.Clear();
                Mark(CaptureStep.SpatialBegin);
                GameManager.SampleCharacterSpatial();
                Mark(CaptureStep.SpatialEnd);
                TryCollectParticipants(participants, encounterScope, spatial, sampleParticipants: false);
            }

            Mark(CaptureStep.PairLoopBegin);
            _synced = false;
            bool hasScout = _participants.TryGetValue(sister, out Participant scout) && scout.faction == CharacterBelong.Ally
                && (GameManager.Data.GetFlags(sister.Hash).Feature & CharacterFeature.Companion) != 0;
            if (hasScout)
            {
                float scoutRange = PerceptionLogic.ResolveSightDistance(scout.perception, sightRange);
                if (scoutRange > 0f && float.IsFinite(scoutRange))
                {
                    Scout(scout, scoutRange * scoutRange, obstructionLayers,
                        Mathf.Clamp(sisterSightLimit, 1, ActionTargetSelection.MaxTargets));
                }
                Listen(scout);
            }
            foreach (Participant observer in _participants.Values)
            {
                // 知覚を個別に設定した個体だけが、自分の目と耳で相手を探す。
                if ((hasScout && observer.actor == scout.actor) || !PerceptionLogic.SeeksTargets(observer.perception)) { continue; }
                Look(observer, obstructionLayers);
            }
            Mark(CaptureStep.PairLoopEnd);

            foreach (KeyValuePair<ActorRef, Contact> item in _contacts)
            {
                Contact contact = item.Value;
                if (!_participants.TryGetValue(contact.sighting.Observer, out Participant observer)
                    || !_participants.TryGetValue(item.Key, out Participant target) || !CanReport(observer, target)
                    || observer.faction != contact.faction || observer.scene != contact.observerScene
                    || target.scene != contact.targetScene || target.world != contact.sighting.World)
                {
                    _expired.Add(item.Key);
                    continue;
                }
                if (!CanSee(sister, item.Key)) { KnownTargetsFor(observer.faction).Add(contact.sighting); }
            }
            RemoveExpired();
            foreach (var sighting in _sisterSightings)
            {
                // 交戦履歴のある相手だけ位置を更新する。目視だけで新しい追跡記録は作らない。
                if (_contacts.ContainsKey(sighting.Target))
                {
                    _contacts[sighting.Target] = new Contact(sighting, _participants[sighting.Observer],
                        _participants[sighting.Target]);
                }
                _allySightings.Add(sighting);
            }
            IndexReports(_allySightings);
            IndexReports(_enemySightings);
        }

        private bool TryCollectParticipants(IReadOnlyList<ActorRef> participants, Scene encounterScope,
            CharacterSpatialTable spatial, bool sampleParticipants)
        {
            for (int i = 0; i < participants.Count; i++)
            {
                ActorRef actor = participants[i];
                if (_participants.ContainsKey(actor)
                    || !MultiLockTargeting3D.TryGetLiveActor(actor, out CharacterActor3D character)) { continue; }

                if (sampleParticipants)
                {
                    Mark(CaptureStep.SpatialBegin);
                    bool needsNewId = GameManager.SampleCharacterSpatial(character);
                    Mark(CaptureStep.SpatialEnd);
                    if (needsNewId) { return false; }
                }
                if (!spatial.TryGetSampled(actor, out ActorPose3D pose, out ActorMotion3D motion, out ActorBody3D shape)
                    || !motion.IsBodyEnabled || !spatial.Scenes.TryGetScene(motion.sceneSlot, out Scene scene, out PhysicsScene world)) { continue; }

                CharacterFlags flags = GameManager.Data.GetFlags(actor.Hash);
                CharacterBelong faction = BattleFaction(flags.Belong);
                if (faction != CharacterBelong.Ally && faction != CharacterBelong.Enemy) { continue; }
                Scene scope = encounterScope.IsValid() ? encounterScope : scene;
                Game.Core.CharacterInfo definition = character.Definition;
                PerceptionProfile perception = definition != null ? definition.perception : default;
                Participant participant = new(actor, faction, scene, scope, world, character.Body, pose, shape,
                    spatial.Surfaces.Resolve(motion.groundSurfaceId), PerceptionLogic.IsNoisy(motion.velocity, flags.ActState),
                    perception);
                HasStun |= participant.stunRemaining > 0f;
                _participants.Add(actor, participant);
            }
            return true;
        }

        // 後から新しい通知が届いた場合、その地点まで消さない。
        internal void Investigated(in EncounterSighting3D report)
        {
            if (_contacts.TryGetValue(report.Target, out Contact current) && current.sighting.ObservationTick == report.ObservationTick)
            {
                _contacts.Remove(report.Target);
            }
        }

        private void RemoveExpired()
        {
            foreach (ActorRef actor in _expired) { _contacts.Remove(actor); }
            _expired.Clear();
        }

        private void Scout(in Participant sister, float rangeSquared, LayerMask obstructionLayers, int limit)
        {
            _candidates.Clear();
            foreach (Participant target in _participants.Values)
            {
                if (!CanReport(sister, target)) { continue; }
                Mark(CaptureStep.DistanceCheck);
                Vector3 offset = target.bodyCenter - sister.bodyCenter;
                float d = offset.sqrMagnitude;
                if (float.IsFinite(d) && d <= rangeSquared
                    && PerceptionLogic.IsWithinViewAngle(sister.forward, offset, sister.perception.viewAngleDegrees))
                {
                    _candidates.Add((d, target.actor));
                }
            }
            if (_candidates.Count == 0) { return; }
            _candidates.Sort(s_CompareCandidates);
            SyncSightLines();
            foreach ((float distanceSquared, ActorRef actor) candidate in _candidates)
            {
                Participant target = _participants[candidate.actor];
                if (candidate.distanceSquared > 0f)
                {
                    float distance = Mathf.Sqrt(candidate.distanceSquared);
                    Vector3 direction = (target.bodyCenter - sister.bodyCenter) / distance;
                    Mark(CaptureStep.RaycastBegin);
                    bool hitSomething = sister.world.Raycast(sister.bodyCenter, direction, out RaycastHit hit, distance,
                        obstructionLayers, QueryTriggerInteraction.Ignore);
                    Mark(CaptureStep.RaycastEnd);
                    if (hitSomething && hit.collider != target.body) { continue; }
                }
                _sisterSightings.Add(new EncounterSighting3D(sister.actor, target.actor, Tick, target.position,
                    target.bodyCenter, target.world, target.groundSurface, EncounterEvidence3D.Sight));
                if (_sisterSightings.Count >= limit) { return; }
            }
        }

        private void SyncSightLines()
        {
            if (_synced) { return; }
            _synced = true;
            Mark(CaptureStep.SyncBegin);
            // 遭遇の観測は共有tickの前にも単独で実行されるため、その場で射線を同期する。
            Physics.SyncTransforms();
            Mark(CaptureStep.SyncEnd);
        }

        /// <summary>シスターが見ていない相手のうち、音を立てている相手を報告する。</summary>
        private void Listen(in Participant observer)
        {
            foreach (Participant target in _participants.Values)
            {
                if (CanSee(observer.actor, target.actor) || !CanReport(observer, target)
                    || !PerceptionLogic.CanHear(observer.perception, target.bodyCenter - observer.bodyCenter, target.isNoisy)) { continue; }
                ReportPerceived(observer, target, EncounterEvidence3D.Sound);
            }
        }

        /// <summary>知覚を個別に設定した個体が、視野と聴覚で気づいた相手を自分の陣営へ報告する。</summary>
        private void Look(in Participant observer, LayerMask obstructionLayers)
        {
            using ProfilerMarker.AutoScope sample = s_LookMarker.Auto();
            foreach (Participant target in _participants.Values)
            {
                if (!CanReport(observer, target)) { continue; }
                Mark(CaptureStep.DistanceCheck);
                Vector3 offset = target.bodyCenter - observer.bodyCenter;
                bool perceived = PerceptionLogic.IsSightCandidate(observer.perception, 0f, observer.forward, offset)
                    && HasLineOfSight(observer, target, offset, obstructionLayers);
                if (perceived || PerceptionLogic.CanHear(observer.perception, offset, target.isNoisy))
                {
                    ReportPerceived(observer, target, perceived ? EncounterEvidence3D.Sight : EncounterEvidence3D.Sound);
                }
            }
        }

        internal bool HasDirectSight(ActorRef observer, ActorRef target, float sightRange, LayerMask obstructionLayers)
        {
            if (!_participants.TryGetValue(observer, out Participant viewer)
                || !_participants.TryGetValue(target, out Participant subject) || !CanReport(viewer, subject)) { return false; }
            Vector3 offset = subject.bodyCenter - viewer.bodyCenter;
            return PerceptionLogic.IsSightCandidate(viewer.perception, sightRange, viewer.forward, offset)
                && HasLineOfSight(viewer, subject, offset, obstructionLayers);
        }

        private bool HasLineOfSight(in Participant observer, in Participant target, Vector3 offset, LayerMask obstructionLayers)
        {
            float distance = offset.magnitude;
            if (!(distance > 0f)) { return true; }
            SyncSightLines();
            Mark(CaptureStep.RaycastBegin);
            bool hitSomething = observer.world.Raycast(observer.bodyCenter, offset / distance, out RaycastHit hit, distance,
                obstructionLayers, QueryTriggerInteraction.Ignore);
            Mark(CaptureStep.RaycastEnd);
            return !hitSomething || hit.collider == target.body;
        }

        private void ReportPerceived(in Participant observer, in Participant target, EncounterEvidence3D evidence)
        {
            if (_contacts.TryGetValue(target.actor, out Contact current) && current.sighting.ObservationTick == Tick)
            {
                bool heard = evidence == EncounterEvidence3D.Sound;
                bool wasHeard = current.sighting.Evidence == EncounterEvidence3D.Sound;
                if (heard != wasHeard)
                {
                    if (heard) { return; }
                }
                else if (!_participants.TryGetValue(current.sighting.Observer, out Participant previous)
                    || !IsCloserObserver(observer, previous, target)) { return; }
            }
            EncounterSighting3D report = new(observer.actor, target.actor, Tick, target.position, target.bodyCenter,
                target.world, target.groundSurface, evidence);
            _contacts[target.actor] = new Contact(report, observer, target);
        }

        private static bool IsCloserObserver(in Participant candidate, in Participant current, in Participant target)
        {
            float candidateDistance = (candidate.bodyCenter - target.bodyCenter).sqrMagnitude;
            float currentDistance = (current.bodyCenter - target.bodyCenter).sqrMagnitude;
            return candidateDistance < currentDistance
                || (candidateDistance == currentDistance && CompareActors(candidate.actor, current.actor) < 0);
        }

        [NoAutoStaticsCleanup]
        private static readonly Comparison<(float distanceSquared, ActorRef actor)> s_CompareCandidates = CompareCandidates;

        private static int CompareCandidates((float distanceSquared, ActorRef actor) left, (float distanceSquared, ActorRef actor) right)
        {
            int result = left.distanceSquared.CompareTo(right.distanceSquared);
            return result != 0 ? result : CompareActors(left.actor, right.actor);
        }

        private static int CompareActors(ActorRef left, ActorRef right)
        {
            int result = left.Hash.CompareTo(right.Hash);
            return result != 0 ? result : left.Generation.CompareTo(right.Generation);
        }

        private static bool CanReport(in Participant observer, in Participant target) => observer.faction != target.faction
            && observer.scope == target.scope && observer.world == target.world;

        private static bool Opposed(CharacterBelong a, CharacterBelong b) => a == CharacterBelong.Ally && b == CharacterBelong.Enemy
            || a == CharacterBelong.Enemy && b == CharacterBelong.Ally;

        private static CharacterBelong BattleFaction(CharacterBelong belong) => belong & (CharacterBelong.Ally | CharacterBelong.Enemy);

        internal List<EncounterSighting3D> KnownTargetsFor(CharacterBelong faction) => faction == CharacterBelong.Ally ? _allySightings : _enemySightings;

        internal bool IsCommandParticipant(ActorRef actor, CharacterBelong faction)
            => _participants.TryGetValue(actor, out Participant participant) && participant.faction == faction && !participant.confused;

        internal bool TryFindGuardFocus(ActorRef owner, in EncounterSighting3D report,
            out ActorRef ally, out Vector3 facing)
        {
            ally = default;
            facing = default;
            if (!_participants.TryGetValue(report.Target, out Participant shield) || !shield.guarding
                || !_participants.TryGetValue(owner, out Participant mover)) { return false; }
            facing = shield.forward;
            Vector3 towardMover = mover.position - shield.position;
            towardMover.y = 0f;
            float alignment = Mathf.Max(0.94f, Vector3.Dot(facing, towardMover.normalized));
            foreach (Participant candidate in _participants.Values)
            {
                if (candidate.actor == owner || candidate.faction != mover.faction || !CanReport(shield, candidate)) { continue; }
                Vector3 offset = candidate.position - shield.position;
                if (offset.sqrMagnitude > 36f || Mathf.Abs(offset.y) > 1f) { continue; }
                offset.y = 0f;
                float dot = Vector3.Dot(facing, offset.normalized);
                if (dot <= alignment) { continue; }
                alignment = dot;
                ally = candidate.actor;
            }
            return ally.IsValid;
        }

        internal bool CanShareSquad(ActorRef member, ActorRef commander)
            => _participants.TryGetValue(member, out Participant actor)
                && _participants.TryGetValue(commander, out Participant leader) && actor.faction == leader.faction
                && !actor.confused && !leader.confused && actor.scope == leader.scope && actor.world == leader.world;

        internal void AccumulateCommandSummary(EncounterCommandSummary3D summary, ActionExecutionSystem execution,
            Dictionary<ActorRef, ActorRef> squadAssignments, ActorRef alliedCommander, ActorRef enemyCommander)
        {
            SoACharaDataDic data = GameManager.Data;
            foreach (Participant participant in _participants.Values)
            {
                if (participant.confused || !data.TryGetValue(participant.actor.Hash, out int index)) { continue; }
                int maxHp = data.GetCharacterVitalLimitsByIndex(index).maxHp;
                float hpFraction = maxHp > 0 ? (float)data.GetCharacterResourcesByIndex(index).currentHp / maxHp : 0f;
                if (!squadAssignments.TryGetValue(participant.actor, out ActorRef commander))
                {
                    ActorRef fallback = participant.faction == CharacterBelong.Ally ? alliedCommander : enemyCommander;
                    if (CanShareSquad(participant.actor, fallback)) { commander = fallback; }
                }
                summary.AddParticipant(participant.faction, commander, participant.position, hpFraction,
                    IsEngaged(in participant, execution));
            }
            foreach (EncounterSighting3D sighting in _allySightings)
            {
                summary.AddThreat(CharacterBelong.Ally, sighting.Position);
            }
            foreach (EncounterSighting3D sighting in _enemySightings)
            {
                summary.AddThreat(CharacterBelong.Enemy, sighting.Position);
            }
        }

        private bool IsEngaged(in Participant participant, ActionExecutionSystem execution)
        {
            execution.CopyActiveAttackTargets(participant.actor, _activeAttackTargets);
            foreach (ActorRef target in _activeAttackTargets)
            {
                if (_participants.TryGetValue(target, out Participant opponent) && CanReport(participant, opponent)) { return true; }
            }
            return false;
        }

        public IReadOnlyList<EncounterSighting3D> SightingsFor(CharacterBelong faction) => BattleFaction(faction) switch
        {
            CharacterBelong.Ally => _allySightings,
            CharacterBelong.Enemy => _enemySightings,
            _ => Array.Empty<EncounterSighting3D>(),
        };

        public bool CanSee(ActorRef observer, ActorRef target)
        {
            foreach (var sighting in _sisterSightings)
            {
                if (sighting.Observer == observer && sighting.Target == target) { return true; }
            }
            return false;
        }

        internal bool KnowsTarget(ActorRef recipient, ActorRef target) => target.IsValid && TryChooseSighting(recipient, target, out _);

        internal bool HasCurrentReport(ActorRef recipient, ActorRef reporter)
        {
            ActorRegistry actors = GameManager.Actors;
            if (recipient == reporter || actors == null || !actors.IsCurrent(recipient) || !actors.IsCurrent(reporter)
                || !_participants.TryGetValue(recipient, out Participant receiver)
                || !_participants.TryGetValue(reporter, out Participant source)
                || source.faction != receiver.faction || source.scope != receiver.scope || source.world != receiver.world)
            {
                return false;
            }
            foreach (EncounterSighting3D report in SightingsFrom(reporter, source.faction))
            {
                if (actors.IsCurrent(report.Target)) { return true; }
            }
            return false;
        }

        internal bool CanRetainSighting(ActorRef recipient, CharacterBelong faction, in EncounterSighting3D sighting)
            => sighting.ObservationTick < Tick
                && _participants.TryGetValue(recipient, out Participant observer)
                && _participants.TryGetValue(sighting.Observer, out Participant source)
                && _participants.TryGetValue(sighting.Target, out Participant target)
                && observer.faction == faction && observer.faction == source.faction && CanReport(observer, target)
                && observer.scope == source.scope && observer.world == sighting.World && observer.world == source.world;

        internal bool CanUseReport(ActorRef recipient, in EncounterSighting3D report)
            => _participants.TryGetValue(recipient, out Participant receiver) && _participants.TryGetValue(report.Target, out Participant target)
                && CanReport(receiver, target);

        public bool TryChooseSighting(ActorRef recipient, ActorRef preferred, out EncounterSighting3D best)
        {
            best = default;
            if (!_participants.TryGetValue(recipient, out Participant receiver)) { return false; }
            List<EncounterSighting3D> reports = KnownTargetsFor(receiver.faction);
            if (preferred.IsValid)
            {
                if (!_participants.TryGetValue(preferred, out Participant target) || !CanReport(receiver, target)
                    || !_targetIndices.TryGetValue(preferred, out int index)) { return false; }
                best = reports[index];
            }
            else
            {
                float nearest = float.PositiveInfinity;
                foreach (EncounterSighting3D report in reports)
                {
                    if (!CanUseReport(recipient, report)) { continue; }
                    float distance = (report.Position - receiver.position).sqrMagnitude;
                    if (!float.IsFinite(distance) || distance >= nearest) { continue; }
                    best = report;
                    nearest = distance;
                }
            }
            return best.Target.IsValid;
        }
    }
}
