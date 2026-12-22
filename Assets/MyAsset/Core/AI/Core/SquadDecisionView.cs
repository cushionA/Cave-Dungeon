namespace Game.Core
{
    /// <summary>指揮判断に渡す陣営の集計と、現行の遭遇観測。</summary>
    public readonly struct SquadDecisionView
    {
        public ActorRef Commander { get; }
        public ActorRef Reporter { get; }
        public uint Attempt { get; }
        public long ObservationTick { get; }
        public bool IsOpeningRallyPending { get; }
        public bool HasRequiredReport { get; }
        /// <summary>直近の定期集計。集計後に離脱した個体を含むことがある。</summary>
        public SquadSummary Squad { get; }
        /// <summary>同じ定期集計の格子。評価中のみ参照する。</summary>
        public FactionInfluenceView Influence { get; }

        public SquadDecisionView(uint attempt, uint openingRallyAttempt, ActorRef openingRallyCommander,
            ActorRef commander, bool hasEnemyOrder, bool hasRequiredReport, SquadSummary squad,
            FactionInfluenceView influence, long observationTick = 0, ActorRef reporter = default)
        {
            Commander = commander;
            Reporter = reporter;
            Attempt = attempt;
            ObservationTick = observationTick;
            IsOpeningRallyPending = openingRallyAttempt != 0 && openingRallyAttempt == attempt && !hasEnemyOrder
                && (!commander.IsValid || !openingRallyCommander.IsValid || openingRallyCommander == commander);
            HasRequiredReport = hasRequiredReport;
            Squad = squad;
            Influence = influence;
        }
    }
}
