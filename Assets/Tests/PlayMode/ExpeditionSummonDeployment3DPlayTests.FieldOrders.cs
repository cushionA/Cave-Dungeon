using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionSummonDeployment3DPlayTests
    {
        private const string k_PersistentOrderRoom = "Exploration field order persistent room";
        private const string k_OrderAreaPath = "Assets/Scenes/StreamingAreaB3DTestScene.unity";
        private Scene _foreignOrderScene;
        private bool _streamsOrderArea;

        [UnityTest]
        public IEnumerator ExplorationLever_RallyInterruptsSisterOnTheWay() => InterruptLever(false);

        [UnityTest]
        public IEnumerator ExplorationLever_GroupDriveInterruptsSisterOnTheWay() => InterruptLever(true);

        [UnityTest]
        public IEnumerator ExplorationLever_RallyInFlightCancelsOperationAndKeepsLanding() => InterruptLever(false, true);

        [UnityTest]
        public IEnumerator ExplorationLever_GroupDriveInFlightCancelsOperationAndKeepsLanding() => InterruptLever(true, true);

        [UnityTest]
        public IEnumerator ExplorationLever_GroupUpdateFirstInFlightHandsOffBeforeCombatMovement()
            => InterruptLever(true, true, true);

        private IEnumerator InterruptLever(bool group, bool airborne = false, bool groupFirst = false)
        {
            var knight = CreateCharacter("Knight", new Vector3(-4f, .04f, -4f), CharacterFeature.Player);
            knight.gameObject.SetActive(true);
            var enemy = CreateCharacter("Enemy", new Vector3(1f, .04f, .5f), CharacterFeature.Minion, CharacterBelong.Enemy);
            enemy.gameObject.SetActive(true);
            var encounter = NewObject("Encounter", Vector3.zero).AddComponent<EncounterCombat3D>();
            encounter.enabled = false;
            SetSerializedField(encounter, "knight", knight);
            var sister = _deployment.GetComponent<CharacterActor3D>();
            var companion = sister.gameObject.AddComponent<CompanionController3D>();
            SetSerializedField(companion, "knight", knight);
            SetSerializedField(companion, "groupCombat", encounter);
            Assert.IsTrue(encounter.Register(sister.gameObject.AddComponent<EncounterCombatant3D>()));
            _scoutPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            PrepareOrderGroup(knight, encounter);
            var barrel = CreateBox("Barrel", new Vector3(1.5f, .6f, .5f), new Vector3(.4f, 1f, .4f));
            var prop = barrel.gameObject.AddComponent<ExplosiveProp3D>();
            SetSerializedField(prop, "hitCollider", barrel);
            SetSerializedField(prop, "blastRadius", 1.2f);
            SetSerializedField(prop, "blastDamage", 60);
            int initialHp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            var point = new Vector3(4f, 0f, -4f);
            BoxCollider landing = null;
            if (airborne)
            {
                _floor.size = new Vector3(18f, .5f, 14f);
                _floor.transform.position = new Vector3(-7.5f, -.25f, 0f);
                landing = CreateBox("Lever platform", new Vector3(5f, .375f, -4f), new Vector3(4f, .5f, 4f));
                landing.gameObject.layer = _floor.gameObject.layer;
                var start = NewObject("Takeoff", new Vector3(1f, 0f, -4f)).transform;
                var end = NewObject("Landing", new Vector3(3.5f, .625f, -4f)).transform;
                SetSerializedField(companion, "leverWaypoints", new[] { start, end });
                SetSerializedField(companion, "leverJumpLinks", new[] { new EncounterJumpLink3D(start, end, landing, maxAscent: .75f) });
                SetSerializedField(sister.Motor, "moveSpeed", 6f);
                point = new Vector3(4.5f, .625f, -4f);
            }
            var lever = CompanionController3DPlayTests.CreateLever(point, point, prop);
            SceneManager.MoveGameObjectToScene(lever.gameObject, _room);
            SetSerializedField(companion, "levers", new[] { lever });
            SetSerializedField(companion, "leverGroundLayers", (LayerMask)LayerMask.GetMask("Ground"));
            companion.SetAIConfig(CompanionController3DPlayTests.LeverTactic());
            Physics.SyncTransforms();
            GameManager.Instance.enabled = true;
            for (int i = 0; i < 60 && sister.transform.position.x < .4f; i++) { yield return new WaitForFixedUpdate(); }
            if (airborne)
            {
                for (int i = 0; i < 60 && sister.Motor.FeetPosition.y < .25f; i++) { yield return new WaitForFixedUpdate(); }
                Assert.IsFalse(sister.Motor.IsGrounded);
                Assert.GreaterOrEqual(sister.Motor.FeetPosition.y, .25f);
            }
            var tactics = (CompanionTactics3D)typeof(CompanionController3D).GetField("_tactics",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(companion);
            Assert.AreSame(lever, tactics.CurrentLever);
            float before = sister.transform.position.x;
            Assert.Greater(before, .3f);
            if (group)
            {
                encounter.enabled = true;
                Assert.IsTrue(encounter.Drives(sister));
                if (groupFirst)
                {
                    typeof(EncounterCombat3D).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(encounter, null);
                    Assert.IsTrue(sister.Motor.IsFinishingEncounterJump);
                    Assert.IsNull(tactics.CurrentLever);
                }
            }
            else { Assert.IsTrue(_deployment.TryIssueExplorationOrder(knight, BroadcastAction.Rally)); }
            if (airborne)
            {
                for (int i = 0; i < 70 && !sister.Motor.IsGrounded; i++)
                {
                    yield return new WaitForFixedUpdate();
                    Assert.IsNull(tactics.CurrentLever);
                    Assert.IsFalse(lever.HasBeenPulled);
                }
                Assert.AreSame(landing, sister.Motor.Ground.Surface);
                Assert.AreEqual(initialHp, GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp);
                yield break;
            }
            for (int i = 0; i < 12; i++)
            {
                yield return new WaitForFixedUpdate();
                Assert.IsNull(tactics.CurrentLever);
                Assert.IsFalse(lever.HasBeenPulled);
            }
            if (!group) { Assert.Less(sister.transform.position.x, before); }
        }

        [UnityTest]
        public IEnumerator ExplorationKeyboardOrders_RallyAndDefendYieldToTheEncounterAndRestoreFollow()
        {
            Vector3 spawn = _positions[0].position;
            CharacterActor3D knight = CreateCharacter("Knight", spawn + Vector3.forward * 2f, CharacterFeature.Player);
            EncounterCombat3D encounter = NewObject("Encounter", Vector3.zero).AddComponent<EncounterCombat3D>();
            encounter.enabled = false;
            SetSerializedField(encounter, "knight", knight);
            _scoutPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            CharacterActor3D sister = _deployment.GetComponent<CharacterActor3D>();
            sister.transform.position = spawn + Vector3.right * 0.9f + Vector3.forward * 0.25f;
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            SetSerializedField(companion, "knight", knight);
            SetSerializedField(companion, "groupCombat", encounter);
            CharacterActor3D scout = PrepareOrderGroup(knight, encounter);
            ActorRef scoutIdentity = scout.Actor;
            Vector3 defend = new Vector3(spawn.x, 0f, spawn.z - 1.7f);
            Camera camera = OrderCamera(defend);
            using var input = new ExplorationOrderKeyboard(knight, _deployment, camera);
            var receipts = new List<FieldOrderReceipt>();
            using IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            yield return new WaitForFixedUpdate();
            float originalSisterDistance = Vector3.Distance(knight.Motor.FeetPosition, sister.Motor.FeetPosition);
            Assert.That(originalSisterDistance, Is.GreaterThan(1.5f));

            input.Press(true);
            Assert.That(_deployment.ActiveExplorationOrder, Is.Null);
            input.Release(0.08);
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.Rally));
            for (int i = 0; i < 45 && _deployment.ActiveExplorationOrder.HasValue; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(_deployment.ActiveExplorationOrder, Is.Null);
            Assert.That(Vector3.Distance(scout.Motor.FeetPosition, knight.Motor.FeetPosition), Is.LessThan(1.22f));
            Assert.That(Vector3.Distance(sister.Motor.FeetPosition, knight.Motor.FeetPosition), Is.LessThan(1.22f));
            Assert.That(receipts.Exists(receipt => receipt.Recipient == sister.Actor
                && receipt.Status == FieldOrderReceiptStatus.Accepted), Is.True);
            Assert.That(receipts.Exists(receipt => receipt.Recipient == sister.Actor
                && receipt.Status == FieldOrderReceiptStatus.Completed), Is.True);

            input.Tap(0.45);
            input.Tap(0.45);
            input.Aim(defend);
            input.Tap();
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.DefendPoint));
            const float settledDefendDistance = 0.32f;
            for (int i = 0; i < 65 && Vector3.Distance(scout.Motor.FeetPosition, defend) > settledDefendDistance; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(Vector3.Distance(scout.Motor.FeetPosition, defend), Is.LessThanOrEqualTo(settledDefendDistance));
            Assert.That(scout.Motor.Ground.Surface, Is.SameAs(_floor));
            float defendedZ = scout.Motor.FeetPosition.z;
            for (int i = 0; i < 4; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.Motor.FeetPosition.z, Is.EqualTo(defendedZ).Within(0.05f));
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.DefendPoint));

            input.Press(true);
            encounter.enabled = true;
            input.Release(0.08);
            Assert.That(encounter.ActiveOrder, Is.Null, "A press from exploration cannot issue into a newly active encounter.");
            yield return new WaitForFixedUpdate();
            Assert.That(_deployment.ActiveExplorationOrder, Is.Null);

            encounter.enabled = false;
            for (int i = 0; i < 65; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(Vector3.Distance(scout.Motor.FeetPosition, knight.Motor.FeetPosition), Is.InRange(2.02f, 2.23f));
            Assert.That(scout.Actor, Is.EqualTo(scoutIdentity));
        }

        [UnityTest]
        public IEnumerator ExplorationRally_ReportsPendingAcceptedCompletedAndInvalidatedRecipients()
        {
            Vector3 spawn = _positions[0].position;
            CharacterActor3D knight = CreateCharacter("Knight", spawn + Vector3.forward * 4f, CharacterFeature.Player);
            CharacterActor3D scout = PrepareOrderGroup(knight);
            Camera camera = OrderCamera(spawn);
            using var input = new ExplorationOrderKeyboard(knight, _deployment, camera);
            var receipts = new List<FieldOrderReceipt>();
            using IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            ActorRef original = scout.Actor;
            ActorRef issuer = knight.Actor;
            var freeze = new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f };

            Assert.That(GameManager.StatusEffects.Apply(original.Hash, freeze), Is.True);
            input.Tap();
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(1));
            FieldOrderReceipt pending = receipts[0];
            Assert.That(pending.OrderId, Is.Positive);
            Assert.That(pending.Source, Is.EqualTo(issuer));
            Assert.That(pending.Recipient, Is.EqualTo(original));
            Assert.That(pending.Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            Assert.That(GameManager.StatusEffects.Remove(original.Hash, StatusEffectId.Freeze), Is.True);

            for (int i = 0; i < 65 && _deployment.ActiveExplorationOrder.HasValue; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(receipts, Has.Count.EqualTo(3));
            Assert.That(receipts[1].Status, Is.EqualTo(FieldOrderReceiptStatus.Accepted));
            Assert.That(receipts[2].Status, Is.EqualTo(FieldOrderReceiptStatus.Completed));
            Assert.That(receipts[1].OrderId, Is.EqualTo(pending.OrderId));
            Assert.That(receipts[2].OrderId, Is.EqualTo(pending.OrderId));
            Assert.That(receipts[2].Recipient, Is.EqualTo(original));

            knight.transform.position += Vector3.forward * 2f;
            Physics.SyncTransforms();
            Assert.That(GameManager.StatusEffects.Apply(original.Hash, freeze), Is.True);
            input.Tap();
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(4));
            long secondOrder = receipts[3].OrderId;
            Assert.That(secondOrder, Is.GreaterThan(pending.OrderId));
            scout.gameObject.SetActive(false);
            scout.gameObject.SetActive(true);
            Assert.That(scout.Actor, Is.Not.EqualTo(original));
            yield return new WaitForFixedUpdate();
            Assert.That(receipts.Exists(receipt => receipt.OrderId == secondOrder && receipt.Recipient == original
                && receipt.Status == FieldOrderReceiptStatus.Failed), Is.True);
            Assert.That(receipts.Exists(receipt => receipt.OrderId == secondOrder && receipt.Recipient == scout.Actor
                && receipt.Status == FieldOrderReceiptStatus.Accepted), Is.True);

            Assert.That(_deployment.TryIssueExplorationOrder(knight, BroadcastAction.ReleaseOrder), Is.True);
            yield return new WaitForFixedUpdate();
            Assert.That(receipts.Exists(receipt => receipt.OrderId == secondOrder && receipt.Recipient == scout.Actor
                && receipt.Status == FieldOrderReceiptStatus.Cancelled), Is.True);
            Assert.That(receipts.Exists(receipt => receipt.OrderId == secondOrder && receipt.Recipient == original
                && receipt.Status == FieldOrderReceiptStatus.Cancelled), Is.False);
        }

        [UnityTest]
        public IEnumerator ExplorationKeyboardDefend_WhenOrderPointLosesItsFloor_ResumesFollowing()
        {
            Vector3 spawn = _positions[0].position;
            CharacterActor3D knight = CreateCharacter("Knight", spawn + Vector3.forward * 2f, CharacterFeature.Player);
            CharacterActor3D scout = PrepareOrderGroup(knight);
            Vector3 station = new Vector3(spawn.x, 0.04f, spawn.z - 1.7f);
            BoxCollider orderFloor = CreateBox("Defend floor", station + new Vector3(0f, -0.2f, -0.65f),
                new Vector3(2f, 0.4f, 2f));
            orderFloor.gameObject.layer = _floor.gameObject.layer;
            Camera camera = OrderCamera(station);
            using var input = new ExplorationOrderKeyboard(knight, _deployment, camera);
            var receipts = new List<FieldOrderReceipt>();
            using IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            var freeze = new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f };
            Assert.That(GameManager.StatusEffects.Apply(scout.Actor.Hash, freeze), Is.True);
            yield return new WaitForFixedUpdate();

            input.Tap(0.45);
            input.Tap(0.45);
            input.Aim(station);
            input.Tap();
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.DefendPoint));
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(1));
            Assert.That(receipts[0].Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            Assert.That(receipts[0].Action, Is.EqualTo(BroadcastAction.DefendPoint));
            Assert.That(receipts[0].Source, Is.EqualTo(knight.Actor));
            Assert.That(receipts[0].Recipient, Is.EqualTo(scout.Actor));
            long completedOrder = receipts[0].OrderId;
            Assert.That(GameManager.StatusEffects.Remove(scout.Actor.Hash, StatusEffectId.Freeze), Is.True);

            for (int i = 0; i < 65 && receipts.Count < 3; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(receipts, Has.Count.EqualTo(3));
            Assert.That(receipts[1].Status, Is.EqualTo(FieldOrderReceiptStatus.Accepted));
            Assert.That(receipts[2].Status, Is.EqualTo(FieldOrderReceiptStatus.Completed));
            Assert.That(receipts[2].OrderId, Is.EqualTo(completedOrder));
            Assert.That(Vector3.Distance(scout.Motor.FeetPosition, station), Is.LessThanOrEqualTo(0.32f));
            Assert.That(scout.Motor.Ground.Surface, Is.SameAs(orderFloor));
            Vector3 defendedPosition = scout.Motor.FeetPosition;
            yield return new WaitForFixedUpdate();
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.DefendPoint));
            Assert.That(Vector3.Distance(scout.Motor.FeetPosition, defendedPosition), Is.LessThan(0.03f));
            Assert.That(receipts, Has.Count.EqualTo(3));

            orderFloor.size = new Vector3(2f, 0.4f, 0.5f);
            yield return new WaitForFixedUpdate();
            Assert.That(orderFloor.enabled && orderFloor.gameObject.activeInHierarchy, Is.True);
            Assert.That(_deployment.ActiveExplorationOrder, Is.Null);
            Assert.That(receipts, Has.Count.EqualTo(3));
            for (int i = 0; i < 65; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.Motor.Ground.Surface, Is.SameAs(_floor));
            Assert.That(Vector3.Distance(scout.Motor.FeetPosition, knight.Motor.FeetPosition), Is.InRange(2.02f, 2.23f));

            orderFloor.size = new Vector3(2f, 0.4f, 2f);
            Assert.That(GameManager.StatusEffects.Apply(scout.Actor.Hash, freeze), Is.True);
            input.Aim(station);
            input.Tap();
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(4));
            Assert.That(receipts[3].Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            Assert.That(receipts[3].OrderId, Is.GreaterThan(completedOrder));

            orderFloor.size = new Vector3(2f, 0.4f, 0.5f);
            yield return new WaitForFixedUpdate();
            Assert.That(_deployment.ActiveExplorationOrder, Is.Null);
            Assert.That(receipts, Has.Count.EqualTo(5));
            Assert.That(receipts[4].OrderId, Is.EqualTo(receipts[3].OrderId));
            Assert.That(receipts[4].Status, Is.EqualTo(FieldOrderReceiptStatus.Failed));
        }

        [UnityTest]
        public IEnumerator ExplorationFocus_WhenCoverSeparatesSummonFromTarget_StartsAttackAndCoverStopsHit()
        {
            Vector3 spawn = _positions[0].position;
            CharacterActor3D knight = CreateCharacter("Knight", spawn + new Vector3(1.5f, 0f, 1.5f), CharacterFeature.Player);
            CharacterActor3D enemy = CreateCharacter("Focus target", spawn + Vector3.forward * 1.5f,
                CharacterFeature.Minion, CharacterBelong.Enemy);
            knight.gameObject.SetActive(true);
            enemy.gameObject.SetActive(true);
            EncounterCombatant3D template = _scoutPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            SetSerializedField(template, "attack", CreateOrderMelee());
            CharacterActor3D scout = PrepareOrderGroup(knight);
            BoxCollider cover = CreateBox("Cover on the summon's side", spawn + new Vector3(0f, 0.9f, 0.75f),
                new Vector3(1.2f, 2f, 0.15f));
            cover.gameObject.layer = _floor.gameObject.layer;
            GameManager.Instance.enabled = true;
            yield return new WaitForFixedUpdate();
            int initialHp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            Assert.IsTrue(_deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, enemy.Actor));

            ActionExecution attack = default;
            for (int step = 0; step < 30; step++)
            {
                yield return new WaitForFixedUpdate();
                if (GameManager.Actions.Execution.GetPrimary(scout.Actor.Hash, out attack)
                    && attack.phase == AnimationPhase.Active) { break; }
            }
            Assert.That(attack.targetRef, Is.EqualTo(enemy.Actor));
            Assert.That(attack.phase, Is.EqualTo(AnimationPhase.Active));
            Assert.That(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, Is.EqualTo(initialHp));
        }

        [UnityTest]
        public IEnumerator ExplorationKeyboardFocus_RejectsAForeignWorldAndDropsTheOldTargetGeneration()
        {
            Vector3 spawn = _positions[0].position;
            CharacterActor3D knight = CreateCharacter("Knight", spawn + Vector3.forward * 2f, CharacterFeature.Player);
            CharacterActor3D enemy = CreateCharacter("Focus target", spawn - Vector3.forward * 2.5f,
                CharacterFeature.Minion, CharacterBelong.Enemy);
            enemy.gameObject.SetActive(true);
            _foreignOrderScene = SceneManager.CreateScene("Foreign 3D exploration order world",
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            CharacterActor3D foreign = CreateCharacter("Other world enemy", enemy.transform.position,
                CharacterFeature.Minion, CharacterBelong.Enemy);
            SceneManager.MoveGameObjectToScene(foreign.gameObject, _foreignOrderScene);
            foreign.gameObject.SetActive(true);
            AttackInfo melee = CreateOrderMelee();
            EncounterCombatant3D combatant = _scoutPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            SetSerializedField(combatant, "attack", melee);
            CharacterActor3D scout = PrepareOrderGroup(knight);
            Camera camera = OrderCamera(enemy.transform.position);
            using var input = new ExplorationOrderKeyboard(knight, _deployment, camera);
            GameManager.Instance.enabled = true;
            yield return new WaitForFixedUpdate();

            Assert.IsTrue(GameManager.CombatLoadout.TryAssignFieldOrder(0, BroadcastAction.DesignateTarget));
            var receipts = new List<FieldOrderReceipt>();
            using var listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            input.Aim(enemy.Body.bounds.center);
            input.Tap();
            yield return new WaitForFixedUpdate();
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.DesignateTarget));
            Assert.IsTrue(receipts.Exists(r => r.Recipient == scout.Actor && r.Action == BroadcastAction.DesignateTarget));

            input.Tap(0.45);
            input.Aim(enemy.Body.bounds.center);
            input.Tap();
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.FocusFire));
            Assert.IsFalse(_deployment.TryIssueExplorationOrder(knight, BroadcastAction.DesignateTarget, enemy.Actor));
            Assert.That(_deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, foreign.Actor), Is.False);
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.FocusFire));
            int initialHp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            for (int i = 0; i < 80 && GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp == initialHp; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(scout.Motor.FeetPosition.z, Is.LessThan(spawn.z - 0.3f));
            Assert.That(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, Is.LessThan(initialHp));
            Assert.That(GameManager.Data.GetVitals(foreign.Actor.Hash).currentHp, Is.EqualTo(initialHp));

            ActorRef retired = enemy.Actor;
            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            Assert.That(enemy.Actor, Is.Not.EqualTo(retired));
            yield return new WaitForFixedUpdate();
            Assert.That(_deployment.ActiveExplorationOrder, Is.Null);
            Assert.That(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, Is.EqualTo(initialHp));

            input.Tap(0.45);
            input.Tap(0.45);
            Assert.That(input.Adapter.ActiveFieldOrder, Is.EqualTo(BroadcastAction.ReleaseOrder));
            input.Tap();
            Assert.That(_deployment.ActiveExplorationOrder, Is.Null);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator ExplorationKeyboardDefend_AcceptsManagedAreaFloorUntilItUnloads()
        {
            Scene originalRoom = _room;
            _room = SceneManager.CreateScene(k_PersistentOrderRoom);
            foreach (GameObject root in originalRoom.GetRootGameObjects()) { SceneManager.MoveGameObjectToScene(root, _room); }
            yield return SceneManager.UnloadSceneAsync(originalRoom);

            LevelStreamingController streaming = GameManager.LevelStreaming;
            TestSceneHelper.UseEditorStreamingScenes(streaming, k_OrderAreaPath);
            _streamsOrderArea = true;
            Assert.That(streaming.RequestAreaLoad(k_OrderAreaPath), Is.True);
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!streaming.Orchestrator.IsLoaded(k_OrderAreaPath) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(streaming.Orchestrator.IsLoaded(k_OrderAreaPath), Is.True);
            Scene area = SceneManager.GetSceneByPath(k_OrderAreaPath);
            Assert.That(area.GetPhysicsScene(), Is.EqualTo(_room.GetPhysicsScene()));

            CharacterActor3D knight = CreateCharacter("Knight at the deep mine", new Vector3(1.55f, 0.04f, 11.15f),
                CharacterFeature.Player);
            _positions[0].position = new Vector3(-0.55f, 0.02f, 11.5f);
            CharacterActor3D scout = PrepareOrderGroup(knight);
            SetSerializedField(_deployment, "followGroundLayers", (LayerMask)LayerMask.GetMask("Ground", "Default"));
            Vector3 station = new Vector3(0.25f, 0f, 10.2f);
            Camera camera = OrderCamera(station);
            using var input = new ExplorationOrderKeyboard(knight, _deployment, camera);
            yield return new WaitForFixedUpdate();
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(area));

            input.Tap(0.45);
            input.Tap(0.45);
            input.Aim(station);
            input.Tap();
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.DefendPoint));

            _foreignOrderScene = SceneManager.CreateScene("Unmanaged room sharing expedition physics");
            Vector3 foreignPoint = station + Vector3.left * 4f;
            BoxCollider unrelatedFloor = CreateBox("Unmanaged floor", foreignPoint + Vector3.down * 0.25f,
                new Vector3(2f, 0.5f, 2f));
            SceneManager.MoveGameObjectToScene(unrelatedFloor.gameObject, _foreignOrderScene);
            Physics.SyncTransforms();
            Assert.That(_foreignOrderScene.GetPhysicsScene(), Is.EqualTo(_room.GetPhysicsScene()));
            Assert.That(_deployment.TryIssueExplorationOrder(knight, BroadcastAction.DefendPoint,
                position: foreignPoint, surface: unrelatedFloor), Is.False);
            Assert.That(_deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.DefendPoint));

            for (int i = 0; i < 60 && Vector3.Distance(scout.Motor.FeetPosition, station) > 0.33f; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(Vector3.Distance(scout.Motor.FeetPosition, station), Is.LessThanOrEqualTo(0.33f));
            Assert.That(scout.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(area));
            ActorRef identity = scout.Actor;

            yield return SceneManager.UnloadSceneAsync(area);
            yield return new WaitForFixedUpdate();
            Assert.That(_deployment.ActiveExplorationOrder, Is.Null);
            Assert.That(scout.Actor, Is.EqualTo(identity));
        }
