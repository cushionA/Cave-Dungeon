using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;

namespace Game.Core
{
    public sealed class RuleCommandDecider : ICommandDecider
    {
        [NoAutoStaticsCleanup]
        public static RuleCommandDecider Instance { get; } = new RuleCommandDecider();

        private RuleCommandDecider() { }

        public void Decide(in SquadDecisionView view, List<CommandProposal> output)
        {
            if (view.IsOpeningRallyPending && view.Commander.IsValid && view.HasRequiredReport)
            {
                output.Add(new CommandProposal(BroadcastAction.Rally, FieldOrderIssuer.EnemyCommander, view.Commander));
            }
        }
    }
}
