using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>コーディネーターが指定する参加個体の目撃だけを固定し、観測側の陣営で分ける。</summary>
    internal sealed class EncounterObservation3D
    {
        private readonly struct Participant
        {
            public readonly ActorRef actor;
            public readonly CharacterBelong faction;
            public readonly Scene scope;
            public readonly PhysicsScene world;
            public readonly CharacterController body;
            public readonly Vector3 bodyCenter;
            public readonly Vector3 position;
            public readonly Collider groundSurface;

            /// <summary>位置・胴の中心・接地面は空間情報の表から読む。射線の命中判定に使う胴のコライダーだけを物体から持つ。</summary>
            public Participant(ActorRef actor, CharacterBelong faction, Scene scope, PhysicsScene world, CharacterController body,
                in ActorPose3D pose, in ActorBody3D shape, Collider ground)
            {
                this.actor = actor;
                this.faction = faction;
                this.scope = scope;
                this.world = world;
                this.body = body;
                bodyCenter = shape.center;
                position = pose.feet;
                groundSurface = CaptureGround(ground, world);
            }

            private static Collider CaptureGround(Collider ground, PhysicsScene world)
            {
                if (ground == null || !ground.enabled) { return null; }
                GameObject floor = ground.gameObject;
                Scene floorScene = floor.scene;
                return floor.activeInHierarchy && floorScene.isLoaded && floorScene.GetPhysicsScene() == world ? ground : null;
            }
        }

        private static readonly Comparison<Participant> s_CompareParticipants = CompareParticipants;
        private readonly List<Participant> _participants = new List<Participant>(24);
        private readonly Dictionary<ActorRef, Participant> _participantsByActor = new Dictionary<ActorRef, Participant>(24);
        private readonly HashSet<(ActorRef observer, ActorRef target)> _visiblePairs = new HashSet<(ActorRef, ActorRef)>();
        private readonly List<EncounterSighting3D> _allySightings = new List<EncounterSighting3D>(24);
        private readonly List<EncounterSighting3D> _enemySightings = new List<EncounterSighting3D>(24);
        // The first report for each target preserves the encounter's original distance tie order.
        private readonly List<(EncounterSighting3D sighting, Scene scope)> _allyTargets = new();
        private readonly List<(EncounterSighting3D sighting, Scene scope)> _enemyTargets = new();
        private bool[] _targetReported = Array.Empty<bool>();
        private readonly IReadOnlyList<EncounterSighting3D> _allyView;
        private readonly IReadOnlyList<EncounterSighting3D> _enemyView;

        public EncounterObservation3D()
        {
            _allyView = _allySightings.AsReadOnly();
            _enemyView = _enemySightings.AsReadOnly();
        }

        public long Tick { get; private set; }

        /// <summary>同じ範囲と物理空間にいる相手を確認する。遭遇範囲の指定時は参加資格の検査を呼び出し側が行う。</summary>
        public void Capture(IReadOnlyList<ActorRef> participants, float sightRange, LayerMask obstructionLayers, Scene encounterScope = default)
        {
            Tick++;
            _participants.Clear();
            _participantsByActor.Clear();
            _visiblePairs.Clear();
            _allySightings.Clear();
            _enemySightings.Clear();
            _allyTargets.Clear();
            _enemyTargets.Clear();
            if (participants == null || participants.Count == 0 || !(sightRange > 0f) || !float.IsFinite(sightRange))
            {
                return;
            }

            // 射線は物理側の位置を使うので同期する。位置は観測の時点の値が要るため、表を全行書き直してから読む。
            Physics.SyncTransforms();
            GameManager.SampleCharacterSpatial();
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null) { return; }
            for (int i = 0; i < participants.Count; i++)
            {
                ActorRef actor = participants[i];
                if (_participantsByActor.ContainsKey(actor) || !MultiLockTargeting3D.TryGetActor(actor, out CharacterActor3D character)
                    || !spatial.TryGetSampled(actor, out ActorPose3D pose, out ActorMotion3D motion, out ActorBody3D shape)
                    || !spatial.Worlds.TryGetScene(motion.worldSlot, out PhysicsScene world))
                {
                    continue;
                }

                CharacterBelong faction = BattleFaction(GameManager.Data.GetFlags(actor.Hash).Belong);
                if (faction == CharacterBelong.Ally || faction == CharacterBelong.Enemy)
                {
                    Scene scope = encounterScope.IsValid() ? encounterScope : character.gameObject.scene;
                    var participant = new Participant(actor, faction, scope, world, character.Body, pose, shape,
                        spatial.Surfaces.Resolve(motion.groundSurfaceId));
                    _participants.Add(participant);
                    _participantsByActor.Add(actor, participant);
                }
            }

            _participants.Sort(s_CompareParticipants);
            if (_targetReported.Length < _participants.Count) { _targetReported = new bool[_participants.Capacity]; }
            else { Array.Clear(_targetReported, 0, _participants.Count); }
            float rangeSquared = sightRange * sightRange;
            foreach (Participant observer in _participants)
            {
                List<EncounterSighting3D> sightings = observer.faction == CharacterBelong.Ally ? _allySightings : _enemySightings;
                List<(EncounterSighting3D sighting, Scene scope)> targets = observer.faction == CharacterBelong.Ally ? _allyTargets : _enemyTargets;
                for (int i = 0; i < _participants.Count; i++)
                {
                    Participant target = _participants[i];
                    if (observer.faction == target.faction || observer.scope != target.scope || observer.world != target.world
                        || !HasSight(observer, target, rangeSquared, obstructionLayers))
                    {
                        continue;
                    }

                    var sighting = new EncounterSighting3D(observer.actor, target.actor, Tick, target.position,
                        target.bodyCenter, target.world, target.groundSurface);
                    sightings.Add(sighting);
                    if (!_targetReported[i])
                    {
                        targets.Add((sighting, target.scope));
                        _targetReported[i] = true;
                    }
                    _visiblePairs.Add((observer.actor, target.actor));
                }
            }
        }

        /// <summary>指定陣営が最後の観測で得た目撃。登録識別子の順で列挙する。</summary>
        public IReadOnlyList<EncounterSighting3D> SightingsFor(CharacterBelong faction)
        {
            switch (BattleFaction(faction))
            {
                case CharacterBelong.Ally: return _allyView;
                case CharacterBelong.Enemy: return _enemyView;
                default: return Array.Empty<EncounterSighting3D>();
            }
        }

        /// <summary>最後に固定した観測を、その時点の世代付き参照で確認する。</summary>
        public bool CanSee(ActorRef observer, ActorRef target) => _visiblePairs.Contains((observer, target));

        internal bool HasCurrentReport(ActorRef recipient, ActorRef reporter)
        {
            ActorRegistry actors = GameManager.Actors;
            if (recipient == reporter || actors == null || !actors.IsCurrent(recipient) || !actors.IsCurrent(reporter)
                || !_participantsByActor.TryGetValue(recipient, out Participant receiver)
                || !_participantsByActor.TryGetValue(reporter, out Participant source)
                || source.faction != receiver.faction || source.scope != receiver.scope || source.world != receiver.world)
            {
                return false;
            }

            foreach (EncounterSighting3D sighting in SightingsFor(source.faction))
            {
                if (sighting.Observer == reporter && sighting.ObservationTick == Tick
                    && sighting.World == receiver.world && actors.IsCurrent(sighting.Target)) { return true; }
            }
            return false;
        }

        internal bool CanRetainSighting(ActorRef recipient, CharacterBelong faction, in EncounterSighting3D sighting)
            => sighting.ObservationTick < Tick
                && _participantsByActor.TryGetValue(recipient, out Participant observer)
                && _participantsByActor.TryGetValue(sighting.Observer, out Participant source)
                && _participantsByActor.TryGetValue(sighting.Target, out Participant target)
                && observer.faction == faction && observer.faction == source.faction && observer.faction != target.faction
                && observer.scope == source.scope && observer.scope == target.scope
                && observer.world == sighting.World && observer.world == target.world && observer.world == source.world;

        /// <summary>観測時の位置から最も近い目撃を選ぶ。同じ相手なら自身の目撃を優先する。</summary>
        public bool TryChooseSighting(ActorRef recipient, ActorRef preferred, out EncounterSighting3D best)
        {
            best = default;
            if (!_participantsByActor.TryGetValue(recipient, out Participant observer)) { return false; }

            float distanceSquared = float.PositiveInfinity;
            List<(EncounterSighting3D sighting, Scene scope)> targets = observer.faction == CharacterBelong.Ally ? _allyTargets : _enemyTargets;
            foreach ((EncounterSighting3D sighting, Scene scope) in targets)
            {
                if (scope != observer.scope || sighting.World != observer.world
                    || (preferred.IsValid && sighting.Target != preferred)) { continue; }
                float candidateDistance = (sighting.Position - observer.position).sqrMagnitude;
                if (candidateDistance >= distanceSquared) { continue; }
                distanceSquared = candidateDistance;
                best = sighting;
            }
            if (best.Target.IsValid && best.Observer != recipient && CanSee(recipient, best.Target))
            {
                best = new EncounterSighting3D(recipient, best.Target, Tick, best.Position, best.TargetCenter,
                    best.World, best.GroundSurface);
            }
            return best.Target.IsValid;
        }

        private static bool HasSight(in Participant observer, in Participant target, float rangeSquared, LayerMask obstructionLayers)
        {
            Vector3 offset = target.bodyCenter - observer.bodyCenter;
            float distanceSquared = offset.sqrMagnitude;
            if (!float.IsFinite(distanceSquared) || distanceSquared > rangeSquared) { return false; }
            if (distanceSquared <= 0f) { return true; }

            float distance = Mathf.Sqrt(distanceSquared);
            return !observer.world.Raycast(observer.bodyCenter, offset / distance, out RaycastHit hit, distance,
                obstructionLayers, QueryTriggerInteraction.Ignore) || hit.collider == target.body;
        }

        private static CharacterBelong BattleFaction(CharacterBelong belong) => belong & (CharacterBelong.Ally | CharacterBelong.Enemy);

        private static int CompareParticipants(Participant left, Participant right)
        {
            int hashOrder = left.actor.Hash.CompareTo(right.actor.Hash);
            return hashOrder != 0 ? hashOrder : left.actor.Generation.CompareTo(right.actor.Generation);
        }
    }
}
