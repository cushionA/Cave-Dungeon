using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>3Dで見えている個体を既存の戦術評価に渡し、その行動を3Dで実行する。</summary>
    internal sealed class CompanionTactics3D : IActionCommandBackend, IModeActionCancellation, IDisposable
    {
        private const float k_ModeDecisionInterval = 0.25f;
        private const float k_MinimumModeDwell = 0.25f;
        private static readonly ProfilerMarker s_CaptureMarker = new("CompanionTactics3D.Capture");

        private readonly CharacterActor3D _owner;
        private readonly ActorRef _ownerRef;
        private readonly CharacterActor3D _knight;
        private readonly PlayerCharacterInput3D _knightInput;
        private readonly GameActionRuntime _actions;
        private readonly GameEvents _events;
        private readonly SaveManager _saves;
        private readonly AttackInfo[] _attacks;
        private readonly string[] _attackIds;
        private readonly float _sightRange;
        private readonly LayerMask _obstructionLayers;
        private readonly float _followDistance;
        private readonly Func<ActorRef, bool> _checkSight;
        private readonly AIObservationContext _observation;
        private readonly List<int> _hashes = new List<int>();
        private readonly List<ActorRef> _previous = new List<ActorRef>();
        private readonly AITargetRelations _targets = new AITargetRelations();
        private readonly JudgmentLoop _judgment;
        private readonly ModeController _modes;
        private (bool mode, bool transitions)[] _needsActorScan = Array.Empty<(bool, bool)>();
        private long _modeAttempt;
        private ushort _modeBeforeOrder;
        private string _manualModeToSubmit;
        private int _manualModeDeadline;
        private CompanionAIConfig? _nextConfig;
        private int _modeTick;
        private long _tick;
        private long _instance;
        private ActionCommandKind _motion;
        private ActorRef _motionTarget;
        private ActorRef _lastAttacker;
        private ulong _lastAttackerLoadRevision;
        private float _motionEnd;

        public int ActiveModeIndex => _modes.CurrentModeIndex;
        public bool IsExecuting => _instance != 0 && _actions.Execution.TryGetInstance(_instance, out _);
        public event Action OnActionCompleted;

        internal CompanionTactics3D(CharacterActor3D owner, CharacterActor3D knight, GameActionRuntime actions,
            AttackInfo[] attacks, float sightRange, LayerMask obstructionLayers, float followDistance)
        {
            _owner = owner;
            _ownerRef = owner.Actor;
            _knight = knight;
            _knightInput = knight != null ? knight.GetComponent<PlayerCharacterInput3D>() : null;
            _actions = actions;
            _events = GameManager.Events;
            _saves = GameManager.Saves;
            _attacks = attacks ?? Array.Empty<AttackInfo>();
            _attackIds = Array.ConvertAll(_attacks, attack => attack != null ? attack.PersistentId : null);
            _sightRange = sightRange;
            _obstructionLayers = obstructionLayers;
            _followDistance = followDistance;
            _checkSight = CheckCandidateSight;
            _observation = GameManager.CreateActorObservation();
            ActionExecutor executor = new ActionExecutor();
            executor.SetExecutionBackend(this);
            _judgment = new JudgmentLoop(executor, GameManager.Data, _ownerRef.Hash);
            _modes = new ModeController(_judgment);
            _events.OnDamageDealtEvent += RecordIncomingHit;
        }

        private bool CanChangeMode()
        {
            if (_motion != ActionCommandKind.Unsupported && Time.fixedTime < _motionEnd) { return false; }
            if (_instance != 0 && _actions.Execution.TryGetInstance(_instance, out ActionExecution ownAction)
                && !ownAction.canCancel) { return false; }
            return !_actions.Execution.GetPrimary(_ownerRef.Hash, out ActionExecution primary)
                || primary.instanceId == _instance;
        }

        internal void SetConfig(CompanionAIConfig config)
        {
            _manualModeToSubmit = null;
            if (_modeAttempt != 0)
            {
                _nextConfig = config;
                return;
            }
            ApplyConfig(config, IsModeReorder(config.modes));
        }

        internal void SetManualMode(string decisionModeId, float timeout)
        {
            float seconds = float.IsFinite(timeout) && timeout > 0f
                ? timeout : CompanionAIConfig.k_DefaultManualOverrideTimeoutSeconds;
            _modes.Withdraw(ModeProposalSource.Manual);
            _manualModeToSubmit = decisionModeId;
            _manualModeDeadline = TickAfter(seconds, Time.fixedDeltaTime);
        }

        private int TickAfter(float seconds, float deltaTime)
        {
            double ticks = Math.Ceiling(seconds / (double)deltaTime);
            return _modeTick + (int)Math.Clamp(ticks, 1d, int.MaxValue - (double)_modeTick);
        }

        private void SubmitManualMode()
        {
            if (_manualModeToSubmit == null) { return; }
            if (_modeTick > _manualModeDeadline)
            {
                _manualModeToSubmit = null;
                return;
            }
            if (!_modes.TryGetModeId(_manualModeToSubmit, out ushort modeId)) { return; }
            _modes.Submit(new ModeProposal(modeId, ModeProposalSource.Manual, _manualModeDeadline), _modeTick);
            _manualModeToSubmit = null;
        }

        private void UpdateOrderMode(long attempt, int modeIndex)
        {
            if (_nextConfig.HasValue) { return; }
            if (attempt != 0 && _modes.TryGetModeId(modeIndex, out ushort modeId))
            {
                _modes.Submit(new ModeProposal(modeId, ModeProposalSource.Order), _modeTick);
            }
            else if (attempt == 0 && _modeAttempt != 0)
            {
                _modes.Submit(new ModeProposal(_modeBeforeOrder, ModeProposalSource.Order), _modeTick);
            }
            else
            {
                _modes.Withdraw(ModeProposalSource.Order);
            }
        }

        private void ApplyConfig(CompanionAIConfig config, bool preserveCurrentMode = false)
        {
            _needsActorScan = GetActorScanRequirements(config);
            _modes.SetModes(config.modes, config.modeTransitionRules, _modeTick, preserveCurrentMode);
            _judgment.ResetTargetAfterModeConfiguration();
        }

        private bool IsModeReorder(AIMode[] modes)
        {
            if (modes == null || modes.Length != _needsActorScan.Length) { return false; }
            bool reordered = false;
            for (int i = 0; i < modes.Length; i++)
            {
                if (!_modes.TryGetModeId(modes[i].decisionModeId, out ushort modeId)
                    || !_modes.TryGetModeIndex(modeId, out int oldIndex)) { return false; }
                reordered |= i != oldIndex;
            }
            return reordered;
        }

        private static (bool mode, bool transitions)[] GetActorScanRequirements(CompanionAIConfig config)
        {
            AIMode[] modes = config.modes ?? Array.Empty<AIMode>();
            (bool mode, bool transitions)[] needs = new (bool mode, bool transitions)[modes.Length];
            for (int i = 0; i < modes.Length; i++)
            {
                AIMode mode = modes[i];
                needs[i].mode = mode.targetRules is { Length: > 0 }
                    || mode.actionRules != null && Array.Exists(mode.actionRules, rule => NeedsOtherActors(rule.conditions));
            }
            foreach (ModeTransitionRule rule in config.modeTransitionRules ?? Array.Empty<ModeTransitionRule>())
            {
                // 遷移が成立すると同じ判断内で移行先の戦術が同じ観測を読む。
                bool targetNeedsActors = (uint)rule.targetModeIndex < (uint)needs.Length && needs[rule.targetModeIndex].mode;
                if (!targetNeedsActors && !NeedsOtherActors(rule.conditions)) { continue; }
                for (int i = 0; i < needs.Length; i++)
                {
                    if (rule.sourceModeIndex < 0 || rule.sourceModeIndex == i) { needs[i].transitions = true; }
                }
            }
            return needs;
        }

        private static bool NeedsOtherActors(AICondition[] conditions) => conditions != null
            && Array.Exists(conditions, condition => condition.conditionType switch
            {
                AIConditionType.HpRatio or AIConditionType.MpRatio or AIConditionType.StaminaRatio or AIConditionType.ArmorRatio
                    or AIConditionType.MpAmount or AIConditionType.StaminaAmount => !condition.filter.includeSelf,
                AIConditionType.SelfActState or AIConditionType.NearbyHostileProjectileCount => false,
                _ => true,
            });

        void IActionExecutionBackend.Tick(float deltaTime)
        {
            if (_instance != 0 && !IsExecuting)
            {
                _instance = 0;
                OnActionCompleted?.Invoke();
            }
        }

        internal void Evaluate(float deltaTime)
            => Evaluate(deltaTime, 0, 0, permitModeChange: true, evaluateActions: true);

        internal bool Evaluate(float deltaTime, long orderAttempt, int orderMode, bool permitModeChange,
            bool evaluateActions, bool evaluateAutonomous = true)
        {
            _modeTick++;
            if (_nextConfig.HasValue && permitModeChange && CanChangeMode())
            {
                ApplyConfig(_nextConfig.Value);
                _nextConfig = null;
                _modeBeforeOrder = _modes.CurrentModeId;
                _modeAttempt = 0;
                return false;
            }
            if (_needsActorScan.Length == 0) { return false; }

            SubmitManualMode();
            UpdateOrderMode(orderAttempt, orderMode);
            bool hasExternalProposal = _modes.TryGetPendingMode(_modeTick, out ModeProposal proposal)
                && proposal.Source != ModeProposalSource.Autonomous;
            bool evaluateTransitions = evaluateAutonomous && !hasExternalProposal && !_nextConfig.HasValue && permitModeChange
                && _modeTick >= _modes.State.NextJudgeTick && _modes.HasTransitionRules;
            bool hasObservation = false;
            if (evaluateActions || evaluateTransitions)
            {
                (bool mode, bool transitions) needs = _needsActorScan[_modes.CurrentModeIndex];
                bool pendingNeedsActors = _modes.TryGetModeIndex(proposal.ModeId, out int pendingIndex)
                    && _needsActorScan[pendingIndex].mode;
                Capture(needs.mode || pendingNeedsActors || (evaluateTransitions && needs.transitions)
                    || _judgment.CurrentTargetHash != 0);
                hasObservation = _judgment.UseObservation(_observation, _targets);
            }
            if (evaluateTransitions && hasObservation)
            {
                int nextTick = TickAfter(k_ModeDecisionInterval, deltaTime);
                _modes.ScheduleAutonomous(nextTick);
                _modes.Withdraw(ModeProposalSource.Autonomous);
                if (_modes.TryProposeAutonomous(_ownerRef.Hash, _judgment.CurrentTargetHash, _observation,
                    _modeTick, out ModeProposal transition))
                {
                    _modes.Submit(new ModeProposal(transition.ModeId, transition.Source, nextTick - 1, transition.Reason), _modeTick);
                }
            }
            else if (hasExternalProposal || !evaluateAutonomous)
            {
                _modes.Withdraw(ModeProposalSource.Autonomous);
            }

            bool accepted = ResolveMode(orderAttempt, permitModeChange, deltaTime, out bool waitForBoundary);
            if (evaluateActions && hasObservation && !waitForBoundary)
            {
                _judgment.Tick(deltaTime, null, Time.fixedTime);
            }
            return accepted;
        }

        private bool ResolveMode(long orderAttempt, bool permitModeChange, float deltaTime, out bool waitForBoundary)
        {
            waitForBoundary = _nextConfig.HasValue;
            if (!_modes.TryGetPendingMode(_modeTick, out ModeProposal proposal))
            {
                if (_modes.State.PendingModeId != 0)
                {
                    _modes.Resolve(_modeTick, canCancel: false, minDwellTicks: 0);
                }
                return false;
            }

            bool newOrderBoundary = proposal.Source == ModeProposalSource.Order && orderAttempt != _modeAttempt;
            ushort previousMode = _modes.CurrentModeId;
            bool changesMode = proposal.ModeId != previousMode;
            bool canChange = permitModeChange && (!changesMode && !newOrderBoundary || CanChangeMode());
            int minimumDwellTicks = Mathf.CeilToInt(k_MinimumModeDwell / deltaTime);
            _modes.Resolve(_modeTick, canChange, minimumDwellTicks, waitForBoundaryWhenUnchanged: newOrderBoundary);
            if (_modes.State.PendingModeId != 0)
            {
                // 古いモードの持続行動を積み直すと切替境界に到達できない。
                waitForBoundary |= !canChange;
                return false;
            }
            if (_modes.State.Source != ModeProposalSource.Order || _modes.CurrentModeId != proposal.ModeId
                || proposal.Source != ModeProposalSource.Order) { return false; }

            if (orderAttempt == 0)
            {
                _modeAttempt = 0;
                _modes.Withdraw(ModeProposalSource.Order);
                return false;
            }
            if (_modeAttempt == 0) { _modeBeforeOrder = previousMode; }
            _modeAttempt = orderAttempt;
            return true;
        }

#if UNITY_INCLUDE_TESTS
        /// <summary>全可視個体の検証用スナップショット。次の判断までに読み終える。</summary>
        internal AIObservationContext Capture()
        {
            Capture(true);
            foreach (int hash in _hashes) { _observation.TryGetActorReference(hash, out _); }
            return _observation;
        }
#endif

        private void Capture(bool scanActors)
        {
            using ProfilerMarker.AutoScope sample = s_CaptureMarker.Auto();
            _observation.BeginSnapshot(++_tick, Time.fixedTime);
            PhysicsScene world = _owner.gameObject.scene.GetPhysicsScene();
            SoACharaDataDic data = GameManager.Data;
            ActorRegistry actors = GameManager.Actors;
            _hashes.Clear();
#if UNITY_INCLUDE_TESTS
            BuiltActorRows = 0;
#endif
            ActionTargetSelection playerLocks = default;
            if (scanActors)
            {
                data.GetAllHashes(_hashes);
                IReadOnlyList<ActorRef> marks = _knightInput != null ? _knightInput.MultiLockTargets : Array.Empty<ActorRef>();
                for (int i = 0; i < marks.Count; i++) { playerLocks.TryAdd(marks[i]); }
            }
            else
            {
                _hashes.Add(_ownerRef.Hash);
            }
            if (scanActors || _judgment.RequiresNearbyHostileProjectileCount) { Physics.SyncTransforms(); }
            Vector3 origin = scanActors ? _owner.Body.bounds.center : default;
            foreach (int hash in _hashes)
            {
                if (!actors.TryGet(hash, out ActorRef reference) || !data.TryGetValue(hash, out int dataIndex)
                    || data.GetManagedCharacterByIndex(dataIndex) is not CharacterActor3D actor
                    || actor == null || actor.Actor != reference) { continue; }

                ref readonly CharacterVitals currentVitals = ref data.GetCharacterVitalsByIndex(dataIndex);
                ref readonly CharacterFlags flags = ref data.GetCharacterFlagsByIndex(dataIndex);
                if (currentVitals.currentHp <= 0 || flags.IsVanished || !actor.Body.enabled
                    || actor.gameObject.scene.GetPhysicsScene() != world
                    || (actor != _owner && !(Vector3.Distance(origin, actor.Body.bounds.center) <= _sightRange))) { continue; }

                // 探索の判断は固定更新末の空間表同期より前にも行うので、その場の足元を読む。
                Vector3 position = actor.Motor.FeetPosition;
                CharacterVitals vitals = currentVitals;
                vitals.position = new Vector2(position.x, position.z);
                AIActorObservation observed = AIActorObservation.CaptureFromSummary(reference, vitals,
                    data.GetActorCombatSummaryByIndex(dataIndex), flags, lockedByPlayer: playerLocks.Contains(reference));
#if UNITY_INCLUDE_TESTS
                if (_observation.AddSharedActor(observed)) { BuiltActorRows++; }
#else
                _observation.AddSharedActor(observed);
#endif
                _targets.Register(reference);
            }
            _observation.CompleteActorCapture();
            if (scanActors) { _actions.CaptureObservedAttackWindups3D(_observation, _ownerRef); }
            foreach (ActorRef previous in _previous)
            {
                if (!_observation.Contains(previous)) { _targets.Remove(previous); }
            }
            _previous.Clear();
            IReadOnlyList<int> observedHashes = _observation.ActorHashes;
            for (int i = 0; i < observedHashes.Count; i++)
            {
                if (!_observation.TryGetActorReference(observedHashes[i], out ActorRef actor)) { continue; }
                _previous.Add(actor);
            }
            ProjectileManager3D projectiles = _judgment.RequiresNearbyHostileProjectileCount ? GameManager.Projectiles3D : null;
            if (projectiles != null && projectiles.isActiveAndEnabled && _observation.Contains(_ownerRef))
            {
                int count = projectiles.CountNearbyHostileProjectiles(_owner, AIObservationContext.NearbyHostileProjectileRadius);
                _observation.SetNearbyHostileProjectileCount(_ownerRef, count);
            }
            if (_knight != null) { _observation.SetProtectedPlayer(_knight.Actor); }
            if (_lastAttacker.IsValid && _lastAttackerLoadRevision == _saves.LoadRevision)
            {
                _observation.RecordLastAttacker(_ownerRef, _lastAttacker);
            }
            if (scanActors) { _observation.DeferCandidateSight(_ownerRef, _checkSight); }
        }

        private bool CheckCandidateSight(ActorRef candidate) =>
            MultiLockTargeting3D.TryGetActor(candidate, out CharacterActor3D target)
                && target.gameObject.scene.GetPhysicsScene() == _owner.gameObject.scene.GetPhysicsScene()
                && CanSee(_owner, target, _sightRange, _obstructionLayers);

        private void RecordIncomingHit(DamageResult hit, int _, int __)
        {
            if (hit.defenderRef != _ownerRef || hit.totalDamage <= 0 || !hit.attackerRef.IsValid
                || _saves.IsApplyingLoad) { return; }

            _lastAttacker = hit.attackerRef;
            _lastAttackerLoadRevision = _saves.LoadRevision;
        }

#if UNITY_INCLUDE_TESTS
        internal static long SightRaycastCount { get; private set; }
        internal int ScannedActorCount => _hashes.Count;
        internal IReadOnlyList<ActorRef> CapturedActors => _previous;
        internal int BuiltActorRows { get; private set; }
        internal long AcceptedCommandCount { get; private set; }
        internal ActionCommandKind CurrentMotion => _motion;
        internal ActorRef CurrentMotionTarget => _motionTarget;
#endif

        internal static bool CanSee(CharacterActor3D source, CharacterActor3D target, float range, LayerMask obstructions)
        {
            Vector3 origin = source.Body.bounds.center;
            Vector3 ray = target.Body.bounds.center - origin;
            float distance = ray.magnitude;
            if (!(distance <= range)) { return false; }
            if (distance == 0f) { return true; }
#if UNITY_INCLUDE_TESTS
            SightRaycastCount++;
#endif
            return !source.gameObject.scene.GetPhysicsScene().Raycast(origin, ray / distance, out RaycastHit hit,
                distance, obstructions, QueryTriggerInteraction.Ignore) || hit.collider == target.Body;
        }

        internal static Vector3 FollowDirection(CharacterActor3D source, CharacterActor3D target, float distance)
        {
            if (target == null || !target.IsAlive || !target.Body.enabled
                || source.gameObject.scene.GetPhysicsScene() != target.gameObject.scene.GetPhysicsScene()) { return Vector3.zero; }
            Vector3 offset = target.Motor.FeetPosition - source.Motor.FeetPosition;
            offset.y = 0f;
            return offset.sqrMagnitude > distance * distance ? offset.normalized : Vector3.zero;
        }

        internal bool TryGetMovement(out Vector3 direction)
        {
            direction = Vector3.zero;
            if (_motion == ActionCommandKind.Unsupported || Time.fixedTime >= _motionEnd) { return false; }
            MultiLockTargeting3D.TryGetActor(_motionTarget, out CharacterActor3D target);
            switch (_motion)
            {
                case ActionCommandKind.Follow: direction = FollowDirection(_owner, target != null ? target : _knight, _followDistance); break;
                case ActionCommandKind.MoveToTarget: direction = FollowDirection(_owner, target, 1f); break;
                case ActionCommandKind.Flee:
                case ActionCommandKind.Retreat: direction = -FollowDirection(_owner, target, 0f); break;
                case ActionCommandKind.Guard:
                    if (!IsExecuting) { return false; }
                    direction = FollowDirection(_owner, _knight, _followDistance);
                    break;
            }
            return true;
        }

        internal static bool Supports(ActionCommandKind kind) => kind is ActionCommandKind.Attack or ActionCommandKind.Cast
            or ActionCommandKind.Follow or ActionCommandKind.MoveToTarget or ActionCommandKind.Retreat
            or ActionCommandKind.Flee or ActionCommandKind.Guard or ActionCommandKind.Idle;

        bool IActionCommandBackend.Supports(ActionCommandKind kind) => Supports(kind);

        public bool Execute(int ownerHash, int targetHash, ActionSlot slot) => ExecuteCommand(ownerHash, targetHash, ActionCommand.FromLegacySlot(slot)).Accepted;

        public ActionDispatchResult ExecuteCommand(int ownerHash, int targetHash, in ActionCommand command)
        {
            if (_owner.Actor != _ownerRef || ownerHash != _ownerRef.Hash) { return new ActionDispatchResult(ActionDispatchStatus.InvalidOwner); }
            if (!Supports(command.kind)) { return new ActionDispatchResult(ActionDispatchStatus.Unsupported); }
            if (IsExecuting) { return new ActionDispatchResult(ActionDispatchStatus.Rejected); }
            ActorRef target = _observation.TryGetActor(targetHash, out AIActorObservation captured) ? captured.actor : default;
            if (command.kind is ActionCommandKind.Attack or ActionCommandKind.Cast)
            {
                ActionDispatchStatus reference = ActionDefinitionReference.Resolve(command.attack.definitionId,
                    command.attack.legacyIndex, _attackIds, out int index);
                if (reference != ActionDispatchStatus.Accepted) { return new ActionDispatchResult(reference); }
                AttackInfo attack = _attacks[index];
                if (attack == null || !MultiLockTargeting3D.TryGetActor(target, out CharacterActor3D actor)
                    || !AttackTargetRules.CanAffect(_ownerRef, GameManager.Data.GetFlags(ownerHash).Belong,
                        target, GameManager.Data.GetFlags(target.Hash).Belong, AttackTargetRelation.Hostile))
                {
                    return new ActionDispatchResult(ActionDispatchStatus.InvalidTarget);
                }
                Vector3 direction = actor.Motor.FeetPosition - _owner.Motor.FeetPosition;
                float range = attack.aiEvaluation.effectiveRangeMax > 0f ? attack.aiEvaluation.effectiveRangeMax
                    : attack.attack3D.shape == AttackShape3D.Projectile ? _sightRange : 2.3f;
                if (direction.sqrMagnitude > range * range) { return new ActionDispatchResult(ActionDispatchStatus.InvalidTarget); }
                direction.y = 0f;
                if (direction.sqrMagnitude > 0.001f) { _owner.transform.rotation = Quaternion.LookRotation(direction); }
                if (!_actions.Execute3D(_owner, attack, target, out _instance)) { return new ActionDispatchResult(ActionDispatchStatus.Rejected); }
            }
            else
            {
                float duration = command.sustained.duration > 0f ? command.sustained.duration : 0.3f;
                if (command.kind == ActionCommandKind.Guard
                    && !_actions.TrySetGuarding(ownerHash, true, out _instance, duration, direction3D: GetObservedGuardDirection(target)))
                {
                    return new ActionDispatchResult(ActionDispatchStatus.Rejected);
                }
                _motion = command.kind;
                _motionTarget = target;
                _motionEnd = Time.fixedTime + duration;
            }
#if UNITY_INCLUDE_TESTS
            AcceptedCommandCount++;
#endif
            return new ActionDispatchResult(ActionDispatchStatus.Accepted, _instance, targetRef: target);
        }

        private Vector2 GetObservedGuardDirection(ActorRef target)
        {
            if (!MultiLockTargeting3D.TryGetActor(target, out CharacterActor3D threat)
                || threat.gameObject.scene.GetPhysicsScene() != _owner.gameObject.scene.GetPhysicsScene()) { return default; }
            SoACharaDataDic data = GameManager.Data;
            if (!AttackTargetRules.CanAffect(_ownerRef, data.GetFlags(_ownerRef.Hash).Belong,
                target, data.GetFlags(target.Hash).Belong, AttackTargetRelation.Hostile)) { return default; }

            Vector3 facing = threat.Motor.FeetPosition - _owner.Motor.FeetPosition;
            return new Vector2(facing.x, facing.z);
        }

        public void CancelCurrent() => CancelForModeChange(force: true);

        public void CancelForModeChange(bool force)
        {
            if (_instance != 0) { _actions.Execution.Cancel(_instance, force); }
            _instance = 0;
            _motion = ActionCommandKind.Unsupported;
            _motionTarget = default;
        }

        internal void SkipEvaluation() => _modeTick++;

        internal void Stop()
        {
            _modes.Withdraw(ModeProposalSource.Autonomous);
            _judgment.ForceEvaluate();
        }

        public void Dispose()
        {
            _events.OnDamageDealtEvent -= RecordIncomingHit;
            try
            {
                _judgment.Dispose();
                _judgment.Executor.SetExecutionBackend(null);
            }
            finally
            {
                _observation.ReleaseSharedActors();
            }
        }
    }
}
