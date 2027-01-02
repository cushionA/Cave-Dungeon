using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;

namespace Game.Runtime
{
    public sealed partial class EncounterCombat3D
    {
        [NoAutoStaticsCleanup]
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

        // 編成の人数とは独立した、標的側の担当数上限。別隊が既に引き受けた分を差し引く。
        private int AvailableForTeam(Order order, int limit)
        {
            if (order.team < 0) { return limit; }
            foreach (Order other in _orders.Values)
            {
                if (other.team < 0 || other.team == order.team) { continue; }
                if (other.target == order.target && other.focusRecipients != null)
                {
                    limit -= other.focusRecipients.Count;
                }
                if (other.designations != null) { limit -= other.designations.CountLiveFor(order.target); }
            }
            return Math.Max(0, limit);
        }

        private void FillFocusVacancies(Order order, CharacterBelong faction)
        {
            _targetOrderCandidates.Clear();
            foreach (EncounterCombatant3D member in _activeCombatants)
            {
                if (!IsTargetOrderCandidate(member, faction) || member.Actor.OrderTeam != order.team || member.Attack == null || !member.Actor.Body.enabled) { continue; }
                ActorRef actor = member.Actor.Actor;
                if (order.focusRecipients.ContainsKey(actor) || (order.recipientReceipts != null
                    && order.recipientReceipts.TryGetValue(actor, out FieldOrderReceiptStatus status) && IsTerminalOrderReceipt(status))) { continue; }
                _targetOrderCandidates.Add(member);
            }
            _targetOrderCandidates.Sort(s_CompareTargetOrderPriority);
            int available = AvailableForTeam(order, order.focusRecipientLimit) - order.focusRecipients.Count;
            int count = Math.Min(available, _targetOrderCandidates.Count);
            for (int i = 0; i < count; i++)
            {
                EncounterCombatant3D member = _targetOrderCandidates[i];
                order.focusRecipients.Add(member.Actor.Actor, member);
            }
            _targetOrderCandidates.Clear();
        }

        private bool TryDesignateIdleMembers(Order order, CharacterBelong faction, int limit)
        {
            _orders.TryGetValue((faction, order.team), out Order previous);
            if (previous?.action == BroadcastAction.FocusFire && MultiLockTargeting3D.TryGetActor(previous.target, out _)) { return false; }

            order.designations = new FieldOrderDesignations3D();
            bool isLimited = limit > 0;
            if (isLimited) { limit = AvailableForTeam(order, limit); }
            _targetOrderCandidates.Clear();
            foreach (EncounterCombatant3D member in _activeCombatants)
            {
                CharacterActor3D actor = member != null ? member.Actor : null;
                if (actor == null || actor.OrderTeam != order.team || actor.Actor == order.source || !GameManager.Actors.IsCurrent(actor.Actor)) { continue; }
                bool isEligible = isLimited ? IsTargetOrderCandidate(member, faction) && actor.Body.enabled
                    : Faction(actor) == faction && !GameManager.Data.GetFlags(actor.Actor.Hash).IsConfusedEnemy;
                if (isEligible) { _targetOrderCandidates.Add(member); }
            }
            if (isLimited) { _targetOrderCandidates.Sort(s_CompareTargetOrderPriority); }
            int remaining = isLimited ? limit : int.MaxValue;
            FieldOrderDesignations3D previousDesignations = previous?.designations;
            foreach (EncounterCombatant3D member in _targetOrderCandidates)
            {
                ActorRef recipient = member.Actor.Actor;
                if (remaining == 0 && previousDesignations != null
                    && previousDesignations.TryGetTarget(recipient, out ActorRef previousTarget) && previousTarget == order.target)
                {
                    continue;
                }
                if (order.designations.Retain(recipient, previousDesignations) == order.target)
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
            return received || (isLimited && previousDesignations?.ExceedsTargetLimit(order.target, limit) == true);
        }

        private bool IsTargetOrderCandidate(EncounterCombatant3D member, CharacterBelong faction)
        {
            if (member == null || !_combatants.Contains(member) || !member.isActiveAndEnabled) { return false; }
            CharacterActor3D actor = member.Actor;
            return actor != CurrentKnight && IsParticipant(actor) && GameManager.Actors.IsCurrent(actor.Actor)
                && Faction(actor) == faction && !GameManager.Data.GetFlags(actor.Actor.Hash).IsConfusedEnemy;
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
