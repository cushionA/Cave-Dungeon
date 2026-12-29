using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>開幕集合に使う値だけを固定する。可変の陣営格子や観測への参照を持たない。</summary>
    public readonly struct CommandDecisionInput
    {
        public long ObservationTick { get; }
        public uint Attempt { get; }
        public ActorRef Commander { get; }
        public ActorRef Reporter { get; }
        public bool IsPending { get; }
        public bool HasRequiredReport { get; }
        public int MemberCount { get; }
        public int MinimumMembers { get; }

        internal CommandDecisionInput(in SquadDecisionView view, int minimumMembers)
        {
            ObservationTick = view.ObservationTick;
            Attempt = view.Attempt;
            Commander = view.Commander;
            Reporter = view.Reporter;
            IsPending = view.IsOpeningRallyPending;
            HasRequiredReport = view.HasRequiredReport;
            MemberCount = view.Squad.Count;
            MinimumMembers = minimumMembers;
        }

        public bool TryReplay(out CommandProposal proposal)
        {
            proposal = default;
            if (!IsPending || !Commander.IsValid || !HasRequiredReport || MemberCount < MinimumMembers) { return false; }
            proposal = new CommandProposal(BroadcastAction.Rally, FieldOrderIssuer.EnemyCommander, Commander);
            return true;
        }
    }

    /// <summary>開幕集合の発令条件を分隊の最少人数で調整する。発令権限は既存の受付口が確認する。</summary>
    public sealed class DecisionTableCommandDecider : ICommandDecider
    {
        private readonly DecisionBudget _budget;
        private CommandDecisionInput _previous;
        private CommandProposal _pending;

        public int MinimumMembers { get; set; }
        public CommandDecisionInput LastInput { get; private set; }
        public bool TimedOut { get; private set; }

        private const int k_BudgetMicroseconds = 250;

        public DecisionTableCommandDecider() : this(new DecisionBudget(k_BudgetMicroseconds)) { }
#if UNITY_INCLUDE_TESTS
        public static DecisionTableCommandDecider WithClockForTest(System.Func<long> clock)
            => new(new DecisionBudget(k_BudgetMicroseconds, clock));
#endif
        internal DecisionTableCommandDecider(DecisionBudget budget) => _budget = budget;

        public void Decide(in SquadDecisionView view, List<CommandProposal> output)
        {
            long start = _budget.Begin();
            CommandDecisionInput input = new CommandDecisionInput(view, MinimumMembers);
            LastInput = input;
            bool proposed = input.TryReplay(out CommandProposal proposal);
            TimedOut = _budget.Expired(start);
            if (TimedOut)
            {
                // 古い報告・再登録・他の号令で失効する。再利用は次の観測一回に限る。
                if (_pending.Source.IsValid && input.ObservationTick == _previous.ObservationTick + 1
                    && input.Attempt == _previous.Attempt && input.Commander == _previous.Commander
                    && input.Reporter == _previous.Reporter && input.MinimumMembers == _previous.MinimumMembers
                    && input.IsPending && input.HasRequiredReport && input.MemberCount >= input.MinimumMembers)
                {
                    output.Add(_pending);
                }
                _pending = default;
                return;
            }
            _previous = input;
            _pending = proposal;
            if (proposed) { output.Add(proposal); }
        }
    }
}
