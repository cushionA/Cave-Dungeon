namespace Game.Core
{
    /// <summary>調停結果を読むための個体ごとの値。IDの0はモードなし。</summary>
    public readonly struct ActorDecisionState
    {
        public ushort CurrentModeId { get; }
        public ushort PendingModeId { get; }
        public int ModeSinceTick { get; }
        public int NextJudgeTick { get; }
        public ModeProposalSource Source { get; }
        public ModeProposalSource PendingSource { get; }
        public byte Reason { get; }

        internal ActorDecisionState(ushort currentModeId, int modeSinceTick, int nextJudgeTick,
            ModeProposalSource source = ModeProposalSource.None, byte reason = 0,
            ushort pendingModeId = 0, ModeProposalSource pendingSource = ModeProposalSource.None)
        {
            CurrentModeId = currentModeId;
            PendingModeId = pendingModeId;
            ModeSinceTick = modeSinceTick;
            NextJudgeTick = nextJudgeTick;
            Source = source;
            PendingSource = pendingSource;
            Reason = reason;
        }
    }
}
