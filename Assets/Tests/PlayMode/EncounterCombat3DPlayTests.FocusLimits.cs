using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class EncounterCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator FocusFire_WithPositiveTargetLimit_AdmitsByRankAndRefillsAWithdrawnRecipient()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(2, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first,
                out CharacterActor3D reserve);
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor));
            yield return new WaitForFixedUpdate();
            ActorRef retired = veteran.Actor;
            CollectionAssert.AreEquivalent(new[] { retired, first.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
            long originalOrder = receipts[0].OrderId;
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(2));

            receipts.Clear();
            veteran.enabled = false;
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.ActiveOrder, Is.EqualTo(BroadcastAction.FocusFire));
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(2));
            CollectionAssert.AreEquivalent(new[] { retired },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Failed));
            CollectionAssert.AreEquivalent(new[] { reserve.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
            Assert.That(receipts.TrueForAll(r => r.OrderId == originalOrder), Is.True);

            veteran.enabled = true;
            Assert.That(veteran.Actor, Is.Not.EqualTo(retired));
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(2));
            Assert.That(receipts.Exists(r => r.Recipient == veteran.Actor), Is.False);

            receipts.Clear();
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor));
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEquivalent(new[] { veteran.Actor, first.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
            FieldOrderReceipt replacement = receipts.Find(r => r.Status == FieldOrderReceiptStatus.Pending);
            Assert.That(replacement.OrderId, Is.GreaterThan(originalOrder));
            CollectionAssert.AreEquivalent(new[] { (originalOrder, first.Actor), (originalOrder, reserve.Actor) },
                receipts.FindAll(r => r.Status == FieldOrderReceiptStatus.Cancelled)
                    .ConvertAll(r => (r.OrderId, r.Recipient)));

            receipts.Clear();
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.ActiveOrder, Is.Null);
            CollectionAssert.AreEquivalent(new[] { veteran.Actor, first.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Cancelled));
            Assert.That(receipts.TrueForAll(r => r.OrderId == replacement.OrderId), Is.True);
        }

        [UnityTest]
        public IEnumerator FocusFire_WithZeroTargetLimit_AdmitsTheWholeEligibleSquad()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(0, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first,
                out CharacterActor3D reserve);
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor));
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEquivalent(new[] { veteran.Actor, first.Actor, reserve.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(3));
        }

        [UnityTest]
        public IEnumerator DesignateTarget_WhenTheTargetLimitIsFull_KeepsTheCurrentOrder()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(1, out CharacterActor3D knight,
                out CharacterActor3D target, out _, out _, out _);
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DesignateTarget, target.Actor));
            yield return new WaitForFixedUpdate();
            Assert.That(OrderRecipients(receipts, BroadcastAction.DesignateTarget, FieldOrderReceiptStatus.Accepted),
                Has.Count.EqualTo(1));
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(1));

            Assert.IsFalse(encounter.TryIssue(knight, BroadcastAction.DesignateTarget, target.Actor));
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.ActiveOrder, Is.EqualTo(BroadcastAction.DesignateTarget));
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(1));
            Assert.That(receipts, Has.Count.EqualTo(1));
        }

        private EncounterCombat3D CreateTargetLimitEncounter(int targetingLimit, out CharacterActor3D knight,
            out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first,
            out CharacterActor3D reserve)
        {
            Surface("Target limit floor", Vector3.down * 0.5f, new Vector3(24f, 1f, 24f), Quaternion.identity);
            knight = Actor("Knight", new Vector3(0f, 0.04f, -6f), CharacterBelong.Ally, CharacterFeature.Player);
            target = Actor("Ordered target", new Vector3(0f, 0.04f, 6f), CharacterBelong.Enemy, CharacterFeature.Minion,
                targetingLimit: targetingLimit);
            veteran = Actor("Veteran", new Vector3(3f, 0.04f, -4f), CharacterBelong.Ally, CharacterFeature.Summon,
                rank: CharacterRank.A);
            first = Actor("First in formation", new Vector3(0f, 0.04f, -4f), CharacterBelong.Ally, CharacterFeature.Summon);
            reserve = Actor("Reserve", new Vector3(-3f, 0.04f, -4f), CharacterBelong.Ally, CharacterFeature.Summon);
            EncounterCombat3D encounter = new GameObject("Target limit encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            AttackInfo attack = CreateMeleeAttack();
            RegisterAttacker(reserve, 1);
            RegisterAttacker(first, 0);
            RegisterAttacker(veteran, 2);
            Assert.IsTrue(encounter.Register(Member(target, 0)));
            return encounter;

            void RegisterAttacker(CharacterActor3D actor, int priority)
            {
                EncounterCombatant3D member = Member(actor, priority);
                Set(member, "attack", attack);
                Assert.IsTrue(encounter.Register(member));
            }
        }

        private static List<ActorRef> OrderRecipients(List<FieldOrderReceipt> receipts, BroadcastAction action,
            FieldOrderReceiptStatus status)
            => receipts.FindAll(r => r.Action == action && r.Status == status).ConvertAll(r => r.Recipient);
    }
}
