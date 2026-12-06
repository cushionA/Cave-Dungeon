namespace Game.Core
{
    /// <summary>指揮判断に渡す陣営の集計と、現行の遭遇観測。</summary>
    public readonly struct SquadDecisionView
    {
        public ActorRef Commander { get; }
        public bool IsOpeningRallyPending { get; }
        public bool HasRequiredReport { get; }
        public SquadSummary Squad { get; }
        public FactionInfluenceView Influence { get; }

        public SquadDecisionView(uint attempt, uint openingRallyAttempt, ActorRef openingRallyCommander,
            ActorRef commander, bool hasEnemyOrder, bool hasRequiredReport, SquadSummary squad,
            FactionInfluenceView influence)
        {
            Commander = commander;
            IsOpeningRallyPending = openingRallyAttempt != 0 && openingRallyAttempt == attempt && !hasEnemyOrder
                && (!commander.IsValid || !openingRallyCommander.IsValid || openingRallyCommander == commander);
            HasRequiredReport = hasRequiredReport;
            Squad = squad;
            Influence = influence;
        }
    }
}
