using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionMechanism3DPlayTests
    {
        private readonly List<ScriptableObject> _assets = new();
        private Scene _previous;
        private Scene _room;
        private CharacterActor3D _knight;
        private static readonly WaitForFixedUpdate s_Step = new();

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _previous = SceneManager.GetActiveScene();
            _room = SceneManager.CreateScene(nameof(ExpeditionMechanism3DPlayTests), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_room);
            new GameObject("World").AddComponent<GameManager>();
            _knight = Actor(Vector3.zero, CharacterFeature.Player);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            if (_previous.isLoaded) { SceneManager.SetActiveScene(_previous); }
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator Timer_StandingNearAClosedGate_RestoreCannotGrantPassage()
        {
            PassageGate3D gate = Gate();
            Set(gate, "passage", Box(new Vector3(0, 1, 6), new Vector3(3, 3, 2), true));
            ExpeditionSavePoint3D.PlaceKnight(_knight, Vector3.forward * 5.18f, Quaternion.identity);
            yield return s_Step;
            Assert.IsFalse(gate.IsOpen);
            Assert.NotNull(GameManager.Saves.Save(0));
            gate.gameObject.SetActive(false);
            gate.gameObject.SetActive(true);
            Assert.IsFalse(gate.IsOpen, "戸口の手前で再有効化");
            gate.OpenTemporarily();
            yield return Steps(9);
            Assert.IsTrue(gate.IsOpen, "通過中は期限を過ぎても閉じない");
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return s_Step;
            Assert.IsFalse(gate.IsOpen, "ロード時は手前の待機者だけで開かない");
            gate.OpenTemporarily();
            ExpeditionSavePoint3D.PlaceKnight(_knight, Vector3.forward * 6f, Quaternion.identity);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return s_Step;
            Assert.IsTrue(gate.IsOpen, "戸口にいる本人は挟まない");
        }

        [UnityTest]
        public IEnumerator Timer_AlliesOnOppositeSides_WaitsUntilTheyLeaveTheApproachTogether()
        {
            PassageGate3D gate = Gate();
            Set(gate, "partyRoute", Box(new Vector3(0, 1, 6), new Vector3(3, 3, 6), true));
            ExpeditionSavePoint3D.PlaceKnight(_knight, Vector3.forward * 8, Quaternion.identity);
            CharacterActor3D follower = Actor(Vector3.forward * 4, CharacterFeature.Summon);
            gate.OpenTemporarily();
            yield return Steps(9);
            Assert.Zero(gate.Remaining);
            Assert.IsTrue(gate.IsOpen, "戸口だけが空いた時点では隊列を分断しない");
            ExpeditionSavePoint3D.PlaceKnight(follower, Vector3.forward * 7, Quaternion.identity);
            yield return s_Step;
            Assert.IsFalse(gate.IsOpen);
        }

        [UnityTest]
        public IEnumerator Recovery_BridgeControlledFromAnotherObject_CannotReplaceTheFixedShore()
        {
            Floor(Vector3.zero);
            Vector3 bridgeFeet = Vector3.right * 6;
            BoxCollider deck = Floor(bridgeFeet);
            RotatingBridge3D bridge = Inactive<RotatingBridge3D>();
            Set(bridge, "pivot", deck.transform);
            Set(bridge, "deck", deck);
            ConfigureStops(bridge, new GameObject("North"), new GameObject("West"));
            BoxCollider water = Box(Vector3.down * 4f, Vector3.one, true);
            FallRecovery3D recovery = Inactive<FallRecovery3D>();
            Set(recovery, "volume", water);
            recovery.gameObject.SetActive(true);
            Stand(_knight, Vector3.zero);
            yield return s_Step;
            Stand(_knight, bridgeFeet);
            yield return s_Step;
            ExpeditionSavePoint3D.PlaceKnight(_knight, water.transform.position, Quaternion.identity);
            yield return s_Step;
            Assert.That(_knight.Motor.FeetPosition.sqrMagnitude, Is.LessThan(.1f));
        }

        [UnityTest]
        public IEnumerator Recovery_WaterAndMissingDock_UseSafeFloorWithoutResettingProgress()
        {
            BoxCollider pier = Floor(Vector3.zero);
            Floor(Vector3.right * 7f);
            BoxCollider water = Box(new Vector3(0f, -2f, 5f), new Vector3(5f, 2f, 3f), true);
            RecoveryPoint3D fallback = Point(Vector3.right * 7f).gameObject.AddComponent<RecoveryPoint3D>();
            FallRecovery3D recovery = Inactive<FallRecovery3D>();
            Set(recovery, "volume", water);
            Set(recovery, "fallback", new[] { fallback });
            recovery.gameObject.SetActive(true);
            GameManager.Flags.SetLocalFlag(_room.name, "chest", true);
            Stand(_knight, Vector3.zero);
            yield return s_Step;
            Drop();
            yield return s_Step;
            Assert.That(_knight.Motor.FeetPosition.sqrMagnitude, Is.LessThan(.04f));
            Assert.AreEqual(Vector3.zero, _knight.Motor.Velocity);

            pier.enabled = false;
            Drop();
            yield return s_Step;
            Assert.That(_knight.Motor.FeetPosition.x, Is.EqualTo(7f).Within(.05f));
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(_room.name, "chest"));
            // 判定範囲外の下層は通常の着地。
            Vector3 lower = new Vector3(-7f, -4f, 0f);
            Floor(lower);
            Stand(_knight, lower);
            yield return s_Step;
            Assert.That(_knight.Motor.FeetPosition.y, Is.LessThan(-3.8f));

            void Drop()
            {
                ExpeditionSavePoint3D.PlaceKnight(_knight, water.transform.position, Quaternion.identity);
                _knight.Motor.Simulate(Vector3.zero, false, .1f);
                Assert.Less(_knight.Motor.Velocity.y, 0f);
            }
        }

        [UnityTest]
        public IEnumerator RopeLadder_OpensOnlyFromAbove_RejectsBlockedLandingAndRestoresPerSlot()
        {
            Vector3 upper = new Vector3(0f, 3f, 3f);
            Floor(Vector3.zero);
            Floor(upper, 2f);
            Ladder3D ladder = Inactive<Ladder3D>();
            NpcInteraction3D bottom = Point(Vector3.zero).gameObject.AddComponent<NpcInteraction3D>();
            NpcInteraction3D top = Point(upper).gameObject.AddComponent<NpcInteraction3D>();
            GameObject rope = new GameObject("Rope");
            Set(ladder, "bottom", bottom);
            Set(ladder, "top", top);
            Set(ladder, "deployed", rope);
            Set(ladder, "flagId", "rope");
            Set(ladder, "speed", 20f);
            ladder.gameObject.SetActive(true);
            Stand(_knight, Vector3.zero);
            yield return s_Step;
            Assert.IsFalse(bottom.TryInteract(_knight));
            Assert.IsFalse(rope.activeSelf);
            Assert.NotNull(GameManager.Saves.Save(1));
            Stand(_knight, upper);
            Assert.IsTrue(top.TryInteract(_knight));
            Assert.IsTrue(rope.activeSelf);
            Assert.NotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(top.TryInteract(_knight));
            yield return Steps(25);
            Assert.That(_knight.Motor.FeetPosition.y, Is.LessThan(.2f));
            CharacterActor3D ally = Actor(upper, CharacterFeature.Summon);
            Stand(ally, upper);
            Assert.IsFalse(bottom.TryInteract(_knight));
            ally.gameObject.SetActive(false);
            Assert.IsTrue(bottom.TryInteract(_knight));
            yield return Steps(25);
            Assert.That(_knight.Motor.FeetPosition.y, Is.EqualTo(3f).Within(.2f));
            Assert.IsTrue(GameManager.Saves.Load(1));
            yield return s_Step;
            Assert.IsFalse(rope.activeSelf);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return s_Step;
            Assert.IsTrue(rope.activeSelf);
        }

        [UnityTest]
        public IEnumerator Plate_DeduplicatesContactsAndClearsOnDismissal_LatchSurvivesReload()
        {
            BoxCollider floor = Floor(Vector3.zero);
            PassageGate3D gate = Gate();
            PressurePlate3D plate = Plate(floor, gate);
            Stand(_knight, Vector3.zero);
            CharacterActor3D ally = Actor(Vector3.right, CharacterFeature.Summon);
            Stand(ally, Vector3.right);
            ally.gameObject.AddComponent<SphereCollider>().isTrigger = true;
            yield return Steps(2);
            Assert.AreEqual(2, plate.Occupants);
            Assert.IsTrue(gate.IsOpen);
            _knight.Motor.Simulate(Vector3.zero, true, .02f);
            yield return s_Step;
            Assert.AreEqual(1, plate.Occupants);
            ally.gameObject.SetActive(false);
            yield return Steps(2);
            Assert.IsFalse(gate.IsOpen);
            gate.LatchOpen();
            Assert.NotNull(GameManager.Saves.Save(0));
            plate.gameObject.SetActive(false);
            gate.gameObject.SetActive(false);
            gate.gameObject.SetActive(true);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return Steps(2);
            Assert.IsTrue(gate.IsOpen);
            Assert.Zero(plate.Occupants);
        }

        [UnityTest]
        public IEnumerator Timer_RestartPauseAndStraddler_UseOneDeadlineAndWaitForClearance()
        {
            PassageGate3D gate = Gate();
            yield return s_Step;
            gate.OpenTemporarily();
            yield return Steps(4);
            gate.OpenTemporarily();
            yield return Steps(3);
            Assert.IsTrue(gate.IsOpen);
            Time.timeScale = 0f;
            float before = gate.Remaining;
            yield return null;
            yield return null;
            Assert.AreEqual(before, gate.Remaining);
            Time.timeScale = 1f;
            CharacterActor3D sister = Actor(Vector3.forward * 6f, CharacterFeature.Companion);
            yield return Steps(6);
            Assert.Zero(gate.Remaining);
            Assert.IsTrue(gate.IsOpen);
            sister.gameObject.SetActive(false);
            yield return s_Step;
            Assert.IsFalse(gate.IsOpen);
            gate.OpenTemporarily();
            gate.gameObject.SetActive(false);
            Assert.IsFalse(gate.IsOpen);
            gate.gameObject.SetActive(true);
            yield return s_Step;
            Assert.IsFalse(gate.IsOpen);
            gate.OpenTemporarily();
            gate.LatchOpen();
            yield return Steps(10);
            Assert.IsTrue(gate.IsOpen);
        }

        [UnityTest]
        public IEnumerator Crate_PushStopsBeforeWall_WeightsPlateSupportsAndBlocksFire()
        {
            Floor(Vector3.zero);
            BoxCollider pad = Floor(Vector3.forward * 4f);
            PassageGate3D gate = Gate();
            PressurePlate3D plate = Plate(pad, gate);
            BoxCollider box = Box(new Vector3(0, .5f, 1), Vector3.one);
            PushCrate3D crate = box.gameObject.AddComponent<PushCrate3D>();
            Box(new Vector3(0, 1, 4f), new Vector3(3f, 2f, .3f));
            Stand(_knight, Vector3.zero);
            yield return s_Step;
            for (int i = 0; i < 100; i++)
            {
                _knight.Motor.SimulatePlayerStep(Vector3.forward, false, Time.fixedDeltaTime, _knight, GameManager.Actions);
                yield return s_Step;
            }
            Assert.That(box.bounds.center.z, Is.InRange(2.55f, 3.36f));
            Stand(_knight, Vector3.zero);
            yield return Steps(2);
            Assert.AreEqual(1, plate.Occupants);
            Assert.IsTrue(gate.IsOpen);
            Assert.IsTrue(_room.GetPhysicsScene().Raycast(Vector3.up * .6f + Vector3.forward, Vector3.forward, out RaycastHit hit, 3f));
            Assert.AreEqual(box, hit.collider);
            Stand(_knight, box.bounds.center + Vector3.up * .5f);
            Assert.AreEqual(box, _knight.Motor.Ground.Surface);
            crate.ResetPosition();
            Assert.That(box.transform.position.z, Is.GreaterThan(2f), "乗っている間は動かさない");
            Stand(_knight, Vector3.zero);
            CharacterActor3D ally = Actor(Vector3.forward, CharacterFeature.Summon);
            Stand(ally, Vector3.forward);
            crate.ResetPosition();
            Assert.Greater(box.transform.position.z, 2f, "初期位置にいる仲間を押し出さない");
            Stand(ally, new Vector3(1.2f, 0f, 3f));
            yield return Steps(2);
            Assert.AreEqual(2, plate.Occupants);
            crate.ResetPosition();
            yield return Steps(2);
            Assert.AreEqual(1, plate.Occupants);
            Assert.IsTrue(gate.IsOpen);
            ally.gameObject.SetActive(false);
            yield return Steps(2);
            Assert.That(box.transform.position.z, Is.EqualTo(1f).Within(.01f));
            Assert.IsFalse(gate.IsOpen);
        }

        [UnityTest]
        public IEnumerator Bridge_SweepOccupiedOrMoving_RejectsInputAndRestoresLastDock()
        {
            RotatingBridge3D bridge = Inactive<RotatingBridge3D>();
            Transform pivot = Point(Vector3.zero);
            GameObject first = new GameObject("West");
            GameObject second = new GameObject("North");
            Set(bridge, "pivot", pivot);
            Set(bridge, "secondAngles", new Vector3(0, 90, 0));
            ConfigureStops(bridge, first, second);
            yield return s_Step;
            bridge.Toggle();
            Assert.IsFalse(bridge.IsMoving);
            ExpeditionSavePoint3D.PlaceKnight(_knight, Vector3.right * 6f, Quaternion.identity);
            bridge.Toggle();
            bridge.Toggle();
            Assert.IsTrue(bridge.IsMoving);
            Assert.IsFalse(first.activeSelf || second.activeSelf);
            yield return Steps(9);
            Assert.That(pivot.eulerAngles.y, Is.EqualTo(90f).Within(.01f));
            Assert.IsTrue(second.activeSelf);
            bridge.Toggle();
            yield return s_Step;
            Assert.NotNull(GameManager.Saves.Save(0));
            yield return Steps(9);
            Assert.IsTrue(first.activeSelf);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return s_Step;
            Assert.IsTrue(second.activeSelf);
            Assert.IsFalse(bridge.IsMoving);
        }

        [UnityTest]
        public IEnumerator Drawbridge_StopsForAnIntruder_AndEnablesItsDeckOnlyWhenDocked()
        {
            RotatingBridge3D bridge = Inactive<RotatingBridge3D>();
            Transform pivot = Point(Vector3.zero);
            BoxCollider deck = Floor(Vector3.forward, 2f);
            deck.transform.SetParent(pivot);
            Set(bridge, "pivot", pivot);
            Set(bridge, "deck", deck);
            Set(bridge, "secondAngles", Vector3.left * 90f);
            GameObject rail = new GameObject("Rail");
            Set(bridge, "firstFence", rail);
            ConfigureStops(bridge, new GameObject("Lowered"), new GameObject("Raised"));
            ExpeditionSavePoint3D.PlaceKnight(_knight, Vector3.right * 6f, Quaternion.identity);
            bridge.Toggle();
            yield return s_Step;
            Assert.IsFalse(deck.enabled);
            Assert.IsTrue(rail.activeSelf);
            Quaternion rotation = pivot.rotation;
            CharacterActor3D summon = Actor(Vector3.zero, CharacterFeature.Summon);
            yield return Steps(7);
            Assert.AreEqual(rotation, pivot.rotation);
            Assert.IsTrue(bridge.IsMoving);
            summon.gameObject.SetActive(false);
            yield return Steps(8);
            Assert.IsTrue(bridge.AtSecond && rail.activeSelf);
            Assert.That(Vector3.Dot(pivot.forward, Vector3.up), Is.GreaterThan(.999f));
            bridge.Toggle();
            yield return Steps(8);
            Assert.IsFalse(bridge.AtSecond || rail.activeSelf);
            Assert.IsTrue(deck.enabled);
            Assert.AreEqual(Quaternion.identity, pivot.rotation);
        }

        [UnityTest]
        public IEnumerator Water_RejectsRefillOnParty_ChangesFloorAndWaterTogetherAcrossSlots()
        {
            WaterLevel3D sluice = Inactive<WaterLevel3D>();
            Transform surface = Point(Vector3.zero);
            GameObject deep = new GameObject("Drowning volume");
            GameObject shallow = new GameObject("Stairs");
            Set(sluice, "water", surface);
            Set(sluice, "drop", 3f);
            ConfigureStops(sluice, deep, shallow);
            ExpeditionSavePoint3D.PlaceKnight(_knight, Vector3.right * 6f, Quaternion.identity);
            yield return s_Step;
            Assert.IsTrue(deep.activeSelf);
            Assert.NotNull(GameManager.Saves.Save(1));
            sluice.Toggle();
            sluice.Toggle();
            yield return Steps(9);
            Assert.IsTrue(shallow.activeSelf);
            Assert.IsFalse(deep.activeSelf);
            Assert.That(surface.position.y, Is.EqualTo(-3f).Within(.01f));
            CharacterActor3D ally = Actor(Vector3.zero, CharacterFeature.Summon);
            sluice.Toggle();
            Assert.IsFalse(sluice.IsMoving);
            GameManager.Flags.SetLocalFlag(_room.name, "chest", true);
            Assert.NotNull(GameManager.Saves.Save(0));
            ally.gameObject.SetActive(false);
            sluice.Toggle();
            yield return Steps(9);
            Assert.IsTrue(deep.activeSelf);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return s_Step;
            Assert.IsTrue(shallow.activeSelf);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(_room.name, "chest"));
            Assert.IsTrue(GameManager.Saves.Load(1));
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(_room.name, "chest"));
            yield return s_Step;
            Assert.IsTrue(deep.activeSelf);
            Assert.AreEqual(0f, surface.position.y);
        }

        [UnityTest]
        public IEnumerator Recovery_ThinEdgeAndClosedShortcut_KeepTheLastStableFootprint()
        {
            BoxCollider pier = Floor(Vector3.zero);
            Vector3 gated = new(7f, 0f, 0f);
            Floor(gated);
            Floor(-gated);
            BoxCollider water = Box(new Vector3(0f, -2f, 5f), new Vector3(5f, 2f, 3f), true);
            RecoveryPoint3D shortcut = Point(gated).gameObject.AddComponent<RecoveryPoint3D>();
            Set(shortcut, "conditions", new FlagConditionSet(FlagConditionMode.All,
                new FlagCondition(FlagConditionScope.MapLocal, "shortcut")));
            RecoveryPoint3D fallback = Point(-gated).gameObject.AddComponent<RecoveryPoint3D>();
            FallRecovery3D recovery = Inactive<FallRecovery3D>();
            Set(recovery, "volume", water);
            Set(recovery, "fallback", new[] { shortcut, fallback });
            recovery.gameObject.SetActive(true);
            Stand(_knight, Vector3.zero);
            yield return s_Step;
            Stand(_knight, Vector3.forward * 1.96f);
            yield return s_Step;
            ExpeditionSavePoint3D.PlaceKnight(_knight, water.transform.position, Quaternion.identity);
            yield return s_Step;
            Assert.That(_knight.Motor.FeetPosition.sqrMagnitude, Is.LessThan(.1f));
            pier.enabled = false;
            ExpeditionSavePoint3D.PlaceKnight(_knight, water.transform.position, Quaternion.identity);
            yield return s_Step;
            Assert.That(_knight.Motor.FeetPosition.x, Is.EqualTo(-7f).Within(.01f));
            GameManager.Flags.SetLocalFlag(_room.name, "shortcut", true);
            BoxCollider ceiling = Box(gated + Vector3.up, Vector3.one);
            Physics.SyncTransforms();
            ExpeditionSavePoint3D.PlaceKnight(_knight, water.transform.position, Quaternion.identity);
            yield return s_Step;
            Assert.That(_knight.Motor.FeetPosition.x, Is.EqualTo(-7f).Within(.01f));
            ceiling.enabled = false;
            ExpeditionSavePoint3D.PlaceKnight(_knight, water.transform.position, Quaternion.identity);
            yield return s_Step;
            Assert.That(_knight.Motor.FeetPosition.x, Is.EqualTo(7f).Within(.01f));
        }

        [UnityTest]
        public IEnumerator Ladder_CancelOrLoseDestination_ReturnsToOriginWithControls()
        {
            Vector3 upper = new(0f, 3f, 3f);
            Floor(Vector3.zero);
            BoxCollider platform = Floor(upper, 2f);
            Ladder3D ladder = Inactive<Ladder3D>();
            NpcInteraction3D bottom = Point(Vector3.zero).gameObject.AddComponent<NpcInteraction3D>();
            Set(ladder, "bottom", bottom);
            Set(ladder, "top", Point(upper).gameObject.AddComponent<NpcInteraction3D>());
            ladder.gameObject.SetActive(true);
            Stand(_knight, Vector3.zero);
            Assert.IsTrue(bottom.TryInteract(_knight));
            yield return Steps(8);
            Assert.Greater(_knight.Motor.FeetPosition.y, .25f);
            ladder.Cancel();
            yield return s_Step;
            Assert.IsNull(_knight.Motor.Ladder);
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.IsTrue(bottom.TryInteract(_knight));
            yield return Steps(6);
            platform.enabled = false;
            yield return Steps(120);
            Assert.IsNull(_knight.Motor.Ladder);
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.That(_knight.Motor.FeetPosition.sqrMagnitude, Is.LessThan(.1f));
        }

        [UnityTest]
        public IEnumerator Timer_ConfusedEnemyInDoorway_StillHasABody()
        {
            PassageGate3D gate = Gate();
            gate.OpenTemporarily();
            CharacterActor3D enemy = Actor(Vector3.forward * 6f, CharacterFeature.Minion, CharacterBelong.Enemy);
            Assert.IsTrue(GameManager.StatusEffects.Apply(enemy.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Confusion, duration = 2f }));
            Assert.IsTrue(GameManager.Data.GetFlags(enemy.Actor.Hash).IsConfusedEnemy);
            yield return Steps(9);
            Assert.IsTrue(gate.IsOpen);
            enemy.gameObject.SetActive(false);
            yield return s_Step;
            Assert.IsFalse(gate.IsOpen);
        }

        [UnityTest]
        public IEnumerator Timer_KeepOriginalDeadlineAndClearOnLoad_SeparatesCooldownFromOpenDuration()
        {
            PassageGate3D gate = Gate();
            Set(gate, "allowRestart", false);
            Assert.NotNull(GameManager.Saves.Save(0));
            gate.OpenTemporarily();
            yield return Steps(4);
            gate.OpenTemporarily();
            yield return Steps(4);
            Assert.IsFalse(gate.IsOpen);
            gate.OpenTemporarily();
            Assert.IsTrue(gate.IsOpen);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return s_Step;
            Assert.IsFalse(gate.IsOpen);
            gate.OpenTemporarily();
            yield return Steps(3);
            Assert.IsTrue(gate.IsOpen);
        }

        private void ConfigureStops(TwoStopMechanism3D mechanism, GameObject first, GameObject second)
        {
            Set(mechanism, "firstAccess", first);
            Set(mechanism, "secondAccess", second);
            Set(mechanism, "flagId", "stop");
            Set(mechanism, "duration", Time.fixedDeltaTime * 6f);
            Set(mechanism, "clearance", Box(Vector3.zero, Vector3.one * 5f, true));
            mechanism.gameObject.SetActive(true);
        }

        private PassageGate3D Gate()
        {
            PassageGate3D gate = Inactive<PassageGate3D>();
            Set(gate, "barrier", Box(new Vector3(0f, 1f, 6f), new Vector3(2f, 2f, .4f)));
            Set(gate, "flagId", "latch");
            Set(gate, "duration", Time.fixedDeltaTime * 6f);
            Set(gate, "allowRestart", true);
            gate.gameObject.SetActive(true);
            return gate;
        }

        private static PressurePlate3D Plate(BoxCollider floor, PassageGate3D gate)
        {
            PressurePlate3D plate = Inactive<PressurePlate3D>();
            Set(plate, "surface", floor);
            Set(plate, "gate", gate);
            Set(plate, "targets", MechanismTargets.Knight | MechanismTargets.Summon | MechanismTargets.Crate);
            plate.gameObject.SetActive(true);
            return plate;
        }

        private static T Inactive<T>() where T : Component
        {
            GameObject root = new GameObject(typeof(T).Name);
            root.SetActive(false);
            return root.AddComponent<T>();
        }

        private static void Set(Component target, string field, object value)
        {
            System.Type type = target.GetType();
            FieldInfo info = null;
            while (type != null && info == null)
            {
                info = type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
                type = type.BaseType;
            }
            Assert.NotNull(info, field);
            info.SetValue(target, value);
        }

        private static IEnumerator Steps(int count)
        {
            for (int i = 0; i < count; i++) { yield return s_Step; }
        }

        private static Transform Point(Vector3 point)
        {
            Transform marker = new GameObject("Marker").transform;
            marker.position = point;
            return marker;
        }

        private CharacterActor3D Actor(Vector3 feet, CharacterFeature feature, CharacterBelong belong = CharacterBelong.Ally)
        {
            GameObject body = new GameObject(feature.ToString());
            body.SetActive(false);
            body.transform.position = feet + Vector3.up * .04f;
            CharacterController capsule = body.AddComponent<CharacterController>();
            capsule.height = 1.6f;
            capsule.radius = .3f;
            capsule.center = Vector3.up * .8f;
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(belong, feature);
            _assets.Add(info);
            actor.SetCharacterInfoForTest(info);
            body.SetActive(true);
            return actor;
        }

        private static void Stand(CharacterActor3D actor, Vector3 feet)
        {
            ExpeditionSavePoint3D.PlaceKnight(actor, feet + Vector3.up * .04f, Quaternion.identity);
            for (int i = 0; i < 8; i++) { actor.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
            Assert.IsTrue(actor.Motor.IsGrounded);
        }

        private static BoxCollider Floor(Vector3 at, float size = 4f)
            => Box(at - Vector3.up * .1f, new Vector3(size, .2f, size));

        private static BoxCollider Box(Vector3 at, Vector3 size, bool trigger = false)
        {
            BoxCollider box = Point(at).gameObject.AddComponent<BoxCollider>();
            box.size = size;
            box.isTrigger = trigger;
            return box;
        }
    }
}
