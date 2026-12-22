using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>条件の観測値を含む一回分の決定表。再生には世界、射線、時刻の読み取りが不要。</summary>
    public sealed class ModeDecisionInput
    {
        private readonly List<(int index, ushort destination, int end)> _rows = new();
        private readonly List<(AICondition condition, bool known, float value)> _facts = new();

        public long ObservationTick { get; private set; }
        public int Tick { get; private set; }
        public long Attempt { get; private set; }
        public uint Configuration { get; private set; }
        public ActorRef Owner { get; private set; }
        public ActorRef Target { get; private set; }
        public ushort CurrentModeId { get; private set; }
        public int ValidUntilTick { get; private set; }

        internal ModeDecisionInput() { }

        internal ModeDecisionInput(ModeDecisionInput source)
        {
            ObservationTick = source.ObservationTick;
            Tick = source.Tick;
            Attempt = source.Attempt;
            Configuration = source.Configuration;
            Owner = source.Owner;
            Target = source.Target;
            CurrentModeId = source.CurrentModeId;
            ValidUntilTick = source.ValidUntilTick;
            _rows.AddRange(source._rows);
            _facts.AddRange(source._facts);
        }

        internal bool Capture(in ModeDecisionView view, DecisionBudget budget, long start)
        {
            _rows.Clear();
            _facts.Clear();
            ObservationTick = view.ObservationTick;
            Tick = view.Tick;
            Attempt = view.Attempt;
            Configuration = view.Configuration;
            Owner = view.ObservedActor(view.OwnerHash);
            Target = view.ObservedActor(view.TargetHash);
            CurrentModeId = view.State.CurrentModeId;
            // 次回の判定が時間切れなら一周期だけ継続できる。再利用で期限を延長しない。
            long interval = Math.Max(1L, (long)view.State.NextJudgeTick - Tick);
            ValidUntilTick = (int)Math.Min(int.MaxValue, Tick + interval * 2 - 1);
            ReadOnlySpan<RuleModeDecider.Transition> rules = view.Transitions;
            for (int i = 0; i < rules.Length; i++)
            {
                if (budget.Expired(start)) { return false; }
                RuleModeDecider.Transition rule = rules[i];
                if (rule.SourceModeId != 0 && rule.SourceModeId != CurrentModeId) { continue; }
                foreach (AICondition condition in rule.Conditions)
                {
                    if (budget.Expired(start)) { return false; }
                    bool known = view.TryGetConditionValue(condition, out float value);
                    _facts.Add((condition, known, value));
                }
                _rows.Add((i, rule.TargetModeId, _facts.Count));
            }
            return true;
        }

        public bool TryReplay(out ModeProposal proposal, out int matchedRow)
        {
            proposal = default;
            matchedRow = -1;
            int first = 0;
            foreach ((int index, ushort destination, int end) in _rows)
            {
                bool matches = true;
                for (int i = first; i < end; i++)
                {
                    (AICondition condition, bool known, float value) = _facts[i];
                    if (!known || !ConditionEvaluator.Compare(value, condition)) { matches = false; break; }
                }
                first = end;
                if (!matches) { continue; }
                matchedRow = index;
                if (destination == 0 || destination == CurrentModeId) { return false; }
                proposal = new ModeProposal(destination, ModeProposalSource.Autonomous, ValidUntilTick);
                return true;
            }
            return false;
        }
    }

    /// <summary>同じ順序で条件を固定してから先頭一致で提案する。適用は ModeArbiter が行う。</summary>
    public sealed class DecisionTableModeDecider : IModeDecider
    {
        private readonly DecisionBudget _budget;
        private readonly ModeDecisionInput _input = new();
        private (long attempt, uint config, ActorRef owner, ActorRef target, ushort mode) _scope;
        private int _tick;
        private long _observation;
        private ModeProposal _previous;
        private bool _complete;

        public int MatchedRow { get; private set; } = -1;
        public bool TimedOut { get; private set; }
        public ActorRef ProposalTarget => _previous.ModeId == 0 ? default : _scope.target;

        public DecisionTableModeDecider() : this(new DecisionBudget(1000)) { }
        internal DecisionTableModeDecider(DecisionBudget budget) => _budget = budget;

        public ModeDecisionInput SaveLastInput() => _complete ? new ModeDecisionInput(_input) : null;

        public void Invalidate()
        {
            _complete = false;
            _previous = default;
            MatchedRow = -1;
            TimedOut = false;
        }

        public bool TryPropose(in ModeDecisionView view, out ModeProposal proposal)
        {
            long start = _budget.Begin();
            _complete = _input.Capture(view, _budget, start);
            (long, uint, ActorRef, ActorRef, ushort) scope = (_input.Attempt, _input.Configuration,
                _input.Owner, _input.Target, _input.CurrentModeId);
            int matched = -1;
            proposal = default;
            bool proposed = _complete && _input.TryReplay(out proposal, out matched);
            TimedOut = !_complete || _budget.Expired(start);
            MatchedRow = TimedOut ? -1 : matched;
            if (TimedOut)
            {
                bool valid = _previous.IsValidAt(view.Tick) && _scope == scope && _input.Owner.IsValid
                    && view.Tick > _tick && view.ObservationTick >= _observation;
                if (!valid) { _previous = default; }
                proposal = _previous;
                return valid;
            }
            _scope = scope;
            _tick = view.Tick;
            _observation = view.ObservationTick;
            _previous = proposal;
            return proposed;
        }
    }
}
