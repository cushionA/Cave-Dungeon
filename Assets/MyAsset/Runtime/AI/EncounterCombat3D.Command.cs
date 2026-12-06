using System.Collections.Generic;
using Game.Core;
using Unity.Profiling;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class EncounterCombat3D
    {
        private static readonly ProfilerMarker s_CommandSummaryMarker = new("EncounterCombat3D.CommandSummary");

        private readonly EncounterCommandSummary3D _commandSummary = new();
        private readonly List<CommandProposal> _commandProposals = new(1);
        private readonly Dictionary<ActorRef, ActorRef> _squadAssignments = new();
        private readonly HashSet<ActorRef> _squadCommanders = new();

        internal SquadSummary GetCommandSquad(CharacterBelong faction, ActorRef commander)
            => _commandSummary.SquadFor(faction, commander);

        private void RefreshCommandSummary(GameActionRuntime actions)
        {
            if (!_commandSummary.TryBeginCapture(Time.fixedTimeAsDouble)) { return; }
            using ProfilerMarker.AutoScope sample = s_CommandSummaryMarker.Auto();
            _squadAssignments.Clear();
            _squadCommanders.Clear();
            foreach (EncounterCombatant3D member in _activeCombatants)
            {
                CharacterActor3D assignedCommander = member.SquadCommander;
                if (assignedCommander == null || !_observation.CanShareSquad(member.Actor.Actor, assignedCommander.Actor)) { continue; }
                _squadAssignments[member.Actor.Actor] = assignedCommander.Actor;
                _squadCommanders.Add(assignedCommander.Actor);
            }

            ActorRef allied = alliedCommander != null ? alliedCommander.Actor : default;
            ActorRef enemy = enemyCommander != null ? enemyCommander.Actor : default;
            foreach (ActorRef commander in _squadCommanders) { _squadAssignments[commander] = commander; }
            if (_observation.IsCommandParticipant(allied, CharacterBelong.Ally)) { _squadAssignments[allied] = allied; }
            if (_observation.IsCommandParticipant(enemy, CharacterBelong.Enemy)) { _squadAssignments[enemy] = enemy; }

            _observation.AccumulateCommandSummary(_commandSummary, actions.Execution, _squadAssignments, allied, enemy);
            _commandSummary.CompleteCapture();
        }

        private void EvaluateOpeningEnemyRally()
        {
            if (_openingEnemyRallyAttempt == 0) { return; }
            if (_observedObjective == null || !ReferenceEquals(_observedObjective, objective) || !_observedObjective.IsGroupBattle)
            {
                ClearOpeningEnemyRally();
                return;
            }

            const CharacterBelong faction = CharacterBelong.Enemy;
            ActorRef commander = enemyCommander != null ? enemyCommander.Actor : default;
            bool hasRequiredReport = ReferenceEquals(enemyOpeningRallyReporter, null)
                || (enemyOpeningRallyReporter != null && _observation.HasCurrentReport(commander, enemyOpeningRallyReporter.Actor));
            SquadDecisionView view = new(_observedAttempt, _openingEnemyRallyAttempt, _openingEnemyRallyCommander,
                commander, _orders.ContainsKey(faction), hasRequiredReport,
                GetCommandSquad(faction, commander), _commandSummary.InfluenceFor(faction));

            if (!view.IsOpeningRallyPending)
            {
                ClearOpeningEnemyRally();
                return;
            }

            _commandProposals.Clear();
            RuleCommandDecider.Instance.Decide(in view, _commandProposals);
            foreach (CommandProposal proposal in _commandProposals)
            {
                if (!MultiLockTargeting3D.TryGetActor(proposal.Source, out CharacterActor3D source)
                    || !TryIssue(source, proposal.Issuer, proposal.Action)) { continue; }

                _orders[faction].commanderAnchorsRally = true;
                ClearOpeningEnemyRally();
                break;
            }
        }

        private void ClearOpeningEnemyRally()
        {
            _openingEnemyRallyAttempt = 0;
            _openingEnemyRallyCommander = default;
        }
    }
}
