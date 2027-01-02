using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// AI judgment loop that periodically evaluates target selection and action selection
    /// based on the current AIMode's rules and intervals.
    /// 第1層: targetRulesでターゲット選択
    /// 第2層: actionRulesでアクション選択（ターゲットは第1層で確定済み）
    /// 第3層: 行動実行（常に何かする = 棒立ち防止）
    /// </summary>
    public class JudgmentLoop : IDisposable
    {
        private ActionExecutor _executor;
        private readonly SoACharaDataDic _data;
        private int _ownerHash;
        private AIMode _currentMode;
        // 旧SoA互換経路だけで使用。Runtimeの標的正本はAITargetRelations。
        private int _currentTargetHash;
        private float _targetJudgeTimer;
        private ActorRef _targetRequiringPlayerLock;
        private float _actionJudgeTimer;
        private AIObservationContext _observation;
        private AITargetRelations _targets;
        private ActorRef _owner;


        private AICompiledMode _compiledMode;
        private AICompiledMode[] _compiledModes;
        private int _revision;
        private bool _disposed;
        private bool _modesRequireNearbyHostileProjectileCount;
        private readonly Func<ActionSlot, int, bool> _canSelectObservedAction;
        private AIRuleChance _ruleChance;


        internal ActorRef CurrentTargetRef => _targets != null && _targets.TryGetTarget(_owner, out ActorRef target)
            ? target : default;
        public int CurrentTargetHash => _targets != null ? CurrentTargetRef.Hash : _currentTargetHash;
        public long ObservationTick => _observation != null ? _observation.Tick : 0;
        public bool RequiresTargetLineOfSight { get; private set; }
        public bool RequiresNearbyHostileProjectileCount =>
            _modesRequireNearbyHostileProjectileCount || TransitionsRequireNearbyHostileProjectileCount;

        internal bool TransitionsRequireNearbyHostileProjectileCount { get; set; }

        /// <summary>作戦ルールの発動確率の抽選器。既定は主体のアクターキーから作る。テストでは種を固定したものに差し替える。</summary>
        public AIRuleChance RuleChance
        {
            get => _ruleChance;
            set => _ruleChance = value ?? AIRuleChance.ForOwner(_ownerHash);
        }

        public void ResetActorLifetime()
        {
            InvalidateDecision();
            SetTarget(0);
            _executor.CancelCurrent();
            _owner = default;
            _observation = null;
            _targets = null;
            _currentTargetHash = 0;
            _targetJudgeTimer = _actionJudgeTimer = 0f;
            // 主体が入れ替わるので、抽選の列も最初から始める。
            _ruleChance = AIRuleChance.ForOwner(_ownerHash);
        }

        public bool UseObservation(AIObservationContext observation, AITargetRelations targets)
        {
            if (_disposed || observation == null || targets == null || !observation.TryGetObservedCandidate(_ownerHash, out AIActorCandidate owner)
                || (_owner.IsValid && !_owner.Equals(owner.actor))) { return false; }
            _owner = owner.actor;
            _observation = observation;
            _targets = targets;
            if (_targetRequiringPlayerLock.IsValid) { RecheckPlayerLock(owner); }
            return true;
        }

        private void RecheckPlayerLock(in AIActorCandidate owner)
        {
            ActorRef current = CurrentTargetRef;
            if (current.IsValid && current != _targetRequiringPlayerLock)
            {
                _targetRequiringPlayerLock = default;
                return;
            }
            if (current.IsValid && _observation.TryGetCandidateView(current.Hash, out AIActorCandidate target)
                && target.actor == current && AIQueryKernel.IsPlayerLockedEnemy(owner, target)
                && _observation.ConfirmSight(target)) { return; }

            // 標的と行動は別タイマー。既発動の行動は完了させ、次の行動判定は新しい標的で行う。
            InvalidateDecision();
            SetTarget(0);
            _targetJudgeTimer = 0f;
        }

        private void SetTarget(int hash)
        {
            if (hash == 0) { _targetRequiringPlayerLock = default; }
            if (_targets == null) { _currentTargetHash = hash; return; }
            ActorRef target = hash != 0 && _observation.TryGetObservedCandidate(hash, out AIActorCandidate value) ? value.actor : default;
            _targets.SetTarget(_owner, target);
        }

        private bool EvaluateConditions(AICondition[] conditions, float currentTime)
        {
            return _observation != null
                ? ConditionEvaluator.EvaluateAll(conditions, _ownerHash, CurrentTargetHash, _observation)
                : ConditionEvaluator.EvaluateAll(conditions, _ownerHash, CurrentTargetHash, _data, currentTime);
        }
        public ActionExecutor Executor => _executor;

        // 観測を用意しない従来の Core 試験だけが直接データを渡す。
        internal JudgmentLoop(ActionExecutor executor, SoACharaDataDic data, int ownerHash,
            Func<ActionSlot, int, bool> canSelectObservedAction = null)
            : this(executor, ownerHash, canSelectObservedAction)
        {
            _data = data;
        }

        public JudgmentLoop(ActionExecutor executor, int ownerHash,
            Func<ActionSlot, int, bool> canSelectObservedAction = null)
        {
            _executor = executor;
            _ownerHash = ownerHash;
            _canSelectObservedAction = canSelectObservedAction;
            _ruleChance = AIRuleChance.ForOwner(ownerHash);
            _compiledMode = new AICompiledMode(default);
            _compiledModes = new[] { _compiledMode };
        }

        /// <summary>
        /// Sets the active AI mode and resets judgment timers.
        /// 現在実行中のアクションをキャンセルして即座に新モードの評価を可能にする。
        /// </summary>
        public void SetMode(AIMode mode)
        {
            SetCapturedMode(AIConfigurationCopy.Clone(mode));
        }

        /// <summary>ModeControllerが所有するsnapshotだけを渡す。毎tickやモード切替で再コピーしない。</summary>
        internal void SetCapturedMode(AIMode mode)
        {
            SetCapturedMode(mode, new[] { new AICompiledMode(mode) }, 0);
        }

        internal void SetCapturedMode(AIMode mode, AICompiledMode[] compiledModes, int modeIndex,
            bool forceCancellation = true)
        {
            if (!ReferenceEquals(_compiledModes, compiledModes))
            {
                RequiresTargetLineOfSight = Array.Exists(compiledModes, compiled => compiled.requiresTargetLineOfSight);
                _modesRequireNearbyHostileProjectileCount =
                    Array.Exists(compiledModes, compiled => compiled.requiresNearbyHostileProjectileCount);
            }
            _compiledModes = compiledModes;
            _compiledMode = compiledModes[modeIndex];
            InvalidateDecision();
            _currentMode = mode;
            _targetJudgeTimer = mode.judgeInterval.x;
            // アクション評価を即座に実行するためタイマーを0にする
            _actionJudgeTimer = 0f;
            // 旧モードのアクションをキャンセル（Waitが残り続ける問題を防止）
            _executor.CancelForModeChange(forceCancellation);
        }

        public void ResetTargetAfterModeConfiguration()
        {
            SetTarget(0);
            _targetJudgeTimer = 0f;
        }

        /// <summary>
        /// ターゲットと行動の判定タイマーを強制的に満了状態にする。
        /// 次の Tick で即座に target/action 再評価が走る。
        /// 混乱解除 / 強制ターゲットクリア / イベント完了等、
        /// AI が保持している target/action が即座に陳腐化するケースで呼ぶ。
        /// 現在実行中のアクションもキャンセルする。
        /// </summary>
        public void ForceEvaluate()
        {
            InvalidateDecision();
            _targetJudgeTimer = 0f;
            _actionJudgeTimer = 0f;
            SetTarget(0);
            _executor.CancelCurrent();
        }

        /// <summary>観測前と世代のリセット後には、抽選もタイマーの消費もしない。</summary>
        public void TickObserved(float deltaTime)
        {
            if (_observation != null) { TickObserved(deltaTime, null); }
        }

        private void TickObserved(float deltaTime, List<int> candidates)
        {
            if (AdvanceTimers(deltaTime, out bool targetDue, out bool actionDue) && (targetDue || actionDue))
            {
                EvaluateObserved(candidates, targetDue, actionDue);
            }
        }

        internal void Tick(float deltaTime, List<int> candidates, float currentTime)
        {
            if (_observation != null) { TickObserved(deltaTime, candidates); return; }
            if (!AdvanceTimers(deltaTime, out bool targetDue, out bool actionDue)) { return; }
            if (targetDue) { EvaluateTarget(candidates, currentTime); }
            if (actionDue) { EvaluateAction(currentTime); }
        }

        /// <summary>
        /// 第1層: targetRulesを優先度順に評価し、グローバルターゲットを選択する。
        /// </summary>
        internal void EvaluateTarget(List<int> candidates, float currentTime)
        {
            if (_observation != null) { EvaluateObserved(candidates, true, false); return; }
            if (_currentMode.targetRules == null || _currentMode.targetSelects == null)
            {
                return;
            }

            int selectedTarget = CurrentTargetHash;
            for (int i = 0; i < _currentMode.targetRules.Length; i++)
            {
                AIRule rule = _currentMode.targetRules[i];
                if (EvaluateConditions(rule.conditions, currentTime) && _ruleChance.Passes(rule.probability))
                {
                    int selectIndex = rule.actionIndex;
                    if (selectIndex >= 0 && selectIndex < _currentMode.targetSelects.Length)
                    {
                        AITargetSelect select = _currentMode.targetSelects[selectIndex];
                        selectedTarget = TargetSelector.SelectTarget(select, _ownerHash, candidates, _data, currentTime);
                        if (selectedTarget == 0 && select.continueIfEmpty) { continue; }
                    }
                    break;
                }
            }
            SetTarget(selectedTarget);
        }

        /// <summary>
        /// 第2層: actionRulesを優先度順に評価し、アクションを選択・実行する。
        /// ターゲットは第1層で確定済み。行動にターゲット上書きはない。
        /// </summary>
        internal void EvaluateAction(float currentTime)
        {
            if (_observation != null) { EvaluateObserved(null, false, true); return; }
            if (_currentMode.actionRules == null || _currentMode.actions == null)
            {
                return;
            }

            for (int i = 0; i < _currentMode.actionRules.Length; i++)
            {
                AIRule rule = _currentMode.actionRules[i];
                if (EvaluateConditions(rule.conditions, currentTime) && _ruleChance.Passes(rule.probability))
                {
                    int actionIdx = rule.actionIndex;
                    if (actionIdx >= 0 && actionIdx < _currentMode.actions.Length)
                    {
                        ExecuteSelectedAction(actionIdx);
                    }
                    return;
                }
            }

            int fallback = _compiledMode.ranges.defaultActionIndex;
            if (fallback >= 0 && fallback < _currentMode.actions.Length)
            {
                ExecuteSelectedAction(fallback);
            }
        }

        /// <summary>行動の選択を保留している間も判定までの時間を進め、期限の消化は次の Tick に任せる。</summary>
        public void ElapseIntervals(float deltaTime)
        {
            _targetJudgeTimer -= deltaTime;
            _actionJudgeTimer -= deltaTime;
        }

        private bool AdvanceTimers(float deltaTime, out bool targetDue, out bool actionDue)
        {
            targetDue = actionDue = false;
            if (_disposed || _targets != null && !_targets.IsCurrent(_owner)) { _executor.CancelCurrent(); return false; }
            if (_targets == null && _currentTargetHash != 0 && (!_data.TryGetValue(_currentTargetHash, out _)
                || _data.GetResources(_currentTargetHash).currentHp <= 0)) { _currentTargetHash = 0; }
            ElapseIntervals(deltaTime);
            _executor.Tick(deltaTime);
            if (_disposed || _targets != null && !_targets.IsCurrent(_owner)) { return false; }
            targetDue = _targetJudgeTimer <= 0f;
            actionDue = _actionJudgeTimer <= 0f;
            if (targetDue) { _targetJudgeTimer = _currentMode.judgeInterval.x; }
            if (actionDue) { _actionJudgeTimer = _currentMode.judgeInterval.y; }
            return true;
        }

        private void EvaluateObserved(List<int> candidates, bool selectTarget, bool selectAction)
        {
            AIManagedWorld world = new AIManagedWorld { observation = _observation };
            AIManagedProgram program = new AIManagedProgram
            {
                mode = _compiledMode, canSelectAction = _canSelectObservedAction, chance = _ruleChance,
            };
            AIManagedCandidates input = new AIManagedCandidates { observation = _observation, hashes = candidates ?? _observation.CandidateHashes };
            AIDecisionResult result = AIQueryKernel.Decide(_ownerHash, CurrentTargetHash,
                selectTarget, selectAction, ref world, ref program, ref input);
            result.owner = _owner;
            result.target = _observation.TryGetObservedCandidate(result.targetHash, out AIActorCandidate target) ? target.actor : default;
            result.observationTick = _observation.Tick;
            result.revision = _revision;
            ApplyDecision(result, _revision);
        }

        internal void ApplyDecision(AIDecisionResult result, int revision)
        {
            if (revision != _revision || !IsCurrentDecision(result)) { return; }
            if (result.target.IsValid && (!_targets.IsCurrent(result.target) || !_observation.Contains(result.target)))
            {
                InvalidateTarget();
                return;
            }
            SetTarget(result.targetHash);
            if (result.targetSelectIndex >= 0)
            {
                _targetRequiringPlayerLock = _compiledMode.selects[result.targetSelectIndex].filter.lockedByPlayer
                    ? result.target : default;
            }
            if (result.actionIndex >= 0)
            {
                ExecuteSelectedAction(result.actionIndex);
            }
        }

        private bool IsCurrentDecision(in AIDecisionResult result) =>
            !_disposed && result.revision == _revision && _observation != null
            && result.observationTick == _observation.Tick && result.owner == _owner
            && _targets != null && _targets.IsCurrent(_owner);

        private void ExecuteSelectedAction(int index)
        {
            _executor.Execute(_ownerHash, CurrentTargetHash, _compiledMode.actions[index]);
        }

        internal void InvalidateDecision() => _revision++;

        internal void InvalidateTarget()
        {
            ForceEvaluate();
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            InvalidateDecision();
            SetTarget(0);
        }
    }
}
