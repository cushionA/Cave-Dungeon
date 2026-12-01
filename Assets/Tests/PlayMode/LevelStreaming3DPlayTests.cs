using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;
using Type = System.Type;

namespace Game.Tests.PlayMode
{
    public sealed class LevelStreaming3DPlayTests
    {
        private const string k_AreaA = "Assets/Scenes/StreamingAreaA3DTestScene.unity";
        private const string k_AreaB = "Assets/Scenes/StreamingAreaB3DTestScene.unity";
        private const string k_NotRegistered = "Assets/Scenes/StreamingMissingTestScene.unity";
        private readonly List<CharacterInfo> _characters = new List<CharacterInfo>();
        private Scene _origin;
        private Scene _unmanaged;
        private ChallengeDefinition _challenge;
        private InputActionAsset _actions;
        private InputTestFixture _devices;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (string path in new[] { k_AreaA, k_AreaB })
            {
                Scene area = SceneManager.GetSceneByPath(path);
                if (area.isLoaded) { yield return SceneManager.UnloadSceneAsync(area); }
            }
            if (_origin.isLoaded) { yield return SceneManager.UnloadSceneAsync(_origin); }
            if (_unmanaged.isLoaded) { yield return SceneManager.UnloadSceneAsync(_unmanaged); }
            foreach (CharacterInfo info in _characters) { Object.Destroy(info); }
            _characters.Clear();
            if (_challenge != null) { Object.Destroy(_challenge); }
            if (_actions != null) { Object.Destroy(_actions); }
            _devices?.TearDown();
            _devices = null;
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator NativeBoundary_StreamsActualAdjacentAreasAndPreservesPersistentKnight()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(LevelStreaming3DPlayTests));
            LevelStreamingController streaming = CreateStreaming();
            CreateOriginGeometry();
            CharacterActor3D knight = CreateActor("Native Knight", CharacterFeature.Player, new Vector3(0f, 0.04f, 1.2f));
            CharacterActor3D companion = CreateActor("Native Companion", CharacterFeature.Companion, new Vector3(1.3f, 0.04f, -2f));
            Assert.That(knight.Actor.IsValid, Is.True);
            ActorRef registration = knight.Actor;
            var started = new List<string>();
            var loaded = new List<string>();
            var unloaded = new List<string>();
            using var starts = GameManager.Events.OnSceneLoadStarted.Subscribe(started.Add);
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            streaming.Orchestrator.OnAreaUnloadCompleted += unloaded.Add;

            yield return DriveTo(companion, 1.15f);
            yield return DriveTo(knight, -1.4f);
            Assert.That(started, Is.Empty, "A companion and a knight crossing against the configured direction must leave the boundary idle.");

            LogAssert.Expect(LogType.Error, $"[LevelStreamingController] Scene load failed for '{k_NotRegistered}'. No fallback scene configured.");
            Assert.IsTrue(streaming.RequestAreaLoad(k_NotRegistered));
            yield return DriveTo(knight, 1.25f);
            yield return WaitForSceneChange(loaded, k_AreaA);
            Scene areaA = SceneManager.GetSceneByPath(k_AreaA);
            Assert.That(areaA.isLoaded, Is.True);
            Assert.That(areaA.GetPhysicsScene(), Is.EqualTo(_origin.GetPhysicsScene()));
            Assert.That(streaming.Orchestrator.ActiveScene, Is.EqualTo(k_AreaA));
            Assert.That(streaming.RequestAreaUnload(_origin.name), Is.False);

            yield return DriveTo(knight, 5.8f);
            yield return WaitForSceneChange(loaded, k_AreaB);
            Scene areaB = SceneManager.GetSceneByPath(k_AreaB);
            Assert.That(areaB.isLoaded, Is.True);
            Assert.That(areaB.GetPhysicsScene(), Is.EqualTo(_origin.GetPhysicsScene()));
            Assert.That(areaA.isLoaded, Is.True, "The entering area must coexist with the area behind until the exit boundary.");
            Assert.That(streaming.Orchestrator.ActiveScene, Is.EqualTo(k_AreaB));

