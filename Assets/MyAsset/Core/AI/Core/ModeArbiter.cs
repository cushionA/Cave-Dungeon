using System;

namespace Game.Core
{
    /// <summary>個体のモード入力を優先度と行動の境界で調停する。</summary>
    public sealed class ModeArbiter
    {
        private readonly ModeProposal[] _proposals = new ModeProposal[(int)ModeProposalSource.Forced + 1];

        public ActorDecisionState State { get; private set; }

        public void Reset(ushort initialModeId, int tick)
        {
            Array.Clear(_proposals, 0, _proposals.Length);
            State = new ActorDecisionState(initialModeId, tick, tick);
        }

        public void ScheduleAutonomous(int nextTick)
        {
            State = new ActorDecisionState(State.CurrentModeId, State.ModeSinceTick, nextTick,
                State.Source, State.Reason, State.PendingModeId, State.PendingSource);
        }

        public bool Submit(in ModeProposal proposal, int tick)
        {
            int slot = (int)proposal.Source;
            if (slot == 0 || slot >= _proposals.Length || !proposal.IsValidAt(tick)) { return false; }
            _proposals[slot] = proposal;
            return true;
        }

        public void Withdraw(ModeProposalSource source)
        {
            int slot = (int)source;
            if (slot == 0 || slot >= _proposals.Length) { return; }
            _proposals[slot] = default;
            if (State.PendingSource == source) { SetPending(default); }
        }

        public bool TryGetPendingMode(int tick, out ModeProposal proposal)
        {
            for (int slot = _proposals.Length - 1; slot > 0; slot--)
            {
                if (!_proposals[slot].IsValidAt(tick)) { continue; }
                proposal = _proposals[slot];
                return true;
            }
            proposal = default;
            return false;
        }

        /// <summary>適用するモードが変わった場合だけtrueを返す。</summary>
        public bool Resolve(int tick, bool canCancel, int minDwellTicks, bool waitForBoundaryWhenUnchanged = false)
        {
            if (!TryGetPendingMode(tick, out ModeProposal winner))
            {
                SetPending(default);
                return false;
            }

            bool changesMode = winner.ModeId != State.CurrentModeId;
            bool waitingForAction = !canCancel && (changesMode || waitForBoundaryWhenUnchanged);
            bool waitingForDwell = changesMode && winner.Source == ModeProposalSource.Autonomous
                && (long)tick - State.ModeSinceTick < minDwellTicks;
            if (winner.Source != ModeProposalSource.Forced && (waitingForAction || waitingForDwell))
            {
                SetPending(winner);
                return false;
            }

            if (winner.Source == ModeProposalSource.Forced) { _proposals[(int)ModeProposalSource.Forced] = default; }
            if (changesMode || winner.Source == ModeProposalSource.Autonomous)
            {
                // 変更前のモードを前提にした自律提案は、変更後に再評価する。
                _proposals[(int)ModeProposalSource.Autonomous] = default;
            }
            State = new ActorDecisionState(winner.ModeId, changesMode ? tick : State.ModeSinceTick,
                State.NextJudgeTick, winner.Source, winner.Reason);
            return changesMode;
        }

        private void SetPending(in ModeProposal proposal)
        {
            State = new ActorDecisionState(State.CurrentModeId, State.ModeSinceTick, State.NextJudgeTick,
                State.Source, State.Reason, proposal.ModeId, proposal.Source);
        }
    }
}
