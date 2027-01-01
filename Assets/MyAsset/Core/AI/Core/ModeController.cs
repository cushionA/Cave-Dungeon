using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// Rule for transitioning between AI modes based on conditions.
    /// sourceModeIndex が -1 の場合は全モードから評価される（後方互換）。
    /// </summary>
    [Serializable]
    public struct ModeTransitionRule
    {
        public AICondition[] conditions;
        public int targetModeIndex;
        /// <summary>
        /// この遷移ルールが有効なソースモードのインデックス。
        /// -1 の場合はどのモードからでも評価される。
        /// </summary>
        public int sourceModeIndex;
    }

    /// <summary>戦術を実行用IDで保持し、調停されたモードを行動判断に渡す。</summary>
    public class ModeController
    {
        private readonly ModeArbiter _arbiter = new ModeArbiter();
        private readonly RuleModeDecider _ruleDecider = new RuleModeDecider();
        private IModeDecider _decider;
        private readonly JudgmentLoop _judgmentLoop;
        private AIMode[] _modes = Array.Empty<AIMode>();
        private AICompiledMode[] _compiledModes = Array.Empty<AICompiledMode>();
        private Dictionary<string, ushort> _modeIdByKey = new Dictionary<string, ushort>(StringComparer.Ordinal);
        private Dictionary<ushort, int> _indexByModeId = new Dictionary<ushort, int>();
        private ushort[] _modeIds = Array.Empty<ushort>();
        private ushort _lastModeId;
        private ushort _reclaimCursor;
        private uint _configuration;

        /// <summary>
        /// 一度割り当てた実行時IDを戦術から外れた後も覚え、同じモードに戻したときに同じIDを使う。
        /// 未使用のIDがなくなった場合だけ、今の戦術にないモードのIDを回収する。
        /// </summary>
        private readonly Dictionary<string, ushort> _assignedModeIds = new Dictionary<string, ushort>(StringComparer.Ordinal);
        private readonly HashSet<ushort> _reservedModeIds = new HashSet<ushort>();
        private const ushort k_MaxRuntimeModeId = ushort.MaxValue - 1;

        public ActorDecisionState State => _arbiter.State;
        public bool HasTransitionRules => !ReferenceEquals(_decider, _ruleDecider) || _ruleDecider.HasTransitions;
        public ushort CurrentModeId => State.CurrentModeId;
        public int CurrentModeIndex => TryGetModeIndex(CurrentModeId, out int index) ? index : 0;
        public AIMode CurrentMode => TryGetModeIndex(CurrentModeId, out int index)
            ? AIConfigurationCopy.Clone(_modes[index]) : default;

        // 観測スナップショットだけで判断する個体は、行動の実行を3Dの戦闘側に委ねる。
        internal AICompiledMode CurrentProgram => _compiledModes[CurrentModeIndex];
        internal void ResetObservedMode() => _arbiter.Reset(_modeIds[0], 0);

        public event Action<int> OnModeChanged;

        public ModeController(JudgmentLoop judgmentLoop, IModeDecider decider = null)
        {
            _judgmentLoop = judgmentLoop;
            _decider = decider ?? _ruleDecider;
        }

        public void SetDecider(IModeDecider decider)
        {
            IModeDecider selected = decider ?? _ruleDecider;
            if (ReferenceEquals(_decider, selected)) { return; }
            _decider = selected;
            _configuration++;
            _arbiter.Withdraw(ModeProposalSource.Autonomous);
        }

        /// <summary>戦術を取り込み、古い提案を破棄する。既定では先頭のモードから開始する。</summary>
        public void SetModes(AIMode[] modes, ModeTransitionRule[] transitionRules, int tick = 0,
            bool preserveCurrentMode = false)
        {
            if (modes?.Length > k_MaxRuntimeModeId)
            {
                throw new InvalidOperationException("Runtime mode IDs are exhausted for this actor.");
            }
            AIMode[] snapshot = AIConfigurationCopy.CloneModes(modes) ?? Array.Empty<AIMode>();
            AIConfigurationCopy.NormalizeDecisionModeIds(snapshot);
            if (snapshot.Length > k_MaxRuntimeModeId - 2) { CheckModeIdCapacity(snapshot); }
            Dictionary<string, ushort> modeIdByKey = new Dictionary<string, ushort>(snapshot.Length, StringComparer.Ordinal);
            Dictionary<ushort, int> indexByModeId = new Dictionary<ushort, int>(snapshot.Length);
            AICompiledMode[] compiledModes = new AICompiledMode[snapshot.Length];
            ushort[] modeIds = new ushort[snapshot.Length];
            bool hasReclaimed = false;
            for (int i = 0; i < snapshot.Length; i++)
            {
                string key = snapshot[i].decisionModeId;
                if (!_assignedModeIds.TryGetValue(key, out ushort modeId))
                {
                    modeId = AllocateModeId(snapshot, ref hasReclaimed);
                    _assignedModeIds.Add(key, modeId);
                }
                modeIds[i] = modeId;
                modeIdByKey.Add(key, modeId);
                indexByModeId.Add(modeId, i);
                compiledModes[i] = new AICompiledMode(snapshot[i]);
            }
            _modes = snapshot;
            _compiledModes = compiledModes;
            _modeIds = modeIds;
            _modeIdByKey = modeIdByKey;
            _indexByModeId = indexByModeId;
            _ruleDecider.Configure(transitionRules, _modeIds);
            _configuration++;
            if (_judgmentLoop != null)
            {
                _judgmentLoop.TransitionsRequireNearbyHostileProjectileCount = _ruleDecider.RequiresNearbyHostileProjectileCount;
            }

            if (_modeIds.Length == 0)
            {
                _arbiter.Reset(0, tick);
                _judgmentLoop?.SetCapturedMode(default);
                return;
            }
            ushort initialId = preserveCurrentMode && _indexByModeId.ContainsKey(CurrentModeId) ? CurrentModeId : _modeIds[0];
            _arbiter.Reset(initialId, tick);
            ApplyMode(forceCancellation: true);
        }

        public bool TryGetModeId(int index, out ushort modeId)
        {
            modeId = (uint)index < (uint)_modeIds.Length ? _modeIds[index] : (ushort)0;
            return modeId != 0;
        }

        public bool TryGetModeId(string decisionModeId, out ushort modeId)
        {
            modeId = 0;
            return decisionModeId != null && _modeIdByKey.TryGetValue(decisionModeId, out modeId);
        }

        public bool TryGetModeIndex(ushort modeId, out int index) => _indexByModeId.TryGetValue(modeId, out index);

        public bool Submit(in ModeProposal proposal, int tick)
            => _indexByModeId.ContainsKey(proposal.ModeId) && _arbiter.Submit(proposal, tick);

        public void Withdraw(ModeProposalSource source) => _arbiter.Withdraw(source);

        public void ScheduleAutonomous(int nextTick) => _arbiter.ScheduleAutonomous(nextTick);

        /// <summary>適用条件を調べる前に、現在有効な最優先の提案を読む。</summary>
        public bool TryGetPendingMode(int tick, out ModeProposal proposal) => _arbiter.TryGetPendingMode(tick, out proposal);

        public bool TryProposeAutonomous(int ownerHash, int targetHash, AIObservationContext observation, int tick,
            out ModeProposal proposal, long attempt = 0)
        {
            if (observation != null)
            {
                ModeDecisionView view = new ModeDecisionView(observation, _modeIds, State, ownerHash, targetHash, tick,
                    attempt, _configuration, _ruleDecider.Transitions);
                if (_decider.TryPropose(view, out proposal) && proposal.Source == ModeProposalSource.Autonomous) { return true; }
            }
            proposal = default;
            return false;
        }

        /// <summary>判断境界で提案を適用し、モードが変わった場合だけtrueを返す。</summary>
        public bool Resolve(int tick, bool canCancel, int minDwellTicks, bool waitForBoundaryWhenUnchanged = false)
        {
            if (!_arbiter.Resolve(tick, canCancel, minDwellTicks, waitForBoundaryWhenUnchanged)) { return false; }
            ApplyMode(forceCancellation: State.Source == ModeProposalSource.Forced);
            return true;
        }

        private void CheckModeIdCapacity(AIMode[] snapshot)
        {
            ushort current = State.CurrentModeId;
            ushort pending = State.PendingModeId;
            int reserved = current != 0 ? 1 : 0;
            if (pending != 0 && pending != current) { reserved++; }
            if (snapshot.Length + reserved <= k_MaxRuntimeModeId) { return; }

            // 適用中・保留中のIDが新しい戦術にある場合は、戦術の枠と二重に数えない。
            foreach (AIMode mode in snapshot)
            {
                if (_assignedModeIds.TryGetValue(mode.decisionModeId, out ushort id) && (id == current || id == pending))
                {
                    reserved--;
                }
            }
            if (snapshot.Length + reserved > k_MaxRuntimeModeId)
            {
                throw new InvalidOperationException("Runtime mode IDs are exhausted for this actor.");
            }
        }

        private ushort AllocateModeId(AIMode[] snapshot, ref bool hasReclaimed)
        {
            if (_lastModeId < k_MaxRuntimeModeId) { return ++_lastModeId; }
            if (!hasReclaimed)
            {
                ForgetModesOutside(snapshot);
                hasReclaimed = true;
            }
            for (int checkedIds = 0; checkedIds < k_MaxRuntimeModeId; checkedIds++)
            {
                _reclaimCursor = (ushort)(_reclaimCursor % k_MaxRuntimeModeId + 1);
                if (_reservedModeIds.Add(_reclaimCursor)) { return _reclaimCursor; }
            }
            throw new InvalidOperationException("Runtime mode IDs are exhausted for this actor.");
        }

        /// <summary>
        /// 今の戦術にないモードの対応を忘れ、そのIDを再利用できるようにする。
        /// 適用中・保留中のIDは、戦術から外れても別のモードに割り当てない。
        /// </summary>
        private void ForgetModesOutside(AIMode[] snapshot)
        {
            HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (AIMode mode in snapshot) { keys.Add(mode.decisionModeId); }
            List<string> removed = new List<string>();
            foreach (KeyValuePair<string, ushort> pair in _assignedModeIds)
            {
                if (!keys.Contains(pair.Key)) { removed.Add(pair.Key); }
            }
            foreach (string key in removed) { _assignedModeIds.Remove(key); }

            _reservedModeIds.Clear();
            foreach (ushort modeId in _assignedModeIds.Values) { _reservedModeIds.Add(modeId); }
            _reservedModeIds.Add(State.CurrentModeId);
            _reservedModeIds.Add(State.PendingModeId);
            _reservedModeIds.Add(0);
        }

        private void ApplyMode(bool forceCancellation)
        {
            int index = CurrentModeIndex;
            _judgmentLoop?.SetCapturedMode(_modes[index], _compiledModes, index, forceCancellation);
            OnModeChanged?.Invoke(index);
        }
    }
}
