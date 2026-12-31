#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredPassage_ReenablingBoundaryImmediatelyMatchesLoadedAndUnloadedFloor()
        {
            yield return LoadMock();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            AreaBoundaryTrigger3D entrance = Find<AreaBoundaryTrigger3D>("Load passage A from mine");
            var barrier = (BoxCollider)new SerializedObject(entrance).FindProperty("passageBarrier").objectReferenceValue;
            Assert.IsTrue(barrier.enabled);

            entrance.gameObject.SetActive(false);
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            Assert.IsTrue(barrier.enabled);
            entrance.gameObject.SetActive(true);
            Assert.IsFalse(barrier.enabled, "An available floor must open the passage during OnEnable.");

            entrance.gameObject.SetActive(false);
            Assert.IsTrue(streaming.Orchestrator.TryActivateLoadedArea(streaming.Orchestrator.PersistentScene));
            Assert.IsTrue(streaming.RequestAreaUnload(k_PassageA));
            float deadline = Time.realtimeSinceStartup + 5f;
            while (streaming.Orchestrator.IsLoaded(k_PassageA) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(streaming.Orchestrator.IsLoaded(k_PassageA));
            Assert.IsFalse(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
            Assert.IsFalse(barrier.enabled);
            entrance.gameObject.SetActive(true);
            Assert.IsTrue(barrier.enabled, "An absent floor must close the passage during OnEnable.");
        }

        [UnityTest]
        public IEnumerator AuthoredPassages_WalkingOutAndBackRestoresMineAndReleasesBothFloors()
        {
            using ModalTestInput routing = new();
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Gamepad", pad);
            var areas = GameManager.LevelStreaming.Orchestrator;
            var arrivals = new List<string>();
            using var transitions = GameManager.Events.OnAreaTransition.Subscribe(pair => arrivals.Add(pair.toAreaId));
            yield return WalkTo(9.8f);
            float deadline = Time.realtimeSinceStartup + 5f;
            while (areas.IsLoaded(k_PassageA) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(areas.IsLoaded(k_PassageA));
            Assert.AreEqual(k_PassageB, areas.ActiveScene);
            yield return new WaitForSeconds(0.45f);
            Assert.IsTrue(sister.isActiveAndEnabled);
            Assert.That(sister.Motor.FeetPosition.x, Is.EqualTo(knight.Motor.FeetPosition.x).Within(0.1f));
            Assert.That(knight.Motor.FeetPosition.z - sister.Motor.FeetPosition.z, Is.InRange(1f, 2f));

            yield return WalkTo(-2f);
            Assert.That(Mathf.Abs(knight.Motor.FeetPosition.x), Is.LessThan(0.3f));
            Assert.IsTrue(sister.Motor.IsGrounded);
            Assert.That(sister.Motor.FeetPosition.z, Is.LessThan(1f));
            deadline = Time.realtimeSinceStartup + 5f;
            while ((areas.IsLoaded(k_PassageA) || areas.IsLoaded(k_PassageB)) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.AreEqual(areas.PersistentScene, areas.ActiveScene);
            Assert.AreEqual(k_Mock, GameManager.Flags.CurrentMapId);
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(_mock));
            Assert.IsFalse(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
            Assert.IsFalse(SceneManager.GetSceneByPath(k_PassageB).isLoaded);
            CollectionAssert.AreEqual(new[] { k_PassageA, k_PassageB, k_PassageA, areas.PersistentScene }, arrivals);

            yield return WalkTo(8f);
            Assert.AreEqual(k_PassageB, areas.ActiveScene);
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene.path, Is.EqualTo(k_PassageB));

            IEnumerator WalkTo(float z)
            {
                float sign = Mathf.Sign(z - knight.Motor.FeetPosition.z);
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.up * sign });
                InputSystem.Update();
                for (int i = 0; i < 350 && sign * (z - knight.Motor.FeetPosition.z) > 0f; i++)
                {
                    yield return new WaitForFixedUpdate();
                }
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.Update();
                Assert.That(sign * (z - knight.Motor.FeetPosition.z), Is.LessThanOrEqualTo(0f),
                    $"目標 Z={z}、騎士 {knight.Motor.FeetPosition}、シスター {sister.Motor.FeetPosition}");
            }
        }

        [UnityTest]
        public IEnumerator AuthoredPassages_HeldMovementWaitsForBothDestinationFloors()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            LevelStreamingController streaming = GameManager.LevelStreaming;
            PlaceKnight(knight, new Vector3(0f, 0.04f, -1f));
            streaming.enabled = false; // Keep the normal queue pending while physics and movement continue.
            yield return HoldTravelDirection(knight, Vector3.forward, 60);
            Assert.IsTrue(streaming.Orchestrator.IsAreaLoadPending(k_PassageA));
            Assert.That(knight.Motor.FeetPosition.z, Is.InRange(0.1f, 1.5f));
            Assert.IsTrue(knight.Motor.IsGrounded);
            Assert.AreEqual(_mock, knight.Motor.Ground.Surface.gameObject.scene);
            streaming.enabled = true;
            yield return WalkForward(knight, 4f);
            Assert.AreEqual(k_PassageA, knight.Motor.Ground.Surface.gameObject.scene.path);

            streaming.enabled = false;
            yield return HoldTravelDirection(knight, Vector3.forward, 65);
            Assert.IsTrue(streaming.Orchestrator.IsAreaLoadPending(k_PassageB));
            Assert.That(knight.Motor.FeetPosition.z, Is.InRange(5.6f, 7.5f));
            Assert.IsTrue(knight.Motor.IsGrounded);
            Assert.AreEqual(k_PassageA, knight.Motor.Ground.Surface.gameObject.scene.path);
            streaming.enabled = true;
            yield return WalkForward(knight, 8f);
            Assert.AreEqual(k_PassageB, knight.Motor.Ground.Surface.gameObject.scene.path);
        }

        [UnityTest]
        public IEnumerator AuthoredPassages_ReturningWhileFirstLoadIsPendingKeepsTheMineActive()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            LevelStreamingController streaming = GameManager.LevelStreaming;
            streaming.enabled = false;
            PlaceKnight(knight, new Vector3(0f, 0.04f, -1f));
            yield return HoldTravelDirection(knight, Vector3.forward, 40);
            Assert.IsTrue(streaming.Orchestrator.IsAreaLoadPending(k_PassageA));
            yield return HoldTravelDirection(knight, Vector3.back, 70);
            Assert.That(knight.Motor.FeetPosition.z, Is.LessThan(-1.8f));
            bool released = false;
            streaming.Orchestrator.OnAreaUnloadCompleted += scene => released |= scene == k_PassageA;
            streaming.enabled = true;
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!released && Time.realtimeSinceStartup < deadline)
            {
                knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(released);
            Assert.AreEqual(streaming.Orchestrator.PersistentScene, streaming.Orchestrator.ActiveScene);
            Assert.AreEqual(k_Mock, GameManager.Flags.CurrentMapId);
            Assert.IsFalse(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
        }

        [UnityTest]
        public IEnumerator AuthoredPassage_FailedDestinationKeepsItsApproachWalkable()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            const string missing = "Passage missing from the build";
            var boundary = new SerializedObject(Find<AreaBoundaryTrigger3D>("Load passage A from mine"));
            boundary.FindProperty("sceneToLoad").stringValue = missing;
            boundary.ApplyModifiedPropertiesWithoutUndo();
            PlaceKnight(knight, new Vector3(0f, 0.04f, -1f));
            LogAssert.Expect(LogType.Error, $"[LevelStreamingController] Scene load failed for '{missing}'. No fallback scene configured.");
            yield return HoldTravelDirection(knight, Vector3.forward, 65);
            Assert.That(knight.Motor.FeetPosition.z, Is.InRange(0.1f, 1.5f));
            Assert.IsTrue(knight.Motor.IsGrounded);
            Assert.IsFalse(GameManager.LevelStreaming.Orchestrator.IsAreaLoadPending(missing));
            yield return HoldTravelDirection(knight, Vector3.back, 24);
            Assert.That(knight.Motor.FeetPosition.z, Is.LessThan(0f));
            Assert.AreEqual(_mock, knight.Motor.Ground.Surface.gameObject.scene);
        }

        [UnityTest]
        public IEnumerator AuthoredPerimeter_PlayerJumpAtSouthAndSideWallsKeepsTheSlotPlayable()
            => CheckPerimeterJumps(runUp: false);

        [UnityTest]
        public IEnumerator AuthoredPerimeter_SprintJumpAtSouthAndSideWallsKeepsTheSlotPlayable()
            => CheckPerimeterJumps(runUp: true);

        private IEnumerator CheckPerimeterJumps(bool runUp)
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            GameManager.Saves.SetActiveSlot(1);
            var starts = new[] { new Vector3(2f, 0.04f, -14f), new Vector3(-5.6f, 0.04f, -8f), new Vector3(5.6f, 0.04f, -8f) };
            var directions = new[] { Vector3.back, Vector3.left, Vector3.right };
            for (int side = 0; side < starts.Length; side++)
            {
                Vector3 direction = directions[side];
                PlaceKnight(knight, runUp ? starts[side] - direction * 0.5f : starts[side]);
                yield return HoldTravelDirection(knight, Vector3.zero, 4);
                Assert.IsTrue(knight.Motor.IsGrounded);
                if (runUp)
                {
                    knight.Motor.SimulatePlayerStep(direction, false, Time.fixedDeltaTime, knight, GameManager.Actions, sprintHeld: true);
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsTrue(knight.Motor.SimulatePlayerStep(direction, true, Time.fixedDeltaTime, knight, GameManager.Actions));
                if (runUp) { Assert.Greater(Vector3.Dot(knight.Motor.Velocity, direction), knight.Motor.MoveSpeed); }
                yield return new WaitForFixedUpdate();
                for (int step = 0; step < 85; step++)
                {
                    knight.Motor.SimulatePlayerStep(direction, false, Time.fixedDeltaTime, knight, GameManager.Actions);
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsTrue(knight.Motor.IsGrounded, $"The jump at {directions[side]} must land inside the mine.");
                Assert.AreEqual(_mock, knight.Motor.Ground.Surface.gameObject.scene);
                Assert.IsTrue(knight.IsAlive);
                Vector3 landing = knight.Motor.FeetPosition;
                yield return HoldTravelDirection(knight, -directions[side], 12);
                Assert.That(Vector3.Dot(knight.Motor.FeetPosition - landing, -directions[side]), Is.GreaterThan(0.3f));
                Assert.AreEqual(1, GameManager.Saves.ActiveSlotIndex);
            }
        }

        private static IEnumerator HoldTravelDirection(CharacterActor3D knight, Vector3 direction, int steps)
        {
            for (int step = 0; step < steps; step++)
            {
                knight.Motor.Simulate(direction, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
        }
    }
}
#endif
