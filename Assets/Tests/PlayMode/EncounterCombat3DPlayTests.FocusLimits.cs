using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class EncounterCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator DawnTeams_OneBroadcastHasOneReceiptIdAndSeparateTeamLifetimes()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(0, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first,
                out CharacterActor3D reserve);
            veteran.OrderTeam = 0;
            first.OrderTeam = 3;
            reserve.OrderTeam = 3;
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor));
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEquivalent(new[] { veteran.Actor, first.Actor, reserve.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
            long broadcast = receipts[0].OrderId;
            Assert.IsTrue(receipts.TrueForAll(r => r.OrderId == broadcast), "全隊への一度の発令をまとめて通知する");

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.ReleaseOrder, team: 0));
            Assert.IsTrue(encounter.TryGetPlayerOrderInfo(out BroadcastAction? retained, out _, out _, 3));
            Assert.AreEqual(BroadcastAction.FocusFire, retained);
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.Rally, team: 0));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(receipts.Exists(r => r.Recipient == veteran.Actor && r.OrderId > broadcast
                && r.Action == BroadcastAction.Rally));
        }

        [UnityTest]
        public IEnumerator DawnTeams_OrdersShareTheTargetsLimitAndKeepPriorOrdersIfFull()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(1, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first,
                out CharacterActor3D reserve);
            veteran.OrderTeam = 0;
            first.OrderTeam = 3;
            reserve.OrderTeam = 3;
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor, team: 0));
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.Rally, team: 3));
            Assert.IsFalse(encounter.TryIssue(knight, BroadcastAction.DesignateTarget, target.Actor, team: 3));
            Assert.IsFalse(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor, team: 3));
            Assert.IsTrue(encounter.TryGetPlayerOrderInfo(out BroadcastAction? retained, out _, out _, 3));
            Assert.AreEqual(BroadcastAction.Rally, retained);
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.ReleaseOrder, team: 0));
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DesignateTarget, target.Actor, team: 3));
            Assert.IsFalse(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor, team: 0));
            yield return new WaitForFixedUpdate();
        }

        [UnityTest]
        public IEnumerator FocusFire_PlayerOrderSharesTargetUntilReleased()
        {
            Surface("Floor", Vector3.down * .25f, new Vector3(10f, .5f, 10f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(-2f, .04f, -3f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D foe = Actor("Target", new Vector3(0f, .04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D first = Actor("First", new Vector3(-.5f, .04f, -.8f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D second = Actor("Second", new Vector3(.5f, .04f, -.8f), CharacterBelong.Ally, CharacterFeature.Summon);
            EncounterCombat3D battle = new GameObject("Order sharing").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            AttackInfo swing = CreateMeleeAttack();
            AttackProfile3D profile = swing.attack3D;
            profile.targetLayers = LayerMask.GetMask("Enemy");
            swing.attack3D = profile;
            Assert.IsTrue(battle.Register(Member(foe, 0)));
            foreach (CharacterActor3D ally in new[] { first, second })
            {
                EncounterCombatant3D member = Member(ally, 0);
                Set(member, "attack", swing);
                Set(member, "attackRange", 1.6f);
                Assert.IsTrue(battle.Register(member));
                battle.ReportContact(ally, foe);
            }
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            Assert.IsTrue(battle.TryIssue(knight, BroadcastAction.FocusFire, foe.Actor));
            ActionExecutionSystem actions = GameManager.Actions.Execution;
            for (int step = 0; step < 12 && !actions.GetPrimary(first.Actor.Hash, out _)
                && !actions.GetPrimary(second.Actor.Hash, out _); step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(actions.GetPrimary(first.Actor.Hash, out ActionExecution a));
            Assert.IsTrue(actions.GetPrimary(second.Actor.Hash, out ActionExecution b), "集中攻撃では先行する味方の攻撃終了を待たない");
            Assert.AreEqual(foe.Actor, a.targetRef);
            Assert.AreEqual(foe.Actor, b.targetRef);
            Assert.IsTrue(battle.TryIssue(knight, BroadcastAction.ReleaseOrder));
            actions.CancelGroup(a.groupId);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(actions.IsGroupActive(b.groupId), "片方の中断で別の味方の攻撃を消さない");
            Assert.IsFalse(actions.GetPrimary(first.Actor.Hash, out _), "解除後は残っている攻撃を待つ");
        }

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
        public IEnumerator FocusFire_WhenARecipientIsKilled_RefillsTheSameOrder()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(2, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first,
                out CharacterActor3D reserve);
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor));
            yield return new WaitForFixedUpdate();
            ActorRef defeated = veteran.Actor;
            CollectionAssert.AreEquivalent(new[] { defeated, first.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
            long orderId = receipts[0].OrderId;

            receipts.Clear();
            DamageResult hit = PlayerProgression3DPlayTests.Strike(target, veteran);
            Assert.IsTrue(hit.isKill);
            Assert.That(hit.defenderRef, Is.EqualTo(defeated));
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.ActiveOrder, Is.EqualTo(BroadcastAction.FocusFire));
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(2));
            CollectionAssert.AreEquivalent(new[] { defeated },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Failed));
            CollectionAssert.AreEquivalent(new[] { reserve.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
            Assert.That(receipts.TrueForAll(r => r.OrderId == orderId), Is.True);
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
        public IEnumerator FocusFire_WhenRankAndAssignmentPriorityTie_PrefersTheLowerActorHash()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(2, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first,
                out CharacterActor3D second);
            Set(second.GetComponent<EncounterCombatant3D>(), "assignmentPriority", 0);
            ActorRef lowerHash = first.Actor.Hash.CompareTo(second.Actor.Hash) < 0 ? first.Actor : second.Actor;
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor));
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEquivalent(new[] { veteran.Actor, lowerHash },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
        }

        [UnityTest]
        public IEnumerator FocusFire_WhenAnUnassignedMemberCanAttack_ExecutesWithoutAnOrderReceipt()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(1, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first, out _);
            first.Body.enabled = false;
            first.transform.position = target.transform.position + Vector3.back * 1.2f;
            first.Body.enabled = true;
            first.gameObject.layer = LayerMask.NameToLayer("Player");
            target.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombatant3D member = first.GetComponent<EncounterCombatant3D>();
            Set(member, "attackRange", 1.6f);
            AttackProfile3D profile = member.Attack.attack3D;
            profile.targetLayers = LayerMask.GetMask("Enemy");
            member.Attack.attack3D = profile;
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);

            bool hasStarted = false;
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable receiptListener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            using System.IDisposable actionListener = GameManager.Events.OnActionExecution.Subscribe(notice =>
            {
                if (notice.kind == ActionSignalKind.Started && notice.execution.ownerRef == first.Actor
                    && notice.execution.targetRef == target.Actor)
                {
                    hasStarted = true;
                }
            });

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor));
            for (int step = 0; step < 30 && !hasStarted; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(hasStarted);
            CollectionAssert.AreEquivalent(new[] { veteran.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
            Assert.That(receipts.Exists(receipt => receipt.Recipient == first.Actor), Is.False);
        }

        [UnityTest]
        public IEnumerator FocusFire_WithUnassignedStationOwners_PreservesTheirDefaultClaims()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(1, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first,
                out CharacterActor3D second);
            Set(second.GetComponent<EncounterCombatant3D>(), "assignmentPriority", 0);
            Set(veteran.GetComponent<EncounterCombatant3D>(), "prefersFrontStation", false);
            CharacterActor3D farther = first.Actor.Hash.CompareTo(second.Actor.Hash) < 0 ? first : second;
            CharacterActor3D nearer = farther == first ? second : first;
            Transform front = At("Default front", nearer.Motor.FeetPosition);
            Transform reserve = At("Default reserve", farther.Motor.FeetPosition);
            Set(encounter, "alliedFrontStation", front);
            Set(encounter, "alliedReserveStation", reserve);
            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(nearer));
            Assert.AreSame(reserve, encounter.GetAssignedStation(farther));

            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target.Actor));
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEquivalent(new[] { veteran.Actor },
                OrderRecipients(receipts, BroadcastAction.FocusFire, FieldOrderReceiptStatus.Pending));
            Assert.AreSame(front, encounter.GetAssignedStation(nearer));
            Assert.AreSame(reserve, encounter.GetAssignedStation(farther));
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

        [UnityTest]
        public IEnumerator DesignateTarget_WhenAnUnlimitedAssignmentIsReissuedWithASmallerCap_KeepsTheHighestRank()
            => ReissueDesignationWithSmallerCap(disableExcessBodies: false);

        [UnityTest]
        public IEnumerator DesignateTarget_WhenTheCapShrinksWhileBodiesAreInactive_OldAssignmentsDoNotReturn()
            => ReissueDesignationWithSmallerCap(disableExcessBodies: true);

        private IEnumerator ReissueDesignationWithSmallerCap(bool disableExcessBodies)
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(0, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first,
                out CharacterActor3D reserve);
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DesignateTarget, target.Actor));
            yield return new WaitForFixedUpdate();
            ActorRef[] originalRecipients = { veteran.Actor, first.Actor, reserve.Actor };
            CollectionAssert.AreEquivalent(originalRecipients,
                OrderRecipients(receipts, BroadcastAction.DesignateTarget, FieldOrderReceiptStatus.Accepted));
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(3));
            long originalOrder = receipts[0].OrderId;

            receipts.Clear();
            if (disableExcessBodies)
            {
                first.Body.enabled = false;
                reserve.Body.enabled = false;
            }
            target.Definition.targetingLimit = 1;
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DesignateTarget, target.Actor));
            if (disableExcessBodies)
            {
                first.Body.enabled = true;
                reserve.Body.enabled = true;
            }
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEquivalent(originalRecipients,
                OrderRecipients(receipts, BroadcastAction.DesignateTarget, FieldOrderReceiptStatus.Cancelled));
            Assert.That(receipts.FindAll(r => r.Status == FieldOrderReceiptStatus.Cancelled)
                .TrueForAll(r => r.OrderId == originalOrder), Is.True);
            CollectionAssert.AreEquivalent(new[] { veteran.Actor },
                OrderRecipients(receipts, BroadcastAction.DesignateTarget, FieldOrderReceiptStatus.Accepted));
            Assert.That(receipts.Find(r => r.Status == FieldOrderReceiptStatus.Accepted).OrderId, Is.GreaterThan(originalOrder));
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DesignateTarget_WithAnInactiveBody_DoesNotSpendTargetCapacityOnThatActor()
        {
            EncounterCombat3D encounter = CreateTargetLimitEncounter(1, out CharacterActor3D knight,
                out CharacterActor3D target, out CharacterActor3D veteran, out CharacterActor3D first, out _);
            veteran.Body.enabled = false;
            Assert.IsTrue(GameManager.Actors.IsCurrent(veteran.Actor));
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DesignateTarget, target.Actor));
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEquivalent(new[] { first.Actor },
                OrderRecipients(receipts, BroadcastAction.DesignateTarget, FieldOrderReceiptStatus.Accepted));
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DesignateTarget_WhenTheSameAssignmentIsRetainedTwice_KeepsOneLivePair()
        {
            CreateTargetLimitEncounter(1, out _, out CharacterActor3D target, out _, out CharacterActor3D first, out _);
            yield return new WaitForFixedUpdate();
            FieldOrderDesignations3D previous = new();
            FieldOrderDesignations3D retained = new();
            Assert.IsTrue(previous.Offer(first, target.Actor, pursuing: false));

            Assert.That(retained.Retain(first.Actor, previous), Is.EqualTo(target.Actor));
            Assert.That(retained.Retain(first.Actor, previous), Is.EqualTo(target.Actor));
            Assert.IsTrue(retained.TryGetTarget(first.Actor, out ActorRef actual));
            Assert.That(actual, Is.EqualTo(target.Actor));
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
