using System.Collections.Generic;
using Game.Core;

namespace Game.Runtime
{
    public sealed partial class ExpeditionSummonDeployment3D
    {
        private readonly Queue<FieldOrderReceipt> _explorationRallyReceipts = new();
        private readonly List<ActorRef> _missingExplorationRallyRecipients = new();
        private long _rallyObservationTick;
        private bool _drivingExploration;
        private bool _publishingExplorationRallyReceipts;

        private void RecordExplorationRallyReceipt(Deployment group, CharacterActor3D actor, FieldOrderReceiptStatus status)
        {
            ExplorationOrder order = group.order;
            if (order.rallyRecipients == null || !IsOrderRecipient(actor)) { return; }
            ActorRef recipient = actor.Actor;
            if (order.rallyRecipients.TryGetValue(recipient, out var previous)
                && (previous.status == status || previous.status is FieldOrderReceiptStatus.Accepted or FieldOrderReceiptStatus.Failed))
            {
                return;
            }
            order.rallyRecipients[recipient] = (actor, status);
            QueueExplorationRallyReceipt(order, recipient, status);
        }

        private void FailMissingExplorationRallyRecipients(in ExplorationOrder order)
        {
            _missingExplorationRallyRecipients.Clear();
            foreach (var pair in order.rallyRecipients)
            {
                (CharacterActor3D actor, FieldOrderReceiptStatus status) = pair.Value;
                if (status != FieldOrderReceiptStatus.Failed && (!IsOrderRecipient(actor) || actor.Actor != pair.Key
                    || (actor == _sister && !IsSisterRallyRecipient())))
                {
                    _missingExplorationRallyRecipients.Add(pair.Key);
                }
            }
            foreach (ActorRef recipient in _missingExplorationRallyRecipients)
            {
                order.rallyRecipients[recipient] = (null, FieldOrderReceiptStatus.Failed);
                QueueExplorationRallyReceipt(order, recipient, FieldOrderReceiptStatus.Failed);
            }
        }

        private void CompleteExplorationRally(Deployment group)
        {
            if (IsSisterRallyRecipient())
            {
                RecordExplorationRallyReceipt(group, _sister, FieldOrderReceiptStatus.Accepted);
            }
            foreach ((CharacterActor3D actor, string _) in group.units)
            {
                RecordExplorationRallyReceipt(group, actor, FieldOrderReceiptStatus.Accepted);
            }
            EndExplorationOrder(group, FieldOrderReceiptStatus.Completed);
        }

        private void EndExplorationOrder(Deployment group, FieldOrderReceiptStatus status)
        {
            ExplorationOrder order = group.order;
            group.order = default;
            if (order.rallyRecipients == null) { return; }
            foreach (var pair in order.rallyRecipients)
            {
                if (pair.Value.status != FieldOrderReceiptStatus.Failed)
                {
                    QueueExplorationRallyReceipt(order, pair.Key, status);
                }
            }
        }

        private void QueueExplorationRallyReceipt(in ExplorationOrder order, ActorRef recipient, FieldOrderReceiptStatus status)
            => _explorationRallyReceipts.Enqueue(new FieldOrderReceipt(order.rallyId, _rallyObservationTick,
                order.command.Action, order.command.Issuer, order.command.Source, recipient, status));

        private void PublishExplorationRallyReceipts()
        {
            if (_drivingExploration || _publishingExplorationRallyReceipts || _explorationRallyReceipts.Count == 0) { return; }
            GameEvents events = GameManager.Events;
            _publishingExplorationRallyReceipts = true;
            try
            {
                while (_explorationRallyReceipts.Count > 0 && events != null && ReferenceEquals(events, GameManager.Events))
                {
                    events.FireFieldOrderReceipt(_explorationRallyReceipts.Dequeue());
                }
                _explorationRallyReceipts.Clear();
            }
            finally { _publishingExplorationRallyReceipts = false; }
        }
    }
}
