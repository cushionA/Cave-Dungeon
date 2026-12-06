using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

public class RuleCommandDeciderTests
{
    private static readonly ActorRef Commander = new ActorRef(12, 4);

    [Test]
    public void OpeningRally_CurrentAttemptAndReport_ProposesAuthoredCommander()
    {
        List<CommandProposal> proposals = new List<CommandProposal>();
        SquadDecisionView view = new SquadDecisionView(3, 3, Commander, Commander, false, true, default, default);

        RuleCommandDecider.Instance.Decide(in view, proposals);

        Assert.That(proposals.Count, Is.EqualTo(1));
        Assert.That(proposals[0].Source, Is.EqualTo(Commander));
        Assert.That(proposals[0].Issuer, Is.EqualTo(FieldOrderIssuer.EnemyCommander));
        Assert.That(proposals[0].Action, Is.EqualTo(BroadcastAction.Rally));
    }

    [TestCase(3u, 2u, false)]
    [TestCase(3u, 3u, true)]
    public void OpeningRally_ObsoleteAttemptOrExistingEnemyOrder_StopsTrying(uint attempt, uint pending, bool occupied)
    {
        List<CommandProposal> proposals = new List<CommandProposal>();
        SquadDecisionView view = new SquadDecisionView(attempt, pending, Commander, Commander, occupied, true,
            default, default);

        RuleCommandDecider.Instance.Decide(in view, proposals);

        Assert.That(view.IsOpeningRallyPending, Is.False);
        Assert.That(proposals, Is.Empty);
    }

    [Test]
    public void OpeningRally_CommanderReregisters_StopsTryingForOldGeneration()
    {
        ActorRef replacement = new ActorRef(Commander.Hash, Commander.Generation + 1);
        List<CommandProposal> proposals = new List<CommandProposal>();
        SquadDecisionView view = new SquadDecisionView(3, 3, Commander, replacement, false, true, default, default);

        RuleCommandDecider.Instance.Decide(in view, proposals);

        Assert.That(view.IsOpeningRallyPending, Is.False);
        Assert.That(proposals, Is.Empty);
    }

    [Test]
    public void OpeningRally_WaitsForRegistrationAndReport_RetriesOnLaterObservation()
    {
        List<CommandProposal> proposals = new List<CommandProposal>();
        SquadDecisionView beforeRegistration = new SquadDecisionView(3, 3, default, default, false, false,
            default, default);
        SquadDecisionView beforeReport = new SquadDecisionView(3, 3, default, Commander, false, false,
            default, default);
        SquadDecisionView afterReport = new SquadDecisionView(3, 3, default, Commander, false, true,
            default, default);

        RuleCommandDecider.Instance.Decide(in beforeRegistration, proposals);
        RuleCommandDecider.Instance.Decide(in beforeReport, proposals);

        Assert.That(beforeRegistration.IsOpeningRallyPending, Is.True);
        Assert.That(beforeReport.IsOpeningRallyPending, Is.True);
        Assert.That(proposals, Is.Empty);

        RuleCommandDecider.Instance.Decide(in afterReport, proposals);
        Assert.That(proposals.Count, Is.EqualTo(1));
        Assert.That(proposals[0].Source, Is.EqualTo(Commander));
    }
}
