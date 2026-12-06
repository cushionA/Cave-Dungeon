using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.Runtime
{
    public sealed partial class EncounterCombat3D
    {
        private static readonly Comparison<EncounterCombatant3D> s_CompareTargetOrderPriority = CompareTargetOrderPriority;
        private readonly List<EncounterCombatant3D> _targetOrderCandidates = new();
        private readonly List<ActorRef> _releasedFocusRecipients = new();

        private static bool ReceivesFocus(Order order, ActorRef recipient)
            => order.focusRecipients == null || order.focusRecipients.ContainsKey(recipient);

        private void AssignLimitedFocusRecipients(Order order, CharacterBelong faction, int limit)
        {
            order.focusRecipientLimit = limit;
            order.focusRecipients = new Dictionary<ActorRef, EncounterCombatant3D>(Math.Min(limit, _activeCombatants.Count));
            FillFocusVacancies(order, faction);
        }

        private void RefillLimitedFocusRecipients(Order order, CharacterBelong faction)
        {
            _releasedFocusRecipients.Clear();
            foreach ((ActorRef recipient, EncounterCombatant3D member) in order.focusRecipients)
            {
                if (IsTargetOrderCandidate(member, faction) && member.Actor.Actor == recipient
                    && member.Attack != null && member.Actor.Body.enabled) { continue; }

                _releasedFocusRecipients.Add(recipient);
                if (order.recipientReceipts != null && order.recipientReceipts.TryGetValue(recipient, out FieldOrderReceiptStatus status)
                    && !IsTerminalOrderReceipt(status))
                {
                    order.recipientReceipts[recipient] = FieldOrderReceiptStatus.Failed;
                    QueueOrderReceipt(order, recipient, FieldOrderReceiptStatus.Failed);
                }
            }
            foreach (ActorRef recipient in _releasedFocusRecipients) { order.focusRecipients.Remove(recipient); }
            if (order.hitLeader.IsValid && (!ReceivesFocus(order, order.hitLeader) || !ReceivesFocus(order, order.hitFollower)))
            {
                EndAssignedHit(order);
                order.hitLeader = default;
                order.hitFollower = default;
                order.directExplosive = null;
                order.directExplosiveGeneration = 0;
            }
            if (order.focusRecipients.Count < order.focusRecipientLimit) { FillFocusVacancies(order, faction); }
        }

        private void FillFocusVacancies(Order order, CharacterBelong faction)
        {
            _targetOrderCandidates.Clear();
            foreach (EncounterCombatant3D member in _activeCombatants)
            {
                if (!IsTargetOrderCandidate(member, faction) || member.Attack == null || !member.Actor.Body.enabled) { continue; }
                ActorRef actor = member.Actor.Actor;
                if (order.focusRecipients.ContainsKey(actor) || (order.recipientReceipts != null
                    && order.recipientReceipts.TryGetValue(actor, out FieldOrderReceiptStatus status) && IsTerminalOrderReceipt(status))) { continue; }
                _targetOrderCandidates.Add(member);
            }
            _targetOrderCandidates.Sort(s_CompareTargetOrderPriority);
            int count = Math.Min(order.focusRecipientLimit - order.focusRecipients.Count, _targetOrderCandidates.Count);
            for (int i = 0; i < count; i++)
            {
                EncounterCombatant3D member = _targetOrderCandidates[i];
                order.focusRecipients.Add(member.Actor.Actor, member);
            }
            _targetOrderCandidates.Clear();
        }

        private bool TryDesignateIdleMembers(Order order, CharacterBelong faction, int limit)
        {
            _orders.TryGetValue(faction, out Order previous);
            if (previous?.action == BroadcastAction.FocusFire && MultiLockTargeting3D.TryGetActor(previous.target, out _)) { return false; }

            order.designations = new FieldOrderDesignations3D();
            _targetOrderCandidates.Clear();
            foreach (EncounterCombatant3D member in _activeCombatants)
            {
                if (IsTargetOrderCandidate(member, faction) && member.Actor.Actor != order.source
                    && (limit <= 0 || member.Actor.Body.enabled))
                {
                    _targetOrderCandidates.Add(member);
                }
            }
            if (limit > 0) { _targetOrderCandidates.Sort(s_CompareTargetOrderPriority); }
            int remaining = limit > 0 ? limit : int.MaxValue;
            foreach (EncounterCombatant3D member in _targetOrderCandidates)
            {
                if (order.designations.Retain(member.Actor.Actor, previous?.designations) == order.target)
                {
                    remaining--;
                }
            }

            bool received = false;
            foreach (EncounterCombatant3D member in _targetOrderCandidates)
            {
                if (remaining <= 0) { break; }
                CharacterActor3D actor = member.Actor;
                if (order.designations.Offer(actor, order.target, _lastApproachSightings.ContainsKey(actor.Actor)))
                {
                    received = true;
                    remaining--;
                }
            }
            _targetOrderCandidates.Clear();
            return received;
        }

        private bool IsTargetOrderCandidate(EncounterCombatant3D member, CharacterBelong faction)
        {
            if (member == null || !_combatants.Contains(member) || !member.isActiveAndEnabled) { return false; }
            CharacterActor3D actor = member.Actor;
            return actor != CurrentKnight && IsParticipant(actor) && GameManager.Actors.IsCurrent(actor.Actor) && Faction(actor) == faction;
        }

        private static int CompareTargetOrderPriority(EncounterCombatant3D left, EncounterCombatant3D right)
        {
            Game.Core.CharacterInfo leftDefinition = left.Actor.Definition;
            Game.Core.CharacterInfo rightDefinition = right.Actor.Definition;
            CharacterRank leftRank = leftDefinition != null ? leftDefinition.rank : default;
            CharacterRank rightRank = rightDefinition != null ? rightDefinition.rank : default;
            int rankOrder = (int)rightRank - (int)leftRank;
            return rankOrder != 0 ? rankOrder : CompareAssignmentPriority(left, right);
        }
    }
}
