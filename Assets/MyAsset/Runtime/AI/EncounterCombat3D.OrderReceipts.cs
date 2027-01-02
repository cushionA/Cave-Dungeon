using System.Collections.Generic;
using Game.Core;
using Unity.Profiling;

namespace Game.Runtime
{
    public sealed partial class EncounterCombat3D
    {
        private static readonly ProfilerMarker s_PublishOrderReceiptsMarker = new("EncounterCombat3D.PublishOrderReceipts");

        private readonly Queue<(GameEvents origin, FieldOrderReceipt receipt)> _queuedOrderReceipts = new();
        private readonly List<ActorRef> _missingOrderRecipients = new();
        private bool _publishingOrderReceipts;

        private void RecordOrderReceipt(Order order, CharacterActor3D actor, FieldOrderReceiptStatus status)
        {
            if (!actor.Body.enabled) { return; }
            ActorRef recipient = actor.Actor;
            order.recipientReceipts ??= new Dictionary<ActorRef, FieldOrderReceiptStatus>();
            if (order.recipientReceipts.TryGetValue(recipient, out FieldOrderReceiptStatus previous)
                && (previous == status || IsTerminalOrderReceipt(previous)
                    || (previous == FieldOrderReceiptStatus.Accepted && status == FieldOrderReceiptStatus.Pending))) { return; }
            order.recipientReceipts[recipient] = status;
            QueueOrderReceipt(order, recipient, status);
        }

        private static bool IsTerminalOrderReceipt(FieldOrderReceiptStatus status)
            => status is FieldOrderReceiptStatus.Completed or FieldOrderReceiptStatus.Failed or FieldOrderReceiptStatus.Cancelled;

        private static bool HasFailedRally(Order order, ActorRef recipient)
            => order.recipientReceipts != null && order.recipientReceipts.TryGetValue(recipient, out FieldOrderReceiptStatus status)
                && status == FieldOrderReceiptStatus.Failed;

        private void DropMissingOrderRecipients(CharacterBelong faction, Order order)
        {
            if (order.recipientReceipts == null) { return; }
            _missingOrderRecipients.Clear();
            foreach ((ActorRef recipient, FieldOrderReceiptStatus status) in order.recipientReceipts)
            {
                if (IsTerminalOrderReceipt(status)) { continue; }
                if (!_participants.Contains(recipient)
                    || !MultiLockTargeting3D.TryGetActor(recipient, out CharacterActor3D actor) || !Drives(actor)
                    || Faction(actor) != faction)
                {
                    _missingOrderRecipients.Add(recipient);
                }
            }
            foreach (ActorRef recipient in _missingOrderRecipients)
            {
                order.recipientReceipts[recipient] = FieldOrderReceiptStatus.Failed;
                QueueOrderReceipt(order, recipient, FieldOrderReceiptStatus.Failed);
            }
        }

        private void EndOrder(CharacterBelong faction, Order order, FieldOrderReceiptStatus status)
        {
            if (!_orders.TryGetValue((faction, order.team), out Order current) || !ReferenceEquals(current, order)) { return; }
            _orders.Remove((faction, order.team));
            _orderAssignments.Remove((faction, order.team));
            CloseOrderReceipts(order, status);
        }

        private void CloseOrderReceipts(Order order, FieldOrderReceiptStatus status)
        {
            if (order.recipientReceipts == null) { return; }
            foreach ((ActorRef recipient, FieldOrderReceiptStatus previous) in order.recipientReceipts)
            {
                if (IsTerminalOrderReceipt(previous)) { continue; }
                FieldOrderReceiptStatus final = order.action == BroadcastAction.FocusFire
                    && status == FieldOrderReceiptStatus.Completed && previous != FieldOrderReceiptStatus.Accepted
                    ? FieldOrderReceiptStatus.Cancelled : status;
                QueueOrderReceipt(order, recipient, final);
            }
            order.recipientReceipts.Clear();
        }

        private void QueueOrderReceipt(Order order, ActorRef recipient, FieldOrderReceiptStatus status)
        {
            _queuedOrderReceipts.Enqueue((order.receiptOrigin, new FieldOrderReceipt(order.id, _observation.Tick, order.action,
                order.issuer, order.source, recipient, status)));
        }

        private void PublishOrderReceipts()
        {
            using ProfilerMarker.AutoScope sample = s_PublishOrderReceiptsMarker.Auto();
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
