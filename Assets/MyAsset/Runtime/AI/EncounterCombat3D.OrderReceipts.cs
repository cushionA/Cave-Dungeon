using System.Collections.Generic;
using Game.Core;

namespace Game.Runtime
{
    public sealed partial class EncounterCombat3D
    {
        private readonly Queue<(GameEvents origin, FieldOrderReceipt receipt)> _queuedOrderReceipts = new();
        private readonly List<ActorRef> _missingRallyRecipients = new();
        private bool _publishingOrderReceipts;

        private void RecordRallyReceipt(Order order, CharacterActor3D actor, FieldOrderReceiptStatus status)
        {
            if (!actor.Body.enabled) { return; }
            ActorRef recipient = actor.Actor;
            order.rallyReceipts ??= new Dictionary<ActorRef, FieldOrderReceiptStatus>();
            if (order.rallyReceipts.TryGetValue(recipient, out FieldOrderReceiptStatus previous)
                && (previous == status || previous is FieldOrderReceiptStatus.Accepted or FieldOrderReceiptStatus.Failed)) { return; }
            order.rallyReceipts[recipient] = status;
            QueueOrderReceipt(order, recipient, status);
        }

        private static bool HasFailedRally(Order order, ActorRef recipient)
            => order.rallyReceipts != null && order.rallyReceipts.TryGetValue(recipient, out FieldOrderReceiptStatus status)
                && status == FieldOrderReceiptStatus.Failed;

        private void DropMissingRallyRecipients(CharacterBelong faction, Order order)
        {
            if (order.rallyReceipts == null) { return; }
            _missingRallyRecipients.Clear();
            foreach ((ActorRef recipient, FieldOrderReceiptStatus status) in order.rallyReceipts)
            {
                if (status == FieldOrderReceiptStatus.Failed) { continue; }
                if (!_participants.Contains(recipient)
                    || !MultiLockTargeting3D.TryGetActor(recipient, out CharacterActor3D actor) || !Drives(actor)
                    || Faction(actor) != faction)
                {
                    _missingRallyRecipients.Add(recipient);
                }
            }
            foreach (ActorRef recipient in _missingRallyRecipients)
            {
                order.rallyReceipts[recipient] = FieldOrderReceiptStatus.Failed;
                QueueOrderReceipt(order, recipient, FieldOrderReceiptStatus.Failed);
            }
        }

        private void EndOrder(CharacterBelong faction, Order order, FieldOrderReceiptStatus status)
        {
            if (!_orders.TryGetValue(faction, out Order current) || !ReferenceEquals(current, order)) { return; }
            _orders.Remove(faction);
            _orderAssignments.Remove(faction);
            CloseRallyReceipts(order, status);
        }

        private void CloseRallyReceipts(Order order, FieldOrderReceiptStatus status)
        {
            if (order.rallyReceipts == null) { return; }
            foreach ((ActorRef recipient, FieldOrderReceiptStatus previous) in order.rallyReceipts)
            {
                if (previous != FieldOrderReceiptStatus.Failed) { QueueOrderReceipt(order, recipient, status); }
            }
            order.rallyReceipts.Clear();
        }

        private void QueueOrderReceipt(Order order, ActorRef recipient, FieldOrderReceiptStatus status)
        {
            _queuedOrderReceipts.Enqueue((order.receiptOrigin, new FieldOrderReceipt(order.id, _observation.Tick, order.action,
                order.issuer, order.source, recipient, status)));
        }

        private void PublishOrderReceipts()
        {
            if (_driving || _publishingOrderReceipts || _queuedOrderReceipts.Count == 0) { return; }
            _publishingOrderReceipts = true;
            try
            {
                // 応答の購読から次の号令が出ても、終了済みの号令を取り除いた後に配送する。
                while (_queuedOrderReceipts.TryDequeue(out var queued))
                {
                    if (queued.origin != null && ReferenceEquals(queued.origin, GameManager.Events))
                    {
                        queued.origin.FireFieldOrderReceipt(queued.receipt);
                    }
                }
            }
            finally { _publishingOrderReceipts = false; }
        }
    }
}
