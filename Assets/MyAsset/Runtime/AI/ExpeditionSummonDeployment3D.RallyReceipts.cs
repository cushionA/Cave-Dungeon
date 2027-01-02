using System.Collections.Generic;
using Game.Core;

namespace Game.Runtime
{
    public sealed partial class ExpeditionSummonDeployment3D
    {
        private readonly Queue<(GameEvents origin, FieldOrderReceipt receipt)> _explorationOrderReceipts = new();
        private readonly List<ActorRef> _missingExplorationOrderRecipients = new();
        private long _orderObservationTick;
        private bool _drivingExploration;
        private bool _publishingExplorationOrderReceipts;

        private void RecordExplorationOrderReceipt(Deployment group, CharacterActor3D actor, FieldOrderReceiptStatus status)
        {
            if (actor == null) { return; }
            ExplorationOrder order = group.OrderFor(actor.OrderTeam);
            if (order.recipients == null || !CanRespondToExplorationOrder(order, actor)) { return; }
            ActorRef recipient = actor.Actor;
            if (order.recipients.TryGetValue(recipient, out var previous)
                && (previous.status == status || IsTerminalOrderReceipt(previous.status)
                    || (previous.status == FieldOrderReceiptStatus.Accepted && status == FieldOrderReceiptStatus.Pending)))
            {
                return;
            }
            order.recipients[recipient] = (actor, status);
            QueueExplorationOrderReceipt(order, recipient, status);
        }

        private void FailMissingExplorationOrderRecipients(in ExplorationOrder order)
        {
            if (order.recipients == null) { return; }
            _missingExplorationOrderRecipients.Clear();
            foreach (var pair in order.recipients)
            {
                (CharacterActor3D actor, FieldOrderReceiptStatus status) = pair.Value;
                if (!IsTerminalOrderReceipt(status) && (!CanRespondToExplorationOrder(order, actor) || actor.Actor != pair.Key
                    || (actor == _sister && !IsSisterRallyRecipient())))
                {
                    _missingExplorationOrderRecipients.Add(pair.Key);
                }
            }
            foreach (ActorRef recipient in _missingExplorationOrderRecipients)
            {
                order.recipients[recipient] = (null, FieldOrderReceiptStatus.Failed);
                QueueExplorationOrderReceipt(order, recipient, FieldOrderReceiptStatus.Failed);
            }
        }

        private bool CanRespondToExplorationOrder(in ExplorationOrder order, CharacterActor3D actor)
            => IsOrderRecipient(actor)
                && (!FieldOrderCatalog.RequiresTarget(order.command.Action) || TryGetOrderAttack(actor, out _))
                && (order.designations == null || order.designations.TryGetTarget(actor.Actor, out _))
                && (order.command.Action != BroadcastAction.ModeSync || actor == _sister);

        private void CompleteExplorationRally(Deployment group, int team)
        {
            if (team < 0 && IsSisterRallyRecipient())
            {
                RecordExplorationOrderReceipt(group, _sister, FieldOrderReceiptStatus.Accepted);
            }
            foreach ((CharacterActor3D actor, string _) in group.units)
            {
                if (actor != null && actor.OrderTeam == team) { RecordExplorationOrderReceipt(group, actor, FieldOrderReceiptStatus.Accepted); }
            }
            EndExplorationOrder(group, FieldOrderReceiptStatus.Completed, team);
        }

        private void EndExplorationOrder(Deployment group, FieldOrderReceiptStatus status, int team)
        {
            ExplorationOrder order = group.OrderFor(team);
            group.OrderFor(team) = default;
            if (order.recipients == null) { return; }
            foreach (var pair in order.recipients)
            {
                if (!IsTerminalOrderReceipt(pair.Value.status))
                {
                    QueueExplorationOrderReceipt(order, pair.Key, status);
                }
            }
        }

        private static bool IsTerminalOrderReceipt(FieldOrderReceiptStatus status)
            => status is FieldOrderReceiptStatus.Completed or FieldOrderReceiptStatus.Failed or FieldOrderReceiptStatus.Cancelled;

        private void QueueExplorationOrderReceipt(in ExplorationOrder order, ActorRef recipient, FieldOrderReceiptStatus status)
            => _explorationOrderReceipts.Enqueue((order.receiptOrigin, new FieldOrderReceipt(order.id, _orderObservationTick,
                order.command.Action, order.command.Issuer, order.command.Source, recipient, status)));

        private void PublishExplorationOrderReceipts()
        {
            if (_drivingExploration || _publishingExplorationOrderReceipts || _explorationOrderReceipts.Count == 0) { return; }
            _publishingExplorationOrderReceipts = true;
            try
            {
                while (_explorationOrderReceipts.TryDequeue(out var queued))
                {
                    if (queued.origin != null && ReferenceEquals(queued.origin, GameManager.Events))
                    {
                        queued.origin.FireFieldOrderReceipt(queued.receipt);
                    }
                }
            }
            finally { _publishingExplorationOrderReceipts = false; }
        }
    }
}
