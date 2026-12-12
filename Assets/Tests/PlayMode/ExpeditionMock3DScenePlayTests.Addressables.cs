#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.InputSystem;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredAddressables_MapShortcutOpensTheCatalogTemplate()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();

            AddressableInitializer owner = GameManager.LevelStreaming.GetComponent<AddressableInitializer>();
            Assert.That(owner, Is.Not.Null,
                "The authored expedition must own its startup and passage assets.");
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            var input = knight.GetComponent<PlayerInput>();
            input.actions.FindAction("Player/Map", true).Enable();
            yield return new WaitForFixedUpdate();
            yield return null;

            VisualElement root = Find<UIDocument>("Expedition fast travel panel").rootVisualElement;
            yield return PressMapKey(keyboard, Key.M);
            float deadline = Time.realtimeSinceStartup + 8f;
            while (root.Q<Label>("map-progress") == null && Time.realtimeSinceStartup < deadline) { yield return null; }
            Label progress = root.Q<Label>("map-progress");
            Assert.IsNotNull(progress, "One key press should open the map once its local catalog is ready.");
            Assert.AreEqual("UI", input.currentActionMap.name);
            Assert.That(progress.text, Does.Contain("1/4"));
            var handle = Addressables.LoadAssetAsync<VisualTreeAsset>("ui/map/expedition-world-map");
            try
            {
                yield return handle;
                Assert.AreEqual(AsyncOperationStatus.Succeeded, handle.Status);
                Assert.AreSame(handle.Result, progress.visualTreeAssetSource);
            }
            finally { Addressables.Release(handle); }
            yield return PressMapKey(keyboard, Key.Escape);
            Assert.IsNull(root.Q("expedition-map"));
            Assert.AreEqual("Player", input.currentActionMap.name);
        }

        [UnityTest]
        public IEnumerator AuthoredAddressables_PassageFloorsUseTheCatalogAcrossUnloadAndReentry()
        {
            Assert.Less(SceneUtility.GetBuildIndexByScenePath(k_PassageA), 0);
            Assert.Less(SceneUtility.GetBuildIndexByScenePath(k_PassageB), 0);
            yield return LoadMock();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            var owner = streaming.GetComponent<AddressableInitializer>();
            Assert.IsNotNull(owner);
            Assert.IsFalse(owner.TryGetStageMaterial("passage-a", out _));
            Assert.IsFalse(owner.TryGetStageMaterial("passage-b", out _));
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            yield return CheckAddressableFloor(owner, k_PassageA, "Streaming Area A floor", "passage-a");

            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageB));
            yield return WaitForArea(streaming, k_PassageB);
            yield return CheckAddressableFloor(owner, k_PassageB, "Streaming Area B floor", "passage-b");
            Assert.IsTrue(streaming.RequestAreaUnload(k_PassageA));
            float deadline = Time.realtimeSinceStartup + 8f;
            while (streaming.Orchestrator.IsLoaded(k_PassageA) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(streaming.Orchestrator.IsLoaded(k_PassageA));
            Assert.IsFalse(owner.TryGetStageMaterial("passage-a", out _));
            Assert.IsTrue(owner.TryGetStageMaterial("passage-b", out _));

            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            yield return CheckAddressableFloor(owner, k_PassageA, "Streaming Area A floor", "passage-a");

            yield return SceneManager.UnloadSceneAsync(SceneManager.GetSceneByPath(k_PassageB));
            Assert.IsFalse(owner.TryGetStageMaterial("passage-b", out _));
            Assert.IsTrue(owner.TryGetStageMaterial("passage-a", out _));
        }

        [UnityTest]
        public IEnumerator AuthoredAddressables_NextCycleReopensTheMapAndRetiresThePreviousPassage()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);

            var streaming = GameManager.LevelStreaming;
            var owner = streaming.GetComponent<AddressableInitializer>();
            var panel = Find<ExpeditionNextPlaythroughPanel>("Expedition next playthrough");
            panel.MarkCampaignCleared();
            VisualElement cycle = panel.GetComponent<UIDocument>().rootVisualElement;
            Scene first = _mock;
            var store = new SaveDataStore(_saveDirectory);
            void OnNextScene(Scene scene, LoadSceneMode mode)
            {
                if (mode != LoadSceneMode.Single || scene.path != k_Mock) { return; }
                _mock = scene;
                ExpeditionEvent3DScenePlayTests.UseSaveStore(scene, store);
            }
            SceneManager.sceneLoaded += OnNextScene;
            try
            {
                Submit(cycle, "next-cycle-open");
                Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
                Submit(cycle, "next-cycle-confirm");
                float deadline = Time.realtimeSinceStartup + 10f;
                while (_mock == first && Time.realtimeSinceStartup < deadline) { yield return null; }
                Assert.AreNotEqual(first, _mock);
            }
            finally { SceneManager.sceneLoaded -= OnNextScene; }

            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.AreSame(owner, GameManager.LevelStreaming.GetComponent<AddressableInitializer>());
            Assert.IsFalse(owner.TryGetStageMaterial("passage-a", out _));
            Assert.IsFalse(streaming.Orchestrator.IsLoaded(k_PassageA));
            Assert.IsFalse(streaming.Orchestrator.IsAreaLoadPending(k_PassageA));
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            var input = knight.GetComponent<PlayerInput>();
            input.actions.FindAction("Player/Map", true).Enable();
            yield return null;
            yield return PressMapKey(keyboard, Key.M);
            var root = Find<UIDocument>("Expedition fast travel panel").rootVisualElement;
            float mapDeadline = Time.realtimeSinceStartup + 8f;
            while (root.Q<Label>("map-progress") == null && Time.realtimeSinceStartup < mapDeadline) { yield return null; }
            Assert.IsNotNull(root.Q<Label>("map-progress"), "The new map must work after the duplicate scene bootstrap is retired.");
            Assert.AreEqual("UI", input.currentActionMap.name);
            yield return PressMapKey(keyboard, Key.Escape);
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            yield return CheckAddressableFloor(owner, k_PassageA, "Streaming Area A floor", "passage-a");
        }

        private static IEnumerator CheckAddressableFloor(AddressableInitializer owner, string scenePath, string floorName, string stageId)
        {
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            var floor = scene.GetRootGameObjects().Single(go => go.name == floorName).GetComponent<MeshRenderer>();
            Material presented = floor.sharedMaterial;
            Assert.IsTrue(owner.TryGetStageMaterial(stageId, out Material retained));
            Assert.AreSame(retained, presented);
            var handle = Addressables.LoadAssetAsync<Material>($"material/stage/{stageId}-floor");
            try
            {
                yield return handle;
                Assert.AreEqual(AsyncOperationStatus.Succeeded, handle.Status);
                Assert.IsNotNull(handle.Result);
                Assert.AreSame(handle.Result, presented, "The passage must present the catalog material before it becomes available.");
            }
            finally { Addressables.Release(handle); }
        }
    }
}
#endif
