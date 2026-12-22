using System;

namespace Game.Core
{
    /// <summary>保存された配列インデックスを読み込み時に実行用モードIDへ解決する。</summary>
    internal sealed class RuleModeDecider : IModeDecider
    {
        internal readonly struct Transition
        {
            public readonly ushort SourceModeId;
            public readonly ushort TargetModeId;
            private readonly AICondition[] _conditions;
            public ReadOnlySpan<AICondition> Conditions => _conditions;
            public bool Matches(in ModeDecisionView view) => view.AreConditionsMet(_conditions);

            public Transition(ushort sourceModeId, ushort targetModeId, AICondition[] conditions)
            {
                SourceModeId = sourceModeId;
                TargetModeId = targetModeId;
                _conditions = conditions;
            }
        }

        private Transition[] _transitions = Array.Empty<Transition>();
        internal Transition[] Transitions => _transitions;

        public bool HasTransitions => _transitions.Length > 0;
        public bool RequiresNearbyHostileProjectileCount { get; private set; }

        public void Configure(ModeTransitionRule[] rules, ushort[] modeIds)
        {
            ModeTransitionRule[] snapshot = AIConfigurationCopy.CloneTransitions(rules);
            _transitions = snapshot == null ? Array.Empty<Transition>() : new Transition[snapshot.Length];
            RequiresNearbyHostileProjectileCount = false;
            for (int i = 0; i < _transitions.Length; i++)
            {
                ModeTransitionRule rule = snapshot[i];
                ushort sourceId = rule.sourceModeIndex < 0 ? (ushort)0
                    : rule.sourceModeIndex < modeIds.Length ? modeIds[rule.sourceModeIndex] : ushort.MaxValue;
                ushort targetId = (uint)rule.targetModeIndex < (uint)modeIds.Length ? modeIds[rule.targetModeIndex] : (ushort)0;
                _transitions[i] = new Transition(sourceId, targetId, rule.conditions);
                RequiresNearbyHostileProjectileCount |= rule.conditions != null
                    && Array.Exists(rule.conditions, AICompiledMode.IsNearbyHostileProjectileCountCondition);
            }
        }

        public bool TryPropose(in ModeDecisionView view, out ModeProposal proposal)
        {
            foreach (Transition rule in _transitions)
            {
                if (rule.SourceModeId != 0 && rule.SourceModeId != view.State.CurrentModeId) { continue; }
                if (!rule.Matches(view)) { continue; }

                if (rule.TargetModeId != 0 && rule.TargetModeId != view.State.CurrentModeId)
                {
                    proposal = new ModeProposal(rule.TargetModeId, ModeProposalSource.Autonomous, view.Tick);
                    return true;
                }
                // 最初に成立したルールの遷移先が現在のモードや欠番でも、次のルールは評価しない。
                break;
            }
            proposal = default;
            return false;
        }
    }
}
