using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Collections;
using Unity.Profiling;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>3Dで見えている個体を既存の戦術評価に渡し、その行動を3Dで実行する。</summary>
    internal sealed partial class CompanionTactics3D : IActionCommandBackend, IModeActionCancellation, IDisposable
    {
        private const float k_ModeDecisionInterval = 0.25f;
        private const float k_MinimumModeDwell = 0.25f;
        private static readonly ProfilerMarker s_CaptureMarker = new("CompanionTactics3D.Capture");

        private readonly CharacterActor3D _owner;
        private readonly ActorRef _ownerRef;
        private readonly CharacterActor3D _knight;
        private readonly PlayerCharacterInput3D _knightInput;
        private readonly GameActionRuntime _actions;
        private readonly CompanionMpManager _mp;
        private double _focusStoppedAt = double.NegativeInfinity;
        private readonly GameEvents _events;
        private readonly SaveManager _saves;
        private readonly AttackInfo[] _attacks;
        private readonly string[] _attackIds;
        private readonly AttackInfo _explosiveShot;
        private readonly ExplosiveProp3D[] _explosiveProps;
        private readonly EncounterExplosiveAim3D _explosiveAim;
        private readonly float _defaultSightRange;
        private float _sightRange;
        private float _viewAngleDegrees;
        private readonly LayerMask _obstructionLayers;
        private readonly float _followDistance;
        private readonly Func<ActorRef, bool> _checkSight;
        private readonly AIObservationContext _observation;
#if UNITY_INCLUDE_TESTS
        private readonly List<int> _hashes = new List<int>();
#endif
        private readonly List<ActorRef> _previous = new List<ActorRef>();
        private readonly List<ActorRef> _activeAttackTargets = new(1);
        private readonly AITargetRelations _targets = new AITargetRelations();
        private readonly JudgmentLoop _judgment;
        private readonly ModeController _modes;
        private (EncounterCombat3D encounter, uint attempt, ulong load) _decisionScope;
        internal DecisionTableModeDecider DecisionTable { get; private set; }
        private (bool mode, bool transitions)[] _needsActorScan = Array.Empty<(bool, bool)>();
        private long _modeAttempt;
        private ushort _modeBeforeOrder;
        private string _manualModeToSubmit;
        private double? _manualModeDeadline;
        private CompanionAIConfig? _nextConfig;
        private int _modeTick;
        private long _tick;
        private long _instance;
        private EncounterCombat3D _encounter;
        private ActionCommandKind _motion;
        private ActorRef _motionTarget;
        private const int k_MaxScoredAttackers = 8;
        private readonly DamageScoreTracker _damageScores = new(k_MaxScoredAttackers);
        private readonly List<ActorRef> _scoredAttackers = new(k_MaxScoredAttackers);
        private ActorRef _lastAttacker;
        private ulong _hitLoadRevision;
        private float _motionEnd;
        private long _explosiveObservationTick;
        private int _explosiveTargetHash;
        private EncounterExplosiveAim3D.Selection _selectedExplosive;

        public int ActiveModeIndex => _modes.CurrentModeIndex;
        public bool IsExecuting => _motion == ActionCommandKind.MpRecover
            || _instance != 0 && _actions.Execution.TryGetInstance(_instance, out _);
        public event Action OnActionCompleted;

        internal CompanionTactics3D(CharacterActor3D owner, CharacterActor3D knight, GameActionRuntime actions,
            AttackInfo[] attacks, float sightRange, LayerMask obstructionLayers, float followDistance,
            AttackInfo explosiveShot = null, ExplosiveProp3D[] explosiveProps = null, Lever3D[] levers = null,
            CompanionMpManager mp = null)
        {
            _levers = levers ?? Array.Empty<Lever3D>();
            _owner = owner;
            _mp = mp;
            _ownerRef = owner.Actor;
            _knight = knight;
            _knightInput = knight != null ? knight.GetComponent<PlayerCharacterInput3D>() : null;
            _actions = actions;
            _events = GameManager.Events;
            _saves = GameManager.Saves;
            _attacks = attacks ?? Array.Empty<AttackInfo>();
            _attackIds = Array.ConvertAll(_attacks, attack => attack != null ? attack.PersistentId : null);
            _explosiveShot = explosiveShot;
            _explosiveProps = explosiveProps;
            if (explosiveShot != null && explosiveProps is { Length: > 0 }) { _explosiveAim = new EncounterExplosiveAim3D(); }
            _defaultSightRange = sightRange;
            RefreshPerception();
            _obstructionLayers = obstructionLayers;
            _followDistance = followDistance;
            _checkSight = CheckCandidateSight;
            _observation = GameManager.CreateActorObservation();
            ActionExecutor executor = new ActionExecutor();
            executor.SetExecutionBackend(this);
            _judgment = new JudgmentLoop(executor, GameManager.Data, _ownerRef.Hash, CanUseObservedAction);
            _modes = new ModeController(_judgment);
            _events.OnDamageDealtEvent += RecordIncomingHit;
            InitializeEvents();
        }

        private bool CanChangeMode()
        {
            if (_motion != ActionCommandKind.Unsupported && _motion != ActionCommandKind.MpRecover && Time.fixedTime < _motionEnd) { return false; }
            if (_instance != 0 && _actions.Execution.TryGetInstance(_instance, out ActionExecution ownAction)
                && !ownAction.canCancel) { return false; }
            return !_actions.Execution.GetPrimary(_ownerRef.Hash, out ActionExecution primary)
                || primary.instanceId == _instance;
        }

        internal void SetDecisionTable(bool enabled)
        {
            if (enabled == (DecisionTable != null)) { return; }
            DecisionTable = enabled ? new DecisionTableModeDecider() : null;
            _modes.SetDecider(DecisionTable);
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
            _manualModeDeadline = Time.timeAsDouble + seconds;
        }

        private int TickAfter(float seconds, float deltaTime)
        {
            double ticks = Math.Ceiling(seconds / (double)deltaTime);
            return _modeTick + (int)Math.Clamp(ticks, 1d, int.MaxValue - (double)_modeTick);
        }

        private void SubmitManualMode()
        {
            if (_manualModeToSubmit == null) { return; }
            if (!_modes.TryGetModeId(_manualModeToSubmit, out ushort modeId)) { return; }
            _modes.Submit(new ModeProposal(modeId, ModeProposalSource.Manual), _modeTick);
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
            DecisionTable?.Invalidate();
            _needsActorScan = GetActorScanRequirements(config);
            SetEventInterest(config);
            _modes.SetModes(config.modes, config.modeTransitionRules, _modeTick, preserveCurrentMode);
            if (_manualModeToSubmit == null) { _manualModeDeadline = null; }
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
                AIConditionType.SelfActState or AIConditionType.NearbyHostileProjectileCount
                    or AIConditionType.EventFired => false,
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

        internal bool TryGetDodgeVelocity(out Vector3 velocity)
            => _actions.TryGetDodge3DMovement(_ownerRef, _instance, out velocity);

        internal void EvaluateEncounter(EncounterCombat3D encounter, float deltaTime)
        {
            _encounter = encounter;
            try { Evaluate(deltaTime); }
            finally { _encounter = null; }
        }

        internal void Evaluate(float deltaTime)
            => Evaluate(deltaTime, 0, 0, permitModeChange: true, evaluateActions: true);

        internal bool Evaluate(float deltaTime, long orderAttempt, int orderMode, bool permitModeChange,
            bool evaluateActions, bool evaluateAutonomous = true)
        {
            // 集団戦の時計は評価の有無によらず CompanionController3D.FixedUpdate で進める。
            if (_encounter == null) { AdvanceModeClock(); }
            if (DecisionTable != null)
            {
                uint attempt = _encounter != null && _encounter.OrderSession != null
                    ? _encounter.OrderSession.AttemptVersion : 0;
                ActorRef target = DecisionTable.ProposalTarget;
                if (!ReferenceEquals(_decisionScope.encounter, _encounter) || _decisionScope.attempt != attempt
                    || _decisionScope.load != _saves.LoadRevision
                    || (target.IsValid && !GameManager.Actors.IsCurrent(target)))
                {
                    _decisionScope = (_encounter, attempt, _saves.LoadRevision);
                    _modes.Withdraw(ModeProposalSource.Autonomous);
                    DecisionTable.Invalidate();
                }
            }
            if (_manualModeDeadline is double deadline && Time.timeAsDouble >= deadline)
            {
                _manualModeDeadline = null;
                _manualModeToSubmit = null;
                _modes.Withdraw(ModeProposalSource.Manual);
            }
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
                    _modeTick, out ModeProposal transition, _decisionScope.attempt))
                {
                    int until = DecisionTable != null ? Math.Min(nextTick - 1, transition.ValidUntilTick) : nextTick - 1;
                    _modes.Submit(new ModeProposal(transition.ModeId, transition.Source, until, transition.Reason), _modeTick);
                }
            }
            else if (hasExternalProposal || !evaluateAutonomous)
            {
                _modes.Withdraw(ModeProposalSource.Autonomous);
                DecisionTable?.Invalidate();
            }

            bool accepted = ResolveMode(orderAttempt, permitModeChange, deltaTime, out bool waitForBoundary);
            if (_motion == ActionCommandKind.MpRecover)
            {
                _judgment.ElapseIntervals(deltaTime);
            }
            else if (evaluateActions && hasObservation && !waitForBoundary)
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

            if (orderAttempt == 0 && _modeAttempt != 0 && !_nextConfig.HasValue && proposal.Source == ModeProposalSource.Manual)
            {
                // 手動が適用されるまでは、期限切れに備えて号令の復帰先を保持する。
                _modeAttempt = 0;
                _modes.Withdraw(ModeProposalSource.Order);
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
            RefreshPerception();
            _observation.BeginSnapshot(++_tick, Time.fixedTime);
            PhysicsScene world = _owner.gameObject.scene.GetPhysicsScene();
            SoACharaDataDic data = GameManager.Data;
            CharacterSpatialTable spatial = GameManager.Spatial;
#if UNITY_INCLUDE_TESTS
            _hashes.Clear();
            BuiltActorRows = 0;
#endif
            ActorRef cameraTarget = _knightInput != null ? _knightInput.CameraLockTarget : default;
            ActionTargetSelection playerLocks = default;
            // この評価は共有tickの前や手動でも動き、同じ固定更新で直後に移動と接地判定を行う。
            if (scanActors || _judgment.RequiresNearbyHostileProjectileCount) { Physics.SyncTransforms(); }
            bool hasOwner = spatial.TryGetSampled(_ownerRef, out ActorPose3D ownerPose,
                out ActorMotion3D ownerMotion, out ActorBody3D ownerBody);
            if (scanActors)
            {
                IReadOnlyList<ActorRef> marks = _knightInput != null ? _knightInput.MultiLockTargets : Array.Empty<ActorRef>();
                for (int i = 0; i < marks.Count; i++) { playerLocks.TryAdd(marks[i]); }

                NativeArray<ActorRef>.ReadOnly actors = spatial.Actors;
                NativeArray<ActorPose3D>.ReadOnly poses = spatial.Poses;
                NativeArray<ActorMotion3D>.ReadOnly motions = spatial.Motions;
                NativeArray<ActorBody3D>.ReadOnly bodies = spatial.Bodies;
                for (int slot = 0; slot < spatial.Count; slot++)
                {
                    CaptureActor(actors[slot], poses[slot], motions[slot], bodies[slot]);
                }
            }
            else if (hasOwner)
            {
                CaptureActor(_ownerRef, ownerPose, ownerMotion, ownerBody);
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
            _observation.SetDamageScoresAvailable();
            if (_lastAttacker.IsValid && _hitLoadRevision == _saves.LoadRevision)
            {
                _observation.RecordLastAttacker(_ownerRef, _lastAttacker);
                foreach (ActorRef attacker in _scoredAttackers)
                {
                    _observation.RecordDamageScore(_ownerRef, attacker, _damageScores.GetScore(attacker.Hash, _observation.Time));
                }
            }
            PublishEventLog();
            // 選択済みの標的と「標的なし」を先に写し、全員への射線確認を避ける。
            _targets.CopyTo(_observation);
            if (scanActors)
            {
                _observation.DeferCandidateSight(_ownerRef, _checkSight);
                foreach (ActorRef actor in _previous)
                {
                    _actions.Execution.CopyActiveAttackTargets(actor, _activeAttackTargets);
                    if (_activeAttackTargets.Count == 0) { continue; }
                    // 見える個体の実行中の主標的を一人分だけ数える。判断が保持する標的は変更しない。
                    _observation.RecordTarget(actor, _activeAttackTargets[0]);
                }
            }

            void CaptureActor(ActorRef reference, in ActorPose3D pose, in ActorMotion3D motion, in ActorBody3D body)
            {
#if UNITY_INCLUDE_TESTS
                _hashes.Add(reference.Hash);
#endif
                if (!motion.IsBodyEnabled || !spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene targetWorld)
                    || targetWorld != world || !data.TryGetValue(reference.Hash, out int dataIndex)
                    || (reference != _ownerRef && (!hasOwner || !(Vector3.Distance(ownerBody.center, body.center) <= _sightRange))))
                {
                    return;
                }

                ref readonly CharacterResources currentVitals = ref data.GetCharacterResourcesByIndex(dataIndex);
                ref readonly CharacterFlags flags = ref data.GetCharacterFlagsByIndex(dataIndex);
                if (currentVitals.currentHp <= 0 || flags.IsVanished) { return; }
                if (_encounter != null && reference != _ownerRef
                    && (!MultiLockTargeting3D.TryGetActor(reference, out CharacterActor3D participant)
                        || !_encounter.IsRegisteredParticipant(participant))) { return; }

                AIActorObservation observed = AIActorObservation.CaptureFromSummary(reference, pose, currentVitals,
                    data.GetCharacterVitalLimitsByIndex(dataIndex), data.GetActorCombatSummaryByIndex(dataIndex),
                    flags, lockedByPlayer: reference == cameraTarget || playerLocks.Contains(reference));
#if UNITY_INCLUDE_TESTS
                if (_observation.AddSharedActor(observed)) { BuiltActorRows++; }
#else
                _observation.AddSharedActor(observed);
#endif
                _observation.SetActorGround(reference, pose, motion);
                float stunRemaining = data.GetStatusEffects(reference.Hash).IsActive(StatusEffectId.Stun)
                    ? GameManager.StatusEffects.Store.GetRemainingTime(reference.Hash, StatusEffectId.Stun) : 0f;
                _observation.SetStunRemaining(reference, stunRemaining);
                _targets.Register(reference);
            }
        }

        private bool CheckCandidateSight(ActorRef candidate)
        {
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (!spatial.TryGetSampled(_ownerRef, out ActorPose3D ownerPose, out ActorMotion3D ownerMotion, out ActorBody3D ownerBody)
                || !GameManager.TryGetTargetSpatial(candidate, out _, out ActorMotion3D motion, out ActorBody3D body)
                || !spatial.Scenes.TryGetScene(ownerMotion.sceneSlot, out _, out PhysicsScene world)
                || !spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene targetWorld)
                || world != targetWorld)
            {
                return false;
            }
            LayerMask obstacles = _obstructionLayers;
            if (_encounter != null) { obstacles |= _encounter.ObstructionLayers; }
            return PerceptionLogic.IsWithinViewAngle(ownerPose.HorizontalForward, body.center - ownerBody.center, _viewAngleDegrees)
                && CanSee(world, ownerBody.center, body.center, candidate, _sightRange, obstacles);
        }

        /// <summary>遭遇の観測と同じく、判定のたびにキャラクター定義の知覚を読み直す。</summary>
        private void RefreshPerception()
        {
            PerceptionProfile perception = PerceptionOf(_owner);
            _sightRange = PerceptionLogic.ResolveSightDistance(perception, _defaultSightRange);
            _viewAngleDegrees = perception.viewAngleDegrees;
        }

        /// <summary>キャラクター定義に設定した知覚。定義がなければ共通設定に従う。</summary>
        internal static PerceptionProfile PerceptionOf(CharacterActor3D actor)
        {
            if (actor == null) { return default; }
            Game.Core.CharacterInfo definition = actor.Definition;
            return definition != null ? definition.perception : default;
        }

        private void RecordIncomingHit(DamageResult hit, int _, int __)
        {
            if (hit.defenderRef != _ownerRef || hit.totalDamage <= 0) { return; }
            InterruptFocus();
            if (!hit.attackerRef.IsValid || _saves.IsApplyingLoad || !GameManager.Actors.IsCurrent(hit.attackerRef)) { return; }

            if (_hitLoadRevision != _saves.LoadRevision)
            {
                _damageScores.Clear();
                _scoredAttackers.Clear();
                _hitLoadRevision = _saves.LoadRevision;
            }
            _lastAttacker = hit.attackerRef;
            float now = Time.fixedTime;
            if (!_scoredAttackers.Contains(_lastAttacker))
            {
                // スコアは番号で集計するため、再登録された攻撃者の旧世代を加算前に除く。
                for (int i = _scoredAttackers.Count - 1; i >= 0; i--)
                {
                    if (!GameManager.Actors.IsCurrent(_scoredAttackers[i])) { ForgetAttacker(i); }
                }
                if (_scoredAttackers.Count == k_MaxScoredAttackers)
                {
                    int weakest = 0;
                    for (int i = 1; i < _scoredAttackers.Count; i++)
                    {
                        if (_damageScores.GetScore(_scoredAttackers[i].Hash, now)
                            < _damageScores.GetScore(_scoredAttackers[weakest].Hash, now)) { weakest = i; }
                    }
                    ForgetAttacker(weakest);
                }
                _scoredAttackers.Add(_lastAttacker);
            }
            _damageScores.AddDamage(_lastAttacker.Hash, hit.totalDamage, now);
        }

        private void ForgetAttacker(int index)
        {
            _damageScores.RemoveAttacker(_scoredAttackers[index].Hash);
            _scoredAttackers.RemoveAt(index);
        }

