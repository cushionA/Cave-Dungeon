using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed partial class EncounterCombat3DPlayTests
    {
        private enum FlightTransition { None, CompleteSession, CompleteAfterMemberDisabled, DisableController, DestroyController }
        private enum AttackGeometryChange { None, CoverMovesIntoSight, SupportDisables }

        private delegate bool ChooseAlternative(CharacterBelong faction, CharacterActor3D actor, ActorRef excluded,
            float range, out EncounterSighting3D sighting);
        private delegate bool ChooseUnreserved(CharacterBelong faction, CharacterActor3D actor, float range,
            out EncounterSighting3D sighting);

        private readonly List<ScriptableObject> _assets = new();
        private Scene _previous;
        private Scene _room;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _previous = SceneManager.GetActiveScene();
            _room = SceneManager.CreateScene("Encounter combat 3D", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_room);
            GameObject world = new GameObject("Encounter test GameManager");
            world.SetActive(false);
            world.AddComponent<ProjectileManager3D>();
            world.AddComponent<GameManager>();
            world.SetActive(true);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            SceneManager.SetActiveScene(_previous);
            yield return SceneManager.UnloadSceneAsync(_room);
            TestSceneHelper.Cleanup();
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            yield return null;
        }

        [UnityTest, Performance]
        public IEnumerator SightingTraversal_WithAReservedTargetAndSharedReport_AllocatesNothing()
        {
            const float attackRange = 3f;
            const string sample = "Encounter3D.SightingTraversal";
            BoxCollider floor = Surface("Sight floor", Vector3.down * 0.5f, new Vector3(16f, 1f, 16f), Quaternion.identity);
            CharacterActor3D observer = Actor("Observer", new Vector3(0f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D reporter = Actor("Reporter", new Vector3(1.5f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D nearest = Actor("Nearest target", new Vector3(0f, 0.04f, 1.2f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D farther = Actor("Alternate target", new Vector3(0f, 0.04f, 2.4f), CharacterBelong.Ally, CharacterFeature.Summon);
            EncounterCombat3D battle = new GameObject("Sighting traversal").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", nearest);
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            Set(battle, "approachWaypoints", new[] { floor.transform });
            Assert.IsTrue(battle.Register(Member(observer, 0)));
            Assert.IsTrue(battle.Register(Member(reporter, 1)));
            Assert.IsTrue(battle.Register(Member(farther, 2)));

            for (int step = 0; step < 12 && observer.Motor.Ground.Surface != floor; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreSame(floor, observer.Motor.Ground.Surface);

            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            System.Type battleType = typeof(EncounterCombat3D);
            MissionAttackSlots3D slots = (MissionAttackSlots3D)battleType.GetField("_attackSlots", members).GetValue(battle);
            EncounterObservation3D observation = (EncounterObservation3D)battleType.GetField("_observation", members).GetValue(battle);
            ChooseAlternative chooseAlternative = (ChooseAlternative)battleType.GetMethod("TryChooseApproachAlternative", members)
                .CreateDelegate(typeof(ChooseAlternative), battle);
            ChooseUnreserved chooseUnreserved = (ChooseUnreserved)battleType.GetMethod("TryChooseUnreservedAttackTarget", members)
                .CreateDelegate(typeof(ChooseUnreserved), battle);
            Assert.IsTrue(battle.ReportContact(reporter, nearest));
            Assert.IsTrue(battle.ReportContact(reporter, farther));
            // 同じ位置のまま、2件の接触報告を戦闘の観測に反映する。
            battleType.GetMethod("CaptureFrame", members).Invoke(battle, null);
            Assert.IsFalse(observation.CanSee(observer.Actor, farther.Actor));
            Assert.IsTrue(chooseUnreserved(CharacterBelong.Enemy, observer, attackRange, out EncounterSighting3D beforeReservation));
            Assert.That(beforeReservation.Target, Is.EqualTo(nearest.Actor));
            Assert.That(beforeReservation.Observer, Is.EqualTo(reporter.Actor));
            Assert.IsTrue(slots.TryExecute(reporter, nearest.Actor, CreateMeleeAttack(), out _));
            Assert.IsTrue(slots.IsTargetReservedByOther(nearest.Actor, observer.Actor));

            EncounterSighting3D approach = default;
            EncounterSighting3D attack = default;
            bool choseApproach = false;
            bool choseAttack = false;
            bool hasReport = false;
            Measure.Method(() =>
            {
                choseApproach = chooseAlternative(CharacterBelong.Enemy, observer, nearest.Actor, attackRange, out approach);
                choseAttack = chooseUnreserved(CharacterBelong.Enemy, observer, attackRange, out attack);
                hasReport = observation.HasCurrentReport(observer.Actor, reporter.Actor);
            }).SampleGroup(sample).WarmupCount(32).MeasurementCount(8).IterationsPerMeasurement(1).GC().Run();

            Assert.IsTrue(choseApproach);
            Assert.IsTrue(choseAttack);
            Assert.That(approach.Target, Is.EqualTo(farther.Actor));
            Assert.That(attack.Target, Is.EqualTo(farther.Actor));
            Assert.That(approach.Observer, Is.EqualTo(reporter.Actor));
            Assert.That(attack.Observer, Is.EqualTo(reporter.Actor));
            Assert.IsTrue(hasReport);
            List<double> allocations = PerformanceTest.GetSampleGroup(sample + ".GC()").Samples;
            Assert.That(allocations, Is.Not.Empty);
            Assert.That(allocations, Is.All.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator BridgeDefense_WhenFrontMarkerIsInactive_ReassignsOnlyAvailableStations()
        {
            BoxCollider floor = Surface("Floor", Vector3.down * 0.5f, new Vector3(16f, 1f, 16f), Quaternion.identity);
            Transform frontMarkers = At("Front markers", Vector3.zero);
            Transform front = At("Front", new Vector3(-2f, 0f, 1f));
            front.SetParent(frontMarkers);
            Transform reserve = At("Reserve", new Vector3(-4f, 0f, 1f));
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0f, -4f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D first = Actor("Shield 1", new Vector3(-2f, 0f, -2f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D second = Actor("Shield 2", new Vector3(-4f, 0f, -2f), CharacterBelong.Ally, CharacterFeature.Summon);
            var encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "alliedFrontStation", front);
            Set(encounter, "alliedReserveStation", reserve);
            Assert.IsTrue(encounter.Register(Member(second, 0)));
            Assert.IsTrue(encounter.Register(Member(first, -1)));

            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(first));
            Assert.AreSame(reserve, encounter.GetAssignedStation(second));

            frontMarkers.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            Assert.AreSame(reserve, encounter.GetAssignedStation(first));
            Assert.IsNull(encounter.GetAssignedStation(second));

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DefendPoint, position: front.position, surface: floor));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, encounter.AssignedOrderCount);
            Assert.IsNull(encounter.GetAssignedStation(first));
            Assert.AreSame(reserve, encounter.GetAssignedStation(second));

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.ReleaseOrder));
            first.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            Assert.IsNull(encounter.GetAssignedStation(first));
            Assert.AreSame(reserve, encounter.GetAssignedStation(second));

            frontMarkers.gameObject.SetActive(true);
            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(second));
        }

        [UnityTest]
        public IEnumerator OrderReceipt3D_OpposingRallies_DistinguishPendingAndFailedActorsFromAssignments()
        {
            Surface("Rally floor", Vector3.down * 0.5f, new Vector3(24f, 1f, 24f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", Vector3.back * 7f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D ally = Actor("Ally", Vector3.back * 3f, CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D commander = Actor("Commander", Vector3.forward * 7f, CharacterBelong.Enemy, CharacterFeature.Boss);
            CharacterActor3D guard = Actor("Guard", Vector3.forward * 3f, CharacterBelong.Enemy, CharacterFeature.Minion);
            EncounterCombat3D encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "enemyCommander", commander);
            Assert.IsTrue(encounter.Register(Member(ally, 0)));
            Assert.IsTrue(encounter.Register(Member(commander, 0)));
            Assert.IsTrue(encounter.Register(Member(guard, 1)));
            ActorRef allyRef = ally.Actor;
            ActorRef guardRef = guard.Actor;
            Assert.IsTrue(GameManager.StatusEffects.Apply(allyRef.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 2f }));

            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.Rally));
            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.Rally));
            yield return new WaitForFixedUpdate();

            FieldOrderReceipt pending = receipts.Find(receipt => receipt.Recipient == allyRef);
            FieldOrderReceipt opposing = receipts.Find(receipt => receipt.Recipient == guardRef);
            Assert.That(pending.OrderId, Is.Positive);
            Assert.That(opposing.OrderId, Is.GreaterThan(pending.OrderId));
            Assert.AreEqual(FieldOrderReceiptStatus.Pending, pending.Status);
            Assert.AreEqual(FieldOrderReceiptStatus.Accepted, opposing.Status);
            Assert.AreEqual(commander.Actor, opposing.Source);
            Assert.AreEqual(FieldOrderIssuer.EnemyCommander, opposing.Issuer);
            Assert.AreEqual(0, encounter.AssignedOrderCount);
            Assert.IsFalse(encounter.TryIssue(knight, FieldOrderIssuer.EnemyCommander, BroadcastAction.ReleaseOrder));

            Assert.IsTrue(GameManager.StatusEffects.Remove(allyRef.Hash, StatusEffectId.Freeze));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, encounter.AssignedOrderCount);
            Assert.IsTrue(receipts.Exists(receipt => receipt.OrderId == pending.OrderId && receipt.Recipient == allyRef
                && receipt.Status == FieldOrderReceiptStatus.Accepted));
            ally.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(receipts.Exists(receipt => receipt.OrderId == pending.OrderId && receipt.Recipient == allyRef
                && receipt.Status == FieldOrderReceiptStatus.Failed));
            Assert.That(receipts.FindAll(receipt => receipt.Recipient == guardRef), Has.Count.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator OrderReceipt3D_FailedRecipientRemainsTerminalUntilItsGenerationChanges()
        {
            Surface("Rally floor", Vector3.down * 0.5f, new Vector3(24f, 1f, 24f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D ally = Actor("Ally", Vector3.back * 5f, CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D reserve = Actor("Reserve", Vector3.forward * 7f, CharacterBelong.Ally, CharacterFeature.Summon);
            EncounterCombat3D encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            EncounterCombatant3D member = Member(ally, 0);
            Assert.IsTrue(encounter.Register(member));
            Assert.IsTrue(encounter.Register(Member(reserve, 1)));
            ActorRef original = ally.Actor;

            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.Rally));
            yield return new WaitForFixedUpdate();
            FieldOrderReceipt accepted = receipts.Find(receipt => receipt.Recipient == original);
            Assert.That(accepted.OrderId, Is.Positive);
            Assert.AreEqual(FieldOrderReceiptStatus.Accepted, accepted.Status);

            member.enabled = false;
            yield return new WaitForFixedUpdate();
            member.enabled = true;
            Assert.AreEqual(original, ally.Actor);
            yield return new WaitForFixedUpdate();

            List<FieldOrderReceipt> originalReceipts = receipts.FindAll(receipt => receipt.Recipient == original);
            Assert.That(originalReceipts, Has.Count.EqualTo(2));
            Assert.AreEqual(accepted.OrderId, originalReceipts[1].OrderId);
            Assert.AreEqual(FieldOrderReceiptStatus.Failed, originalReceipts[1].Status);
            Assert.AreEqual(1, encounter.AssignedOrderCount);

            ally.gameObject.SetActive(false);
            ally.gameObject.SetActive(true);
            ActorRef current = ally.Actor;
            Assert.That(current.IsValid, Is.True);
            Assert.AreNotEqual(original, current);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(receipts.Exists(receipt => receipt.OrderId == accepted.OrderId && receipt.Recipient == current
                && receipt.Status == FieldOrderReceiptStatus.Accepted));

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.That(receipts.FindAll(receipt => receipt.Recipient == original), Has.Count.EqualTo(2));
            Assert.IsTrue(receipts.Exists(receipt => receipt.OrderId == accepted.OrderId && receipt.Recipient == current
                && receipt.Status == FieldOrderReceiptStatus.Cancelled));
        }

        [UnityTest]
        public IEnumerator OrderReceipt3D_ImmediateEncounterRestartClosesThePreviousAttempt()
        {
            Surface("Rally floor", Vector3.down * 0.5f, new Vector3(24f, 1f, 24f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D ally = Actor("Ally", Vector3.back * 5f, CharacterBelong.Ally, CharacterFeature.Summon);
            EncounterCombat3D encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Assert.IsTrue(encounter.Register(Member(ally, 0)));
            ChallengeDefinition challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
            _assets.Add(challenge);
            EncounterSession3D session = encounter.gameObject.AddComponent<EncounterSession3D>();
            session.ConfigureForTest(knight, challenge, EncounterTraits.GroupBattle);
            Set(encounter, "objective", session);

            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            bool restartFromEnded = false;
            bool newOrderAccepted = false;
            session.Ended += _ =>
            {
                if (!restartFromEnded) { return; }
                restartFromEnded = false;
                newOrderAccepted = session.TryStartEncounter() && encounter.TryIssue(knight, BroadcastAction.Rally);
            };
            Assert.IsTrue(session.TryStartEncounter());
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.Rally));
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(1));
            FieldOrderReceipt first = receipts[0];
            Assert.AreEqual(FieldOrderReceiptStatus.Accepted, first.Status);

            session.AbortEncounter();
            Assert.IsTrue(session.TryStartEncounter());
            Assert.IsNull(encounter.ActiveOrder);
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(2));
            Assert.AreEqual(first.OrderId, receipts[1].OrderId);
            Assert.AreEqual(FieldOrderReceiptStatus.Cancelled, receipts[1].Status);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.Rally));
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(3));
            Assert.That(receipts[2].OrderId, Is.GreaterThan(first.OrderId));
            Assert.AreEqual(FieldOrderReceiptStatus.Accepted, receipts[2].Status);

            restartFromEnded = true;
            session.AbortEncounter();
            Assert.IsTrue(newOrderAccepted);
            Assert.AreEqual(BroadcastAction.Rally, encounter.ActiveOrder);
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(5));
            Assert.AreEqual(receipts[2].OrderId, receipts[3].OrderId);
            Assert.AreEqual(FieldOrderReceiptStatus.Cancelled, receipts[3].Status);
            Assert.That(receipts[4].OrderId, Is.GreaterThan(receipts[3].OrderId));
            Assert.AreEqual(FieldOrderReceiptStatus.Accepted, receipts[4].Status);
        }

        [UnityTest]
        public IEnumerator TacticDodge_EncounterCoverHidesEnemyUntilWallIsRemoved() => CheckDodgeInEncounter(true);

        [UnityTest]
        public IEnumerator TacticDodge_RallyWaitsForDodgingSister() => CheckDodgeInEncounter(false);

        private IEnumerator CheckDodgeInEncounter(bool withCover)
        {
            Surface("Floor", Vector3.down * 0.5f, new Vector3(24f, 1f, 24f), Quaternion.identity);
            var wall = Surface("Cover", new Vector3(4f, 1f, 1.5f), new Vector3(6f, 2f, 0.1f), Quaternion.identity);
            var knight = Actor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            var ally = Actor("Ally", new Vector3(-0.85f, 0f, -0.85f), CharacterBelong.Ally, CharacterFeature.Summon);
            var sister = Actor("Sister", Vector3.right * 4f, CharacterBelong.Ally, CharacterFeature.Companion);
            var enemy = Actor("Enemy", new Vector3(4f, 0f, 3f), CharacterBelong.Enemy, CharacterFeature.Minion);
            var encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            var controller = sister.gameObject.AddComponent<CompanionController3D>();
            controller.ConfigureForTest(knight);
            Set(controller, "groupCombat", encounter);
            Set(controller, "obstructionLayers", (LayerMask)LayerMask.GetMask("Default"));
            Assert.IsTrue(encounter.Register(Member(ally, 0)));
            Assert.IsTrue(encounter.Register(Member(sister, 1)));
            Assert.IsTrue(encounter.Register(Member(enemy, 0)));
            controller.SetAIConfig(CompanionController3DPlayTests.DodgeTactic());
            int owner = sister.Actor.Hash;
            GameManager.Data.GetMoveParams(owner).dodgeDuration = 0.3f;
            if (withCover)
            {
                for (int i = 0; i < 12; i++)
                {
                    yield return new WaitForFixedUpdate();
                    Assert.IsFalse(GameManager.Actions.IsDodging(owner), "遮蔽越しに敵を選んだ");
                }
            }
            wall.enabled = false;
            for (int i = 0; i < 24 && !GameManager.Actions.IsDodging(owner); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            if (withCover) { yield break; }
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.Rally));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.AreEqual(BroadcastAction.Rally, encounter.ActiveOrder);
        }

        [UnityTest]
        public IEnumerator ConfirmedTactic_DesignationForAnotherAllyDoesNotStopSister()
        {
            var encounter = CreateTargetLimitEncounter(1, out var knight, out var target, out var veteran, out _, out _);
            var sister = Actor("Sister", new Vector3(1f, 0.04f, -6f), CharacterBelong.Ally, CharacterFeature.Companion);
            var controller = sister.gameObject.AddComponent<CompanionController3D>();
            controller.ConfigureForTest(knight);
            Set(controller, "groupCombat", encounter);
            var member = Member(sister, 3);
            Set(member, "attack", CreateMeleeAttack());
            Assert.IsTrue(encounter.Register(member));
            controller.SetAIConfig(CompanionController3DPlayTests.DodgeTactic(fallbackGuard: true));
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DesignateTarget, target.Actor));
            for (int i = 0; i < 15 && !GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            CollectionAssert.AreEquivalent(new[] { veteran.Actor },
                OrderRecipients(receipts, BroadcastAction.DesignateTarget, FieldOrderReceiptStatus.Accepted));
            Assert.AreEqual(BroadcastAction.DesignateTarget, encounter.ActiveOrder);
            Assert.IsTrue(GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding);
        }

        [UnityTest]
        public IEnumerator OrderReceipt3D_CompletionCanIssueANewRally_WithoutClearingItsVersion()
        {
            Surface("Rally floor", Vector3.down * 0.5f, new Vector3(24f, 1f, 24f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D ally = Actor("Ally", new Vector3(-0.85f, 0f, -0.85f), CharacterBelong.Ally, CharacterFeature.Summon);
            EncounterCombat3D encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Assert.IsTrue(encounter.Register(Member(ally, 0)));
            List<FieldOrderReceipt> receipts = new();
            bool replacementAccepted = false;
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipt =>
            {
                receipts.Add(receipt);
                if (receipt.Status == FieldOrderReceiptStatus.Completed && !replacementAccepted)
                {
                    knight.transform.position = Vector3.forward * 6f;
                    replacementAccepted = encounter.TryIssue(knight, BroadcastAction.Rally);
                }
            });
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.Rally));
            yield return new WaitForFixedUpdate();

            Assert.IsTrue(replacementAccepted);
            Assert.AreEqual(BroadcastAction.Rally, encounter.ActiveOrder);
            Assert.That(receipts, Has.Count.EqualTo(2));
            Assert.AreEqual(FieldOrderReceiptStatus.Accepted, receipts[0].Status);
            Assert.AreEqual(FieldOrderReceiptStatus.Completed, receipts[1].Status);
            Assert.AreEqual(receipts[0].OrderId, receipts[1].OrderId);
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(3));
            Assert.That(receipts[2].OrderId, Is.GreaterThan(receipts[1].OrderId));
            Assert.AreEqual(FieldOrderReceiptStatus.Accepted, receipts[2].Status);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.IsNull(encounter.ActiveOrder);
            Assert.That(receipts, Has.Count.EqualTo(4));
            Assert.AreEqual(receipts[2].OrderId, receipts[3].OrderId);
            Assert.AreEqual(FieldOrderReceiptStatus.Cancelled, receipts[3].Status);
        }

        private enum DefenseReceiptCase { ArriveThenRelease, ReleaseEarly, LoseFloor, ReplaceRecipient }

        [UnityTest]
        public IEnumerator DefendReceipt3D_CompletesOnTheOrderedFloorAndHoldsUntilRelease()
            => CheckDefendReceipts(DefenseReceiptCase.ArriveThenRelease);

        [UnityTest]
        public IEnumerator DefendReceipt3D_ExplicitReleaseBeforeArrivalCancelsTheRecipient()
            => CheckDefendReceipts(DefenseReceiptCase.ReleaseEarly);

        [UnityTest]
        public IEnumerator DefendReceipt3D_InvalidFloorBeforeArrivalFailsTheRecipient()
            => CheckDefendReceipts(DefenseReceiptCase.LoseFloor);

        [UnityTest]
        public IEnumerator DefendReceipt3D_ReplacementGenerationReceivesItsOwnAcceptance()
            => CheckDefendReceipts(DefenseReceiptCase.ReplaceRecipient);

        private IEnumerator CheckDefendReceipts(DefenseReceiptCase scenario)
        {
            Surface("Approach", new Vector3(0f, -0.5f, -2.5f), new Vector3(12f, 1f, 7f), Quaternion.identity);
            BoxCollider floor = Surface("Assigned floor", new Vector3(0f, -0.5f, 2f),
                new Vector3(12f, 1f, 2f), Quaternion.identity);
            Transform front = At("Front", new Vector3(0f, 0f, 2f));
            CharacterActor3D knight = Actor("Knight", new Vector3(2f, 0.04f, -3f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D guard = Actor("Guard", new Vector3(0f, 0.04f, -2f), CharacterBelong.Ally, CharacterFeature.Summon);
            var encounter = new GameObject("Defense order").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "alliedFrontStation", front);
            Assert.IsTrue(encounter.Register(Member(guard, 0)));

            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipt =>
            {
                if (receipt.Action == BroadcastAction.DefendPoint) { receipts.Add(receipt); }
            });
            Physics.SyncTransforms();
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DefendPoint, position: front.position, surface: floor));
            ActorRef original = guard.Actor;
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.GetAssignedStation(guard), Is.SameAs(front));
            Assert.That(guard.Motor.Ground.Surface, Is.Not.SameAs(floor));
            Assert.That(receipts.ConvertAll(r => r.Status), Is.EqualTo(new[] { FieldOrderReceiptStatus.Accepted }));
            long orderId = receipts[0].OrderId;

            if (scenario == DefenseReceiptCase.ReplaceRecipient)
            {
                guard.enabled = false;
                guard.enabled = true;
                Assert.AreNotEqual(original, guard.Actor);
                yield return new WaitForFixedUpdate();
                Assert.That(receipts.ConvertAll(r => (r.Recipient, r.Status)), Is.EqualTo(new[]
                {
                    (original, FieldOrderReceiptStatus.Accepted), (original, FieldOrderReceiptStatus.Failed),
                    (guard.Actor, FieldOrderReceiptStatus.Accepted),
                }));
                Assert.That(receipts.TrueForAll(r => r.OrderId == orderId && r.Source == knight.Actor), Is.True);
                yield break;
            }

            if (scenario == DefenseReceiptCase.ArriveThenRelease)
            {
                for (int step = 0; step < 80 && !receipts.Exists(r => r.Status == FieldOrderReceiptStatus.Completed); step++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(guard.Motor.Ground.Surface, Is.SameAs(floor));
                Assert.That(receipts.ConvertAll(r => r.Status), Is.EqualTo(new[]
                {
                    FieldOrderReceiptStatus.Accepted, FieldOrderReceiptStatus.Completed,
                }));
                Assert.That(encounter.ActiveOrder, Is.EqualTo(BroadcastAction.DefendPoint));
                yield return new WaitForFixedUpdate();
                Assert.That(encounter.GetAssignedStation(guard), Is.SameAs(front));
                Assert.That(encounter.AssignedOrderCount, Is.EqualTo(1));
                Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.ReleaseOrder));
                yield return new WaitForFixedUpdate();
                Assert.That(receipts, Has.Count.EqualTo(2), "A completed arrival does not receive a second terminal receipt.");
            }
            else
            {
                bool losesFloor = scenario == DefenseReceiptCase.LoseFloor;
                if (losesFloor) { floor.enabled = false; }
                else { Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.ReleaseOrder)); }
                yield return new WaitForFixedUpdate();
                Assert.That(receipts.ConvertAll(r => r.Status), Is.EqualTo(new[]
                {
                    FieldOrderReceiptStatus.Accepted,
                    losesFloor ? FieldOrderReceiptStatus.Failed : FieldOrderReceiptStatus.Cancelled,
                }));
            }

            Assert.That(encounter.ActiveOrder, Is.Null);
            Assert.That(receipts.TrueForAll(r => r.OrderId == orderId && r.Source == knight.Actor
                && r.Recipient == original), Is.True);
        }

        [UnityTest]
        public IEnumerator BridgeDefense_HasOneFrontAndTransfersWhenItsOwnerLeaves()
        {
            BoxCollider floor = At("Floor", Vector3.down * 0.5f).gameObject.AddComponent<BoxCollider>();
            floor.size = new Vector3(16f, 1f, 16f);
            Transform front = At("Front", new Vector3(-2f, 0f, 1f));
            Transform reserve = At("Reserve", new Vector3(-4f, 0f, -0.5f));
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0f, -4f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D first = Actor("Shield 1", new Vector3(-2f, 0f, -2f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D second = Actor("Shield 2", new Vector3(-4f, 0f, -2f), CharacterBelong.Ally, CharacterFeature.Summon);
            EncounterCombat3D encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "alliedFrontStation", front);
            Set(encounter, "alliedReserveStation", reserve);
            EncounterCombatant3D firstMember = Member(first, -1);
            EncounterCombatant3D secondMember = Member(second, 0);
            Assert.IsTrue(encounter.Register(secondMember));
            Assert.IsTrue(encounter.Register(firstMember));

            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(first));
            Assert.AreSame(reserve, encounter.GetAssignedStation(second));
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DefendPoint, position: front.position, surface: floor));

            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, encounter.AssignedOrderCount);
            Assert.AreSame(front, encounter.GetAssignedStation(first));
            Assert.AreSame(reserve, encounter.GetAssignedStation(second));

            first.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            Assert.IsNull(encounter.GetAssignedStation(first));
            Assert.AreSame(front, encounter.GetAssignedStation(second));
            Assert.AreEqual(1, encounter.AssignedOrderCount);
        }

        [UnityTest]
        public IEnumerator EncounterContact_WhenTheKnightBumpsAnUnknownEnemy_BothFactionsLearnTheContact()
        {
            Surface("Floor", Vector3.down * 0.25f, new Vector3(8f, 0.5f, 8f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 1.2f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D enemy = Actor("Enemy", new Vector3(0f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            EncounterCombat3D encounter = new GameObject("Contact encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Assert.IsTrue(encounter.Register(Member(enemy, 0)));
            var observation = (EncounterObservation3D)typeof(EncounterCombat3D)
                .GetField("_observation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(encounter);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(observation.KnowsTarget(enemy.Actor, knight.Actor));
            Assert.IsFalse(observation.KnowsTarget(knight.Actor, enemy.Actor));

            Physics.SyncTransforms();
            for (int step = 0; step < 20; step++)
            {
                knight.Motor.Simulate(Vector3.back, false, Time.fixedDeltaTime);
                if ((knight.Motor.Collisions & CollisionFlags.Sides) != 0) { break; }
                yield return new WaitForFixedUpdate();
            }
            Assert.That(knight.Motor.Collisions & CollisionFlags.Sides, Is.EqualTo(CollisionFlags.Sides));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(observation.KnowsTarget(enemy.Actor, knight.Actor));
            Assert.IsTrue(observation.KnowsTarget(knight.Actor, enemy.Actor));
            Assert.IsFalse(observation.CanSee(enemy.Actor, knight.Actor));
            Assert.IsFalse(observation.CanSee(knight.Actor, enemy.Actor));
        }

        [UnityTest]
        public IEnumerator EncounterAttack_WhenEarlierStartMovesCover_StartsTheShotAndTheWallStopsIt()
            => CheckAttackGeometryRecheck(AttackGeometryChange.CoverMovesIntoSight);

        [UnityTest]
        public IEnumerator EncounterAttack_WhenEarlierStartDisablesSupport_RejectsTheStaleGrounding()
            => CheckAttackGeometryRecheck(AttackGeometryChange.SupportDisables);

        [UnityTest]
        public IEnumerator EncounterAttack_WhenEarlierStartLeavesGeometryAlone_AcceptsBothAttacks()
            => CheckAttackGeometryRecheck(AttackGeometryChange.None);

        private IEnumerator CheckAttackGeometryRecheck(AttackGeometryChange change)
        {
            Surface("First lane floor", new Vector3(-3f, -0.25f, 0.8f), new Vector3(3f, 0.5f, 4f), Quaternion.identity);
            BoxCollider secondSupport = Surface("Second attacker's floor", new Vector3(3f, -0.25f, -0.4f),
                new Vector3(3f, 0.5f, 2f), Quaternion.identity);
            Surface("Second target's floor", new Vector3(3f, -0.25f, 1.6f), new Vector3(3f, 0.5f, 2f), Quaternion.identity);
            BoxCollider cover = Surface("Off-axis cover", new Vector3(8f, 0.8f, 0.7f),
                new Vector3(1.4f, 1.6f, 0.22f), Quaternion.identity);
            CharacterActor3D knight = Actor("First target", new Vector3(-3f, 0.04f, 1.4f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D secondTarget = Actor("Second target", new Vector3(3f, 0.04f, 1.4f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D first = Actor("First attacker", new Vector3(-3f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D second = Actor("Second attacker", new Vector3(3f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = secondTarget.gameObject.layer = LayerMask.NameToLayer("Player");
            first.gameObject.layer = second.gameObject.layer = LayerMask.NameToLayer("Enemy");
            Physics.SyncTransforms();
            for (int step = 0; step < 12 && (!first.Motor.IsGrounded || !second.Motor.IsGrounded); step++)
            {
                first.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                second.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(first.Motor.IsGrounded);
            Assert.That(second.Motor.Ground.Surface, Is.EqualTo(secondSupport));

            EncounterCombat3D battle = new GameObject("Reentrant terrain change").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            LayerMask ground = LayerMask.GetMask("Ground");
            Set(battle, "obstructionLayers", ground);
            EncounterCombatant3D firstMember = Member(first, -1);
            EncounterCombatant3D secondMember = Member(second, 0);
            AttackInfo attack = CreateMeleeAttack();
            Set(firstMember, "attack", attack);
            AttackInfo shot = CreateMeleeAttack();
            shot.attack3D.shape = AttackShape3D.Projectile;
            shot.attack3D.projectileRadius = 0.06f;
            shot.attack3D.localCenter = new Vector3(0f, 0.8f, 0.15f);
            shot.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true, trajectory = BulletMoveType.Straight, speed = 5f, lifetime = 2f,
            };
            Set(secondMember, "attack", shot);
            Assert.IsTrue(battle.Register(secondMember));
            Assert.IsTrue(battle.Register(firstMember));
            Assert.IsTrue(battle.Register(Member(secondTarget, 1)));
            battle.ReportContact(first, knight);
            battle.ReportContact(second, secondTarget);

            int targetHp = GameManager.Data.GetVitals(secondTarget.Actor.Hash).currentHp;
            bool firstStarted = false;
            bool secondStarted = false;
            bool secondCouldSeeBeforeChange = false;
            bool secondWasGroundedBeforeChange = false;
            using System.IDisposable listener = GameManager.Events.OnActionExecution.Subscribe(notification =>
            {
                if (notification.kind != ActionSignalKind.Started) { return; }
                if (notification.execution.ownerRef == second.Actor && notification.execution.targetRef == secondTarget.Actor)
                {
                    secondStarted = true;
                }
                if (notification.execution.ownerRef != first.Actor || notification.execution.targetRef != knight.Actor) { return; }

                firstStarted = true;
                secondCouldSeeBeforeChange = CompanionTactics3D.CanSee(second, secondTarget, 4f, ground);
                secondWasGroundedBeforeChange = second.Motor.Ground.Surface == secondSupport;
                if (change == AttackGeometryChange.CoverMovesIntoSight) { cover.transform.position = new Vector3(3f, 0.8f, 0.7f); }
                if (change == AttackGeometryChange.SupportDisables) { secondSupport.enabled = false; }
            });

            for (int step = 0; step < 12 && !firstStarted; step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(firstStarted);
            Assert.IsTrue(secondCouldSeeBeforeChange);
            Assert.IsTrue(secondWasGroundedBeforeChange);
            Assert.That(secondStarted, Is.EqualTo(change != AttackGeometryChange.SupportDisables));
            if (!secondStarted) { yield break; }

            bool spawned = false;
            for (int step = 0; step < 45; step++)
            {
                yield return new WaitForFixedUpdate();
                if (GameManager.Projectiles3D.ActiveCount > 0) { spawned = true; }
                else if (spawned) { break; }
            }
            Assert.IsTrue(spawned);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            int remainingHp = GameManager.Data.GetVitals(secondTarget.Actor.Hash).currentHp;
            if (change == AttackGeometryChange.CoverMovesIntoSight) { Assert.That(remainingHp, Is.EqualTo(targetHp)); }
            else { Assert.That(remainingHp, Is.LessThan(targetHp)); }
        }

        [UnityTest]
        public IEnumerator EncounterAttack_WhileHoldingItsOwnSlot_KeepsItsFacingThroughTheHit()
        {
            Surface("Floor", new Vector3(0f, -0.25f, 0f), new Vector3(8f, 0.5f, 8f), Quaternion.identity);
            CharacterActor3D knight = Actor("Reserved target", new Vector3(0f, 0.04f, 1.1f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D alternative = Actor("Free target", new Vector3(1.4f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D fighter = Actor("Attacker", new Vector3(0f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = alternative.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = LayerMask.NameToLayer("Enemy");

            EncounterCombat3D battle = new GameObject("Attack winding up").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D member = Member(fighter, -1);
            AttackInfo attack = CreateMeleeAttack();
            attack.resources &= ~ActionResources.HorizontalMovement;
            Set(member, "attack", attack);
            Set(member, "attackRange", 1.6f);
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.Register(Member(alternative, 1)));
            battle.ReportContact(fighter, knight);
            battle.ReportContact(fighter, alternative);

            int knightHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            int alternativeHp = GameManager.Data.GetVitals(alternative.Actor.Hash).currentHp;
            ActionExecution firstAction = default;
            for (int step = 0; step < 20 && !GameManager.Actions.Execution.GetPrimary(fighter.Actor.Hash, out firstAction); step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(firstAction.targetRef, Is.EqualTo(knight.Actor));
            Assert.That(firstAction.phase, Is.EqualTo(AnimationPhase.Anticipation));
            Assert.IsFalse(GameManager.Actions.IsMovementBlocked(fighter.Actor.Hash));

            Vector3 initialFacing = fighter.transform.forward;
            bool keptFacing = true;
            for (int step = 0; step < 20; step++)
            {
                yield return new WaitForFixedUpdate();
                keptFacing &= Vector3.Dot(fighter.transform.forward, initialFacing) > 0.99f;
                if (GameManager.Data.GetVitals(knight.Actor.Hash).currentHp < knightHp
                    || GameManager.Data.GetVitals(alternative.Actor.Hash).currentHp < alternativeHp) { break; }
            }
            Assert.That((keptFacing, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp < knightHp,
                GameManager.Data.GetVitals(alternative.Actor.Hash).currentHp < alternativeHp), Is.EqualTo((true, true, false)));
        }

        [UnityTest]
        public IEnumerator EncounterAttack_WhenNearestSlotIsReserved_ExecutesAgainstTheNextDirectTarget()
            => CheckContestedAttack(focusFire: false);

        [UnityTest]
        public IEnumerator EncounterAttack_WithFocusFire_KeepsTheOrderedTargetWhenItsSlotIsReserved()
            => CheckContestedAttack(focusFire: true);

        [UnityTest]
        public IEnumerator FocusFireReceipt3D_CompletesOnlyOnLethalHitBeforeTheBossEncounterCloses()
            => CheckFocusFireReceipts(removeTarget: false);

        [UnityTest]
        public IEnumerator FocusFireReceipt3D_WhenTargetGenerationIsReplaced_ReportsFailureWithoutCompletion()
            => CheckFocusFireReceipts(removeTarget: true);

        private IEnumerator CheckFocusFireReceipts(bool removeTarget)
        {
            Surface("Focus floor", Vector3.down * 0.25f, new Vector3(12f, 0.5f, 12f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(-2f, 0.04f, -3f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fighter = Actor("Sword ally", new Vector3(0f, 0.04f, -1.2f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D boss = Actor("Focus target", new Vector3(0f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Boss);
            knight.gameObject.layer = fighter.gameObject.layer = LayerMask.NameToLayer("Player");
            boss.gameObject.layer = LayerMask.NameToLayer("Enemy");

            var battle = new GameObject("Focus encounter").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D member = Member(fighter, 0);
            AttackInfo sword = CreateMeleeAttack();
            AttackProfile3D profile = sword.attack3D;
            profile.targetLayers = LayerMask.GetMask("Enemy");
            sword.attack3D = profile;
            Set(member, "attack", sword);
            Set(member, "attackRange", 1.6f);
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.Register(Member(boss, 0)));

            BossEncounter3D session = null;
            if (!removeTarget)
            {
                ChallengeDefinition challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
                _assets.Add(challenge);
                challenge.SetForTest("focus-boss", "Focus encounter", ChallengeType.BossRush);
                session = battle.gameObject.AddComponent<BossEncounter3D>();
                session.ConfigureForTest(knight, challenge, EncounterTraits.GroupBattle | EncounterTraits.Boss);
                session.ConfigureBossForTest(boss, "focus-boss", new[] { new BossPhaseData { phaseName = "Focus" } },
                    System.Array.Empty<ExpeditionAidUnlocks.BossRule>());
                Set(battle, "objective", session);
                Assert.IsTrue(session.TryStartEncounter());
            }

            ActorRef recipient = fighter.Actor;
            ActorRef target = boss.Actor;
            battle.ReportContact(knight, boss);
            battle.ReportContact(fighter, boss);
            List<FieldOrderReceipt> receipts = new();
            List<DamageResult> hits = new();
            bool started = false;
            bool acceptedBeforeExecution = false;
            using System.IDisposable actionListener = GameManager.Events.OnActionExecution.Subscribe(notice =>
            {
                if (notice.kind == ActionSignalKind.Started && notice.execution.ownerRef == recipient
                    && notice.execution.targetRef == target) { started = true; }
            });
            using System.IDisposable receiptListener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipt =>
            {
                if (receipt.Recipient != recipient || receipt.Action != BroadcastAction.FocusFire) { return; }
                if (receipt.Status == FieldOrderReceiptStatus.Accepted && !started) { acceptedBeforeExecution = true; }
                receipts.Add(receipt);
            });
            using System.IDisposable hitListener = GameManager.Events.OnDamageDealt.Subscribe(damage =>
            {
                if (damage.result.attackerRef == recipient && damage.result.defenderRef == target) { hits.Add(damage.result); }
            });
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            Assert.IsTrue(battle.TryIssue(knight, BroadcastAction.FocusFire, target));
            for (int step = 0; step < 30 && !started; step++) { yield return new WaitForFixedUpdate(); }
            Assert.That(started, Is.True, "The fighter's real slot and execution must accept the target.");
            Assert.That(acceptedBeforeExecution, Is.False);

            FieldOrderReceiptStatus terminal;
            if (removeTarget)
            {
                boss.enabled = false;
                boss.enabled = true;
                Assert.That(boss.Actor, Is.Not.EqualTo(target));
                terminal = FieldOrderReceiptStatus.Failed;
            }
            else
            {
                for (int step = 0; step < 60 && hits.Count == 0; step++) { yield return new WaitForFixedUpdate(); }
                Assert.That(hits, Has.Count.EqualTo(1));
                Assert.That(hits[0].isKill, Is.False);
                Assert.That(session.IsRunning, Is.True);
                Assert.That(receipts.Exists(receipt => receipt.Status == FieldOrderReceiptStatus.Completed), Is.False);
                GameManager.Data.GetResources(target.Hash).currentHp = 1;
                for (int step = 0; step < 100 && session.IsRunning; step++) { yield return new WaitForFixedUpdate(); }
                Assert.That(hits.Exists(hit => hit.isKill && hit.defenderRef == target), Is.True);
                Assert.That(session.Result.state, Is.EqualTo(ChallengeState.Completed));
                terminal = FieldOrderReceiptStatus.Completed;
            }

            yield return new WaitForFixedUpdate();
            Assert.That(battle.ActiveOrder, Is.Null);
            CollectionAssert.AreEqual(new[] { FieldOrderReceiptStatus.Pending, FieldOrderReceiptStatus.Accepted, terminal },
                receipts.ConvertAll(receipt => receipt.Status));
            Assert.That(receipts[0].OrderId, Is.GreaterThan(0));
            Assert.That(receipts.TrueForAll(receipt => receipt.OrderId == receipts[0].OrderId
                && receipt.Source == knight.Actor && receipt.Recipient == recipient), Is.True);
        }

        [UnityTest]
        public IEnumerator EncounterAttack_WhenCoverMovesInFrontOfTheNearestAlternative_StillStartsAgainstIt()
            => CheckContestedAttackAfterCoverMoves(true);

        [UnityTest]
        public IEnumerator EncounterAttack_WhenTheNextReservedAlternativeKeepsSight_UsesTheNearerTarget()
            => CheckContestedAttackAfterCoverMoves(false);

        private IEnumerator CheckContestedAttackAfterCoverMoves(bool moveCover)
        {
            Surface("Floor", new Vector3(0f, -0.25f, 0f), new Vector3(8f, 0.5f, 8f), Quaternion.identity);
            BoxCollider cover = Surface("Off-axis cover", new Vector3(3.5f, 0.75f, -0.35f),
                new Vector3(0.22f, 1.5f, 0.22f), Quaternion.identity);
            CharacterActor3D knight = Actor("Nearest target", new Vector3(0f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D nearer = Actor("Nearer alternative", new Vector3(1.45f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D farther = Actor("Farther alternative", new Vector3(0.5f, 0.04f, -2.05f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D first = Actor("First attacker", new Vector3(-0.5f, 0.04f, -0.7f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D second = Actor("Second attacker", new Vector3(0.5f, 0.04f, -0.7f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = nearer.gameObject.layer = farther.gameObject.layer = LayerMask.NameToLayer("Player");
            first.gameObject.layer = second.gameObject.layer = LayerMask.NameToLayer("Enemy");

            var battle = new GameObject("Contested attack with moving cover").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            LayerMask obstacles = LayerMask.GetMask("Ground");
            Set(battle, "obstructionLayers", obstacles);
            EncounterCombatant3D firstMember = Member(first, -1);
            EncounterCombatant3D secondMember = Member(second, 0);
            AttackInfo attack = CreateMeleeAttack();
            Set(firstMember, "attack", attack);
            Set(secondMember, "attack", attack);
            Set(firstMember, "attackRange", 1.6f);
            Set(secondMember, "attackRange", 1.6f);
            Assert.IsTrue(battle.Register(secondMember));
            Assert.IsTrue(battle.Register(firstMember));
            Assert.IsTrue(battle.Register(Member(nearer, 1)));
            Assert.IsTrue(battle.Register(Member(farther, 2)));
            battle.ReportContact(first, knight);
            battle.ReportContact(second, knight);
            battle.ReportContact(second, nearer);
            battle.ReportContact(second, farther);

            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            long firstId = 0;
            double firstTick = -1d;
            double secondTick = -2d;
            var secondTargets = new List<ActorRef>();
            bool nearerWasVisible = false;
            bool fartherWasVisible = false;
            using System.IDisposable starts = GameManager.Events.OnActionExecution.Subscribe(notice =>
            {
                if (notice.kind != ActionSignalKind.Started) { return; }
                ActionExecution action = notice.execution;
                if (action.ownerRef == second.Actor)
                {
                    secondTargets.Add(action.targetRef);
                    secondTick = Time.fixedTimeAsDouble;
                }
                if (action.ownerRef != first.Actor || action.targetRef != knight.Actor || firstId != 0) { return; }
                firstId = action.instanceId;
                firstTick = Time.fixedTimeAsDouble;
                nearerWasVisible = CompanionTactics3D.CanSee(second, nearer, 4f, obstacles);
                fartherWasVisible = CompanionTactics3D.CanSee(second, farther, 4f, obstacles);
                if (moveCover) { cover.transform.position = new Vector3(0.975f, 0.75f, -0.35f); }
            });

            for (int step = 0; step < 20 && firstId == 0; step++) { yield return new WaitForFixedUpdate(); }
            Assert.That(firstId, Is.Positive);
            Assert.IsTrue(nearerWasVisible);
            Assert.IsTrue(fartherWasVisible);
            Physics.SyncTransforms();
            Assert.That(CompanionTactics3D.CanSee(second, nearer, 4f, obstacles), Is.EqualTo(!moveCover));
            Assert.IsTrue(CompanionTactics3D.CanSee(second, farther, 4f, obstacles));
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(firstId, out ActionExecution firstAction));
            Assert.AreEqual(knight.Actor, firstAction.targetRef);
            Assert.IsTrue(GameManager.Actions.Execution.TryGetGroupId(firstId, out long firstGroup));
            Assert.IsTrue(GameManager.Actions.Execution.IsGroupActive(firstGroup));

            var slotsField = typeof(EncounterCombat3D).GetField("_attackSlots",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(slotsField);
            var slots = (MissionAttackSlots3D)slotsField.GetValue(battle);
            Assert.IsTrue(slots.IsTargetReservedByOther(knight.Actor, second.Actor));
            CollectionAssert.AreEqual(new[] { nearer.Actor }, secondTargets);
            Assert.AreEqual(firstTick, secondTick);
            Assert.That(slots.ActiveCount, Is.EqualTo(2));
        }

        private IEnumerator CheckContestedAttack(bool focusFire)
        {
            Surface("Floor", new Vector3(0f, -0.25f, 0f), new Vector3(8f, 0.5f, 8f), Quaternion.identity);
            CharacterActor3D knight = Actor("Nearest target", new Vector3(0f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D alternative = Actor("Second target", new Vector3(1.45f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D first = Actor("First attacker", new Vector3(-0.5f, 0.04f, -0.7f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D second = Actor("Second attacker", new Vector3(0.5f, 0.04f, -0.7f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = alternative.gameObject.layer = LayerMask.NameToLayer("Player");
            first.gameObject.layer = second.gameObject.layer = LayerMask.NameToLayer("Enemy");

            EncounterCombat3D battle = new GameObject("Contested attack").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            Set(battle, "enemyCommander", first);
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D firstMember = Member(first, -1);
            EncounterCombatant3D secondMember = Member(second, 0);
            AttackInfo attack = CreateMeleeAttack();
            Set(firstMember, "attack", attack);
            Set(secondMember, "attack", attack);
            Set(firstMember, "attackRange", 1.6f);
            Set(secondMember, "attackRange", 1.6f);
            Assert.IsTrue(battle.Register(secondMember));
            Assert.IsTrue(battle.Register(firstMember));
            Assert.IsTrue(battle.Register(Member(alternative, 1)));
            battle.ReportContact(first, knight);
            battle.ReportContact(second, knight);
            battle.ReportContact(second, alternative);
            if (focusFire) { Assert.IsTrue(battle.TryIssue(first, FieldOrderIssuer.EnemyCommander, BroadcastAction.FocusFire, knight.Actor)); }

            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            ActionExecutionSystem actions = GameManager.Actions.Execution;
            ActionExecution firstAction = default;
            for (int step = 0; step < 20 && !actions.GetPrimary(first.Actor.Hash, out firstAction); step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(firstAction.targetRef, Is.EqualTo(knight.Actor));
            bool secondAccepted = actions.GetPrimary(second.Actor.Hash, out ActionExecution secondAction);
            Assert.That(secondAccepted, Is.EqualTo(!focusFire));
            if (secondAccepted) { Assert.That(secondAction.targetRef, Is.EqualTo(alternative.Actor)); }
        }

        [UnityTest]
        public IEnumerator EncounterApproach_WhenNearestVisibleTargetHasNoRoute_UsesTheNextReachableTarget()
            => CheckAlternativeApproach(focusFire: false);

        [UnityTest]
        public IEnumerator EncounterApproach_WithUnreachableFocusFireTarget_DoesNotSwitchTargets()
            => CheckAlternativeApproach(focusFire: true);

        [UnityTest]
        public IEnumerator EncounterApproach_WhenTwoVisibleTargetsHaveNoRoute_UsesTheThirdTarget()
            => CheckAlternativeApproach(focusFire: false, addIsolatedAlternate: true);

        [UnityTest]
        public IEnumerator EncounterApproach_WhenNextTargetSlotIsBusy_UsesAnotherReachableTarget()
        {
            Surface("Near bank", new Vector3(-2.75f, -0.25f, 0f), new Vector3(4.5f, 0.5f, 12f), Quaternion.identity);
            Surface("Far bank", new Vector3(2.75f, -0.25f, 0f), new Vector3(4.5f, 0.5f, 12f), Quaternion.identity);
            Surface("Gap cover", new Vector3(0f, 1.3f, 0f), new Vector3(0.2f, 2.6f, 12f), Quaternion.identity);
            CharacterActor3D knight = Actor("Unreachable target", new Vector3(2.6f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D busy = Actor("Reserved target", new Vector3(-1f, 0.04f, 2f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D alternative = Actor("Free target", new Vector3(-1f, 0.04f, -3.5f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D first = Actor("Slot holder", new Vector3(-1.2f, 0.04f, 2.8f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-0.9f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D scout = Actor("Scout", new Vector3(1.5f, 0.04f, 0.8f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = busy.gameObject.layer = alternative.gameObject.layer = LayerMask.NameToLayer("Player");
            first.gameObject.layer = fighter.gameObject.layer = scout.gameObject.layer = LayerMask.NameToLayer("Enemy");
            LayerMask ground = LayerMask.GetMask("Ground");
            EncounterCombat3D battle = new GameObject("Busy alternate encounter").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            Transform[] waypoints = { At("Near-bank waypoint", new Vector3(-1f, 0f, -1.6f)) };
            Set(battle, "approachWaypoints", waypoints);
            Set(battle, "obstructionLayers", ground);
            Set(battle, "approachGroundLayers", ground);
            EncounterCombatant3D holder = Member(first, -1);
            AttackInfo longWindup = CreateMeleeAttack();
            longWindup.motion.info = new MotionInfo { preMotionDuration = 3f, activeMotionDuration = 0.15f, recoveryDuration = 0.2f };
            Set(holder, "attack", longWindup);
            EncounterCombatant3D member = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attack", CreateMeleeAttack());
            Set(member, "attackRange", 2.1f);
            Assert.IsTrue(battle.Register(holder));
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.Register(Member(scout, 1)));
            Assert.IsTrue(battle.Register(Member(busy, 1)));
            Assert.IsTrue(battle.Register(Member(alternative, 1)));
            battle.ReportContact(first, busy);
            battle.ReportContact(scout, knight);
            battle.ReportContact(fighter, busy);
            battle.ReportContact(fighter, alternative);
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            Assert.IsFalse(CompanionTactics3D.CanSee(fighter, knight, 8f, ground));
            Assert.IsTrue(CompanionTactics3D.CanSee(scout, knight, 8f, ground));
            Assert.IsTrue(CompanionTactics3D.CanSee(fighter, busy, 8f, ground));
            Assert.IsTrue(CompanionTactics3D.CanSee(fighter, alternative, 8f, ground));

            for (int step = 0; step < 20 && !GameManager.Actions.Execution.GetPrimary(first.Actor.Hash, out _); step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(GameManager.Actions.Execution.GetPrimary(first.Actor.Hash, out ActionExecution reservation));
            Assert.That(reservation.targetRef, Is.EqualTo(busy.Actor));
            Assert.That(reservation.phase, Is.EqualTo(AnimationPhase.Anticipation));

            // A closer reserved enemy can be in range when an earlier candidate's route has already failed.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var observation = (EncounterObservation3D)typeof(EncounterCombat3D).GetField("_observation", flags).GetValue(battle);
            var routes = (EncounterApproachRoutes3D)typeof(EncounterCombat3D).GetField("_approachRoutes", flags).GetValue(battle);
            Assert.IsTrue(observation.TryChooseSighting(fighter.Actor, knight.Actor, out EncounterSighting3D distant));
            Assert.That(Vector3.Distance(fighter.Motor.FeetPosition, distant.Position), Is.GreaterThan(member.AttackRange));
            Assert.IsFalse(routes.TryPrepareCandidate(fighter, distant, member.AttackRange, waypoints, null, ground, ground,
                out _, out bool unreachable, investigateReport: true));
            Assert.IsTrue(unreachable);
            Assert.That(Vector3.Distance(fighter.Motor.FeetPosition, busy.Motor.FeetPosition), Is.LessThan(member.AttackRange));
            object[] arguments = { CharacterBelong.Enemy, fighter, knight.Actor, member.AttackRange, default(EncounterSighting3D) };
            var choose = typeof(EncounterCombat3D).GetMethod("TryChooseApproachAlternative", flags);
            Assert.IsTrue((bool)choose.Invoke(battle, arguments));
            var chosen = (EncounterSighting3D)arguments[4];
            Assert.That(chosen.Target, Is.EqualTo(alternative.Actor));
            Assert.IsTrue(routes.TryPrepareCandidate(fighter, chosen, member.AttackRange, waypoints, null, ground, ground,
                out EncounterApproachRoutes3D.Decision route, out _, investigateReport: true));
            Assert.IsTrue(routes.TryFollow(fighter, chosen.Target, route, false, ground, ground, out Vector3 move, out _));
            Assert.That(move.z, Is.LessThan(-0.5f));
        }

        [UnityTest]
        public IEnumerator EncounterApproach_WhenPreferredRouteIsRetried_KeepsThePreparedAlternateUntilItCanSwitch()
        {
            Surface("Near bank", new Vector3(-2.75f, -0.25f, 2f), new Vector3(4f, 0.5f, 10f), Quaternion.identity);
            Surface("Far bank", new Vector3(2.75f, -0.25f, 2f), new Vector3(4f, 0.5f, 10f), Quaternion.identity);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-2.3f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D preferred = Actor("Preferred target", new Vector3(1.5f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D alternate = Actor("Alternate target", new Vector3(-2.3f, 0.04f, 5f), CharacterBelong.Ally, CharacterFeature.Summon);
            LayerMask ground = LayerMask.GetMask("Ground");
            Transform[] waypoints = { At("Near-bank waypoint", new Vector3(-2.3f, 0f, 2.5f)) };
            List<ActorRef> participants = new() { fighter.Actor, preferred.Actor, alternate.Actor };
            EncounterApproachRoutes3D routes = new();
            Physics.SyncTransforms();
            for (int step = 0; step < 12 && !fighter.Motor.IsGrounded; step++)
            {
                fighter.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(fighter.Motor.IsGrounded, Is.True);

            routes.BeginObservation(1, participants);
            Assert.IsFalse(Prepare(preferred, 1, out _, out bool unreachable));
            Assert.IsTrue(unreachable);
            Assert.IsTrue(Prepare(alternate, 1, out EncounterApproachRoutes3D.Decision original, out _));
            for (int step = 0; step < 16; step++) { yield return new WaitForFixedUpdate(); }

            routes.BeginObservation(2, participants);
            Assert.IsFalse(Prepare(preferred, 2, out _, out unreachable));
            Assert.IsTrue(unreachable);
            Assert.IsTrue(Prepare(alternate, 2, out EncounterApproachRoutes3D.Decision retained, out _));
            Assert.That(retained.RouteId, Is.EqualTo(original.RouteId));
            Assert.IsTrue(routes.TryFollow(fighter, alternate.Actor, retained, false, ground, ground, out _, out _));

            Surface("Open crossing", new Vector3(0f, -0.25f, 0f), new Vector3(1.6f, 0.5f, 3f), Quaternion.identity);
            Physics.SyncTransforms();
            Assert.IsFalse(Prepare(preferred, 2, out _, out _));
            for (int step = 0; step < 16; step++) { yield return new WaitForFixedUpdate(); }

            routes.BeginObservation(3, participants);
            Assert.IsTrue(Prepare(alternate, 3, out EncounterApproachRoutes3D.Decision currentAlternate, out _));
            Assert.That(currentAlternate.RouteId, Is.EqualTo(retained.RouteId));
            Assert.IsTrue(Prepare(preferred, 3, out EncounterApproachRoutes3D.Decision switched, out _));
            Assert.That(switched.Target, Is.EqualTo(preferred.Actor));
            Assert.That(switched.RouteId, Is.Not.EqualTo(retained.RouteId));
            Assert.IsFalse(routes.TryFollow(fighter, alternate.Actor, currentAlternate, false, ground, ground, out _, out _));

            bool Prepare(CharacterActor3D target, long tick, out EncounterApproachRoutes3D.Decision route, out bool noRoute)
            {
                EncounterSighting3D sighting = new(fighter.Actor, target.Actor, tick, target.Motor.FeetPosition, target.Body.bounds.center);
                return routes.TryPrepareCandidate(fighter, sighting, 1.6f, waypoints, null, ground, ground, out route, out noRoute);
            }
        }

        private IEnumerator CheckAlternativeApproach(bool focusFire, bool addIsolatedAlternate = false)
        {
            BoxCollider nearBank = Surface("Continuous floor", new Vector3(-2.75f, -0.25f, 2f),
                new Vector3(4f, 0.5f, 10f), Quaternion.identity);
            Surface("Isolated floor", new Vector3(2.75f, -0.25f, 2f), new Vector3(4f, 0.5f, 10f), Quaternion.identity);
            CharacterActor3D knight = Actor("Near target across the gap", new Vector3(1.5f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D alternative = Actor("Further target on this bank", new Vector3(-2.3f, 0.04f, 5f), CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-2.3f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = alternative.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = LayerMask.NameToLayer("Enemy");
            LayerMask ground = LayerMask.GetMask("Ground");
            EncounterCombat3D battle = new GameObject("Split-floor encounter").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            Set(battle, "enemyCommander", fighter);
            Set(battle, "approachWaypoints", new[] { At("Near-bank waypoint", new Vector3(-2.3f, 0f, 2.5f)) });
            Set(battle, "approachGroundLayers", ground);
            Set(battle, "obstructionLayers", ground);
            EncounterCombatant3D member = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attack", CreateMeleeAttack());
            Set(member, "attackRange", 1.6f);
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.Register(Member(alternative, 1)));
            battle.ReportContact(fighter, knight);
            battle.ReportContact(fighter, alternative);
            CharacterActor3D isolated = null;
            if (addIsolatedAlternate)
            {
                isolated = Actor("Second target across the gap", new Vector3(1.5f, 0.04f, 1f), CharacterBelong.Ally, CharacterFeature.Summon);
                isolated.gameObject.layer = LayerMask.NameToLayer("Player");
                Assert.IsTrue(battle.Register(Member(isolated, 1)));
                battle.ReportContact(fighter, isolated);
            }
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            Assert.That(CompanionTactics3D.CanSee(fighter, knight, 8f, ground), Is.True);
            Assert.That(CompanionTactics3D.CanSee(fighter, alternative, 8f, ground), Is.True);
            if (isolated != null) { Assert.That(CompanionTactics3D.CanSee(fighter, isolated, 8f, ground), Is.True); }
            if (focusFire) { Assert.IsTrue(battle.TryIssue(fighter, FieldOrderIssuer.EnemyCommander, BroadcastAction.FocusFire, knight.Actor)); }

            int knightHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            int alternativeHp = GameManager.Data.GetVitals(alternative.Actor.Hash).currentHp;
            int isolatedHp = isolated != null ? GameManager.Data.GetVitals(isolated.Actor.Hash).currentHp : 0;
            for (int step = 0; step < 90 && GameManager.Data.GetVitals(alternative.Actor.Hash).currentHp == alternativeHp; step++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(fighter.Motor.Ground.Surface, Is.EqualTo(nearBank));
            Assert.That(GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, Is.EqualTo(knightHp));
            if (isolated != null) { Assert.That(GameManager.Data.GetVitals(isolated.Actor.Hash).currentHp, Is.EqualTo(isolatedHp)); }
            if (focusFire)
            {
                Assert.That(fighter.Motor.FeetPosition.z, Is.EqualTo(0f).Within(0.05f));
                Assert.That(GameManager.Data.GetVitals(alternative.Actor.Hash).currentHp, Is.EqualTo(alternativeHp));
            }
            else
            {
                Assert.That(fighter.Motor.FeetPosition.z, Is.GreaterThan(3f));
                Assert.That(GameManager.Data.GetVitals(alternative.Actor.Hash).currentHp, Is.LessThan(alternativeHp));
            }
        }

        public enum MeleeGuardCase { Known, Default, OtherTarget, UnknownBehindWall, KnownBehindWall, FormerTarget, SeparatePhysicsScene, NarrowOutside, NarrowEdge, WideInside }

        private static readonly MeleeGuardCase[] MeleeGuardCases =
        {
            MeleeGuardCase.Known, MeleeGuardCase.Default, MeleeGuardCase.OtherTarget,
            MeleeGuardCase.UnknownBehindWall, MeleeGuardCase.KnownBehindWall, MeleeGuardCase.FormerTarget, MeleeGuardCase.SeparatePhysicsScene,
            MeleeGuardCase.NarrowOutside, MeleeGuardCase.NarrowEdge, MeleeGuardCase.WideInside,
        };

        [UnityTest]
        public IEnumerator ReactiveMeleeGuard_UsesOnlyKnownWindupDirectedAtTheCurrentParticipant(
            [ValueSource(nameof(MeleeGuardCases))] MeleeGuardCase test)
        {
            Surface("Floor", Vector3.down * 0.25f, new Vector3(12f, 0.5f, 12f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 1.3f), CharacterBelong.Ally, CharacterFeature.Player);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            knight.transform.rotation = Quaternion.LookRotation(Vector3.back);
            CharacterActor3D defender = Actor("Guard", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            defender.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombat3D encounter = new GameObject("Melee guard encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D member = Member(defender, 0);
            Set(member, "projectileGuardDuration", 0.45f);
            if (test != MeleeGuardCase.Default)
            {
                typeof(EncounterCombatant3D).GetField("guardVisibleMeleeWindup", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.SetValue(member, true);
            }
            Assert.IsTrue(encounter.Register(member));
            yield return new WaitForFixedUpdate();

            Scene remote = default;
            if (test == MeleeGuardCase.SeparatePhysicsScene)
            {
                remote = SceneManager.CreateScene("Foreign melee windup", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
                SceneManager.MoveGameObjectToScene(knight.gameObject, remote);
                Assert.AreNotEqual(_room.GetPhysicsScene(), remote.GetPhysicsScene());
            }
            if (test is MeleeGuardCase.UnknownBehindWall or MeleeGuardCase.KnownBehindWall)
            {
                Surface("Windup cover", new Vector3(0f, 0.8f, 0.65f), new Vector3(1f, 1.6f, 0.1f), Quaternion.identity);
            }

            if (test is not (MeleeGuardCase.UnknownBehindWall or MeleeGuardCase.SeparatePhysicsScene))
            {
                Assert.IsTrue(encounter.ReportContact(defender, knight));
            }
            ActorRef target = defender.Actor;
            if (test == MeleeGuardCase.OtherTarget)
            {
                CharacterActor3D other = Actor("Other target", new Vector3(2f, 0.04f, 0f),
                    CharacterBelong.Enemy, CharacterFeature.Minion);
                target = other.Actor;
            }
            AttackInfo attack = CreateMeleeAttack();
            attack.attack3D.targetLayers = LayerMask.GetMask("Enemy");
            attack.feature |= AttackFeature.JustGuardImmune;
            GameActionRuntime actions = GameManager.Actions;
            Assert.IsTrue(actions.Execute3D(knight, attack, target, out long instance));
            Assert.IsTrue(actions.Execution.TryGetInstance(instance, out ActionExecution accepted));
            Assert.AreEqual(target, accepted.targetRef);
            Assert.AreEqual(knight.Actor, accepted.ownerRef);
            Assert.AreEqual(AnimationPhase.Anticipation, accepted.phase);

            if (test == MeleeGuardCase.FormerTarget)
            {
                defender.gameObject.SetActive(false);
                defender.gameObject.SetActive(true);
                Assert.AreNotEqual(target, defender.Actor);
            }

            bool expectsGuard = test is MeleeGuardCase.Known or MeleeGuardCase.KnownBehindWall or MeleeGuardCase.NarrowEdge or MeleeGuardCase.WideInside;
            float facingAngle = test switch { MeleeGuardCase.NarrowOutside => 60f, MeleeGuardCase.NarrowEdge => 45f,
                MeleeGuardCase.WideInside => 120f, _ => 0f };
            defender.transform.rotation = Quaternion.Euler(0f, facingAngle, 0f);
            int guard = defender.Actor.Hash;
            CombatStats combat = GameManager.Data.GetCombatStats(guard);
            combat.guardStats = new GuardStats
            {
                guardDirection = GuardDirection.Front,
                horizontalGuardAngle3D = test == MeleeGuardCase.WideInside ? 270f : facingAngle > 0f ? 90f : 0f,
                slashCut = 0.5f,
            };
            GameManager.Data.SetCombatStats(guard, combat);
            DamageResult hit = default;
            void ObserveHit(DamageResult result, int _, int victim)
            {
                if (victim == guard) { hit = result; }
            }
            GameManager.Events.OnDamageDealtEvent += ObserveHit;
            try
            {
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(actions.Execution.TryGetInstance(instance, out ActionExecution windup));
                Assert.AreEqual(AnimationPhase.Anticipation, windup.phase);
                Assert.AreEqual(expectsGuard, GameManager.Data.GetDefenseState(guard).isGuarding);
                if (expectsGuard && test != MeleeGuardCase.KnownBehindWall)
                {
                    Assert.AreEqual(0L, hit.actionInstanceId);
                    for (int step = 0; step < 25 && hit.actionInstanceId == 0; step++) { yield return new WaitForFixedUpdate(); }
                    Assert.AreEqual(instance, hit.actionInstanceId);
                    Assert.AreEqual(knight.Actor, hit.attackerRef);
                    Assert.AreEqual(defender.Actor, hit.defenderRef);
                    Assert.AreEqual(GuardResult.Guarded, hit.guardResult);
                }
            }
            finally
            {
                GameManager.Events.OnDamageDealtEvent -= ObserveHit;
                if (remote.isLoaded) { SceneManager.UnloadSceneAsync(remote); }
            }
        }

        [UnityTest]
        public IEnumerator ReactiveProjectileGuard_RequiresOptInAndAnUnblockedProjectilePathWithinTheGuardWindow()
        {
            Surface("Floor", Vector3.down * 0.25f, new Vector3(24f, 0.5f, 24f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(4f, 0.04f, 5f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D defender = Actor("Defender", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D friendly = Actor("Friendly to defender", new Vector3(-4f, 0.04f, 5f), CharacterBelong.Enemy, CharacterFeature.Minion);
            defender.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombat3D encounter = new GameObject("Reactive guard encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D member = Member(defender, 0);
            Assert.IsTrue(encounter.Register(member));
            yield return new WaitForFixedUpdate();
            int hash = defender.Actor.Hash;
            CombatStats combat = GameManager.Data.GetCombatStats(hash);
            combat.guardStats = new GuardStats { guardDirection = GuardDirection.Front, slashCut = 0.5f };
            GameManager.Data.SetCombatStats(hash, combat);
            ProjectileManager3D projectiles = GameManager.Projectiles3D;

            SpawnGuardTestShot(knight, defender, Vector3.forward * 2f, Vector3.back);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding(), "A combatant must opt in before reacting.");
            projectiles.ClearAll();

            Set(member, "projectileGuardDuration", 0.04f);
            SpawnGuardTestShot(knight, defender, Vector3.forward * 2f, Vector3.back);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding(), "The guard would expire before impact.");
            projectiles.ClearAll();
            Set(member, "projectileGuardDuration", 0.45f);

            SpawnGuardTestShot(knight, defender, Vector3.forward * 2f, Vector3.forward);
            SpawnGuardTestShot(knight, defender, Vector3.back * 2f, Vector3.forward);
            SpawnGuardTestShot(friendly, defender, Vector3.forward * 2f, Vector3.back);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding(), "Leaving, rear and friendly shots cannot trigger a front guard.");
            projectiles.ClearAll();

            Surface("Projectile barrier", new Vector3(0f, 0.8f, 1f), new Vector3(1f, 1f, 0.2f), Quaternion.identity);
            SpawnGuardTestShot(knight, defender, Vector3.forward * 2f, Vector3.back, LayerMask.GetMask("Ground"));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding(), "This shot will hit the wall first.");
            projectiles.ClearAll();

            GuardResult hit = GuardResult.NoGuard;
            GameManager.Events.OnDamageDealtEvent += (result, _, victim) =>
            {
                if (victim == hash) { hit = result.guardResult; }
            };
            SpawnGuardTestShot(knight, defender, Vector3.forward * 2f, Vector3.back);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            Assert.That(Vector3.Dot(defender.Motor.Facing, Vector3.forward), Is.GreaterThan(0.999f));
            for (int step = 0; step < 20 && projectiles.ActiveCount > 0; step++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(GuardResult.Guarded, hit);
            for (int step = 0; step < 30 && IsGuarding(); step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(IsGuarding());

            bool IsGuarding() => GameManager.Data.GetDefenseState(hash).isGuarding;
        }

        [UnityTest]
        public IEnumerator EncounterModeSync_ChangesGuardPolicyAtTheActionBoundaryAndRestoresOnRelease()
        {
            Surface("Floor", Vector3.down * 0.25f, new Vector3(24f, 0.5f, 24f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(4f, 0.04f, 5f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D commander = Actor("Commander", new Vector3(-4f, 0.04f, 5f), CharacterBelong.Enemy, CharacterFeature.Boss);
            CharacterActor3D defender = Actor("Defender", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            defender.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombat3D encounter = new GameObject("Mode sync encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "enemyCommander", commander);
            Assert.IsTrue(encounter.Register(Member(commander, 0)));
            EncounterCombatant3D member = Member(defender, 1);
            const string guardMode = "projectile-guard";
            Set(member, "projectileGuardOrderModes", new[] { ProjectileGuardMode(guardMode, 0.45f) });
            Assert.IsTrue(encounter.Register(member));
            yield return new WaitForFixedUpdate();

            ActorRef defenderRef = defender.Actor;
            CombatStats combat = GameManager.Data.GetCombatStats(defenderRef.Hash);
            combat.guardStats = new GuardStats { guardDirection = GuardDirection.Front, slashCut = 0.5f };
            GameManager.Data.SetCombatStats(defenderRef.Hash, combat);
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsFalse(encounter.TryIssue(knight, FieldOrderIssuer.Player, BroadcastAction.ModeSync, modeId: guardMode));
            Assert.IsFalse(encounter.TryIssue(defender, FieldOrderIssuer.EnemyCommander, BroadcastAction.ModeSync, modeId: guardMode));
            Assert.IsFalse(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.ModeSync, modeId: "missing"));
            SpawnGuardTestShot(knight, defender, Vector3.forward * 2f, Vector3.back);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding());
            GameManager.Projectiles3D.ClearAll();

            AttackInfo attack = CreateMeleeAttack();
            attack.resources = ActionResources.Hands;
            attack.cancelAfter = 0.18f;
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            Assert.IsTrue(GameManager.Actions.Execute3D(defender, attack, out long action));
            Assert.IsTrue(execution.TryGetInstance(action, out ActionExecution committed) && !committed.canCancel);
            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.ModeSync, modeId: guardMode));
            yield return new WaitForFixedUpdate();
            FieldOrderReceipt pending = receipts.Find(receipt => receipt.Recipient == defenderRef);
            Assert.That(pending.OrderId, Is.Positive);
            Assert.AreEqual(FieldOrderReceiptStatus.Pending, pending.Status);

            for (int step = 0; step < 20 && !Accepted(); step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(Accepted());
            Assert.IsTrue(execution.TryGetInstance(action, out ActionExecution cancelable) && cancelable.canCancel,
                "Changing a guard policy leaves a cancelable non-guard action executing.");
            Assert.IsTrue(execution.Complete(action));

            SpawnGuardTestShot(knight, defender, Vector3.forward * 2f, Vector3.back);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.ReleaseOrder));
            GameManager.Projectiles3D.ClearAll();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding(), "Releasing the order lets the existing guard finish.");
            Assert.IsTrue(receipts.Exists(receipt => receipt.OrderId == pending.OrderId && receipt.Recipient == defenderRef
                && receipt.Status == FieldOrderReceiptStatus.Cancelled));
            for (int step = 0; step < 30 && IsGuarding(); step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(IsGuarding());
            SpawnGuardTestShot(knight, defender, Vector3.forward * 2f, Vector3.back);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding(), "The next shot uses the default policy restored after release.");

            bool IsGuarding() => GameManager.Data.GetDefenseState(defenderRef.Hash).isGuarding;
            bool Accepted() => receipts.Exists(receipt => receipt.OrderId == pending.OrderId && receipt.Recipient == defenderRef
                && receipt.Status == FieldOrderReceiptStatus.Accepted);
        }

        [UnityTest]
        public IEnumerator EncounterModeSync_WaitsForTacticalOrderAndUsesItsIssuedPolicySnapshot()
        {
            Surface("Floor", Vector3.down * 0.25f, new Vector3(24f, 0.5f, 24f), Quaternion.identity);
            BoxCollider post = Surface("Defend post", new Vector3(0f, -0.15f, 5f), new Vector3(2f, 0.3f, 2f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(4f, 0.04f, 5f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D commander = Actor("Commander", new Vector3(-4f, 0.04f, 5f), CharacterBelong.Enemy, CharacterFeature.Boss);
            CharacterActor3D defender = Actor("Defender", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            defender.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombat3D encounter = new GameObject("Mode sync encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "enemyCommander", commander);
            Assert.IsTrue(encounter.Register(Member(commander, 1)));
            EncounterCombatant3D member = Member(defender, 0);
            const string guardMode = "projectile-guard";
            AIMode selected = ProjectileGuardMode(guardMode, 0.45f);
            AIMode other = ProjectileGuardMode("other", 0f);
            Set(member, "projectileGuardOrderModes", new[] { other, selected });
            Assert.IsTrue(encounter.Register(member));
            yield return new WaitForFixedUpdate();

            ActorRef defenderRef = defender.Actor;
            CombatStats combat = GameManager.Data.GetCombatStats(defenderRef.Hash);
            combat.guardStats = new GuardStats { guardDirection = GuardDirection.Front, slashCut = 0.5f };
            GameManager.Data.SetCombatStats(defenderRef.Hash, combat);
            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.DefendPoint,
                position: new Vector3(0f, 0f, 5f), surface: post));
            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.ModeSync, modeId: guardMode));
            yield return new WaitForFixedUpdate();

            FieldOrderReceipt pending = receipts.Find(receipt => receipt.Action == BroadcastAction.ModeSync && receipt.Recipient == defenderRef);
            Assert.That(pending.OrderId, Is.Positive);
            Assert.AreEqual(FieldOrderReceiptStatus.Pending, pending.Status);
            Assert.IsTrue(receipts.Exists(receipt => receipt.Action == BroadcastAction.DefendPoint && receipt.Status == FieldOrderReceiptStatus.Accepted));

            Set(member, "projectileGuardOrderModes", new[] { selected, other });
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(receipts.Exists(receipt => receipt.OrderId == pending.OrderId && receipt.Status == FieldOrderReceiptStatus.Accepted));
            Set(member, "projectileGuardOrderModes", new[] { other });
            Assert.IsFalse(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.ModeSync, modeId: guardMode));
            post.enabled = false;
            yield return new WaitForFixedUpdate();

            Assert.That(receipts.FindAll(receipt => receipt.OrderId == pending.OrderId && receipt.Status == FieldOrderReceiptStatus.Accepted),
                Has.Count.EqualTo(1));
            Vector3 facing = defender.Motor.Facing;
            SpawnGuardTestShot(knight, defender, facing * 2f, -facing);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(defenderRef.Hash).isGuarding);
        }

        private static AIMode ProjectileGuardMode(string id, float duration) => new AIMode
        {
            modeId = id,
            defaultActionIndex = 0,
            actionRules = System.Array.Empty<AIRule>(),
            actions = new[]
            {
                new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard, paramValue = duration },
            },
        };

        [UnityTest]
        public IEnumerator ReactiveProjectileGuard_DuringCancelableHandsOnlyAttack_PreservesThePrimaryAction()
        {
            const float guardDuration = 0.45f;
            Surface("Floor", Vector3.down * 0.25f, new Vector3(24f, 0.5f, 24f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(4f, 0.04f, 5f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D defender = Actor("Defender", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            defender.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombat3D encounter = new GameObject("Reactive guard encounter").AddComponent<EncounterCombat3D>();
            LayerMask sightObstructions = LayerMask.GetMask("Ground");
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", sightObstructions);
            EncounterCombatant3D member = Member(defender, 0);
            Set(member, "projectileGuardDuration", guardDuration);
            Assert.IsTrue(encounter.Register(member));
            yield return new WaitForFixedUpdate();

            AttackInfo attack = CreateMeleeAttack();
            attack.resources = ActionResources.Hands;
            attack.priority = 1;
            attack.cancelAfter = 0f;
            GameActionRuntime actions = GameManager.Actions;
            int hash = defender.Actor.Hash;
            Assert.IsTrue(actions.Execute3D(defender, attack, out long attackId));
            Assert.IsTrue(actions.IsPrimaryExecuting(hash));
            Assert.IsFalse(actions.IsMovementBlocked(hash));
            Assert.IsTrue(actions.Execution.TryGetInstance(attackId, out ActionExecution committed) && committed.canCancel);

            SpawnGuardTestShot(knight, defender, Vector3.forward * 2f, Vector3.back);
            Assert.IsTrue(GameManager.Projectiles3D.HasIncomingGuardableShot(defender, guardDuration));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(actions.Execution.TryGetInstance(attackId, out _));
            Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator ReactiveProjectileGuard_AuthoredDrillBoltUsesGuardedDamagePath()
        {
            const string boltPath = "Assets/MyAsset/Data/PLACEHOLDER_ReflectionDrillBolt3D.asset";
            AttackInfo bolt = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(boltPath);
            Assert.IsNotNull(bolt);
            Surface("Floor", Vector3.down * 0.25f, new Vector3(24f, 0.5f, 24f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 4f), CharacterBelong.Ally, CharacterFeature.Player);
            knight.transform.rotation = Quaternion.LookRotation(Vector3.back);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            CharacterActor3D defender = Actor("Defender", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            defender.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombat3D encounter = new GameObject("Reactive guard encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D member = Member(defender, 0);
            Set(member, "projectileGuardDuration", 0.45f);
            Assert.IsTrue(encounter.Register(member));
            yield return new WaitForFixedUpdate();

            int defenderHash = defender.Actor.Hash;
            int knightHash = knight.Actor.Hash;
            CombatStats knightCombat = GameManager.Data.GetCombatStats(knightHash);
            knightCombat.attack = new ElementalStatus { fire = 20 };
            GameManager.Data.SetCombatStats(knightHash, knightCombat);
            CombatStats defenderCombat = GameManager.Data.GetCombatStats(defenderHash);
            defenderCombat.guardStats = new GuardStats
            {
                guardDirection = GuardDirection.Front,
                fireCut = 0.5f,
            };
            GameManager.Data.SetCombatStats(defenderHash, defenderCombat);
            int fullHp = GameManager.Data.GetVitals(defenderHash).currentHp;
            DamageResult guardedHit = default;
            int hits = 0;
            void ObserveHit(DamageResult result, int attacker, int victim)
            {
                if (attacker != knightHash || victim != defenderHash) { return; }
                hits++;
                guardedHit = result;
            }

            GameManager.Events.OnDamageDealtEvent += ObserveHit;
            try
            {
                yield return CheckForeignProjectileDoesNotTriggerGuard(bolt, defender);

                ActorRef shooter = knight.Actor;
                ActorRef target = defender.Actor;
                ActionExecutionSystem execution = GameManager.Actions.Execution;
                Assert.IsTrue(GameManager.Actions.Execute3D(knight, bolt, target, out long attackId));
                Assert.IsTrue(execution.TryGetInstance(attackId, out ActionExecution accepted));
                Assert.AreEqual(shooter, accepted.ownerRef);
                Assert.AreEqual(target, accepted.targetRef);
                bool guardedBeforeImpact = false;
                for (int step = 0; step < 140 && hits == 0; step++)
                {
                    yield return new WaitForFixedUpdate();
                    guardedBeforeImpact |= hits == 0 && GameManager.Data.GetDefenseState(defenderHash).isGuarding;
                }

                Assert.IsTrue(guardedBeforeImpact);
                Assert.That(hits, Is.EqualTo(1));
                Assert.That(guardedHit.guardResult, Is.EqualTo(GuardResult.Guarded));
                Assert.AreEqual(attackId, guardedHit.actionInstanceId);
                Assert.AreEqual(shooter, guardedHit.attackerRef);
                Assert.AreEqual(target, guardedHit.defenderRef);
                Assert.That(GameManager.Data.GetVitals(defenderHash).currentHp, Is.LessThan(fullHp));
                Assert.That(Vector3.Dot(defender.Motor.Facing, Vector3.forward), Is.GreaterThan(0.999f));
                for (int step = 0; step < 30 && GameManager.Data.GetDefenseState(defenderHash).isGuarding; step++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsFalse(GameManager.Data.GetDefenseState(defenderHash).isGuarding);
            }
            finally { GameManager.Events.OnDamageDealtEvent -= ObserveHit; }
        }
        private IEnumerator CheckForeignProjectileDoesNotTriggerGuard(AttackInfo bolt, CharacterActor3D observer)
        {
            Scene remote = SceneManager.CreateScene("Foreign projectile world",
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            try
            {
                CharacterActor3D remoteShooter = Actor("Foreign archer", new Vector3(0f, 0.04f, 2f),
                    CharacterBelong.Ally, CharacterFeature.Player);
                SceneManager.MoveGameObjectToScene(remoteShooter.gameObject, remote);
                remoteShooter.transform.rotation = Quaternion.LookRotation(Vector3.back);
                remoteShooter.gameObject.layer = LayerMask.NameToLayer("Player");
                Assert.AreNotEqual(_room.GetPhysicsScene(), remote.GetPhysicsScene());
                Assert.IsTrue(GameManager.Actions.Execute3D(remoteShooter, bolt, out _));
                ProjectileManager3D projectiles = GameManager.Projectiles3D;
                for (int step = 0; step < 100 && projectiles.ActiveCount == 0; step++)
                {
                    yield return new WaitForFixedUpdate();
                }

                Assert.That(projectiles.ActiveCount, Is.EqualTo(1));
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(GameManager.Data.GetDefenseState(observer.Actor.Hash).isGuarding);
                Assert.IsFalse(projectiles.HasIncomingGuardableShot(observer, 0.45f));
                projectiles.ClearAll();
                yield return SceneManager.UnloadSceneAsync(remote);
            }
            finally
            {
                if (remote.isLoaded) { SceneManager.UnloadSceneAsync(remote); }
            }
        }
#endif

        [UnityTest]
        public IEnumerator IncomingShots_UseTheAuthoredHorizontalGuardArc()
        {
            CharacterActor3D knight = Actor("Shooter", Vector3.forward * 6f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D defender = Actor("Guard", Vector3.zero, CharacterBelong.Enemy, CharacterFeature.Minion);
            defender.gameObject.layer = LayerMask.NameToLayer("Enemy");
            yield return null;
            ProjectileManager3D shots = GameManager.Projectiles3D;
            foreach (var (width, incoming, expected) in new[] {
                (90f, 45f, true), (90f, 60f, false), (270f, 120f, true), (270f, 150f, false), (0f, 60f, true) })
            {
                CombatStats combat = GameManager.Data.GetCombatStats(defender.ObjectHash);
                combat.guardStats = new GuardStats
                { guardDirection = GuardDirection.Front, horizontalGuardAngle3D = width };
                GameManager.Data.SetCombatStats(defender.ObjectHash, combat);
                Vector3 heading = Quaternion.Euler(0f, incoming, 0f) * Vector3.forward;
                SpawnGuardTestShot(knight, defender, heading * 2f, -heading);
                Physics.SyncTransforms();
                Assert.AreEqual(expected, shots.HasIncomingGuardableShot(defender, 0.45f), $"Width {width}, source {incoming}");
                shots.ClearAll();
            }
        }

        [UnityTest]
        public IEnumerator IncomingShots_OffsetFlightUsesTheSameHeadingAsTheDirectGuard()
        {
            var source = Actor("Shooter", Vector3.forward * 6f, CharacterBelong.Ally, CharacterFeature.Player);
            var defender = Actor("Guard", Vector3.zero, CharacterBelong.Enemy, CharacterFeature.Minion);
            defender.gameObject.layer = LayerMask.NameToLayer("Enemy");
            yield return null;
            CombatStats stats = GameManager.Data.GetCombatStats(defender.ObjectHash);
            stats.guardStats = new GuardStats { guardDirection = GuardDirection.Front, horizontalGuardAngle3D = 60 };
            GameManager.Data.SetCombatStats(defender.ObjectHash, stats);
            SpawnGuardTestShot(source, defender, new Vector3(.3f, 0, .4f), Vector3.back);
            Physics.SyncTransforms();
            Assert.IsTrue(GameManager.Projectiles3D.HasIncomingGuardableShot(defender, .45f));
        }

        private void SpawnGuardTestShot(CharacterActor3D source, CharacterActor3D defender, Vector3 offset, Vector3 direction,
            LayerMask obstructionLayers = default)
        {
            AttackMotionData attack = new AttackMotionData
            {
                attackElement = Element.Slash, motionValue = 1f, guardDamage = 4f, feature = AttackFeature.JustGuardImmune,
            };
            AttackContext context = AttackContext.Capture(source.Actor, new ElementalStatus { slash = 10 }, 1f,
                GameManager.Data.GetFlags(source.Actor.Hash).Belong, null, targetRelations: AttackTargetRelation.All);
            AttackProfile3D shape = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile, projectileRadius = 0.1f, targetLayers = LayerMask.GetMask("Enemy"),
                obstructionLayers = obstructionLayers,
            };
            MagicDefinition magic = new MagicDefinition
            {
                magicType = MagicType.Attack,
                bulletProfile = new BulletProfile { moveType = BulletMoveType.Straight, speed = 8f, lifeTime = 2f },
            };
            Assert.IsTrue(GameManager.Projectiles3D.Spawn(_room, defender.Body.bounds.center + offset,
                direction, shape, magic, attack, context, defender.Actor));
        }

        [UnityTest]
        public IEnumerator EncounterEnemy_WhenFirstContactIsReported_ClimbsInclineAndHitsOnTheRaisedDeck()
        {
            const float deckHeight = 1f;
            const float rampThickness = 0.3f;
            Surface("Lower floor", new Vector3(0f, -0.25f, -3f), new Vector3(4f, 0.5f, 6.2f), Quaternion.identity);
            Vector3 rampSlope = new Vector3(0f, deckHeight, 4f);
            Quaternion rampRotation = Quaternion.LookRotation(rampSlope, Vector3.up);
            Vector3 rampCenter = rampSlope * 0.5f - rampRotation * Vector3.up * (rampThickness * 0.5f);
            BoxCollider ramp = Surface("Incline", rampCenter, new Vector3(4f, rampThickness, rampSlope.magnitude), rampRotation);
            BoxCollider deck = Surface("Raised deck", new Vector3(0f, deckHeight - 0.25f, 6.5f),
                new Vector3(4f, 0.5f, 5.1f), Quaternion.identity);
            BoxCollider cover = Surface("Cover", new Vector3(0f, 1.5f, 1.7f), new Vector3(4f, 3f, 0.25f), Quaternion.identity);

            Vector3 enemyStart = new Vector3(0f, 0.04f, -2.5f);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, deckHeight + 0.04f, 6.2f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D enemy = Actor("Enemy", enemyStart, CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            enemy.gameObject.layer = LayerMask.NameToLayer("Enemy");
            var encounter = new GameObject("Height and cover encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));

            EncounterCombatant3D member = enemy.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attack", CreateMeleeAttack());
            Set(member, "attackRange", 1.6f);
            Assert.IsTrue(encounter.Register(member));
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);

            int knightHash = knight.Actor.Hash;
            int fullHp = GameManager.Data.GetVitals(knightHash).currentHp;
            for (int step = 0; step < 12; step++) { yield return new WaitForFixedUpdate(); }
            Assert.That(enemy.Motor.FeetPosition.z, Is.EqualTo(enemyStart.z).Within(0.05f));
            Assert.AreEqual(fullHp, GameManager.Data.GetVitals(knightHash).currentHp);

            cover.enabled = false;
            encounter.ReportContact(enemy, knight);
            bool touchedRamp = false;
            for (int step = 0; step < 170 && GameManager.Data.GetVitals(knightHash).currentHp == fullHp; step++)
            {
                yield return new WaitForFixedUpdate();
                touchedRamp |= enemy.Motor.Ground.Surface == ramp;
            }

            Assert.IsTrue(touchedRamp, $"Enemy feet {enemy.Motor.FeetPosition}.");
            Assert.AreSame(deck, enemy.Motor.Ground.Surface);
            Assert.That(enemy.Motor.FeetPosition.y, Is.EqualTo(deckHeight).Within(0.11f));
            Assert.That(GameManager.Data.GetVitals(knightHash).currentHp, Is.LessThan(fullHp));
        }

        [UnityTest]
        public IEnumerator EncounterApproach_WithAllySighting_DetoursAroundSolidWallAndHits()
            => TraverseWall(closeShortRoute: false);

        [UnityTest]
        public IEnumerator EncounterApproach_WhenShortRouteCloses_ReplansAroundOtherSide()
            => TraverseWall(closeShortRoute: true);

        [UnityTest]
        public IEnumerator EncounterApproach_WhenSightIsLost_WalksToLastReportAndClearsAtArrival()
            => CheckLastReportApproach(restart: false, replaceTarget: false);

        [UnityTest]
        public IEnumerator EncounterApproach_WithAuthoredWaypoints_InvestigatesOnlyTheReportedPosition()
            => CheckLastReportApproach(restart: false, replaceTarget: false, withWaypoints: true);

        [UnityTest]
        public IEnumerator EncounterApproach_WhenEncounterRestarts_ClearsTheLastReport()
            => CheckLastReportApproach(restart: true, replaceTarget: false);

        [UnityTest]
        public IEnumerator EncounterApproach_WhenTargetGenerationChanges_ClearsTheLastReport()
            => CheckLastReportApproach(restart: false, replaceTarget: true);

        [UnityTest]
        public IEnumerator EncounterApproach_WhenUnrelatedMemberLeaves_KeepsWalkingToTheLastReport()
            => CheckLastReportApproach(restart: false, replaceTarget: false, removeUnrelated: true);

        private IEnumerator CheckLastReportApproach(bool restart, bool replaceTarget, bool removeUnrelated = false,
            bool withWaypoints = false)
        {
            Surface("Floor", new Vector3(0f, -0.25f, 3f), new Vector3(20f, 0.5f, 14f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 5f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(0f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D scout = Actor("Scout", new Vector3(1.5f, 0.04f, 4f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = scout.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombat3D battle = new GameObject("Last report encounter").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            Set(battle, "enemyCommander", fighter);
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            Set(battle, "sightRange", 4f);
            if (withWaypoints)
            {
                Set(battle, "approachGroundLayers", (LayerMask)LayerMask.GetMask("Ground"));
                Set(battle, "approachWaypoints", new[] { At("Approach waypoint", 2f * Vector3.forward) });
            }
            EncounterSession3D session = null;
            if (!replaceTarget)
            {
                session = battle.gameObject.AddComponent<EncounterSession3D>();
                ChallengeDefinition challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
                _assets.Add(challenge);
                challenge.SetForTest("last-report", "Last report", ChallengeType.TimeAttack, timeLimit: 10f);
                session.ConfigureForTest(knight, challenge, EncounterTraits.GroupBattle);
                Set(battle, "objective", session);
            }
            EncounterCombatant3D member = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attack", CreateMeleeAttack());
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.Register(Member(scout, 1)));
            EncounterCombatant3D unrelated = null;
            if (removeUnrelated)
            {
                unrelated = Member(Actor("Unrelated member", new Vector3(-7f, 0.04f, -2f),
                    CharacterBelong.Enemy, CharacterFeature.Minion), 2);
                Assert.IsTrue(battle.Register(unrelated));
            }
            if (session != null) { Assert.IsTrue(session.TryStartEncounter()); }
            battle.ReportContact(scout, knight);

            Physics.SyncTransforms();
            for (int step = 0; step < 8 && fighter.Motor.FeetPosition.z < 0.1f; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(fighter.Motor.FeetPosition.z, Is.InRange(0.1f, 0.8f));
            Vector3 reportedPosition = knight.Motor.FeetPosition;
            knight.transform.position = new Vector3(7f, 0.04f, 5f);
            Physics.SyncTransforms();
            var observation = (EncounterObservation3D)typeof(EncounterCombat3D)
                .GetField("_observation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(battle);
            Assert.IsTrue(observation.TryChooseSighting(fighter.Actor, knight.Actor, out EncounterSighting3D lastContact));
            Assert.That(lastContact.Position, Is.EqualTo(reportedPosition));
            Assert.That(lastContact.Observer, Is.EqualTo(scout.Actor));
            Assert.IsFalse(observation.CanSee(fighter.Actor, knight.Actor));
            float whenLost = fighter.Motor.FeetPosition.z;

            if (unrelated != null)
            {
                for (int step = 0; step < 3; step++) { yield return new WaitForFixedUpdate(); }
                Assert.That(fighter.Motor.FeetPosition.z, Is.GreaterThan(whenLost + 0.1f));
                battle.Unregister(unrelated);
            }

            if (restart)
            {
                session.AbortEncounter();
                Assert.IsTrue(session.TryStartEncounter());
            }
            if (replaceTarget)
            {
                ActorRef original = knight.Actor;
                knight.gameObject.SetActive(false);
                knight.gameObject.SetActive(true);
                Assert.That(knight.Actor, Is.Not.EqualTo(original));
            }
            if (restart || replaceTarget)
            {
                for (int step = 0; step < 8; step++) { yield return new WaitForFixedUpdate(); }
                Assert.That(battle.Drives(fighter), Is.True);
                Assert.That(fighter.Motor.FeetPosition.z, Is.EqualTo(whenLost).Within(0.02f));
                yield break;
            }

            for (int step = 0; step < 100 && fighter.Motor.FeetPosition.z < reportedPosition.z - 0.35f; step++)
            {
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(GameManager.Actions.Execution.GetPrimary(fighter.Actor.Hash, out _));
            }
            Assert.That(fighter.Motor.FeetPosition.z, Is.InRange(reportedPosition.z - 0.35f, reportedPosition.z));
            Assert.That(fighter.Motor.FeetPosition.x, Is.EqualTo(reportedPosition.x).Within(0.05f));
            for (int step = 0; step < 3; step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(observation.KnowsTarget(fighter.Actor, knight.Actor),
                "The contact should have been investigated at its reported position.");
            fighter.transform.position -= Vector3.forward;
            Physics.SyncTransforms();
            float afterArrival = fighter.Motor.FeetPosition.z;
            for (int step = 0; step < 8; step++) { yield return new WaitForFixedUpdate(); }
            Assert.That(fighter.Motor.FeetPosition.z, Is.EqualTo(afterArrival).Within(0.02f));
        }

        [UnityTest]
        public IEnumerator EncounterApproach_WithDistantVisibleTarget_UsesClearLongDirectFloor()
        {
            Surface("Long floor", new Vector3(0f, -0.25f, 0f), new Vector3(20f, 0.5f, 6f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(7.5f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-7.5f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = LayerMask.NameToLayer("Enemy");
            LayerMask ground = LayerMask.GetMask("Ground");
            EncounterCombat3D encounter = new GameObject("Long direct approach").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", ground);
            Set(encounter, "approachGroundLayers", ground);
            Set(encounter, "approachWaypoints", new[] { At("Rear waypoint", new Vector3(-8.5f, 0f, 0f)) });
            EncounterCombatant3D member = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attack", CreateMeleeAttack());
            Set(member, "attackRange", 1.6f);
            Assert.IsTrue(encounter.Register(member));
            encounter.ReportContact(fighter, knight);

            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            int knightHash = knight.Actor.Hash;
            int fullHp = GameManager.Data.GetVitals(knightHash).currentHp;
            for (int step = 0; step < 220 && GameManager.Data.GetVitals(knightHash).currentHp == fullHp; step++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(fighter.Motor.FeetPosition.x, Is.GreaterThan(5f));
            Assert.That(GameManager.Data.GetVitals(knightHash).currentHp, Is.LessThan(fullHp));
        }

        [UnityTest]
        public IEnumerator EncounterApproach_WhenWalkingDoesNotProgress_InvalidatesOldRouteAndResumesToSameTarget()
        {
            BoxCollider floor = Surface("Unchanged walkable floor", Vector3.down * 0.25f,
                new Vector3(8f, 0.5f, 14f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 4f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fighter = Actor("Fighter", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = LayerMask.NameToLayer("Enemy");
            yield return new WaitForFixedUpdate();
            fighter.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            Assert.AreSame(floor, fighter.Motor.Ground.Surface);

            var routes = new EncounterApproachRoutes3D();
            var participants = new List<ActorRef> { fighter.Actor, knight.Actor };
            var waypoints = new[] { At("Walkway", Vector3.forward * 2f) };
            LayerMask ground = LayerMask.GetMask("Ground");
            ActorRef target = knight.Actor;
            int tick = 0;
            bool Prepare(out EncounterApproachRoutes3D.Decision decision)
            {
                routes.BeginObservation(++tick, participants);
                var sighting = new EncounterSighting3D(fighter.Actor, target, tick,
                    knight.Motor.FeetPosition, knight.Body.bounds.center);
                return routes.TryPrepare(fighter, sighting, 1.6f, waypoints, null, ground, 0, out decision);
            }

            Vector3 initialFeet = fighter.Motor.FeetPosition;
            float beganAt = Time.fixedTime;
            ulong oldId = 0;
            EncounterApproachRoutes3D.Decision stalled = default;
            for (int step = 0; step < 60; step++)
            {
                Assert.IsTrue(Prepare(out EncounterApproachRoutes3D.Decision current));
                if (oldId == 0) { oldId = current.RouteId; }
                Assert.AreEqual(oldId, current.RouteId);
                if (!routes.TryFollow(fighter, target, current, false, ground, 0, out _, out _))
                {
                    stalled = current;
                    break;
                }

                // Floor and sight stay valid while the mover produces no horizontal progress.
                yield return new WaitForFixedUpdate();
                fighter.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                Assert.AreSame(floor, fighter.Motor.Ground.Surface);
                Assert.That((fighter.Motor.FeetPosition - initialFeet).sqrMagnitude, Is.LessThan(0.001f));
            }

            Assert.That(Time.fixedTime - beganAt, Is.GreaterThanOrEqualTo(0.45f));
            Assert.AreEqual(oldId, stalled.RouteId);
            Assert.IsFalse(routes.TryFollow(fighter, target, stalled, false, ground, 0, out _, out _));
            Assert.IsTrue(Prepare(out EncounterApproachRoutes3D.Decision replacement));
            Assert.AreNotEqual(oldId, replacement.RouteId);
            Assert.AreEqual(target, replacement.Target);

            for (int step = 0; step < 65 && (fighter.Motor.FeetPosition - knight.Motor.FeetPosition).sqrMagnitude > 2.25f; step++)
            {
                Assert.IsTrue(routes.TryFollow(fighter, target, replacement, false, ground, 0, out Vector3 move, out bool jump));
                Assert.IsFalse(jump);
                fighter.Motor.Simulate(move, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
                if ((fighter.Motor.FeetPosition - knight.Motor.FeetPosition).sqrMagnitude > 2.25f)
                {
                    Assert.IsTrue(Prepare(out replacement));
                }
            }
            Assert.That((fighter.Motor.FeetPosition - knight.Motor.FeetPosition).sqrMagnitude, Is.LessThanOrEqualTo(2.25f));
            Assert.AreSame(floor, fighter.Motor.Ground.Surface);
            Assert.AreEqual(target, knight.Actor);

            int fullHp = GameManager.Data.GetVitals(target.Hash).currentHp;
            Assert.IsTrue(GameManager.Actions.Execute3D(fighter, CreateMeleeAttack(), target, out _));
            for (int step = 0; step < 25 && GameManager.Data.GetVitals(target.Hash).currentHp == fullHp; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(GameManager.Data.GetVitals(target.Hash).currentHp, Is.LessThan(fullHp));
        }

        [UnityTest]
        public IEnumerator EncounterApproach_WhenObservationOrTargetChanges_RejectsOldRouteDecision()
        {
            Surface("Floor", new Vector3(0f, -0.25f, 0f), new Vector3(16f, 0.5f, 10f), Quaternion.identity);
            CharacterActor3D fighter = Actor("Fighter", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D first = Actor("First target", new Vector3(4f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D second = Actor("Second target", new Vector3(-4f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Summon);
            LayerMask ground = LayerMask.GetMask("Ground");
            Transform[] waypoints = { At("Waypoint", new Vector3(0f, 0f, 1f)) };
            Physics.SyncTransforms();
            for (int step = 0; step < 12 && !fighter.Motor.IsGrounded; step++)
            {
                yield return new WaitForFixedUpdate();
                fighter.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            }
            Assert.IsTrue(fighter.Motor.IsGrounded);

            List<ActorRef> participants = new() { fighter.Actor, first.Actor, second.Actor };
            EncounterApproachRoutes3D routes = new();
            routes.BeginObservation(1, participants);
            EncounterSighting3D oldSighting = new(fighter.Actor, first.Actor, 1, first.Motor.FeetPosition, first.Body.bounds.center);
            Assert.IsTrue(routes.TryPrepare(fighter, oldSighting, 1.6f, waypoints, null, ground, ground,
                out EncounterApproachRoutes3D.Decision firstRoute));
            Assert.AreEqual(fighter.Actor, firstRoute.Owner);
            Assert.AreEqual(first.Actor, firstRoute.Target);
            Assert.AreEqual(1L, firstRoute.ObservationTick);
            Assert.That(firstRoute.ArrivalPoint.x, Is.InRange(2.4f, 4f));
            Assert.That(firstRoute.TravelSeconds, Is.GreaterThan(0f));
            Assert.IsFalse(routes.TryFollow(second, first.Actor, firstRoute, false, ground, ground, out _, out _));
            Assert.IsFalse(routes.TryFollow(fighter, second.Actor, firstRoute, false, ground, ground, out _, out _));
            Assert.IsTrue(routes.TryFollow(fighter, first.Actor, firstRoute, false, ground, ground, out Vector3 east, out bool jumped));
            Assert.That(east.x, Is.GreaterThan(0.9f));
            Assert.IsFalse(jumped);

            routes.BeginObservation(2, participants);
            Assert.IsFalse(routes.TryFollow(fighter, first.Actor, firstRoute, false, ground, ground, out _, out _));
            Assert.IsFalse(routes.TryPrepare(fighter, oldSighting, 1.6f, waypoints, null, ground, ground, out _));
            first.transform.position += Vector3.right * 0.3f;
            Physics.SyncTransforms();
            EncounterSighting3D firstSighting = new(fighter.Actor, first.Actor, 2, first.Motor.FeetPosition, first.Body.bounds.center);
            EncounterSighting3D secondSighting = new(fighter.Actor, second.Actor, 2, second.Motor.FeetPosition, second.Body.bounds.center);
            Assert.IsTrue(routes.TryPrepare(fighter, firstSighting, 1.6f, waypoints, null, ground, ground,
                out EncounterApproachRoutes3D.Decision currentFirst));
            Assert.AreEqual(firstRoute.RouteId, currentFirst.RouteId);
            first.transform.position += Vector3.right * 0.1f;
            Physics.SyncTransforms();
            Assert.IsTrue(routes.TryFollow(fighter, first.Actor, currentFirst, false, ground, ground,
                out Vector3 following, out _));
            Assert.That(following.x, Is.GreaterThan(0.9f));
            first.transform.position += Vector3.right * 0.3f;
            Physics.SyncTransforms();
            Assert.IsFalse(routes.TryFollow(fighter, first.Actor, currentFirst, false, ground, ground, out _, out _));

            Assert.IsTrue(routes.TryPrepare(fighter, secondSighting, 1.6f, waypoints, null, ground, ground,
                out EncounterApproachRoutes3D.Decision currentSecond));
            Assert.AreNotEqual(currentFirst.RouteId, currentSecond.RouteId);
            Assert.IsFalse(routes.TryFollow(fighter, first.Actor, currentFirst, false, ground, ground, out _, out _));
            Assert.IsTrue(routes.TryFollow(fighter, second.Actor, currentSecond, false, ground, ground,
                out Vector3 west, out _));
            Assert.That(west.x, Is.LessThan(-0.9f));

            BoxCollider gate = Surface("Gate", new Vector3(-1.5f, 1f, 0f), new Vector3(0.5f, 2f, 2f), Quaternion.identity);
            Physics.SyncTransforms();
            Assert.IsFalse(routes.TryFollow(fighter, second.Actor, currentSecond, false, ground, ground, out _, out _));
            gate.enabled = false;
            Physics.SyncTransforms();
            Assert.IsTrue(routes.TryPrepare(fighter, secondSighting, 1.6f, waypoints, null, ground, ground,
                out EncounterApproachRoutes3D.Decision replanned));
            Assert.AreNotEqual(currentSecond.RouteId, replanned.RouteId);
            Assert.IsFalse(routes.TryFollow(fighter, second.Actor, currentSecond, false, ground, ground, out _, out _));

            second.gameObject.SetActive(false);
            second.gameObject.SetActive(true);
            Assert.AreNotEqual(replanned.Target, second.Actor);
            Assert.IsFalse(routes.TryFollow(fighter, replanned.Target, replanned, false, ground, ground, out _, out _));
        }

        [UnityTest]
        public IEnumerator EncounterTraversal_WithDirectedJump_CrossesGapAndHitsAfterLanding()
            => TraverseGap(canJump: true, blockLanding: false);

        [UnityTest]
        public IEnumerator EncounterTraversal_WithoutJumpCapability_WalksTheBridge()
            => TraverseGap(canJump: false, blockLanding: false);

        [UnityTest]
        public IEnumerator EncounterTraversal_WithBlockedLanding_WalksTheBridge()
            => TraverseGap(canJump: true, blockLanding: true);

        [UnityTest]
        public IEnumerator EncounterTraversal_WithAuthorizedDescent_LandsOnLowerBankAndHits()
            => TraverseDescent(maxDescent: 0.75f, blockLanding: false, expectCrossing: true);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenDropExceedsAuthoredDescent_StaysOnUpperBank()
            => TraverseDescent(maxDescent: 0.3f, blockLanding: false, expectCrossing: false);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenDescendingLandingIsBlocked_StaysOnUpperBank()
            => TraverseDescent(maxDescent: 0.75f, blockLanding: true, expectCrossing: false);

        public enum ShieldFocus { Ally, TurnsToFlanker, Timeout, Blocked }

        private static readonly ShieldFocus[] ShieldFocusCases =
            { ShieldFocus.Ally, ShieldFocus.TurnsToFlanker, ShieldFocus.Timeout, ShieldFocus.Blocked };

        [UnityTest]
        public IEnumerator ShieldFlank_AttacksFromSideOnlyWhileAllyHoldsAttention(
            [ValueSource(nameof(ShieldFocusCases))] ShieldFocus focus)
        {
            Surface("Floor", Vector3.down * 0.5f, new Vector3(15f, 1f, 15f), Quaternion.identity);
            CharacterActor3D shield = Actor("Shield", Vector3.up * 0.04f, CharacterBelong.Ally, CharacterFeature.Player);
            shield.gameObject.layer = LayerMask.NameToLayer("Player");
            shield.transform.rotation = Quaternion.LookRotation(Vector3.back);
            CharacterActor3D bait = Actor("Front", new Vector3(0f, 0.04f, -1.9f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D flanker = Actor("Side", new Vector3(1.2f, 0.04f, -2.6f), CharacterBelong.Enemy, CharacterFeature.Minion);
            flanker.Definition.perception = new PerceptionProfile(9f, 360f, 0f);
            if (focus == ShieldFocus.Blocked)
            {
                Surface("Side wall", new Vector3(1.65f, 1f, 0f), new Vector3(1.8f, 2f, 0.4f), Quaternion.identity);
            }
            EncounterCombat3D battle = new GameObject("Shield encounter").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", shield);
            Set(battle, "approachGroundLayers", (LayerMask)LayerMask.GetMask("Ground"));
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D member = flanker.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "flankSeconds", focus == ShieldFocus.Timeout ? 0.1f : 2f);
            Set(member, "attack", CreateMeleeAttack());
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.Register(Member(bait, 1)));
            CombatStats stats = GameManager.Data.GetCombatStats(shield.Actor.Hash);
            stats.guardStats = new GuardStats { guardDirection = GuardDirection.Front, horizontalGuardAngle3D = 160f };
            GameManager.Data.SetCombatStats(shield.Actor.Hash, stats);
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(shield.Actor.Hash, true, out _));
            Assert.IsTrue(battle.ReportContact(flanker, shield));
            for (int i = 0; i < 80; i++)
            {
                yield return new WaitForFixedUpdate();
                if (i == 4 && focus == ShieldFocus.TurnsToFlanker)
                {
                    shield.transform.rotation = Quaternion.LookRotation(Vector3.right + Vector3.back);
                }
                if (!GameManager.Actions.Execution.GetPrimary(flanker.Actor.Hash, out ActionExecution swing)) { continue; }
                Assert.AreEqual(shield.Actor, swing.targetRef);
                Vector3 offset = flanker.Motor.FeetPosition - shield.Motor.FeetPosition;
                Assert.AreEqual(focus != ShieldFocus.Ally,
                    GuardJudgmentLogic.CanGuardFrom3D(stats.guardStats, shield.transform.forward, offset), $"Attack from {offset}");
                yield break;
            }
            Assert.Fail("No shield attack");
        }

        [UnityTest]
        public IEnumerator EscortSearch_LostSight_ReturnsToMovingAlly() => CheckEscortSearch(false);

        [UnityTest]
        public IEnumerator EscortSearch_Footsteps_ReturnsToMovingAlly() => CheckEscortSearch(true);

        [UnityTest]
        public IEnumerator EscortSearch_ContinuousFootsteps_CannotRenewExpiredPursuit()
            => CheckEscortSearch(true, continuous: true);

        [UnityTest]
        public IEnumerator EscortSearch_SightOutranksCloserHearing()
            => CheckEscortSearch(true, otherWitness: true);

        private IEnumerator CheckEscortSearch(bool hearing, bool continuous = false, bool otherWitness = false)
        {
            Surface("Floor", Vector3.down * 0.5f, new Vector3(18f, 1f, 18f), Quaternion.identity);
            CharacterActor3D knight = Actor("Lost hostile", new Vector3(0f, 0.04f, 5f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D leader = Actor("Escort target", new Vector3(0f, 0.04f, -2f),
                CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D scout = Actor("Escort", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            EncounterCombat3D battle = new GameObject("Escort battle").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            Set(battle, "approachGroundLayers", (LayerMask)LayerMask.GetMask("Ground"));
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D member = scout.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "escortTarget", leader);
            Set(member, "searchSeconds", 0.5f);
            Set(member, "attack", CreateMeleeAttack());
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.Register(Member(leader, 1)));
            scout.Definition.perception = hearing ? new PerceptionProfile(0f, 0f, 9f) : new PerceptionProfile(9f, 360f, 0f);
            if (otherWitness) { leader.Definition.perception = new PerceptionProfile(12f, 360f, 0f); }
            knight.Motor.Simulate(Vector3.right, false, Time.fixedDeltaTime);
            yield return new WaitForFixedUpdate();
            if (otherWitness)
            {
                var observations = Field<EncounterObservation3D>(battle, "_observation");
                Assert.IsTrue(observations.TryChooseSighting(scout.Actor, knight.Actor, out var report));
                Assert.AreEqual(EncounterEvidence3D.Sight, report.Evidence);
                Assert.AreEqual(leader.Actor, report.Observer);
                yield break;
            }
            if (continuous)
            {
                for (int i = 0; i < 95; i++)
                {
                    knight.Motor.Simulate(i % 2 == 0 ? Vector3.left : Vector3.right, false, Time.fixedDeltaTime);
                    yield return new WaitForFixedUpdate();
                }
                Assert.LessOrEqual(Vector3.Distance(scout.Motor.FeetPosition, leader.Motor.FeetPosition), 1.65f);
                Assert.IsTrue(battle.TryGetManeuver(scout.Actor, out var holding));
                Assert.AreEqual(EncounterCombat3D.ManeuverKind.Escort, holding.kind);
                yield break;
            }
            scout.Definition.perception = default;
            knight.transform.position = Vector3.right * 7f;
            leader.transform.position = new Vector3(-1.5f, 0.04f, -3f);
            Physics.SyncTransforms();
            for (int i = 0; i < 12; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.Motor.FeetPosition.z, Is.GreaterThan(0.6f));
            Assert.That(Mathf.Abs(scout.Motor.FeetPosition.x), Is.LessThan(0.3f));
            Assert.IsTrue(battle.TryGetManeuver(scout.Actor, out var search));
            Assert.AreEqual(EncounterCombat3D.ManeuverKind.Search, search.kind);
            Assert.AreEqual(leader.Actor, search.ally);
            Assert.AreEqual(knight.Actor, search.report.Target);
            Assert.AreEqual(scout.Actor, search.report.Observer);
            Assert.AreEqual(hearing ? EncounterEvidence3D.Sound : EncounterEvidence3D.Sight, search.report.Evidence);
            Assert.AreEqual(search.report.Position, search.destination);
            Assert.Greater(search.deadline, Time.fixedTimeAsDouble);
            for (int i = 0; i < 90; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(battle.TryGetManeuver(scout.Actor, out var escort));
            Assert.AreEqual(EncounterCombat3D.ManeuverKind.Escort, escort.kind);
            Assert.AreEqual(search.report.ObservationTick, escort.report.ObservationTick);
            Assert.LessOrEqual(Vector3.Distance(scout.Motor.FeetPosition, leader.Motor.FeetPosition), 1.65f);
        }

        [UnityTest]
        public IEnumerator EscortRoute_DeadlineBeforeTakeoff_CancelsCrossing()
            => TraverseAscent(null, false, generate: true, returnAfter: 0.14f);

        [UnityTest]
        public IEnumerator EscortRoute_DeadlineInAir_LandsBeforeReturning()
            => TraverseAscent(null, true, generate: true, returnAfter: 0.52f);

        [UnityTest]
        public IEnumerator GeneratedLink_OverheadFloorMovesBeforeTakeoff_RechecksArc()
            => TraverseAscent(null, false, generate: true, lateCeiling: true);

        [UnityTest]
        public IEnumerator GeneratedLink_JumpsBetweenUnlinkedBanks()
            => TraverseAscent(null, true, generate: true);

        [UnityTest]
        public IEnumerator GeneratedLink_ClimbOnlyActorCanScaleHigherBank()
            => TraverseAscent(null, true, upperHeight: 1.7f, canUseJumpLinks: false, climb: true, generate: true);

        [UnityTest]
        public IEnumerator GeneratedLink_RespectsAuthoredHeightLimit()
            => TraverseAscent(0.1f, false, generate: true);

        [UnityTest]
        public IEnumerator GeneratedLink_DoesNotGrantJumpAbility()
            => TraverseAscent(null, false, canUseJumpLinks: false, generate: true);

        [UnityTest]
        public IEnumerator GeneratedLink_RejectsObstructedArc()
            => TraverseAscent(null, false, rimIntersectsArc: true, generate: true);

        [UnityTest]
        public IEnumerator EncounterClimb_WithoutJump_ReachesHighLedgeBeforeAttacking()
            => TraverseAscent(2f, true, upperHeight: 1.7f, canUseJumpLinks: false, climb: true);

        [UnityTest]
        public IEnumerator EncounterClimb_JumperCannotUseClimbOnlyLink()
            => TraverseAscent(2f, false, jumpHeight: 2.6f, climb: true, climbSpeed: 0f);

        [UnityTest]
        public IEnumerator EncounterClimb_RejectsBlockedHeadroom()
            => TraverseAscent(2f, false, upperHeight: 1.7f, climb: true, ceiling: true);

        [UnityTest]
        public IEnumerator EncounterClimb_WhenLedgeDisappears_FallsBackToTheLowerFloor()
            => TraverseAscent(2f, false, upperHeight: 1.7f, climb: true, disableSupportDuringFlight: true);

        [UnityTest]
        public IEnumerator EncounterTraversal_WithAuthorizedAscent_LandsOnUpperBankAndHits()
            => TraverseAscent(maxAscent: 0.75f, expectCrossing: true);

        [UnityTest]
        public IEnumerator EncounterTraversal_WithoutAuthoredAscent_StaysOnLowerBank()
            => TraverseAscent(maxAscent: null, expectCrossing: false);

        [UnityTest]
        public IEnumerator EncounterTraversal_WithoutAuthoredAscent_CrossesRiseWithinFloorTolerance()
            => TraverseAscent(maxAscent: null, expectCrossing: true, upperHeight: 0.1875f);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenRiseExceedsAuthoredAscent_StaysOnLowerBank()
            => TraverseAscent(maxAscent: 0.3f, expectCrossing: false);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenRiseExceedsMotorJumpHeight_StaysOnLowerBank()
            => TraverseAscent(maxAscent: 0.75f, expectCrossing: false, jumpHeight: 0.5f);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenUpperRimIntersectsTheArc_StaysOnLowerBank()
            => TraverseAscent(maxAscent: 0.75f, expectCrossing: false, rimIntersectsArc: true);

        [UnityTest]
        public IEnumerator EncounterTraversal_WithoutJumpCapability_StaysOnLowerBankDespiteReachableAscent()
            => TraverseAscent(maxAscent: 0.75f, expectCrossing: false, canUseJumpLinks: false);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenAuthoredUpperSupportIsDisabled_RejectsEquivalentFloor()
            => TraverseAscent(maxAscent: 0.75f, expectCrossing: false, disableAuthoredSupport: true);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenUpperSupportDisappearsInFlight_StopsSteeringAndLandsBelow()
            => TraverseAscent(maxAscent: 0.75f, expectCrossing: false, disableSupportDuringFlight: true);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenUpperSupportDisappearsInFlight_ReplansViaRampAndHits()
        {
            const float rise = 0.625f;
            BoxCollider lowerBank = Surface("Lower bank", new Vector3(-2.75f, -0.25f, 0f),
                new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            BoxCollider landingPad = Surface("Removable upper landing", new Vector3(1.425f, rise - 0.25f, 0f),
                new Vector3(1.35f, 0.5f, 1.4f), Quaternion.identity);
            BoxCollider upperBank = Surface("Far bank", new Vector3(3.425f, rise - 0.25f, 0f),
                new Vector3(2.65f, 0.5f, 8f), Quaternion.identity);
            Transform takeoff = At("Takeoff", new Vector3(-1.25f, 0f, 0f));
            Transform landing = At("Landing", new Vector3(1.25f, rise, 0f));
            Transform rampStart = At("Ramp base", new Vector3(-1.25f, 0f, 2.5f));
            Transform rampEnd = At("Ramp crest", new Vector3(2.15f, rise, 2.5f));
            Vector3 incline = rampEnd.position - rampStart.position;
            Quaternion rampRotation = Quaternion.LookRotation(incline);
            const float thickness = 0.3f;
            Vector3 rampCenter = (rampStart.position + rampEnd.position) * 0.5f
                - rampRotation * Vector3.up * (thickness * 0.5f);
            BoxCollider ramp = Surface("Walking ramp", rampCenter, new Vector3(1.6f, thickness, incline.magnitude), rampRotation);

            CharacterActor3D knight = Actor("Knight", new Vector3(3.45f, rise + 0.04f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-3.45f, 0.04f, 0f),
                CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = LayerMask.NameToLayer("Enemy");
            Set(fighter.Motor, "moveSpeed", 6f);
            LayerMask ground = LayerMask.GetMask("Ground");
            EncounterCombat3D encounter = new GameObject("Replanning encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", (LayerMask)0);
            Set(encounter, "approachGroundLayers", ground);
            Transform rampQuarter = At("Ramp quarter", rampStart.position + incline * 0.25f);
            Transform rampMiddle = At("Ramp middle", rampStart.position + incline * 0.5f);
            Transform rampThreeQuarters = At("Ramp three quarters", rampStart.position + incline * 0.75f);
            Set(encounter, "approachWaypoints", new[]
            {
                takeoff, landing, rampStart, rampQuarter, rampMiddle, rampThreeQuarters, rampEnd,
            });
            Set(encounter, "approachJumpLinks", new[] { new EncounterJumpLink3D(takeoff, landing, landingPad, maxAscent: 0.75f) });
            EncounterCombatant3D member = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attack", CreateMeleeAttack());
            Set(member, "attackRange", 1.6f);
            Set(member, "canUseJumpLinks", true);
            Assert.IsTrue(encounter.Register(member));
            encounter.ReportContact(fighter, knight);
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);

            int fullHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            int KnightHp() => GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            for (int step = 0; step < 100 && (fighter.Motor.IsGrounded || fighter.Motor.FeetPosition.y <= 0.2f); step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsFalse(fighter.Motor.IsGrounded);
            Assert.That(fighter.Motor.FeetPosition.y, Is.GreaterThan(0.2f));
            Assert.That(Mathf.Abs(fighter.Motor.FeetPosition.z), Is.LessThan(0.25f));
            Assert.That(fighter.Motor.FeetPosition.x, Is.LessThan(-0.75f));
            landingPad.enabled = false;

            bool returnedBelow = false;
            bool walkedRamp = false;
            bool reachedUpperBank = false;
            for (int step = 0; step < 220 && KnightHp() == fullHp; step++)
            {
                yield return new WaitForFixedUpdate();
                Collider support = fighter.Motor.Ground.Surface;
                returnedBelow |= support == lowerBank;
                walkedRamp |= returnedBelow && support == ramp;
                reachedUpperBank |= walkedRamp && support == upperBank;
                if (!reachedUpperBank) { Assert.AreEqual(fullHp, KnightHp()); }
            }
            Assert.IsTrue(returnedBelow);
            Assert.IsTrue(walkedRamp, $"Fighter feet {fighter.Motor.FeetPosition}.");
            Assert.IsTrue(reachedUpperBank);
            Assert.That(KnightHp(), Is.LessThan(fullHp));
        }

        [UnityTest]
        public IEnumerator EncounterApproach_OnlyChecksUnmaskedLayerForTheAuthoredLandingSurface()
        {
            const float upperHeight = 0.625f;
            Surface("Lower bank", new Vector3(-2.75f, -0.25f, 0f), new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            BoxCollider upperBank = Surface("Upper bank", new Vector3(2.75f, upperHeight - 0.25f, 0f),
                new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            Surface("Overhead floor", new Vector3(-0.2f, 2.4f, 0f), new Vector3(0.4f, 0.4f, 1f), Quaternion.identity);
            Transform takeoff = At("Lower takeoff", new Vector3(-1.25f, 0f, 0f));
            Transform landing = At("Upper landing", new Vector3(1.25f, upperHeight, 0f));
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-3.45f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D knight = Actor("Knight", new Vector3(3.45f, upperHeight + 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            Set(fighter.Motor, "moveSpeed", 6f);
            Physics.SyncTransforms();
            for (int step = 0; step < 12 && !fighter.Motor.IsGrounded; step++)
            {
                yield return new WaitForFixedUpdate();
                fighter.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            }
            Assert.IsTrue(fighter.Motor.IsGrounded);

            LayerMask ground = LayerMask.GetMask("Ground");
            Transform[] waypoints = { takeoff, landing };
            EncounterJumpLink3D[] links = { new(takeoff, landing, upperBank, maxAscent: 0.75f) };
            EncounterSighting3D sighting = new(fighter.Actor, knight.Actor, 1, knight.Motor.FeetPosition, knight.Body.bounds.center);
            EncounterApproachRoutes3D routes = new();
            routes.BeginObservation(1, new List<ActorRef> { fighter.Actor, knight.Actor });
            Assert.IsTrue(routes.TryPrepare(fighter, sighting, 1.6f, waypoints, links, ground, 0, out _));

            routes.Remove(fighter.Actor);
            Assert.IsFalse(routes.TryPrepare(fighter, sighting, 1.6f, waypoints, links, ground, ground, out _));
        }

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenSessionEndsInFlight_LandsWithoutAttack()
            => TraverseGap(canJump: true, blockLanding: false, transition: FlightTransition.CompleteSession);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenSessionEndsAfterCombatantIsDisabled_ActorStillLands()
            => TraverseGap(canJump: true, blockLanding: false, transition: FlightTransition.CompleteAfterMemberDisabled);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenControllerIsDisabledInFlight_ActorStillLands()
            => TraverseGap(canJump: true, blockLanding: false, transition: FlightTransition.DisableController);

        [UnityTest]
        public IEnumerator EncounterTraversal_WhenControllerIsDestroyedInFlight_ActorStillLands()
            => TraverseGap(canJump: true, blockLanding: false, transition: FlightTransition.DestroyController);

        [UnityTest]
        public IEnumerator DefendPoint_WhenTheActiveFloorNoLongerSupportsThePoint_ReleasesTheOrder()
        {
            BoxCollider floor = Surface("Defense floor", Vector3.down * 0.5f,
                new Vector3(8f, 1f, 8f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D defender = Actor("Defender", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Summon);
            EncounterCombat3D encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Assert.IsTrue(encounter.Register(Member(defender, 0)));
            yield return new WaitForFixedUpdate();

            List<FieldOrderReceipt> receipts = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipt =>
            {
                if (receipt.Action == BroadcastAction.DefendPoint) { receipts.Add(receipt); }
            });
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DefendPoint, position: Vector3.right * 3f, surface: floor));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(BroadcastAction.DefendPoint, encounter.ActiveOrder);
            Assert.AreEqual(1, encounter.AssignedOrderCount);
            Assert.That(receipts.ConvertAll(receipt => receipt.Status), Is.EqualTo(new[] { FieldOrderReceiptStatus.Accepted }));

            floor.size = new Vector3(2f, 1f, 8f);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(floor.enabled && floor.gameObject.activeInHierarchy);

            Assert.IsNull(encounter.ActiveOrder);
            Assert.AreEqual(0, encounter.AssignedOrderCount);
            Assert.That(receipts.ConvertAll(receipt => (receipt.Recipient, receipt.Status)), Is.EqualTo(new[]
            {
                (defender.Actor, FieldOrderReceiptStatus.Accepted), (defender.Actor, FieldOrderReceiptStatus.Failed),
            }));
        }

        private IEnumerator TraverseDescent(float maxDescent, bool blockLanding, bool expectCrossing)
        {
            const float upperHeight = 0.625f;
            BoxCollider upperBank = Surface("Upper bank", new Vector3(-2.75f, upperHeight - 0.25f, 0f),
                new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            BoxCollider lowerBank = Surface("Lower bank", new Vector3(2.75f, -0.25f, 0f),
                new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            if (blockLanding)
            {
                Surface("Blocked landing", new Vector3(1.25f, 1.8f, 0f), new Vector3(0.55f, 0.6f, 0.9f), Quaternion.identity);
            }
            Transform takeoff = At("Upper takeoff", new Vector3(-1.25f, upperHeight, 0f));
            Transform landing = At("Lower landing", new Vector3(1.25f, 0f, 0f));
            CharacterActor3D knight = Actor("Knight", new Vector3(3.45f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-3.45f, upperHeight + 0.04f, 0f),
                CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = LayerMask.NameToLayer("Enemy");
            LayerMask ground = LayerMask.GetMask("Ground");
            EncounterCombat3D encounter = new GameObject("Descending link encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", ground);
            Set(encounter, "approachGroundLayers", ground);
            Set(encounter, "approachWaypoints", new[] { takeoff, landing });
            Set(encounter, "approachJumpLinks", new[] { new EncounterJumpLink3D(takeoff, landing, lowerBank, maxDescent) });
            EncounterCombatant3D member = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attack", CreateMeleeAttack());
            Set(member, "attackRange", 1.6f);
            Set(member, "canUseJumpLinks", true);
            Assert.IsTrue(encounter.Register(member));
            encounter.ReportContact(fighter, knight);
            Physics.SyncTransforms();
            PhysicsScene world = _room.GetPhysicsScene();
            world.Simulate(Time.fixedDeltaTime);
            Assert.IsFalse(world.Raycast(Vector3.up * 2f, Vector3.down, out _, 3f, ground, QueryTriggerInteraction.Ignore));

            int knightHash = knight.Actor.Hash;
            int fullHp = GameManager.Data.GetVitals(knightHash).currentHp;
            bool crossedGap = false;
            bool reachedLowerBank = false;
            int stepLimit = expectCrossing ? 180 : 100;
            for (int step = 0; step < stepLimit && GameManager.Data.GetVitals(knightHash).currentHp == fullHp; step++)
            {
                yield return new WaitForFixedUpdate();
                crossedGap |= Mathf.Abs(fighter.Motor.FeetPosition.x) < 0.5f && !fighter.Motor.IsGrounded;
                reachedLowerBank |= fighter.Motor.Ground.Surface == lowerBank;
                if (!reachedLowerBank) { Assert.AreEqual(fullHp, GameManager.Data.GetVitals(knightHash).currentHp); }
            }

            Assert.AreEqual(expectCrossing, crossedGap, $"Fighter feet {fighter.Motor.FeetPosition}.");
            Assert.AreEqual(expectCrossing, reachedLowerBank, $"Fighter feet {fighter.Motor.FeetPosition}.");
            if (expectCrossing)
            {
                Assert.AreSame(lowerBank, fighter.Motor.Ground.Surface);
                Assert.That(GameManager.Data.GetVitals(knightHash).currentHp, Is.LessThan(fullHp));
            }
            else
            {
                Assert.AreSame(upperBank, fighter.Motor.Ground.Surface);
                Assert.AreEqual(fullHp, GameManager.Data.GetVitals(knightHash).currentHp);
            }
        }

        private IEnumerator TraverseAscent(float? maxAscent, bool expectCrossing, float jumpHeight = 1.15f,
            bool rimIntersectsArc = false, float upperHeight = 0.625f, bool canUseJumpLinks = true,
            bool disableAuthoredSupport = false, bool disableSupportDuringFlight = false,
            bool climb = false, float climbSpeed = 3f, bool ceiling = false, bool generate = false, float returnAfter = 0f,
            bool lateCeiling = false)
        {
            const float lowerEdge = -0.75f;
            const float upperEnd = 4.75f;
            float upperEdge = rimIntersectsArc || climb ? -0.65f : 0.75f;
            BoxCollider lowerBank = Surface("Lower bank", new Vector3(-2.75f, -0.25f, 0f),
                new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            BoxCollider upperBank = Surface("Upper bank", new Vector3((upperEdge + upperEnd) * 0.5f, upperHeight - 0.25f, 0f),
                new Vector3(upperEnd - upperEdge, 0.5f, 8f), Quaternion.identity);
            BoxCollider linkedSupport = upperBank;
            if (disableAuthoredSupport)
            {
                linkedSupport = Surface("Disabled authored support", upperBank.transform.position,
                    upperBank.size, Quaternion.identity);
                linkedSupport.enabled = false;
            }
            float takeoffX = rimIntersectsArc ? -1.05f : -1.25f;
            Transform takeoff = At("Lower takeoff", new Vector3(takeoffX, 0f, 0f));
            Transform landing = At("Upper landing", new Vector3(climb ? -0.15f : 1.25f, upperHeight, 0f));
            if (ceiling) { Surface("Overhang", new Vector3(-1.25f, 2.1f, 0f), Vector3.one * 0.25f, Quaternion.identity); }
            CharacterActor3D knight = Actor("Knight", new Vector3(3.45f, upperHeight + 0.04f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-3.45f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = LayerMask.NameToLayer("Enemy");
            Set(fighter.Motor, "moveSpeed", 6f);
            Set(fighter.Motor, "jumpHeight", jumpHeight);
            if (climb) { Set(fighter.Motor, "climbSpeed", climbSpeed); }
            LayerMask ground = LayerMask.GetMask("Ground");
            EncounterCombat3D encounter = new GameObject("Ascending link encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", (LayerMask)0);
            Set(encounter, "approachGroundLayers", ground);
            Set(encounter, "approachWaypoints", new[] { takeoff, landing });
            EncounterJumpLink3D link = maxAscent.HasValue
                ? new EncounterJumpLink3D(takeoff, landing, linkedSupport, maxAscent: maxAscent.Value, climbOnly: climb)
                : new EncounterJumpLink3D(takeoff, landing, linkedSupport);
            Set(encounter, "generateTraversalLinks", generate);
            if (!generate || maxAscent.HasValue) { Set(encounter, "approachJumpLinks", new[] { link }); }
            EncounterCombatant3D member = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            CharacterActor3D leader = null;
            if (returnAfter > 0f)
            {
                leader = Actor("Escort target", new Vector3(-3.5f, 0.04f, 1.2f), CharacterBelong.Enemy, CharacterFeature.Minion);
                Assert.IsTrue(encounter.Register(Member(leader, 1)));
                Set(member, "escortTarget", leader);
                Set(member, "searchSeconds", returnAfter);
            }
            Set(member, "attack", CreateMeleeAttack());
            Set(member, "attackRange", 1.6f);
            Set(member, "canUseJumpLinks", canUseJumpLinks);
            Assert.IsTrue(encounter.Register(member));
            encounter.ReportContact(fighter, knight);
            Physics.SyncTransforms();
            PhysicsScene world = _room.GetPhysicsScene();
            world.Simulate(Time.fixedDeltaTime);
            Vector3 gap = new Vector3((lowerEdge + upperEdge) * 0.5f, 2f, 0f);
            Assert.IsFalse(world.Raycast(gap, Vector3.down, out _, 3f, ground, QueryTriggerInteraction.Ignore));

            Assert.IsTrue(world.Raycast(landing.position + Vector3.up, Vector3.down,
                out RaycastHit landingSupport, 2f, ground, QueryTriggerInteraction.Ignore));
            Assert.AreSame(upperBank, landingSupport.collider);

            int knightHash = knight.Actor.Hash;
            int fullHp = GameManager.Data.GetVitals(knightHash).currentHp;
            bool jumped = false;
            bool reachedUpperBank = false;
            bool removedSupport = false;
            float lastSupportedX = 0f;
            float farthest = fighter.Motor.FeetPosition.x;
            for (int step = 0; step < (leader == null ? 125 : 160) && GameManager.Data.GetVitals(knightHash).currentHp == fullHp; step++)
            {
                yield return new WaitForFixedUpdate();
                farthest = Mathf.Max(farthest, fighter.Motor.FeetPosition.x);
                if (lateCeiling && step == 6)
                {
                    Assert.Greater(farthest, -3.3f);
                    Surface("Moving floor", Vector3.up * 2.1f, new Vector3(0.6f, 0.3f, 1.2f), Quaternion.identity);
                    Physics.SyncTransforms();
                }
                if (climb && !removedSupport && fighter.Motor.FeetPosition.y > 0.2f
                    && fighter.Motor.FeetPosition.y < upperHeight - 0.1f)
                {
                    Assert.Less(fighter.Motor.FeetPosition.x, lowerEdge);
                    Assert.LessOrEqual(fighter.Motor.Velocity.y, climbSpeed + 0.01f);
                }
                jumped |= !fighter.Motor.IsGrounded && fighter.Motor.FeetPosition.y > 0.2f;
                if (disableSupportDuringFlight && jumped && !removedSupport)
                {
                    lastSupportedX = fighter.Motor.FeetPosition.x;
                    Assert.Less(lastSupportedX, lowerEdge);
                    upperBank.enabled = false;
                    removedSupport = true;
                }
                else if (removedSupport && !fighter.Motor.IsGrounded)
                {
                    Assert.That(fighter.Motor.FeetPosition.x, Is.EqualTo(lastSupportedX).Within(0.01f));
                }
                reachedUpperBank |= fighter.Motor.Ground.Surface == upperBank;
                if (!reachedUpperBank) { Assert.AreEqual(fullHp, GameManager.Data.GetVitals(knightHash).currentHp); }
            }

            Assert.AreEqual(disableSupportDuringFlight, removedSupport);
            if (leader != null)
            {
                Assert.Greater(farthest, -3.1f);
                Assert.AreEqual(expectCrossing, jumped);
                Assert.AreEqual(expectCrossing, reachedUpperBank);
                Assert.AreSame(lowerBank, fighter.Motor.Ground.Surface);
                Assert.LessOrEqual(Vector3.Distance(leader.Motor.FeetPosition, fighter.Motor.FeetPosition), 1.65f);
                Assert.AreEqual(fullHp, GameManager.Data.GetVitals(knightHash).currentHp);
                yield break;
            }
            Assert.AreEqual(expectCrossing || disableSupportDuringFlight, jumped, $"Fighter feet {fighter.Motor.FeetPosition}.");
            Assert.AreEqual(expectCrossing, reachedUpperBank, $"Fighter feet {fighter.Motor.FeetPosition}.");
            Assert.AreSame(expectCrossing ? upperBank : lowerBank, fighter.Motor.Ground.Surface);
            Assert.AreEqual(expectCrossing, GameManager.Data.GetVitals(knightHash).currentHp < fullHp);
        }

        private IEnumerator TraverseGap(bool canJump, bool blockLanding, FlightTransition transition = FlightTransition.None)
        {
            Surface("Near bank", new Vector3(-2.75f, -0.25f, 0f), new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            BoxCollider farBank = Surface("Far bank", new Vector3(2.75f, -0.25f, 0f), new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            BoxCollider bridge = Surface("Walking bridge", new Vector3(0f, -0.25f, 2.25f), new Vector3(2.5f, 0.5f, 1.25f), Quaternion.identity);
            BoxCollider landingObstruction = Surface("Landing obstruction", new Vector3(1.25f, 2f, 0f),
                new Vector3(0.55f, 0.95f, 0.9f), Quaternion.identity);
            landingObstruction.enabled = blockLanding;
            Transform takeoff = At("Takeoff", new Vector3(-1.25f, 0f, 0f));
            Transform landing = At("Landing", new Vector3(1.25f, 0f, 0f));
            Transform nearBridge = At("Bridge entry", new Vector3(-1.25f, 0f, 2.25f));
            Transform farBridge = At("Bridge exit", new Vector3(1.25f, 0f, 2.25f));
            CharacterActor3D knight = Actor("Knight", new Vector3(3.45f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-3.45f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = LayerMask.NameToLayer("Enemy");
            LayerMask ground = LayerMask.GetMask("Ground");
            EncounterCombat3D encounter = new GameObject("Gap encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", ground);
            Set(encounter, "approachGroundLayers", ground);
            Set(encounter, "approachWaypoints", new[] { takeoff, landing, nearBridge, farBridge });
            Set(encounter, "approachJumpLinks", new[] { new EncounterJumpLink3D(takeoff, landing, farBank) });
            EncounterSession3D session = null;
            if (transition is FlightTransition.CompleteSession or FlightTransition.CompleteAfterMemberDisabled)
            {
                ChallengeDefinition challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
                _assets.Add(challenge);
                session = encounter.gameObject.AddComponent<EncounterSession3D>();
                session.ConfigureForTest(knight, challenge, EncounterTraits.GroupBattle);
                Set(encounter, "objective", session);
                Assert.IsTrue(session.TryStartEncounter());
            }
            EncounterCombatant3D member = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attack", CreateMeleeAttack());
            Set(member, "attackRange", 1.6f);
            Set(member, "canUseJumpLinks", canJump);
            Assert.IsTrue(encounter.Register(member));
            encounter.ReportContact(fighter, knight);
            Physics.SyncTransforms();
            PhysicsScene world = _room.GetPhysicsScene();
            world.Simulate(Time.fixedDeltaTime);
            Assert.IsFalse(world.Raycast(Vector3.up, Vector3.down, out _, 3f, ground, QueryTriggerInteraction.Ignore));

            int knightHash = knight.Actor.Hash;
            int fullHp = GameManager.Data.GetVitals(knightHash).currentHp;
            bool sawJump = false;
            bool sawBridge = false;
            bool sawFarBank = false;
            bool transitionStarted = false;
            for (int step = 0; step < 240 && GameManager.Data.GetVitals(knightHash).currentHp == fullHp; step++)
            {
                yield return new WaitForFixedUpdate();
                Vector3 feet = fighter.Motor.FeetPosition;
                sawJump |= Mathf.Abs(feet.x) < 0.5f && Mathf.Abs(feet.z) < 0.4f && feet.y > 0.35f && !fighter.Motor.IsGrounded;
                if (sawJump && !transitionStarted && transition != FlightTransition.None)
                {
                    transitionStarted = true;
                    switch (transition)
                    {
                        case FlightTransition.CompleteAfterMemberDisabled:
                            member.enabled = false;
                            session.CompleteEncounter();
                            break;
                        case FlightTransition.CompleteSession:
                            session.CompleteEncounter();
                            break;
                        case FlightTransition.DisableController:
                            encounter.enabled = false;
                            break;
                        case FlightTransition.DestroyController:
                            Object.Destroy(encounter.gameObject);
                            break;
                    }
                }
                sawBridge |= Mathf.Abs(feet.x) < 0.5f && fighter.Motor.Ground.Surface == bridge;
                sawFarBank |= fighter.Motor.Ground.Surface == farBank;
                if (!sawFarBank) { Assert.AreEqual(fullHp, GameManager.Data.GetVitals(knightHash).currentHp); }
                if (transitionStarted && sawFarBank) { break; }
            }

            bool expectsJump = canJump && !blockLanding;
            Assert.AreEqual(expectsJump, sawJump, $"Fighter feet {fighter.Motor.FeetPosition}.");
            Assert.AreEqual(!expectsJump, sawBridge, $"Fighter feet {fighter.Motor.FeetPosition}.");
            Assert.IsTrue(sawFarBank, $"Fighter feet {fighter.Motor.FeetPosition}.");
            if (transition != FlightTransition.None)
            {
                Assert.IsTrue(transitionStarted);
                if (session != null) { Assert.AreEqual(ChallengeState.Completed, session.Result.state); }
                if (transition == FlightTransition.DestroyController) { Assert.IsTrue(encounter == null); }
                else { Assert.IsFalse(encounter.Drives(fighter)); }
                Vector3 landed = fighter.Motor.FeetPosition;
                for (int step = 0; step < 25; step++) { yield return new WaitForFixedUpdate(); }
                Assert.AreEqual(fullHp, GameManager.Data.GetVitals(knightHash).currentHp);
                Assert.That(Vector3.Distance(fighter.Motor.FeetPosition, landed), Is.LessThan(0.06f));
            }
            else { Assert.That(GameManager.Data.GetVitals(knightHash).currentHp, Is.LessThan(fullHp)); }
        }

        private IEnumerator TraverseWall(bool closeShortRoute)
        {
            Surface("Floor", new Vector3(0f, -0.25f, 0f), new Vector3(12f, 0.5f, 12f), Quaternion.identity);
            BoxCollider wall = Surface("Solid cover", new Vector3(0f, 1.5f, 0f), new Vector3(3f, 3f, 0.5f), Quaternion.identity);
            BoxCollider gate = Surface("Short route gate", new Vector3(-3.5f, 1.5f, 0f), new Vector3(4f, 3f, 0.5f), Quaternion.identity);
            gate.enabled = false;
            Vector3 start = new Vector3(0f, 0.04f, -3.8f);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 3.8f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fighter = Actor("Fighter", start, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D scout = Actor("Scout", new Vector3(3.5f, 0.04f, 2f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            fighter.gameObject.layer = LayerMask.NameToLayer("Enemy");
            scout.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombatant3D scoutMember = Member(scout, 0);
            scoutMember.enabled = false;
            LayerMask ground = LayerMask.GetMask("Ground");
            EncounterCombat3D encounter = new GameObject("Combat approach").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", ground);
            Set(encounter, "approachGroundLayers", ground);
            Set(encounter, "approachWaypoints", new[]
            {
                At("Long detour near", new Vector3(2.9f, 0f, -1.2f)),
                At("Long detour far", new Vector3(2.9f, 0f, 1.2f)),
                At("Short detour near", new Vector3(-2.15f, 0f, -1.2f)),
                At("Short detour far", new Vector3(-2.15f, 0f, 1.2f)),
            });
            EncounterCombatant3D fighterMember = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            Set(fighterMember, "attack", CreateMeleeAttack());
            Set(fighterMember, "attackRange", 1.6f);
            Assert.IsTrue(encounter.Register(fighterMember));
            Assert.IsTrue(encounter.Register(scoutMember));

            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            int fullHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            for (int step = 0; step < 12; step++) { yield return new WaitForFixedUpdate(); }
            Assert.That(fighter.Motor.FeetPosition.z, Is.EqualTo(start.z).Within(0.05f));
            Assert.AreEqual(fullHp, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp);

            scoutMember.enabled = true;
            encounter.ReportContact(scout, knight);
            bool passedShortSide = false;
            bool passedLongSide = false;
            for (int step = 0; step < 250 && GameManager.Data.GetVitals(knight.Actor.Hash).currentHp == fullHp; step++)
            {
                yield return new WaitForFixedUpdate();
                Vector3 feet = fighter.Motor.FeetPosition;
                if (closeShortRoute && !gate.enabled && feet.x < -0.8f && feet.z < -0.8f) { gate.enabled = true; }
                passedShortSide |= feet.x < -1.8f && Mathf.Abs(feet.z) <= 0.45f;
                passedLongSide |= feet.x > 1.8f && Mathf.Abs(feet.z) <= 0.45f;
                if (feet.z < 0f) { Assert.AreEqual(fullHp, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp); }
            }

            Assert.IsTrue(wall.enabled);
            Assert.AreEqual(closeShortRoute, gate.enabled);
            Assert.AreEqual(!closeShortRoute, passedShortSide, $"Fighter feet {fighter.Motor.FeetPosition}.");
            Assert.AreEqual(closeShortRoute, passedLongSide, $"Fighter feet {fighter.Motor.FeetPosition}.");
            Assert.That(fighter.Motor.FeetPosition.z, Is.GreaterThan(0.5f));
            Assert.That(GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, Is.LessThan(fullHp));
        }

        [UnityTest]
        public IEnumerator AttachedSession_WithBossAndGroupTraits_DrivesOrdersOnlyWhileGroupBattleRuns()
        {
            BoxCollider floor = At("Floor", Vector3.down * 0.5f).gameObject.AddComponent<BoxCollider>();
            floor.size = new Vector3(16f, 1f, 16f);
            Transform front = At("Front", new Vector3(-2f, 0f, 1f));
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0f, -4f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D shield = Actor("Shield", new Vector3(-2f, 0f, -2f), CharacterBelong.Ally, CharacterFeature.Summon);
            ChallengeDefinition definition = ScriptableObject.CreateInstance<ChallengeDefinition>();
            _assets.Add(definition);
            EncounterSession3D boss = new GameObject("Boss session").AddComponent<EncounterSession3D>();
            boss.ConfigureForTest(knight, definition, EncounterTraits.Boss);
            EncounterSession3D groupBoss = new GameObject("Group boss session").AddComponent<EncounterSession3D>();
            groupBoss.ConfigureForTest(knight, definition, EncounterTraits.Boss | EncounterTraits.GroupBattle);
            EncounterCombat3D encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "alliedFrontStation", front);
            Set(encounter, "objective", boss);
            Assert.IsTrue(encounter.Register(Member(shield, 0)));

            Assert.IsTrue(boss.TryStartEncounter());
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(boss.IsRunning);
            Assert.IsFalse(encounter.TryIssue(knight, BroadcastAction.DefendPoint, position: front.position, surface: floor));
            Assert.IsNull(encounter.GetAssignedStation(shield));
            boss.CompleteEncounter();

            Set(encounter, "objective", groupBoss);
            Assert.IsFalse(encounter.TryIssue(knight, BroadcastAction.DefendPoint, position: front.position, surface: floor));
            Assert.IsTrue(groupBoss.TryStartEncounter());
            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(shield));
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DefendPoint, position: front.position, surface: floor));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(BroadcastAction.DefendPoint, encounter.ActiveOrder);
            Assert.AreEqual(1, encounter.AssignedOrderCount);

            groupBoss.CompleteEncounter();
            Assert.IsFalse(encounter.TryIssue(knight, BroadcastAction.DefendPoint, position: front.position, surface: floor));
            yield return new WaitForFixedUpdate();
            Assert.IsNull(encounter.ActiveOrder);
            Assert.IsNull(encounter.GetAssignedStation(shield));
            Assert.AreEqual(0, encounter.AssignedOrderCount);

            Object.Destroy(groupBoss.gameObject);
            yield return null;
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(encounter.TryIssue(knight, BroadcastAction.DefendPoint, position: front.position, surface: floor));
            Assert.IsNull(encounter.GetAssignedStation(shield));
        }

        [UnityTest]
        public IEnumerator Rally_WithConfiguredCommanderOutsideCombatRoster_TransfersOnlyWhileSourceIsCurrent()
        {
            Surface("Rally floor", Vector3.down * 0.5f, new Vector3(18f, 1f, 18f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", Vector3.back * 5f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D commander = Actor("Sister", Vector3.forward * 5f, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D scout = Actor("Scout", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Summon);
            var encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "alliedCommander", commander);
            Assert.That(encounter.Register(Member(scout, 0)), Is.True);

            Assert.That(encounter.TryIssue(commander, FieldOrderIssuer.CompanionAI, BroadcastAction.Rally), Is.True);
            for (int i = 0; i < 8; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.Motor.FeetPosition.z, Is.GreaterThan(0.25f));
            Assert.That(encounter.ActiveOrder, Is.EqualTo(BroadcastAction.Rally));
            Assert.That(encounter.AssignedOrderCount, Is.EqualTo(1));
            Assert.That(encounter.Drives(commander), Is.False);

            ActorRef formerSource = commander.Actor;
            commander.enabled = false;
            commander.enabled = true;
            Assert.That(commander.Actor, Is.Not.EqualTo(formerSource));
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.ActiveOrder, Is.Null);
            Assert.That(encounter.TryIssue(commander, FieldOrderIssuer.CompanionAI, BroadcastAction.Rally), Is.True);

            commander.Body.enabled = false;
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.ActiveOrder, Is.Null);
            Assert.That(encounter.TryIssue(commander, FieldOrderIssuer.CompanionAI, BroadcastAction.Rally), Is.False);
            commander.Body.enabled = true;

            Assert.That(encounter.TryIssue(commander, FieldOrderIssuer.CompanionAI, BroadcastAction.Rally), Is.True);
            SceneManager.MoveGameObjectToScene(commander.gameObject, _previous);
            yield return new WaitForFixedUpdate();
            BroadcastAction? orderFromOtherRoom = encounter.ActiveOrder;
            bool issuedFromOtherRoom = encounter.TryIssue(commander, FieldOrderIssuer.CompanionAI, BroadcastAction.Rally);
            SceneManager.MoveGameObjectToScene(commander.gameObject, _room);
            Assert.That(orderFromOtherRoom, Is.Null);
            Assert.That(issuedFromOtherRoom, Is.False);

            float scoutZ = scout.Motor.FeetPosition.z;
            Assert.That(encounter.TryIssue(knight, BroadcastAction.Rally), Is.True);
            for (int i = 0; i < 8; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.Motor.FeetPosition.z, Is.LessThan(scoutZ - 0.25f));
        }

        [UnityTest]
        public IEnumerator Contact_WhenTwoBodiesCollide_BothLearnTheEnemyWithoutSight()
        {
            EncounterObservation3D observation = CreateUnseenPair(out CharacterActor3D ally, out CharacterActor3D enemy, out _);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(observation.KnowsTarget(ally.Actor, enemy.Actor));
            Assert.IsFalse(observation.KnowsTarget(enemy.Actor, ally.Actor));

            Vector3 origin = ally.transform.position;
            ExpeditionSavePoint3D.PlaceKnight(ally, enemy.transform.position - Vector3.right, Quaternion.identity);
            ally.Motor.Simulate(Vector3.right, false, 0.2f);
            Assert.That(ally.Motor.Collisions & CollisionFlags.Sides, Is.EqualTo(CollisionFlags.Sides));
            Vector3 touchedPosition = ally.Motor.FeetPosition;
            ExpeditionSavePoint3D.PlaceKnight(ally, origin, ally.transform.rotation);
            yield return new WaitForFixedUpdate();

            Assert.IsTrue(observation.KnowsTarget(ally.Actor, enemy.Actor));
            Assert.IsTrue(observation.TryChooseSighting(enemy.Actor, ally.Actor, out EncounterSighting3D report));
            Assert.That(Vector3.Distance(report.Position, touchedPosition), Is.LessThan(0.1f));
            Assert.IsFalse(observation.CanSee(ally.Actor, enemy.Actor));
        }

        [UnityTest]
        public IEnumerator Contact_WhenProjectileDealsDamage_OnlyTheVictimLearnsTheEnemy()
        {
            EncounterObservation3D observation = CreateUnseenPair(out CharacterActor3D defender, out CharacterActor3D source,
                out EncounterCombat3D encounter);
            CharacterActor3D knight = Actor("Knight", Vector3.left * 20f, CharacterBelong.Ally, CharacterFeature.Player);
            ChallengeDefinition challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
            _assets.Add(challenge);
            EncounterSession3D session = encounter.gameObject.AddComponent<EncounterSession3D>();
            session.ConfigureForTest(knight, challenge, EncounterTraits.GroupBattle);
            Set(encounter, "objective", session);
            Assert.IsTrue(session.TryStartEncounter());
            Assert.IsTrue(encounter.ReportContact(source, defender));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(observation.KnowsTarget(source.Actor, defender.Actor));
            session.AbortEncounter();
            Assert.IsTrue(session.TryStartEncounter());

            AttackMotionData motion = new AttackMotionData { motionValue = 1f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(source.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData attack = CombatDataHelper.BuildDamageData(source.ObjectHash, defender.ObjectHash, motion, context.AttackStats);
            context.ApplyTo(ref attack, defender.Actor);
            attack.isProjectile = true;
            DamageResult hit = defender.GetComponent<DamageReceiver>().ReceiveProjectileDamage3D(attack,
                source.transform.position, _room.GetPhysicsScene());
            Assert.That(hit.totalDamage, Is.Positive);
            Assert.IsFalse(hit.isKill);
            yield return new WaitForFixedUpdate();

            Assert.IsTrue(observation.KnowsTarget(defender.Actor, source.Actor));
            Assert.IsFalse(observation.KnowsTarget(source.Actor, defender.Actor));
            Assert.IsFalse(observation.CanSee(defender.Actor, source.Actor));
        }

        private EncounterObservation3D CreateUnseenPair(out CharacterActor3D ally, out CharacterActor3D enemy,
            out EncounterCombat3D encounter)
        {
            Surface("Contact floor", Vector3.down * 0.5f, new Vector3(64f, 1f, 8f), Quaternion.identity);
            ally = Actor("Ally", Vector3.up * 0.04f, CharacterBelong.Ally, CharacterFeature.Summon);
            enemy = Actor("Enemy", new Vector3(20f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            encounter = new GameObject("Contact encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "sightRange", 0.1f);
            Assert.IsTrue(encounter.Register(Member(ally, 0)));
            Assert.IsTrue(encounter.Register(Member(enemy, 0)));
            return (EncounterObservation3D)typeof(EncounterCombat3D).GetField("_observation",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(encounter);
        }

        private static EncounterCombatant3D Member(CharacterActor3D actor, int priority)
        {
            EncounterCombatant3D member = actor.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "prefersFrontStation", true);
            Set(member, "assignmentPriority", priority);
            return member;
        }

        public enum StrikeWindow { Open, WithRoute, TooFar, SlowSwing, Recovering, Shot, ShortLivedShot }

        private static readonly StrikeWindow[] StrikeWindows =
            { StrikeWindow.Open, StrikeWindow.WithRoute, StrikeWindow.TooFar, StrikeWindow.SlowSwing, StrikeWindow.Recovering,
                StrikeWindow.Shot, StrikeWindow.ShortLivedShot };

        [UnityTest]
        public IEnumerator FirstStrike_ApproachesOnlyIfHitPrecedesStunEnd([ValueSource(nameof(StrikeWindows))] StrikeWindow window)
        {
            Surface("Floor", Vector3.down * 0.5f, new Vector3(18f, 1f, 18f), Quaternion.identity);
            CharacterActor3D knight = Actor("Near", new Vector3(1.2f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D stunned = Actor("Stunned", new Vector3(0f, 0.04f, window == StrikeWindow.TooFar ? 6f : 2.4f),
                CharacterBelong.Ally, CharacterFeature.Summon);
            knight.gameObject.layer = stunned.gameObject.layer = LayerMask.NameToLayer("Player");
            CharacterActor3D attacker = Actor("Attacker", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            EncounterCombat3D battle = new GameObject("Timed attack").AddComponent<EncounterCombat3D>();
            attacker.Definition.perception = new PerceptionProfile(12f, 360f, 0f);
            if (window == StrikeWindow.WithRoute)
            {
                Set(battle, "approachWaypoints", new[] { At("Approach", Vector3.forward) });
                Set(battle, "approachGroundLayers", (LayerMask)LayerMask.GetMask("Ground"));
            }
            Set(battle, "knight", knight);
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D member = attacker.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attackRange", 1.5f);
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.Register(Member(stunned, 1)));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(battle.ReportContact(attacker, knight));
            Assert.IsTrue(battle.ReportContact(attacker, stunned));
            AttackInfo strike = CreateMeleeAttack();
            if (window == StrikeWindow.SlowSwing) { strike.motion.info.preMotionDuration = 0.65f; }
            if (window is StrikeWindow.Shot or StrikeWindow.ShortLivedShot)
            {
                Set(member, "attackRange", 4f);
                strike.attack3D.shape = AttackShape3D.Projectile;
                strike.attack3D.projectileRadius = 0.06f;
                strike.attack3D.localCenter = new Vector3(0f, 0.8f, 0.15f);
                strike.projectileInfo = new ProjectileInfo
                {
                    hasProjectile = true, trajectory = BulletMoveType.Straight, speed = 8f,
                    lifetime = window == StrikeWindow.ShortLivedShot ? 0.16f : 1f,
                };
            }
            long prior = 0;
            if (window == StrikeWindow.Recovering)
            {
                AttackInfo previous = CreateMeleeAttack();
                previous.attack3D.localCenter = Vector3.up * 6f;
                Assert.IsTrue(GameManager.Actions.Execute3D(attacker, previous, knight.Actor, out prior));
                Assert.That(GameManager.Actions.FirstStrikeDelay(attacker.Actor.Hash), Is.EqualTo(0.45f).Within(0.001f));
            }
            Set(member, "attack", strike);
            Assert.IsTrue(GameManager.StatusEffects.Apply(stunned.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Stun, duration = 0.6f }));
            bool hitDuringStun = false;
            using System.IDisposable listener = GameManager.Events.OnDamageDealt.Subscribe(damage =>
            {
                if (damage.result.attackerRef == attacker.Actor && damage.result.defenderRef == stunned.Actor
                    && damage.result.totalDamage > 0 && GameManager.StatusEffects.Store.GetRemainingTime(stunned.Actor.Hash,
                        StatusEffectId.Stun) > 0f) { hitDuringStun = true; }
            });
            for (int step = 0; step < 50; step++)
            {
                yield return new WaitForFixedUpdate();
                if (!GameManager.Actions.Execution.GetPrimary(attacker.Actor.Hash, out ActionExecution started)
                    || started.instanceId == prior) { continue; }
                bool ready = window is StrikeWindow.Open or StrikeWindow.WithRoute or StrikeWindow.Shot;
                Assert.AreEqual(ready ? stunned.Actor : knight.Actor, started.targetRef);
                if (ready)
                {
                    for (int i = 0; i < 30 && !hitDuringStun; i++) { yield return new WaitForFixedUpdate(); }
                    Assert.IsTrue(hitDuringStun);
                }
                yield break;
            }
            Assert.Fail("No first strike");
        }

        public enum InterruptResult { Miss, Timeout, Cancel, Hit, WrongTarget, Rally, CallerStunned }

        private static readonly InterruptResult[] InterruptResults =
            { InterruptResult.Miss, InterruptResult.Timeout, InterruptResult.Cancel, InterruptResult.Hit,
                InterruptResult.WrongTarget, InterruptResult.Rally, InterruptResult.CallerStunned };

        [UnityTest]
        public IEnumerator InterruptRequest_BindsGuardStrikeAndTakesOverOnFailure(
            [ValueSource(nameof(InterruptResults))] InterruptResult result)
        {
            Surface("Floor", Vector3.down * 0.5f, new Vector3(14f, 1f, 14f), Quaternion.identity);
            CharacterActor3D knight = Actor("Threat", new Vector3(0f, 0.04f, 1.2f), CharacterBelong.Ally, CharacterFeature.Player);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            knight.transform.rotation = Quaternion.LookRotation(Vector3.back);
            CharacterActor3D caller = Actor("Caller", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D helper = Actor("Guard", new Vector3(1.1f, 0.04f, 1.2f), CharacterBelong.Enemy, CharacterFeature.Minion);
            caller.gameObject.layer = helper.gameObject.layer = LayerMask.NameToLayer("Enemy");
            EncounterCombat3D battle = new GameObject("Interrupt").AddComponent<EncounterCombat3D>();
            caller.Definition.perception = new PerceptionProfile(12f, 360f, 0f);
            Set(battle, "enemyCommander", caller);
            CharacterActor3D other = null;
            if (result == InterruptResult.WrongTarget)
            {
                other = Actor("Bystander", new Vector3(1.1f, 0.04f, 2.45f), CharacterBelong.Ally, CharacterFeature.Summon);
                other.gameObject.layer = LayerMask.NameToLayer("Player");
            }
            Set(battle, "knight", knight);
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D requester = Member(caller, 0);
            EncounterCombatant3D guard = Member(helper, 1);
            Set(battle, "interruptRequester", requester);
            Set(battle, "interruptGuard", guard);
            Set(battle, "interruptTimeout", result == InterruptResult.Timeout ? 0.08f : 0.9f);
            Assert.IsTrue(battle.Register(requester));
            Assert.IsTrue(battle.Register(guard));
            if (result == InterruptResult.CallerStunned)
            {
                CharacterActor3D nearer = Actor("Nearer", new Vector3(-0.95f, 0.04f, 0f),
                    CharacterBelong.Ally, CharacterFeature.Summon);
                nearer.gameObject.layer = LayerMask.NameToLayer("Player");
                Assert.IsTrue(battle.Register(Member(nearer, 2)));
            }
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(battle.ReportContact(caller, knight));
            Assert.IsTrue(battle.ReportContact(helper, knight));
            AttackInfo guardStrike = CreateMeleeAttack();
            if (result == InterruptResult.Miss)
            {
                guardStrike.attack3D.localCenter = Vector3.up * 6f;
                guardStrike.motion.info.recoveryDuration = 1.5f;
            }
            if (result == InterruptResult.WrongTarget)
            {
                guardStrike.attack3D.localCenter = new Vector3(1.25f, 0.8f, 0f);
                guardStrike.attack3D.halfExtents = Vector3.one * 0.4f;
            }
            if (result == InterruptResult.Timeout) { guardStrike.motion.info.preMotionDuration = 0.45f; }
            Set(guard, "attack", guardStrike);
            Set(requester, "attack", CreateMeleeAttack());
            AttackInfo threat = CreateMeleeAttack();
            threat.motion.info.preMotionDuration = 1.5f;
            threat.attack3D.targetLayers = LayerMask.GetMask("Enemy");
            GameActionRuntime actions = GameManager.Actions;
            Assert.IsTrue(actions.Execute3D(knight, threat, caller.Actor, out long incoming));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(actions.Execution.GetPrimary(helper.Actor.Hash, out ActionExecution delegated), "Guard must attack first");
            Assert.AreEqual(knight.Actor, delegated.targetRef);
            Assert.IsFalse(actions.IsPrimaryExecuting(caller.Actor.Hash));
            ActorRef struck = default;
            using System.IDisposable listener = GameManager.Events.OnDamageDealt.Subscribe(damage =>
            {
                if (damage.result.actionInstanceId == delegated.instanceId && damage.result.totalDamage > 0)
                { struck = damage.result.defenderRef; }
            });
            if (result == InterruptResult.Rally)
            {
                Assert.IsTrue(battle.TryIssue(caller, FieldOrderIssuer.EnemyCommander, BroadcastAction.Rally));
                Assert.IsTrue(actions.Execution.Cancel(delegated.instanceId, true));
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(actions.IsPrimaryExecuting(caller.Actor.Hash));
                Assert.IsFalse(actions.IsPrimaryExecuting(helper.Actor.Hash));
                yield break;
            }
            if (result == InterruptResult.CallerStunned)
            {
                Assert.IsTrue(GameManager.StatusEffects.Apply(caller.Actor.Hash,
                    new StatusEffectInfo { effect = StatusEffectId.Stun, duration = 0.14f }));
            }
            if (result is InterruptResult.Cancel or InterruptResult.CallerStunned)
            { Assert.IsTrue(actions.Execution.Cancel(delegated.instanceId, true)); }
            int ticks = result == InterruptResult.Timeout ? 10 : 32;
            for (int i = 0; i < ticks; i++)
            {
                yield return new WaitForFixedUpdate();
                if (result == InterruptResult.Hit && !actions.Execution.TryGetInstance(incoming, out _)) { break; }
                if (!actions.Execution.GetPrimary(caller.Actor.Hash, out ActionExecution takeover)) { continue; }
                Assert.AreNotEqual(InterruptResult.Hit, result);
                if (result == InterruptResult.WrongTarget) { Assert.AreEqual(other.Actor, struck); }
                Assert.AreEqual(knight.Actor, takeover.targetRef);
                bool recovering = actions.Execution.TryGetInstance(delegated.instanceId, out ActionExecution remaining);
                if (result is InterruptResult.Miss or InterruptResult.WrongTarget)
                {
                    Assert.IsTrue(recovering);
                    Assert.AreEqual(AnimationPhase.Recovery, remaining.phase);
                }
                else { Assert.IsFalse(recovering); }
                yield break;
            }
            Assert.AreEqual(InterruptResult.Hit, result);
            Assert.AreEqual(knight.Actor, struck);
        }

        private AttackInfo CreateMeleeAttack()
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            _assets.Add(motion);
            motion.info = new MotionInfo { preMotionDuration = 0.1f, activeMotionDuration = 0.15f, recoveryDuration = 0.2f };
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            _assets.Add(attack);
            attack.motion = motion;
            attack.damageMultiplier = 2f;
            attack.attackElement = Element.Slash;
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee,
                localCenter = new Vector3(0f, 0.8f, 0.95f),
                halfExtents = new Vector3(0.65f, 0.55f, 0.95f),
                targetLayers = LayerMask.GetMask("Player"),
                obstructionLayers = LayerMask.GetMask("Ground"),
            };
            return attack;
        }

        private CharacterActor3D Actor(string name, Vector3 position, CharacterBelong belong, CharacterFeature feature,
            CharacterRank rank = CharacterRank.F, int targetingLimit = 0)
        {
            GameObject body = At(name, position).gameObject;
            body.SetActive(false);
            CharacterController controller = body.AddComponent<CharacterController>();
            controller.center = Vector3.up * 0.8f;
            controller.height = 1.6f;
            controller.radius = 0.3f;
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(belong, feature);
            info.rank = rank;
            info.targetingLimit = targetingLimit;
            _assets.Add(info);
            actor.SetCharacterInfoForTest(info);
            body.SetActive(true);
            return actor;
        }

        private static Transform At(string name, Vector3 position)
        {
            Transform transform = new GameObject(name).transform;
            transform.position = position;
            return transform;
        }

        private static BoxCollider Surface(string name, Vector3 position, Vector3 size, Quaternion rotation)
        {
            Transform surface = At(name, position);
            surface.rotation = rotation;
            surface.gameObject.layer = LayerMask.NameToLayer("Ground");
            BoxCollider collider = surface.gameObject.AddComponent<BoxCollider>();
            collider.size = size;
            return collider;
        }

        private static void Set(object target, string name, object value)
            => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }
}