#endif

        [UnityTest]
        public IEnumerator ExplorationRally_ReceiptsStayWithTheIssuingEventSession()
            => RallyReceiptsStayWithTheIssuingEventSession(inEncounter: false);

        [UnityTest]
        public IEnumerator EncounterRally_ReceiptsStayWithTheIssuingEventSession()
            => RallyReceiptsStayWithTheIssuingEventSession(inEncounter: true);

        private IEnumerator RallyReceiptsStayWithTheIssuingEventSession(bool inEncounter)
        {
            Vector3 spawn = _positions[0].position;
            CharacterActor3D knight = CreateCharacter("Knight", spawn + Vector3.forward * 4f, CharacterFeature.Player);
            knight.gameObject.SetActive(true);
            EncounterCombat3D encounter = null;
            if (inEncounter)
            {
                encounter = NewObject("Encounter", Vector3.zero).AddComponent<EncounterCombat3D>();
                SetSerializedField(encounter, "knight", knight);
                _scoutPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            }
            CharacterActor3D scout = PrepareOrderGroup(knight, encounter);
            Assert.IsTrue(GameManager.StatusEffects.Apply(scout.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f }));
            yield return new WaitForFixedUpdate();

            FieldInfo coreField = typeof(GameManager).GetField("_core", BindingFlags.Instance | BindingFlags.NonPublic);
            object core = coreField.GetValue(GameManager.Instance);
            FieldInfo eventsField = typeof(GameManagerCore).GetField("_events", BindingFlags.Instance | BindingFlags.NonPublic);
            GameEvents original = GameManager.Events;
            using var replacement = new GameEvents(GameManager.Actors);
            var originalReceipts = new List<FieldOrderReceipt>();
            var replacementReceipts = new List<FieldOrderReceipt>();
            using IDisposable oldListener = original.OnFieldOrderReceipt.Subscribe(originalReceipts.Add);
            using IDisposable newListener = replacement.OnFieldOrderReceipt.Subscribe(replacementReceipts.Add);
            try
            {
                for (int phase = 0; phase < 2; phase++)
                {
                    eventsField.SetValue(core, original);
                    Assert.IsTrue(Issue(BroadcastAction.Rally));
                    yield return new WaitForFixedUpdate();
                    Assert.That(originalReceipts, Has.Count.EqualTo(phase + 1));
                    long oldId = originalReceipts[phase].OrderId;
                    Assert.That(originalReceipts[phase].Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));

                    if (phase == 0) { Assert.IsTrue(Issue(BroadcastAction.ReleaseOrder)); }
                    eventsField.SetValue(core, replacement);
                    if (phase == 1) { Assert.IsTrue(Issue(BroadcastAction.ReleaseOrder)); }
                    Assert.IsTrue(Issue(BroadcastAction.Rally));
                    yield return new WaitForFixedUpdate();
                    Assert.That(replacementReceipts, Has.Count.EqualTo(2 * phase + 1),
                        "A cancellation belongs to its issuer's session even if release is processed in the replacement session.");
                    FieldOrderReceipt pending = replacementReceipts[2 * phase];
                    Assert.That(pending.Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
                    Assert.That(pending.OrderId, Is.EqualTo(oldId), "The sessions deliberately reuse an order ID.");
                    Assert.That(pending.Recipient, Is.EqualTo(scout.Actor));

                    Assert.IsTrue(Issue(BroadcastAction.ReleaseOrder));
                    yield return new WaitForFixedUpdate();
                    Assert.That(replacementReceipts, Has.Count.EqualTo(2 * phase + 2));
                    Assert.That(replacementReceipts[2 * phase + 1].Status, Is.EqualTo(FieldOrderReceiptStatus.Cancelled));
                    Assert.That(replacementReceipts[2 * phase + 1].OrderId, Is.EqualTo(pending.OrderId));
                }

                eventsField.SetValue(core, null);
                Assert.IsFalse(Issue(BroadcastAction.Rally));
            }
            finally { eventsField.SetValue(core, original); }

            bool Issue(BroadcastAction action) => inEncounter
                ? encounter.TryIssue(knight, action)
                : _deployment.TryIssueExplorationOrder(knight, action);
        }

        private CharacterActor3D PrepareOrderGroup(CharacterActor3D knight, EncounterCombat3D encounter = null)
        {
            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);
            _floor.gameObject.layer = LayerMask.NameToLayer("Ground");
            SetSerializedField(_deployment, "followGroundLayers", (LayerMask)(1 << _floor.gameObject.layer));
            SetSerializedField(_deployment, "followObstructionLayers", (LayerMask)(1 << _floor.gameObject.layer));
            Configure(encounter, knight);
            Physics.SyncTransforms();
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            _deployment.CopyActiveSummons(_summons);
            return GetUnit(_summons[0].Actor);
        }

        private Camera OrderCamera(Vector3 target)
        {
            Camera camera = NewObject("Field order camera", target + new Vector3(1.5f, 7f, -4f)).AddComponent<Camera>();
            camera.transform.LookAt(target);
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.pixelRect = new Rect(0f, 0f, 640f, 480f);
            return camera;
        }

        private AttackInfo CreateOrderMelee()
        {
            var motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { preMotionDuration = 0.1f, activeMotionDuration = 0.15f, recoveryDuration = 0.15f };
            var attack = ScriptableObject.CreateInstance<AttackInfo>();
            attack.motion = motion;
            attack.attackElement = Element.Slash;
            attack.damageMultiplier = 1f;
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee,
                localCenter = new Vector3(0f, 0.95f, 1.2f),
                halfExtents = new Vector3(0.7f, 0.75f, 1.2f),
                targetLayers = LayerMask.GetMask("Default"),
                obstructionLayers = LayerMask.GetMask("Ground"),
            };
            _assets.Add(motion);
            _assets.Add(attack);
            return attack;
        }

        private sealed class ExplorationOrderKeyboard : IDisposable
        {
            private readonly InputTestFixture _devices = new ProjectWideInputTestFixture();
            private readonly CharacterActor3D _knight;
            private readonly InputActionAsset _actions;
            private readonly Keyboard _keyboard;
            private readonly Mouse _mouse;
            private readonly Camera _camera;

            public PlayerCharacterInput3D Adapter { get; }

            public ExplorationOrderKeyboard(CharacterActor3D knight, ExpeditionSummonDeployment3D deployment, Camera camera)
            {
#if UNITY_EDITOR
                InputActionAsset source = UnityEditor.AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions");
#else
                InputActionAsset source = InputSystem.actions;
#endif
                string shippedActions = source.ToJson();
                _devices.Setup();
                _knight = knight;
                _camera = camera;
                _keyboard = InputSystem.AddDevice<Keyboard>();
                _mouse = InputSystem.AddDevice<Mouse>();
                _actions = InputActionAsset.FromJson(shippedActions);
                PlayerInput input = knight.gameObject.AddComponent<PlayerInput>();
                input.actions = _actions;
                input.defaultActionMap = "Player";
                input.camera = camera;
                input.neverAutoSwitchControlSchemes = true;
                Adapter = knight.gameObject.AddComponent<PlayerCharacterInput3D>();
                SetSerializedField(Adapter, "explorationOrders", deployment);
                knight.gameObject.SetActive(true);
                input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, _mouse);
            }

            public void Aim(Vector3 point)
            {
                Physics.SyncTransforms();
                InputSystem.QueueStateEvent(_mouse, new MouseState { position = _camera.WorldToScreenPoint(point) });
                InputSystem.Update();
            }

            public void Tap(double duration = 0.08)
            {
                Press(true);
                Release(duration);
            }

            public void Release(double duration)
            {
                _devices.currentTime += duration;
                Press(false);
            }

            public void Press(bool pressed)
            {
                InputSystem.QueueStateEvent(_keyboard, pressed ? new KeyboardState(Key.F) : new KeyboardState());
                InputSystem.Update();
            }

            public void Dispose()
            {
                _knight.gameObject.SetActive(false);
                Object.Destroy(_actions);
                _devices.TearDown();
            }
        }
    }
}