#if UNITY_INCLUDE_TESTS
        [AutoStaticsCleanup]
        internal static long SightRaycastCount { get; private set; }
        internal int ScannedActorCount => _hashes.Count;
        internal IReadOnlyList<ActorRef> CapturedActors => _previous;
        internal int BuiltActorRows { get; private set; }
        internal long AcceptedCommandCount { get; private set; }
        internal ActionCommandKind CurrentMotion => _motion;
        internal ActorRef CurrentMotionTarget => _motionTarget;
#endif

        internal static bool CanSee(CharacterActor3D source, CharacterActor3D target, float range, LayerMask obstructions)
            => CanSee(source.gameObject.scene.GetPhysicsScene(), source.Body.bounds.center,
                target.Body.bounds.center, target.Actor, range, obstructions);

        internal static bool CanSee(PhysicsScene world, Vector3 origin, Vector3 center, ActorRef target, float range,
            LayerMask obstructions)
        {
            Vector3 ray = center - origin;
            float distance = ray.magnitude;
            if (!(distance <= range)) { return false; }
            if (distance == 0f) { return true; }
#if UNITY_INCLUDE_TESTS
            SightRaycastCount++;
#endif
            return !world.Raycast(origin, ray / distance, out RaycastHit hit,
                distance, obstructions, QueryTriggerInteraction.Ignore)
                || (GameManager.TryGetCharacterBody(hit.collider, out ActorRef hitActor) && hitActor == target);
        }

        private static bool TryGetFollowTarget(CharacterActor3D source, CharacterActor3D target,
            out ActorPose3D pose, out ActorMotion3D motion)
        {
            pose = default;
            motion = default;
            return target != null && GameManager.TryGetTargetSpatial(target.Actor, out pose, out motion, out _)
                && GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene world)
                && source.gameObject.scene.GetPhysicsScene() == world;
        }

        internal static Vector3 FollowDirection(CharacterActor3D source, CharacterActor3D target, float distance)
        {
            if (!TryGetFollowTarget(source, target, out ActorPose3D pose, out _)) { return Vector3.zero; }
            Vector3 offset = pose.feet - source.Motor.FeetPosition;
            offset.y = 0f;
            return offset.sqrMagnitude > distance * distance ? offset.normalized : Vector3.zero;
        }

        internal static Vector3 FollowKnight(CharacterActor3D actor, CharacterActor3D leader, float followDistance,
            LayerMask groundLayers, LayerMask obstructionLayers)
        {
            if (!TryGetFollowTarget(actor, leader, out ActorPose3D pose, out ActorMotion3D motion)) { return Vector3.zero; }
            Vector3 feet = actor.Motor.FeetPosition;
            Vector3 offset = feet - pose.feet;
            offset.y = 0f;
            Vector3 travel = motion.velocity;
            travel.y = 0f;
            float clearance = leader.Body.radius + actor.Body.radius + leader.Body.skinWidth + actor.Body.skinWidth;
            float distance = Mathf.Max(followDistance, clearance);
            // 折り返す騎士の通り道だけを空ける。壁際や足場の切れ目では通れる側を選ぶ。
            if (offset.sqrMagnitude < (distance + clearance) * (distance + clearance)
                && Vector3.Dot(offset, travel) > 0f)
            {
                Vector3 side = Vector3.Cross(Vector3.up, travel).normalized;
                float lateral = Vector3.Dot(offset, side);
                if (Mathf.Abs(lateral) >= clearance) { return Vector3.zero; }
                if (lateral < 0f) { side = -side; }
                Vector3 step = EncounterApproachRoutes3D.WalkStepTowardPoint(actor,
                    feet + side * (clearance - Mathf.Abs(lateral)), 0f, groundLayers, obstructionLayers);
                if (step != Vector3.zero) { return step; }
                return EncounterApproachRoutes3D.WalkStepTowardPoint(actor,
                    feet - side * (clearance + Mathf.Abs(lateral)), 0f, groundLayers, obstructionLayers);
            }
            return offset.sqrMagnitude > distance * distance ? -offset.normalized : Vector3.zero;
        }

        internal bool TryGetMovement(out Vector3 direction)
        {
            direction = Vector3.zero;
            if (_motion == ActionCommandKind.Unsupported || Time.fixedTime >= _motionEnd) { return false; }
            MultiLockTargeting3D.TryGetActor(_motionTarget, out CharacterActor3D target);
            switch (_motion)
            {
                case ActionCommandKind.Follow:
                    // 騎士への追従は、探索と集団戦それぞれの通常の隊列判断に任せる。
                    if (target == null || target == _knight) { return false; }
                    direction = FollowDirection(_owner, target, _followDistance);
                    break;
                case ActionCommandKind.MoveToTarget: direction = FollowDirection(_owner, target, 1f); break;
                case ActionCommandKind.Flee:
                case ActionCommandKind.Retreat: direction = -FollowDirection(_owner, target, 0f); break;
                case ActionCommandKind.PullLever: return false;
                case ActionCommandKind.Guard:
                    if (!IsExecuting) { return false; }
                    direction = FollowDirection(_owner, _knight, _followDistance);
                    break;
            }
            return true;
        }

        internal static bool Supports(ActionCommandKind kind) => kind is ActionCommandKind.Attack or ActionCommandKind.Cast
            or ActionCommandKind.Follow or ActionCommandKind.MoveToTarget or ActionCommandKind.Retreat
            or ActionCommandKind.Flee or ActionCommandKind.Guard or ActionCommandKind.Idle or ActionCommandKind.ShootExplosive
            or ActionCommandKind.PullLever or ActionCommandKind.Dodge or ActionCommandKind.MpRecover;

        private bool CanFocus(float timeout) => _mp != null && _mp.CanFocus && float.IsFinite(timeout) && timeout >= 0f
            && _focusStoppedAt != Time.fixedTimeAsDouble && !_actions.Execution.GetPrimary(_ownerRef.Hash, out _)
            && !GameManager.Data.GetStatusEffects(_ownerRef.Hash).BlocksActions;

        internal void InterruptFocus()
        {
            if (_motion != ActionCommandKind.MpRecover) { return; }
            _mp.StopMpRecovery();
            // 同じ固定更新で期限切れや被弾直後の再選択が起きないようにする。
            _focusStoppedAt = Time.fixedTimeAsDouble;
            _motion = ActionCommandKind.Unsupported;
            _motionEnd = 0f;
        }

        private bool CanUseObservedAction(ActionSlot slot, int targetHash)
        {
            if (slot.execType == ActionExecType.Sustained && slot.paramId == (int)SustainedAction.MpRecover)
            {
                return CanFocus(slot.paramValue);
            }
            if (slot.execType != ActionExecType.Instant) { return true; }
            if (slot.paramId == (int)InstantAction.UseItem) { return false; }
            if (slot.paramId == (int)InstantAction.ShootExplosive) { return TrySelectExplosive(targetHash); }
            if (slot.paramId == (int)InstantAction.PullLever) { return _encounter == null && TrySelectLever(targetHash); }
            if (slot.paramId == (int)InstantAction.Dodge)
            {
                float cost = GameManager.Data.GetMoveParams(_ownerRef.Hash).dodgeStaminaCost;
                float stamina = GameManager.Data.GetResources(_ownerRef.Hash).currentStamina;
                return _owner.Motor.IsGrounded && float.IsFinite(stamina) && cost >= 0f && stamina >= cost;
            }
            return true;
        }

        private bool TrySelectExplosive(int targetHash)
        {
            if (_explosiveAim == null || IsExecuting) { return false; }
            long tick = _observation.Tick;
            if (_explosiveObservationTick == tick && _explosiveTargetHash == targetHash) { return _selectedExplosive.Prop != null; }
            _explosiveObservationTick = tick;
            _explosiveTargetHash = targetHash;
            _selectedExplosive = default;
            if (!_observation.TryGetActor(targetHash, out AIActorObservation target)
                || !GameManager.TryGetTargetSpatial(target.actor, out _, out _, out ActorBody3D body)) { return false; }
            return _explosiveAim.TrySelect(_owner, target.actor, body.center, _explosiveShot, _explosiveProps,
                _sightRange, _actions, out _selectedExplosive, requireResources: true);
        }

        bool IActionCommandBackend.Supports(ActionCommandKind kind) => Supports(kind);

        public bool Execute(int ownerHash, int targetHash, ActionSlot slot) => ExecuteCommand(ownerHash, targetHash, ActionCommand.FromLegacySlot(slot)).Accepted;

        public ActionDispatchResult ExecuteCommand(int ownerHash, int targetHash, in ActionCommand command)
        {
            if (_owner.Actor != _ownerRef || ownerHash != _ownerRef.Hash) { return new ActionDispatchResult(ActionDispatchStatus.InvalidOwner); }
            if (!Supports(command.kind)) { return new ActionDispatchResult(ActionDispatchStatus.Unsupported); }
            if (IsExecuting) { return new ActionDispatchResult(ActionDispatchStatus.Rejected); }
            ActorRef target = _observation.TryGetActor(targetHash, out AIActorObservation captured) ? captured.actor : default;
            if (command.kind == ActionCommandKind.MpRecover)
            {
                if (!CanFocus(command.sustained.duration)) { return new ActionDispatchResult(ActionDispatchStatus.Rejected); }
                _mp.StartMpRecovery(command.sustained.duration);
                _motion = command.kind;
                _motionTarget = default;
                _motionEnd = float.PositiveInfinity;
            }
            else if (command.kind == ActionCommandKind.ShootExplosive)
            {
                if ((_selectedExplosive.Prop == null || _explosiveObservationTick != _observation.Tick
                    || _selectedExplosive.Enemy != target) && !TrySelectExplosive(targetHash))
                {
                    return new ActionDispatchResult(ActionDispatchStatus.InvalidTarget);
                }
                Vector3 facing = _selectedExplosive.HitCollider.bounds.center - _owner.Motor.FeetPosition;
                facing.y = 0f;
                if (facing.sqrMagnitude > 0.001f) { _owner.transform.rotation = Quaternion.LookRotation(facing); }
                bool accepted = _encounter != null
                    ? _encounter.TryTacticAttack(_owner, target, _explosiveShot, _sightRange, _sightRange, out _instance, _selectedExplosive)
                    : _actions.TryExecuteExplosiveShot3D(_owner, _explosiveShot, _selectedExplosive, out _instance);
                if (!accepted)
                {
                    return new ActionDispatchResult(ActionDispatchStatus.Rejected);
                }
            }
            else if (command.kind == ActionCommandKind.PullLever)
            {
                if (_encounter != null || !TryStartLever(targetHash, target)) { return new ActionDispatchResult(ActionDispatchStatus.InvalidTarget); }
            }
            else if (command.kind is ActionCommandKind.Attack or ActionCommandKind.Cast)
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
                // 発射時と同じ銃口位置・対象レイヤー・ロック距離を、攻撃枠の確保前にも検査する。
                if (!MultiLockTargeting3D.CanLockPrimaryForAI(_owner, target, attack))
                {
                    return new ActionDispatchResult(ActionDispatchStatus.InvalidTarget);
                }
                bool accepted = _encounter != null
                    ? _encounter.TryTacticAttack(_owner, target, attack, range, _sightRange, out _instance)
                    : _actions.Execute3D(_owner, attack, target, out _instance);
                if (!accepted) { return new ActionDispatchResult(ActionDispatchStatus.Rejected); }
            }
            else if (command.kind == ActionCommandKind.Dodge)
            {
                Vector2 away = -GetObservedGuardDirection(target);
                if (away.sqrMagnitude < 0.0001f)
                {
                    Vector3 facing = _owner.Motor.Facing;
                    away = new Vector2(-facing.x, -facing.z);
                }
                if (!_owner.Motor.IsGrounded || !_actions.TryDodge(ownerHash, away, out _instance))
                {
                    return new ActionDispatchResult(ActionDispatchStatus.Rejected);
                }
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
            InterruptFocus();
            if (_instance != 0) { _actions.Execution.Cancel(_instance, force); }
            _instance = 0;
            _motion = ActionCommandKind.Unsupported;
            _motionTarget = default;
            _lever = null;
        }

        internal void AdvanceModeClock() => _modeTick++;

        internal void Stop()
        {
            _modes.Withdraw(ModeProposalSource.Autonomous);
            _judgment.ForceEvaluate();
        }

        public void Dispose()
        {
            _events.OnDamageDealtEvent -= RecordIncomingHit;
            _damageScores.Dispose();
            DisposeEvents();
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
