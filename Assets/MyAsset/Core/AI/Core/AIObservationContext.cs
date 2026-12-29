using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    public readonly struct AIObservedGround3D
    {
        public Vector3 Feet { get; }
        public byte SceneSlot { get; }
        public ushort GroundSurfaceId { get; }
        public bool IsGrounded { get; }

        internal AIObservedGround3D(in ActorPose3D pose, in ActorMotion3D motion)
        {
            Feet = pose.feet;
            SceneSlot = motion.sceneSlot;
            GroundSurfaceId = motion.groundSurfaceId;
            IsGrounded = motion.IsGrounded;
        }
    }

    public static class AIFirstStrikeTiming
    {
        public static bool CanLandBefore(float recovery, float approach, float windup, float flight,
            float remaining, out float seconds)
        {
            seconds = recovery + approach + windup + flight;
            return recovery >= 0f && approach >= 0f && windup >= 0f && flight >= 0f
                && float.IsFinite(remaining) && seconds < remaining;
        }
    }

    /// <summary>AIが同じtickで読む値だけを捕捉する。SoAへの参照や戦闘定義全体を保持しない。</summary>
    public readonly struct AIActorObservation
    {
        public readonly ActorRef actor;
        public readonly Vector2 position;
        public readonly CharacterFlags flags;
        public readonly int currentHp;
        public readonly float hpPercent;
        public readonly float hpFraction;
        public readonly float mpPercent;
        public readonly float staminaPercent;
        public readonly float currentMp;
        public readonly float currentStamina;
        public readonly float armorPercent;
        public readonly int attackPower;
        public readonly int defensePower;
        public readonly Element weakPoints;
        public readonly bool lockedByPlayer;

        private AIActorObservation(ActorRef actor, Vector2 position, in CharacterResources vitals, in CharacterVitalLimits limits,
            in ActorCombatSummary combat, in CharacterFlags flags, bool lockedByPlayer)
        {
            this.actor = actor;
            this.lockedByPlayer = lockedByPlayer;
            this.position = position;
            this.flags = flags;
            currentHp = vitals.currentHp;
            // 条件と並び替えは従来の演算順が違うため、相互変換せずそれぞれ捕捉する。
            hpPercent = limits.maxHp > 0 ? 100f * vitals.currentHp / limits.maxHp : 0f;
            hpFraction = limits.maxHp > 0 ? (float)vitals.currentHp / limits.maxHp : 0f;
            mpPercent = limits.maxMp > 0 ? 100f * vitals.currentMp / limits.maxMp : 0f;
            staminaPercent = limits.maxStamina > 0 ? 100f * vitals.currentStamina / limits.maxStamina : 0f;
            currentMp = vitals.currentMp;
            currentStamina = vitals.currentStamina;
            armorPercent = limits.maxArmor > 0 ? 100f * vitals.currentArmor / limits.maxArmor : 0f;
            attackPower = combat.AttackPower;
            defensePower = combat.DefensePower;
            weakPoints = combat.WeakPoints;
        }

        internal AIActorObservation(ActorRef actor, Vector2 position, CharacterFlags flags, int currentHp,
            float hpPercent, float hpFraction, float mpPercent, float staminaPercent, float armorPercent,
            float currentMp, float currentStamina,
            int attackPower, int defensePower, Element weakPoints, bool lockedByPlayer)
        {
            this.lockedByPlayer = lockedByPlayer;
            this.actor = actor; this.position = position; this.flags = flags; this.currentHp = currentHp;
            this.hpPercent = hpPercent; this.hpFraction = hpFraction; this.mpPercent = mpPercent;
            this.staminaPercent = staminaPercent; this.armorPercent = armorPercent;
            this.currentMp = currentMp; this.currentStamina = currentStamina;
            this.attackPower = attackPower; this.defensePower = defensePower; this.weakPoints = weakPoints;
        }

        /// <summary>個別に組み立てた戦闘値をAI観測へ投影する。</summary>
        public static AIActorObservation Capture(ActorRef actor, in CharacterVitals vitals,
            in CombatStats combat, in CharacterFlags flags, bool lockedByPlayer = false, Vector2 planarPosition = default) =>
            new AIActorObservation(actor, planarPosition, vitals.Resources, vitals.Limits,
                ActorCombatSummary.From(combat), flags, lockedByPlayer);

        /// <summary>足元と確定済みの戦闘要約を現在の観測に取り込む。</summary>
        public static AIActorObservation CaptureFromSummary(ActorRef actor, in ActorPose3D pose, in CharacterVitals vitals,
            in ActorCombatSummary combat, in CharacterFlags flags, bool lockedByPlayer = false) =>
            CaptureFromSummary(actor, pose, vitals.Resources, vitals.Limits, combat, flags, lockedByPlayer);

        public static AIActorObservation CaptureFromSummary(ActorRef actor, in ActorPose3D pose,
            in CharacterResources vitals, in CharacterVitalLimits limits, in ActorCombatSummary combat,
            in CharacterFlags flags, bool lockedByPlayer = false) =>
            new AIActorObservation(actor, new Vector2(pose.feet.x, pose.feet.z), vitals, limits, combat, flags, lockedByPlayer);
    }

    internal readonly struct AIActorCandidate
    {
        private readonly AIActorIdentity _identity;
        internal readonly int index;
        internal readonly int row;
        internal readonly bool lockedByPlayer;

        internal AIActorCandidate(in AIActorIdentity identity, bool lockedByPlayer, int index = -1, int row = -1)
        {
            _identity = identity;
            this.lockedByPlayer = lockedByPlayer;
            this.index = index;
            this.row = row;
        }

        internal ActorRef actor => _identity.actor;
        internal Vector2 position => _identity.position;
        internal CharacterFlags flags => _identity.flags;
        internal int currentHp => _identity.currentHp;
    }

    /// <summary>3Dで直接観測した技の予備動作。実行カタログと共通実行器のIDを使う。</summary>
    public readonly struct AIObservedAttackWindup3D
    {
        public ActorRef Source { get; }
        public long ExecutionId { get; }
        public int DefinitionId { get; }
        public float PhaseElapsed { get; }

        public AIObservedAttackWindup3D(ActorRef source, long executionId, int definitionId, float phaseElapsed)
        {
            Source = source;
            ExecutionId = executionId;
            DefinitionId = definitionId;
            PhaseElapsed = phaseElapsed;
        }
    }

    /// <summary>同じ固定tickの判断器が共有する値snapshot。取得していない情報はfalseで返す。</summary>
    public sealed class AIObservationContext
    {
        public const float NearbyHostileProjectileRadius = 8f;

#if UNITY_INCLUDE_TESTS
        public static int SharedActorRowPayloadBytes => AIActorObservationTable.RowPayloadBytes;
#endif

        private enum Sight : byte { Unknown, Occluded, Visible }

        private struct SharedCandidate
        {
            public int row;
            public bool lockedByPlayer;
            public Sight sight;
        }

        private readonly Dictionary<int, AIActorObservation> _actors;
        private readonly AIActorObservationTable _sharedActors;
        private readonly Dictionary<int, int> _candidateIndices;
        private List<SharedCandidate> _sharedCandidates;
        private List<SharedCandidate> _previousCandidates;
        private readonly List<int> _hashes = new List<int>();
        private readonly Dictionary<(ActorRef owner, ActorRef source), float> _scores = new Dictionary<(ActorRef, ActorRef), float>();
        private readonly Dictionary<ActorRef, ActorRef> _lastAttackers = new Dictionary<ActorRef, ActorRef>();
        private readonly Dictionary<ActorRef, ActorRef> _targets = new Dictionary<ActorRef, ActorRef>();
        private readonly Dictionary<ActorRef, float> _stunRemaining = new Dictionary<ActorRef, float>();
        private readonly Dictionary<ActorRef, AIObservedGround3D> _actorGround = new();
        private readonly Dictionary<ActorRef, int> _nearbyHostileProjectileCounts = new Dictionary<ActorRef, int>();
        private readonly Dictionary<(ActorRef observer, ActorRef source), AIObservedAttackWindup3D> _attackWindups3D = new();
        private readonly Dictionary<(ActorRef owner, ActorRef target), bool> _targetLineOfSight = new();
        private readonly Dictionary<ActorRef, int> _targetCounts = new Dictionary<ActorRef, int>();
        private AIEventLog _eventLog;
        private bool _damageScoresAvailable;
        private bool _targetsAvailable;

        private ActorRef _protectedPlayer;
        private ActorRef _sightObserver;
        private Func<ActorRef, bool> _checkSight;
        private List<int> _confirmedHashes;
        private List<(float priority, int order, ActorRef actor)> _ranked;

        public ActorRef ProtectedPlayer => _checkSight == null || !_protectedPlayer.IsValid || ConfirmSight(_protectedPlayer)
            ? _protectedPlayer : default;
        internal ActorRef CandidateProtectedPlayer => _protectedPlayer;
        public long Tick { get; private set; }
        public float Time { get; private set; }
        public IReadOnlyList<int> ActorHashes => _checkSight == null ? _hashes : _confirmedHashes;
        internal IReadOnlyList<int> CandidateHashes => _hashes;

        internal bool DamageScoresAvailable => _damageScoresAvailable;
        internal bool TargetRelationsAvailable => _targetsAvailable;

        public AIObservationContext() => _actors = new Dictionary<int, AIActorObservation>();

        internal AIObservationContext(AIActorObservationTable sharedActors)
        {
            _sharedActors = sharedActors ?? throw new ArgumentNullException(nameof(sharedActors));
            _candidateIndices = new Dictionary<int, int>();
            _sharedCandidates = new List<SharedCandidate>();
            _previousCandidates = new List<SharedCandidate>();
        }

        /// <summary>個体の取得が終わったら、前回の観測で保持していた共有行を手放す。</summary>
        public void CompleteActorCapture()
        {
            if (_previousCandidates == null) { return; }
            ReleasePreviousActors();
            if (_previousCandidates.Capacity < _sharedCandidates.Capacity)
            {
                _previousCandidates.Capacity = _sharedCandidates.Capacity;
            }
        }

        private void ReleasePreviousActors()
        {
            foreach (SharedCandidate candidate in _previousCandidates) { _sharedActors.Release(candidate.row); }
            _previousCandidates.Clear();
        }

        /// <summary>観測者の破棄時に、この観測が保持している共有行を手放す。</summary>
        public void ReleaseSharedActors()
        {
            if (_sharedActors == null) { return; }
            ReleasePreviousActors();
            foreach (SharedCandidate candidate in _sharedCandidates) { _sharedActors.Release(candidate.row); }
            _sharedCandidates.Clear();
            _candidateIndices.Clear();
            _actorGround.Clear();
            _hashes.Clear();
            _confirmedHashes?.Clear();
        }

        internal bool TryGetLastAttacker(int ownerHash, out ActorRef attacker)
        {
            attacker = default;
            return TryGetObservedCandidate(ownerHash, out AIActorCandidate owner)
                && _lastAttackers.TryGetValue(owner.actor, out attacker) && ConfirmSight(attacker);
        }

        internal void CopyDamageScores(List<KeyValuePair<(ActorRef owner, ActorRef source), float>> output)
        {
            output.Clear();
            foreach (KeyValuePair<(ActorRef owner, ActorRef source), float> score in _scores)
            {
                output.Add(score);
            }
        }

        public void BeginSnapshot(long tick, float time)
        {
            Tick = tick;
            Time = time;
            _checkSight = null;
            _sightObserver = default;
            if (_sharedActors != null)
            {
                // 値が変わっていない行は、同じ観測者の再取得でもそのまま参照する。
                ReleasePreviousActors();
                (_previousCandidates, _sharedCandidates) = (_sharedCandidates, _previousCandidates);
                _candidateIndices.Clear();
            }
            _actors?.Clear(); _hashes.Clear(); _scores.Clear(); _lastAttackers.Clear();
            _targets.Clear(); _targetCounts.Clear(); _stunRemaining.Clear(); _targetLineOfSight.Clear();
            _actorGround.Clear();
            _nearbyHostileProjectileCounts.Clear();
            _attackWindups3D.Clear();
            _protectedPlayer = default;
            _eventLog = null;
            _damageScoresAvailable = false;
            _targetsAvailable = false;
        }

        public void AddActor(in AIActorObservation actor)
        {
            if (_sharedActors != null) { AddSharedActor(actor); return; }
            if (!actor.actor.IsValid) { return; }
            if (!_actors.TryGetValue(actor.actor.Hash, out AIActorObservation previous))
            {
                _hashes.Add(actor.actor.Hash);
            }
            else if (previous.actor != actor.actor)
            {
                ForgetReplacedActor(previous.actor);
            }
            _actors[actor.actor.Hash] = actor;
            ClearInvalidProtectedPlayer(actor);
        }

        /// <summary>個体を候補に登録し、新しい共有行を作った場合に真を返す。</summary>
        public bool AddSharedActor(in AIActorObservation actor)
        {
            if (!actor.actor.IsValid) { return false; }
            if (_sharedActors == null) { throw new InvalidOperationException("This observation does not use a shared actor table."); }
            int row = _sharedActors.Retain(actor, out bool added);
            SharedCandidate candidate = new SharedCandidate { row = row, lockedByPlayer = actor.lockedByPlayer };
            if (_candidateIndices.TryGetValue(actor.actor.Hash, out int index))
            {
                SharedCandidate previous = _sharedCandidates[index];
                ActorRef previousActor = _sharedActors.GetIdentity(previous.row).actor;
                if (previousActor == actor.actor) { candidate.sight = previous.sight; }
                else { ForgetReplacedActor(previousActor); }
                _sharedActors.Release(previous.row);
                _sharedCandidates[index] = candidate;
            }
            else
            {
                _candidateIndices.Add(actor.actor.Hash, _sharedCandidates.Count);
                _sharedCandidates.Add(candidate);
                _hashes.Add(actor.actor.Hash);
            }
            ClearInvalidProtectedPlayer(actor);
            return added;
        }

        private void ForgetReplacedActor(ActorRef previous)
        {
            ForgetTargetOf(previous);
            if (_targetCounts.Remove(previous))
            {
                foreach (int hash in _hashes)
                {
                    if (!TryGetCandidateView(hash, out AIActorCandidate owner)) { continue; }
                    if (_targets.TryGetValue(owner.actor, out ActorRef target) && target == previous) { _targets.Remove(owner.actor); }
                }
            }
            _stunRemaining.Remove(previous);
            _actorGround.Remove(previous);
            _nearbyHostileProjectileCounts.Remove(previous);
        }

        private void ClearInvalidProtectedPlayer(in AIActorObservation actor)
        {
            if (_protectedPlayer.Hash == actor.actor.Hash && (_protectedPlayer != actor.actor || !IsLiving(actor)))
            {
                _protectedPlayer = default;
            }
        }

        /// <summary>この観測では候補の安価な条件と優先順を先に評価し、必要になった個体だけを視認する。</summary>
        public void DeferCandidateSight(ActorRef observer, Func<ActorRef, bool> checkSight)
        {
            if (_sharedActors != null && _checkSight != null && _sightObserver != observer)
            {
                for (int i = 0; i < _sharedCandidates.Count; i++)
                {
                    SharedCandidate candidate = _sharedCandidates[i];
                    candidate.sight = Sight.Unknown;
                    _sharedCandidates[i] = candidate;
                }
            }
            _checkSight = checkSight;
            _sightObserver = observer;
            _confirmedHashes ??= new List<int>();
            _confirmedHashes.Clear();
            if (Contains(observer)) { _confirmedHashes.Add(observer.Hash); }
        }

        internal bool TryGetCandidateView(int hash, out AIActorCandidate actor)
        {
            if (_sharedActors == null)
            {
                if (_actors.TryGetValue(hash, out AIActorObservation local))
                {
                    actor = new AIActorCandidate(new AIActorIdentity(local), local.lockedByPlayer);
                    return true;
                }
            }
            else if (_candidateIndices.TryGetValue(hash, out int index))
            {
                SharedCandidate candidate = _sharedCandidates[index];
                actor = new AIActorCandidate(_sharedActors.GetIdentity(candidate.row), candidate.lockedByPlayer, index, candidate.row);
                return true;
            }
            actor = default;
            return false;
        }

        internal bool TryGetObservedCandidate(int hash, out AIActorCandidate actor)
        {
            if (TryGetCandidateView(hash, out actor) && ConfirmSight(actor)) { return true; }
            actor = default;
            return false;
        }

        internal AIActorVitals ReadVitals(in AIActorCandidate actor) => _sharedActors == null
            ? new AIActorVitals(_actors[actor.actor.Hash]) : _sharedActors.GetVitals(actor.row);

        internal AIActorCombat ReadCombat(in AIActorCandidate actor) => _sharedActors == null
            ? new AIActorCombat(_actors[actor.actor.Hash]) : _sharedActors.GetCombat(actor.row);

        internal bool ConfirmSight(ActorRef actor)
        {
            if (_checkSight == null || actor == _sightObserver) { return true; }
            if (_sharedActors != null)
            {
                return TryGetCandidateView(actor.Hash, out AIActorCandidate candidate)
                    && candidate.actor == actor && ConfirmSight(candidate);
            }
            if (!_targetLineOfSight.TryGetValue((_sightObserver, actor), out bool visible))
            {
                visible = _checkSight(actor);
                _targetLineOfSight.Add((_sightObserver, actor), visible);
                if (visible) { _confirmedHashes.Add(actor.Hash); }
            }
            return visible;
        }

        internal bool ConfirmSight(in AIActorCandidate actor)
        {
            if (_checkSight == null || actor.actor == _sightObserver) { return true; }
            if (actor.index < 0) { return ConfirmSight(actor.actor); }
            if (_targetLineOfSight.Count != 0
                && _targetLineOfSight.TryGetValue((_sightObserver, actor.actor), out bool recorded)) { return recorded; }

            SharedCandidate candidate = _sharedCandidates[actor.index];
            if (candidate.sight == Sight.Unknown)
            {
                bool visible = _checkSight(actor.actor);
                candidate.sight = visible ? Sight.Visible : Sight.Occluded;
                _sharedCandidates[actor.index] = candidate;
                if (visible) { _confirmedHashes.Add(actor.actor.Hash); }
            }
            return candidate.sight == Sight.Visible;
        }

        internal bool TrySelectBySight(in AITargetSelect select, int ownerHash, IReadOnlyList<int> candidates, out int target)
        {
            target = 0;
            if (_checkSight == null) { return false; }
            if (!TryGetObservedCandidate(ownerHash, out AIActorCandidate owner)) { return true; }

            AIManagedWorld world = new AIManagedWorld { observation = this, rankingCandidates = true };
            TargetFilter filter = select.EffectiveFilter;
            _ranked ??= new List<(float, int, ActorRef)>();
            _ranked.Clear();
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!TryGetCandidateView(candidates[i], out AIActorCandidate candidate)
                    || !AIQueryKernel.MatchesFilter(filter, owner, candidate, ref world, out _)
                    || !AIQueryKernel.TrySortValue(select.sortKey, ownerHash, owner, candidate, ref world, out float value)) { continue; }
                _ranked.Add((select.isDescending ? -value : value, i, candidate.actor));
            }
            _ranked.Sort((left, right) =>
            {
                int comparison = left.priority.CompareTo(right.priority);
                return comparison != 0 ? comparison : left.order.CompareTo(right.order);
            });
            foreach ((float priority, int order, ActorRef actor) candidate in _ranked)
            {
                if (!ConfirmSight(candidate.actor)) { continue; }
                target = candidate.actor.Hash;
                break;
            }
            return true;
        }

        public bool TryGetActor(int hash, out AIActorObservation actor)
        {
            if (_sharedActors == null)
            {
                if (_actors.TryGetValue(hash, out actor) && ConfirmSight(actor.actor)) { return true; }
            }
            else if (TryGetObservedCandidate(hash, out AIActorCandidate candidate))
            {
                actor = _sharedActors.Read(candidate.row, candidate.lockedByPlayer);
                return true;
            }
            actor = default;
            return false;
        }

        public bool TryGetActorReference(int hash, out ActorRef actor)
        {
            bool observed = TryGetObservedCandidate(hash, out AIActorCandidate candidate);
            actor = candidate.actor;
            return observed;
        }

        public bool Contains(ActorRef actor) => actor.IsValid && TryGetCandidateView(actor.Hash, out AIActorCandidate value)
            && value.actor == actor && ConfirmSight(value);

        public void SetObservedAttackWindup3D(ActorRef observer, in AIObservedAttackWindup3D windup)
        {
            if (Contains(observer) && Contains(windup.Source)) { _attackWindups3D[(observer, windup.Source)] = windup; }
        }

        public bool TryGetObservedAttackWindup3D(ActorRef observer, ActorRef source, out AIObservedAttackWindup3D windup)
        {
            if (_attackWindups3D.TryGetValue((observer, source), out windup) && Contains(observer) && Contains(source)) { return true; }
            windup = default;
            return false;
        }

        public void SetDamageScoresAvailable() => _damageScoresAvailable = true;
        public void SetTargetRelationsAvailable() => _targetsAvailable = true;

        public void SetProtectedPlayer(ActorRef player)
        {
            _protectedPlayer = TryGetObservedCandidate(player.Hash, out AIActorCandidate actor) && actor.actor == player
                && actor.currentHp > 0 && actor.flags.ActState != ActState.Dead && !actor.flags.IsVanished ? player : default;
        }

        private static bool IsLiving(in AIActorObservation actor) =>
            actor.currentHp > 0 && actor.flags.ActState != ActState.Dead && !actor.flags.IsVanished;

        public void SetStunRemaining(ActorRef actor, float seconds)
        {
            if (!Contains(actor)) { return; }
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f) { _stunRemaining.Remove(actor); }
            else { _stunRemaining[actor] = seconds; }
        }

        public bool TryGetStunRemaining(ActorRef actor, out float seconds)
        {
            if (TryGetCandidateStunRemaining(actor, out seconds) && Contains(actor)) { return true; }
            seconds = 0f;
            return false;
        }

        internal bool TryGetCandidateStunRemaining(ActorRef actor, out float seconds) =>
            _stunRemaining.TryGetValue(actor, out seconds);

        public void SetNearbyHostileProjectileCount(ActorRef observer, int count)
        {
            if (!Contains(observer) || count < 0) { return; }
            _nearbyHostileProjectileCounts[observer] = count;
        }

        public bool TryGetNearbyHostileProjectileCount(ActorRef observer, out int count)
        {
            count = 0;
            return Contains(observer) && _nearbyHostileProjectileCounts.TryGetValue(observer, out count);
        }

        public void SetTargetLineOfSight(ActorRef owner, ActorRef target, bool visible)
        {
            if (!Contains(owner) || !Contains(target)) { return; }
            _targetLineOfSight[(owner, target)] = visible;
        }

        public bool TryGetTargetLineOfSight(ActorRef owner, ActorRef target, out bool visible)
        {
            visible = false;
            if (!Contains(owner) || !Contains(target)) { return false; }
            if (_targetLineOfSight.TryGetValue((owner, target), out visible)) { return true; }
            if (_sharedActors == null || owner != _sightObserver || !_candidateIndices.TryGetValue(target.Hash, out int index))
            {
                return false;
            }
            Sight sight = _sharedCandidates[index].sight;
            visible = sight == Sight.Visible;
            return sight != Sight.Unknown;
        }

        public void RecordDamageScore(ActorRef owner, ActorRef source, float score)
        {
            if (Contains(owner) && Contains(source)) { _scores[(owner, source)] = score; }
        }

        public void SetActorGround(ActorRef actor, in ActorPose3D pose, in ActorMotion3D motion)
        {
            if (!TryGetCandidateView(actor.Hash, out AIActorCandidate candidate) || candidate.actor != actor) { return; }
            if (!motion.IsSampled || candidate.flags.IsVanished) { _actorGround.Remove(actor); }
            else { _actorGround[actor] = new AIObservedGround3D(pose, motion); }
        }

        public bool TryGetActorGround(ActorRef actor, out AIObservedGround3D ground)
        {
            if (_actorGround.TryGetValue(actor, out ground) && TryGetObservedCandidate(actor.Hash, out AIActorCandidate candidate)
                && candidate.actor == actor && !candidate.flags.IsVanished) { return true; }
            ground = default;
            return false;
        }

        /// <summary>持ち主の出来事の記録をこの観測で読めるようにする。数えるときはスナップショットの時刻を使う。</summary>
        public void SetEventLog(AIEventLog log)
        {
            if (log != null && Contains(log.Owner)) { _eventLog = log; }
        }

        internal bool TryCountEvents(int ownerHash, in AIEventQuery query, out int count)
        {
            count = 0;
            // 種類が未設定の条件と、確認待ちの変換済み条件は、比較の向きによらず成立させない。
            uint required = AIEventKinds.InterestOf(query.kind);
            if (required == 0 || query.isAwaitingReview || _eventLog == null || (_eventLog.Interest & required) != required
                || !TryGetObservedCandidate(ownerHash, out AIActorCandidate owner)
                || owner.actor != _eventLog.Owner) { return false; }
            count = _eventLog.CountMatching(query, Time);
            return true;
        }

        public void RecordLastAttacker(ActorRef owner, ActorRef source)
        {
            if (Contains(owner) && Contains(source)) { _lastAttackers[owner] = source; }
        }

        public bool TryGetDamageScore(int ownerHash, int sourceHash, out float score)
        {
            score = 0f;
            if (!_damageScoresAvailable || !TryGetObservedCandidate(ownerHash, out AIActorCandidate owner)
                || !TryGetObservedCandidate(sourceHash, out AIActorCandidate source)) { return false; }
            _scores.TryGetValue((owner.actor, source.actor), out score);
            return true;
        }

        internal bool TryGetCandidateDamageScore(int ownerHash, int sourceHash, out float score)
        {
            score = 0f;
            if (!_damageScoresAvailable || !TryGetCandidateView(ownerHash, out AIActorCandidate owner)
                || !TryGetCandidateView(sourceHash, out AIActorCandidate source)) { return false; }
            _scores.TryGetValue((owner.actor, source.actor), out score);
            return true;
        }

        internal void BeginTargetRelations()
        {
            _targets.Clear();
            _targetCounts.Clear();
            // 初回に全員が標的なしでも、次の観測で個体ごとに異なる標的を数えられるようにする。
            _targetCounts.EnsureCapacity(_hashes.Count);
            SetTargetRelationsAvailable();
        }

        /// <summary>所有者ごとに1件を更新する。defaultは観測済みの「標的なし」、観測外の標的は不明。</summary>
        public void RecordTarget(ActorRef owner, ActorRef target)
        {
            if (!Contains(owner)) { return; }
            if (_targets.TryGetValue(owner, out ActorRef previous) && previous == target) { return; }
            ForgetTargetOf(owner);
            if (target != default && !Contains(target)) { return; }
            _targets[owner] = target;
            if (!target.IsValid) { return; }
            _targetCounts.TryGetValue(target, out int count);
            _targetCounts[target] = count + 1;
        }

        private void ForgetTargetOf(ActorRef owner)
        {
            if (!_targets.TryGetValue(owner, out ActorRef previous)) { return; }
            _targets.Remove(owner);
            if (!previous.IsValid) { return; }
            int count = _targetCounts[previous];
            if (count == 1) { _targetCounts.Remove(previous); }
            else { _targetCounts[previous] = count - 1; }
        }

        public bool TryGetTargetOf(ActorRef owner, out ActorRef target)
        {
            if (TryGetCandidateTargetOf(owner, out target) && Contains(owner)) { return true; }
            target = default;
            return false;
        }

        internal bool TryGetCandidateTargetOf(ActorRef owner, out ActorRef target)
        {
            target = default;
            return _targetsAvailable && _targets.TryGetValue(owner, out target);
        }

        public bool TryGetTargetingCount(int targetHash, out int count)
        {
            count = 0;
            return _targetsAvailable && TryGetObservedCandidate(targetHash, out AIActorCandidate target)
                && TryGetCandidateTargetingCount(target.actor, out count);
        }

        internal bool TryGetCandidateTargetingCount(ActorRef target, out int count)
        {
            count = 0;
            if (!_targetsAvailable) { return false; }
            _targetCounts.TryGetValue(target, out count);
            return true;
        }

        public bool Matches(in TargetFilter filter, int ownerHash, in AIActorObservation candidate)
        {
            if (!Contains(candidate.actor)) { return false; }
            AIManagedWorld world = new AIManagedWorld { observation = this };
            return AIQueryKernel.MatchesFilter(filter, ownerHash, candidate.actor.Hash, ref world);
        }

        public bool TryGetConditionValue(in AICondition condition, int ownerHash, int targetHash, out float value)
        {
            AIManagedWorld world = new AIManagedWorld { observation = this };
            return AIQueryKernel.TryConditionValue(condition, ownerHash, targetHash, ref world, out value);
        }

        public bool TryGetSortValue(TargetSortKey key, int ownerHash, int targetHash, out float value)
        {
            AIManagedWorld world = new AIManagedWorld { observation = this };
            return AIQueryKernel.TrySortValue(key, ownerHash, targetHash, ref world, out value);
        }
    }
}