            yield return DriveTo(knight, 9.7f);
            yield return WaitForSceneChange(unloaded, k_AreaA);
            Assert.That(SceneManager.GetSceneByPath(k_AreaA).isLoaded, Is.False);
            Assert.That(areaB.isLoaded, Is.True);
            Assert.That(_origin.isLoaded, Is.True);
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(areaB));
            Assert.That(knight.Actor, Is.EqualTo(registration));
            Assert.That(knight.gameObject.scene, Is.EqualTo(_origin));
            Assert.That(started, Is.EqualTo(new[] { k_NotRegistered, k_AreaA, k_AreaB }));
            Assert.That(loaded, Is.EqualTo(new[] { k_AreaA, k_AreaB }));
            Assert.That(unloaded, Is.EqualTo(new[] { k_AreaA }));

            yield return SceneManager.UnloadSceneAsync(areaB);
            Assert.That(streaming.Orchestrator.IsLoaded(k_AreaB), Is.False);
            Assert.That(streaming.Orchestrator.ActiveScene, Is.EqualTo(_origin.name));
            Assert.That(unloaded, Is.EqualTo(new[] { k_AreaA }));
            Assert.That(streaming.RequestAreaLoad(k_AreaB), Is.True);
            float reloadDeadline = Time.realtimeSinceStartup + 5f;
            while (loaded.Count < 3 && Time.realtimeSinceStartup < reloadDeadline) { yield return null; }
            Assert.That(loaded, Is.EqualTo(new[] { k_AreaA, k_AreaB, k_AreaB }));
            Assert.That(SceneManager.GetSceneByPath(k_AreaB).isLoaded, Is.True);
        }

        [UnityTest]
        public IEnumerator StreamedNpc_IsDiscoveredByInputAndRejectsPendingInteractionWhenUnloadStarts()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(StreamedNpc_IsDiscoveredByInputAndRejectsPendingInteractionWhenUnloadStarts));
            _unmanaged = SceneManager.CreateScene("Unmanaged neighbor");
            LevelStreamingController streaming = CreateStreaming();
            List<string> loaded = new List<string>();
            List<string> unloaded = new List<string>();
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            streaming.Orchestrator.OnAreaUnloadCompleted += unloaded.Add;
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            yield return WaitForSceneChange(loaded, k_AreaA);
            Scene area = SceneManager.GetSceneByPath(k_AreaA);
            CharacterActor3D knight = CreateActor("Persistent knight", CharacterFeature.Player, new Vector3(0f, 0.04f, 4f));
            ActorRef owner = knight.Actor;
            Keyboard keyboard = SetUpInteractionInput(knight);
            List<NpcInteraction3D> used = new List<NpcInteraction3D>();
            NpcInteraction3D npc = CreateNpc(area, used, new Vector3(1f, 0f, 4f));
            NpcInteraction3D foreign = CreateNpc(_unmanaged, used, new Vector3(0.3f, 0f, 4f));
            Assert.That(_unmanaged.GetPhysicsScene(), Is.EqualTo(area.GetPhysicsScene()));
            Assert.IsFalse(foreign.CanInteract(owner.Hash));
            Assert.IsTrue(npc.CanInteract(owner.Hash));

            QueueInteraction(keyboard);
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEqual(new[] { npc }, used, "Input must discover a loaded area's unlinked NPC.");

            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaB));
            yield return WaitForSceneChange(loaded, k_AreaB);
            QueueInteraction(keyboard);
            Assert.IsTrue(streaming.RequestAreaUnload(k_AreaA));
            Assert.IsFalse(npc.CanInteract(owner.Hash));
            yield return new WaitForFixedUpdate();
            Assert.That(used.Count, Is.EqualTo(1));

            yield return WaitForSceneChange(unloaded, k_AreaA);
            Assert.IsFalse(area.isLoaded);
            loaded.Remove(k_AreaA);
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            yield return WaitForSceneChange(loaded, k_AreaA);
            NpcInteraction3D replacement = CreateNpc(SceneManager.GetSceneByPath(k_AreaA), used, new Vector3(1f, 0f, 4f));
            knight.Body.enabled = false;
            knight.transform.position = new Vector3(0f, 0.04f, 4f);
            knight.Body.enabled = true;
            Physics.SyncTransforms();
            QueueInteraction(keyboard);
            yield return new WaitForFixedUpdate();
            Assert.That(used.Count, Is.EqualTo(2));
            Assert.AreSame(replacement, used[1]);
            Assert.AreEqual(owner, knight.Actor);
            Assert.AreEqual(_origin, knight.gameObject.scene);
        }

        [UnityTest]
        public IEnumerator StreamedNpc_SlotRestoreCancelsBothHeldAndQueuedInput()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(StreamedNpc_SlotRestoreCancelsBothHeldAndQueuedInput));
            LevelStreamingController streaming = CreateStreaming();
            List<string> loaded = new List<string>();
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            yield return WaitForSceneChange(loaded, k_AreaA);
            Scene area = SceneManager.GetSceneByPath(k_AreaA);
            CharacterActor3D knight = CreateActor("Persistent knight", CharacterFeature.Player, new Vector3(0f, 0.04f, 4f));
            ActorRef owner = knight.Actor;
            Keyboard keyboard = SetUpInteractionInput(knight);
            List<NpcInteraction3D> used = new List<NpcInteraction3D>();
            NpcInteraction3D npc = CreateNpc(area, used, new Vector3(1f, 0f, 4f));
            SaveManager saves = GameManager.Saves;
            Assert.IsNotNull(saves.Save(0));
            Assert.IsNotNull(saves.Save(1));

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            InputSystem.Update();
            Assert.IsTrue(saves.Load(0));
            FinishInteraction(keyboard);
            yield return new WaitForFixedUpdate();
            Assert.IsEmpty(used, "A press held across a load must not create a pending interaction in the restored slot.");

            QueueInteraction(keyboard);
            Assert.IsTrue(saves.Load(1));
            yield return new WaitForFixedUpdate();
            Assert.IsEmpty(used, "A completed hold from before the load must not execute after the load.");

            QueueInteraction(keyboard);
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEqual(new[] { npc }, used);
            Assert.AreEqual(owner, knight.Actor);
        }

        [UnityTest]
        public IEnumerator AutomaticEncounter_WhenSameSceneObjectiveBecomesAvailable_StartsOnce()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(AutomaticEncounter_WhenSameSceneObjectiveBecomesAvailable_StartsOnce));
            CreateStreaming();
            CharacterActor3D knight = CreateActor("Local knight", CharacterFeature.Player, Vector3.zero);
            GameObject goalObject = NewRoot("Local objective", Vector3.forward * 20f);
            BoxCollider goal = goalObject.AddComponent<BoxCollider>();
            goal.isTrigger = true;
            goal.enabled = false;
            _challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
            _challenge.SetForTest("waiting-goal", "Waiting goal", ChallengeType.TimeAttack, timeLimit: 15f);
            EncounterGoal3D encounter = goalObject.AddComponent<EncounterGoal3D>();
            encounter.ConfigureForTest(knight, _challenge, goal);
            ((EncounterSession3D)encounter).ConfigureForTest(knight, _challenge, autoStart: true);
            int starts = 0;
            encounter.Started += () => starts++;

            yield return null;
            Assert.That(encounter.IsRunning, Is.False);
            Assert.That(starts, Is.Zero);

            goal.enabled = true;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.IsRunning, Is.True);
            Assert.That(starts, Is.EqualTo(1));

            encounter.AbortEncounter();
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.IsRunning, Is.False);
            Assert.That(starts, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator StreamedEncounter_WithNoCrossSceneReferenceUsesThePersistentKnightGeneration()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(StreamedEncounter_WithNoCrossSceneReferenceUsesThePersistentKnightGeneration));
            LevelStreamingController streaming = CreateStreaming();
            List<string> loaded = new List<string>();
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            yield return WaitForSceneChange(loaded, k_AreaA);
            Scene area = SceneManager.GetSceneByPath(k_AreaA);
            CharacterActor3D knight = CreateActor("Persistent knight", CharacterFeature.Player, new Vector3(0f, 0.04f, 3.4f));
            GameObject goalObject = new GameObject("Objective in streamed area");
            SceneManager.MoveGameObjectToScene(goalObject, area);
            goalObject.transform.position = new Vector3(0f, 0.8f, 4.4f);
            BoxCollider goal = goalObject.AddComponent<BoxCollider>();
            goal.isTrigger = true;
            _challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
            _challenge.SetForTest("streamed-goal", "Streamed goal", ChallengeType.TimeAttack, timeLimit: 15f);
            EncounterGoal3D encounter = goalObject.AddComponent<EncounterGoal3D>();
            encounter.ConfigureForTest(null, _challenge, goal);
            List<ChallengeState> ended = new List<ChallengeState>();
            encounter.Ended += ended.Add;

            yield return DriveTo(knight, 3.5f);
            Assert.IsTrue(encounter.TryStartEncounter());
            Assert.IsFalse(encounter.TryStartEncounter());
            ActorRef previous = knight.Actor;
            knight.enabled = false;
            knight.enabled = true;
            Assert.AreNotEqual(previous, knight.Actor);
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEqual(new[] { ChallengeState.Failed }, ended);

            SaveManager saves = GameManager.Saves;
            Assert.IsNotNull(saves.Save(0));
            Assert.IsTrue(encounter.TryStartEncounter());
            ActorRef current = knight.Actor;
            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual(current, knight.Actor);
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEqual(new[] { ChallengeState.Failed, ChallengeState.Failed }, ended);

            Assert.IsTrue(encounter.TryStartEncounter());
            yield return DriveTo(knight, 4.4f);
            encounter.CompleteEncounter();
            encounter.CompleteEncounter();
            CollectionAssert.AreEqual(new[] { ChallengeState.Failed, ChallengeState.Failed, ChallengeState.Completed }, ended);
            Assert.That(knight.gameObject.scene, Is.EqualTo(_origin));
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator StreamedQuest_UsesThePersistentJournalAndKeepsProgressAfterUnloading()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(StreamedQuest_UsesThePersistentJournalAndKeepsProgressAfterUnloading));
            LevelStreamingController streaming = CreateStreaming();
            List<string> loaded = new List<string>();
            List<string> unloaded = new List<string>();
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            streaming.Orchestrator.OnAreaUnloadCompleted += unloaded.Add;
            CharacterActor3D knight = CreateActor("Persistent knight", CharacterFeature.Player, new Vector3(0f, 0.04f, 3.4f));
            Type journalType = Type.GetType("PixelCrushers.QuestMachine.Wrappers.QuestJournal, Assembly-CSharp-firstpass", true);
            NewRoot("Streamed quest journal", Vector3.zero).AddComponent(journalType);
            Object quest = UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/MyAsset/Data/PLACEHOLDER_MineSurveyQuest3D.asset");
            Assert.IsNotNull(quest);
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            yield return WaitForSceneChange(loaded, k_AreaA);
            Component giver = CreateQuestGiver(SceneManager.GetSceneByPath(k_AreaA), quest);
            MethodInfo accept = giver.GetType().GetMethod("TryAccept");
            MethodInfo report = giver.GetType().GetMethod("TryReport");
            PropertyInfo stage = giver.GetType().GetProperty("Stage");

            Assert.That(stage.GetValue(giver), Is.EqualTo(0));
            Assert.IsTrue((bool)accept.Invoke(giver, null));
            Assert.IsFalse((bool)accept.Invoke(giver, null));
            Assert.That(stage.GetValue(giver), Is.EqualTo(1));
            yield return DriveTo(knight, 4.4f);
            Assert.That(stage.GetValue(giver), Is.EqualTo(2));

            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaB));
            yield return WaitForSceneChange(loaded, k_AreaB);
            Assert.IsTrue(streaming.RequestAreaUnload(k_AreaA));
            Assert.IsFalse((bool)report.Invoke(giver, null));
            yield return WaitForSceneChange(unloaded, k_AreaA);
            loaded.Remove(k_AreaA);
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            yield return WaitForSceneChange(loaded, k_AreaA);
            Component replacement = CreateQuestGiver(SceneManager.GetSceneByPath(k_AreaA), quest);
            Assert.That(stage.GetValue(replacement), Is.EqualTo(2));
            Assert.IsTrue((bool)report.Invoke(replacement, null));
            Assert.IsFalse((bool)report.Invoke(replacement, null));
            Assert.That(stage.GetValue(replacement), Is.EqualTo(3));
            Assert.That(knight.gameObject.scene, Is.EqualTo(_origin));
        }

        private static Component CreateQuestGiver(Scene scene, Object quest)
        {
            GameObject root = new GameObject("Streamed quest giver");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.position = new Vector3(0f, 0.8f, 4.4f);
            BoxCollider objective = root.AddComponent<BoxCollider>();
            objective.isTrigger = true;
            Type giverType = Type.GetType("Game.Runtime.ExpeditionQuestGiver, Assembly-CSharp", true);
            Component giver = root.AddComponent(giverType);
            SetField(giver, "quest", quest);
            SetField(giver, "objective", objective);
            return giver;
        }
