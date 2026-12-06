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
        private readonly IModeDecider _decider;
        private readonly JudgmentLoop _judgmentLoop;
        private AIMode[] _modes = Array.Empty<AIMode>();
        private AICompiledMode[] _compiledModes = Array.Empty<AICompiledMode>();
        private Dictionary<string, ushort> _modeIdByKey = new Dictionary<string, ushort>(StringComparer.Ordinal);
        private Dictionary<ushort, int> _indexByModeId = new Dictionary<ushort, int>();
        private ushort[] _modeIds = Array.Empty<ushort>();
        private ushort _lastModeId;

        public ActorDecisionState State => _arbiter.State;
        public bool HasTransitionRules => !ReferenceEquals(_decider, _ruleDecider) || _ruleDecider.HasTransitions;
        public ushort CurrentModeId => State.CurrentModeId;
        public int CurrentModeIndex => TryGetModeIndex(CurrentModeId, out int index) ? index : 0;
        public AIMode CurrentMode => TryGetModeIndex(CurrentModeId, out int index)
            ? AIConfigurationCopy.Clone(_modes[index]) : default;

        public event Action<int> OnModeChanged;

        public ModeController(JudgmentLoop judgmentLoop, IModeDecider decider = null)
        {
            _judgmentLoop = judgmentLoop;
            _decider = decider ?? _ruleDecider;
        }

        /// <summary>戦術を取り込み、古い提案を破棄する。既定では先頭のモードから開始する。</summary>
        public void SetModes(AIMode[] modes, ModeTransitionRule[] transitionRules, int tick = 0,
            bool preserveCurrentMode = false)
        {
            AIMode[] snapshot = AIConfigurationCopy.CloneModes(modes) ?? Array.Empty<AIMode>();
            AIConfigurationCopy.NormalizeDecisionModeIds(snapshot);
            Dictionary<string, ushort> modeIdByKey = new Dictionary<string, ushort>(snapshot.Length, StringComparer.Ordinal);
            Dictionary<ushort, int> indexByModeId = new Dictionary<ushort, int>(snapshot.Length);
            AICompiledMode[] compiledModes = new AICompiledMode[snapshot.Length];
            ushort[] modeIds = new ushort[snapshot.Length];
            ushort lastModeId = _lastModeId;
            for (int i = 0; i < snapshot.Length; i++)
            {
                string key = snapshot[i].decisionModeId;
                if (!_modeIdByKey.TryGetValue(key, out ushort modeId))
                {
                    if (lastModeId == ushort.MaxValue - 1)
                    {
                        throw new InvalidOperationException("Runtime mode IDs are exhausted for this actor.");
                    }
                    modeId = ++lastModeId;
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
            _lastModeId = lastModeId;
            _ruleDecider.Configure(transitionRules, _modeIds);
            _judgmentLoop.TransitionsRequireNearbyHostileProjectileCount = _ruleDecider.RequiresNearbyHostileProjectileCount;

            if (_modeIds.Length == 0)
            {
                _arbiter.Reset(0, tick);
                _judgmentLoop.SetCapturedMode(default);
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
            out ModeProposal proposal)
        {
            if (observation != null)
            {
                ModeDecisionView view = new ModeDecisionView(observation, _modeIds, State, ownerHash, targetHash, tick);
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

        /// <summary>観測から遷移を直ちに適用する既存呼び出し用の入口。</summary>
        public void EvaluateTransitions(int ownerHash, int targetHash, AIObservationContext observation)
        {
            if (observation != null) { EvaluateTransitions(ownerHash, targetHash, null, observation.Time, observation); }
        }

        public void EvaluateTransitions(int ownerHash, int targetHash,
            SoACharaDataDic data, float currentTime, AIObservationContext observation = null)
        {
            int tick = observation == null ? State.ModeSinceTick : (int)Math.Clamp(observation.Tick, int.MinValue, int.MaxValue);
            ModeProposal proposal;
            bool proposed;
            if (observation == null)
            {
                ModeDecisionView view = new ModeDecisionView(null, _modeIds, State, ownerHash, targetHash, tick);
                proposed = _ruleDecider.TryProposeLegacy(view, data, currentTime, out proposal);
            }
            else { proposed = TryProposeAutonomous(ownerHash, targetHash, observation, tick, out proposal); }
            if (proposed && Submit(proposal, tick)) { Resolve(tick, canCancel: true, minDwellTicks: 0); }
        }

        /// <summary>既存呼び出しで指定されたモードを強制提案する。</summary>
        public void SwitchMode(int modeIndex)
        {
            int tick = State.ModeSinceTick;
            if (TryGetModeId(modeIndex, out ushort modeId))
            {
                Submit(new ModeProposal(modeId, ModeProposalSource.Forced, tick), tick);
                Resolve(tick, canCancel: true, minDwellTicks: 0);
            }
        }

        private void ApplyMode(bool forceCancellation)
        {
            int index = CurrentModeIndex;
            _judgmentLoop.SetCapturedMode(_modes[index], _compiledModes, index, forceCancellation);
            OnModeChanged?.Invoke(index);
        }
    }
}
