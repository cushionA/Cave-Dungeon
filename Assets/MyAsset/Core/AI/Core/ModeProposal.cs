namespace Game.Core
{
    /// <summary>モードを提案した経路。値が大きい方を優先する。</summary>
    public enum ModeProposalSource : byte
    {
        None,
        Autonomous,
        Order,
        Manual,
        Forced,
    }

    /// <summary>変更先と適用可能な最終tickを表す。IDは現在の戦術に属する。</summary>
    public readonly struct ModeProposal
    {
        public ushort ModeId { get; }
        public ModeProposalSource Source { get; }
        public byte Reason { get; }
        public int ValidUntilTick { get; }

        public ModeProposal(ushort modeId, ModeProposalSource source, int validUntilTick = int.MaxValue, byte reason = 0)
        {
            ModeId = modeId;
            Source = source;
            Reason = reason;
            ValidUntilTick = validUntilTick;
        }

        internal bool IsValidAt(int tick) => ModeId != 0 && tick <= ValidUntilTick;
    }
}