#endif

        private Keyboard SetUpInteractionInput(CharacterActor3D knight)
        {
#if UNITY_EDITOR
            InputActionAsset source = UnityEditor.AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions");
#else
            InputActionAsset source = InputSystem.actions;
#endif
            Assert.IsNotNull(source);
            _actions = InputActionAsset.FromJson(source.ToJson());
            _devices = new InputTestFixture();
            _devices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            PlayerInput input = knight.gameObject.AddComponent<PlayerInput>();
            input.enabled = false;
            input.actions = _actions;
            input.defaultActionMap = "Player";
            input.neverAutoSwitchControlSchemes = true;
            input.enabled = true;
            knight.gameObject.AddComponent<PlayerCharacterInput3D>();
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            return keyboard;
        }

        private void QueueInteraction(Keyboard keyboard)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            InputSystem.Update();
            FinishInteraction(keyboard);
        }

        private void FinishInteraction(Keyboard keyboard)
        {
            _devices.currentTime += InputSystem.settings.defaultHoldTime + 0.05;
            InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
        }

        private static NpcInteraction3D CreateNpc(Scene scene, List<NpcInteraction3D> used, Vector3 position)
        {
            GameObject body = new GameObject("Streamed NPC");
            SceneManager.MoveGameObjectToScene(body, scene);
            body.transform.position = position;
            NpcInteraction3D npc = body.AddComponent<NpcInteraction3D>();
            UnityEvent compared = new UnityEvent();
            compared.AddListener(() => used.Add(npc));
            SetField(npc, "onInteracted", compared);
            return npc;
        }

        private LevelStreamingController CreateStreaming()
        {
            GameObject manager = NewRoot("Streaming test GameManager", Vector3.zero);
            manager.SetActive(false);
            LevelStreamingController streaming = manager.AddComponent<LevelStreamingController>();
            SetField(streaming, "persistentSceneName", _origin.name);
            manager.AddComponent<GameManager>();
            manager.SetActive(true);
            return streaming;
        }

        private void CreateOriginGeometry()
        {
            GameObject floor = NewRoot("Persistent floor", new Vector3(0f, -0.25f, -2f));
            floor.AddComponent<BoxCollider>().size = new Vector3(5f, 0.5f, 7f);

            GameObject transition = NewRoot("Native boundary into A", new Vector3(0f, 0.9f, 0f));
            BoxCollider trigger = transition.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(5f, 2f, 0.55f);
            Rigidbody anchor = transition.AddComponent<Rigidbody>();
            anchor.isKinematic = true;
            anchor.useGravity = false;
            AreaBoundaryTrigger3D boundary = transition.AddComponent<AreaBoundaryTrigger3D>();
            SetField(boundary, "sceneToLoad", k_AreaA);
            SetField(boundary, "expectedEntryDirection", Vector2.up);
        }

        private CharacterActor3D CreateActor(string name, CharacterFeature feature, Vector3 position)
        {
            GameObject owner = NewRoot(name, position);
            owner.SetActive(false);
            CharacterController body = owner.AddComponent<CharacterController>();
            body.radius = 0.32f;
            body.height = 1.65f;
            body.center = Vector3.up * 0.825f;
            CharacterActor3D actor = owner.AddComponent<CharacterActor3D>();
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Ally, feature);
            _characters.Add(info);
            actor.SetCharacterInfoForTest(info);
            owner.SetActive(true);
            return actor;
        }

        private GameObject NewRoot(string name, Vector3 position)
        {
            GameObject result = new GameObject(name);
            SceneManager.MoveGameObjectToScene(result, _origin);
            result.transform.position = position;
            return result;
        }

        private static IEnumerator DriveTo(CharacterActor3D actor, float targetZ)
        {
            float direction = Mathf.Sign(targetZ - actor.transform.position.z);
            int steps = 0;
            while (direction * (targetZ - actor.transform.position.z) > 0f && steps++ < 100)
            {
                actor.Motor.Simulate(Vector3.forward * direction, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(Mathf.Abs(actor.transform.position.z - targetZ), Is.LessThan(0.25f));
            yield return null;
        }

        private static IEnumerator WaitForSceneChange(List<string> changes, string path)
        {
            float stop = Time.realtimeSinceStartup + 5f;
            while (!changes.Contains(path) && Time.realtimeSinceStartup < stop)
            {
                yield return null;
            }
            Assert.That(changes, Does.Contain(path));
        }

        private static void SetField(object target, string field, object value)
        {
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        }
    }
}
