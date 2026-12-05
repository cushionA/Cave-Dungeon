#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredAddressables_DestroyingTheCatalogOwnerRetiresTheVisibleFloor()
        {
            yield return LoadMock();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            AddressableInitializer owner = streaming.GetComponent<AddressableInitializer>();
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            Assert.IsTrue(owner.TryGetStageMaterial("passage-a", out Material material));
            Scene scene = SceneManager.GetSceneByPath(k_PassageA);
            MeshRenderer floor = scene.GetRootGameObjects().Single(root => root.TryGetComponent<ExpeditionStageFloor3D>(out _))
                .GetComponent<MeshRenderer>();
            Assert.That(floor.sharedMaterial, Is.SameAs(material));

            Object.DestroyImmediate(owner);
            Assert.IsFalse(streaming.Orchestrator.IsAvailableArea(k_PassageA));
            Assert.IsFalse(streaming.IsLoadedAreaOf(_mock, scene));
            if (floor != null)
            {
                Assert.IsFalse(floor.enabled);
                Assert.IsNull(floor.sharedMaterial);
            }
            float deadline = Time.realtimeSinceStartup + 8f;
            while (scene.isLoaded && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(scene.isLoaded);
            Assert.IsFalse(streaming.Orchestrator.IsLoaded(k_PassageA));
        }

        [UnityTest]
        public IEnumerator AuthoredAddressables_RetiringDuringNativeSceneLoadUnloadsTheLateArrival()
        {
            yield return LoadMock();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            AddressableInitializer owner = streaming.GetComponent<AddressableInitializer>();
            LevelStreamingOrchestrator areas = streaming.Orchestrator;
            int beforeLoad = SceneManager.sceneCount;
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            float deadline = Time.realtimeSinceStartup + 8f;
            Scene loading = default;
            while (!loading.IsValid() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                loading = LevelStreamingController.FindNewlyAddedArea(beforeLoad, k_PassageA);
            }
            Assert.IsTrue(loading.IsValid(), "Unity must already own a pending additive scene.");
            Assert.IsFalse(loading.isLoaded);
            Assert.IsTrue(areas.IsAreaLoadPending(k_PassageA));
            Assert.IsTrue(owner.TryGetStageMaterial("passage-a", out _));

            bool unloaded = false;
            void OnUnload(Scene scene) { if (scene == loading) { unloaded = true; } }
            SceneManager.sceneUnloaded += OnUnload;
            try
            {
                Object.DestroyImmediate(streaming);
                Assert.IsFalse(owner.TryGetStageMaterial("passage-a", out _));
                Assert.IsFalse(areas.IsAreaLoadPending(k_PassageA));
                Assert.IsFalse(areas.IsAvailableArea(k_PassageA));
                deadline = Time.realtimeSinceStartup + 8f;
                while (!unloaded && Time.realtimeSinceStartup < deadline) { yield return null; }
                Assert.IsTrue(unloaded, "The late completion must unload its exact scene instance.");
                Assert.IsFalse(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
                Assert.IsFalse(areas.IsLoaded(k_PassageA));
            }
            finally { SceneManager.sceneUnloaded -= OnUnload; }
        }

        [UnityTest]
        public IEnumerator AuthoredAddressables_RetiringDuringNativeSceneUnloadReleasesTheStageOnce()
        {
            yield return LoadMock();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            AddressableInitializer owner = streaming.GetComponent<AddressableInitializer>();
            LevelStreamingOrchestrator areas = streaming.Orchestrator;
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            Scene owned = SceneManager.GetSceneByPath(k_PassageA);
            Assert.IsTrue(areas.TryActivateLoadedArea(areas.PersistentScene));

            int nativeUnloads = 0;
            void OnUnload(Scene scene) { if (scene == owned) { nativeUnloads++; } }
            SceneManager.sceneUnloaded += OnUnload;
            try
            {
                Assert.IsTrue(streaming.RequestAreaUnload(k_PassageA));
                Assert.AreEqual(StreamingState.Unloading, areas.State);
                Assert.IsTrue(owner.TryGetStageMaterial("passage-a", out _));
                bool retained = true;
                owner.StagesRetiring += () => retained = owner.TryGetStageMaterial("passage-a", out _);
                Object.DestroyImmediate(owner);
                Assert.IsFalse(retained, "The retiring passage must surrender ownership before the initializer disposes.");
                Assert.IsFalse(areas.IsLoaded(k_PassageA));
                Assert.IsFalse(streaming.IsLoadedAreaOf(_mock, owned));

                float deadline = Time.realtimeSinceStartup + 8f;
                while ((nativeUnloads == 0 || areas.State == StreamingState.Unloading) && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.AreEqual(1, nativeUnloads);
                Assert.AreNotEqual(StreamingState.Unloading, areas.State);
                Assert.AreEqual(areas.PersistentScene, areas.ActiveScene);
                Assert.IsFalse(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
                Assert.IsFalse(areas.IsAvailableArea(k_PassageA));
            }
            finally { SceneManager.sceneUnloaded -= OnUnload; }
        }

        [UnityTest]
        public IEnumerator AuthoredAddressables_NextCycleRetiresThePreviousUnlabelledSceneLoad()
        {
            const string eventPath = "Assets/Scenes/ExpeditionEvent3DScene.unity";
            yield return LoadMock(makeActive: true);
            LevelStreamingController streaming = GameManager.LevelStreaming;
            TestSceneHelper.UseEditorStreamingScenes(streaming, eventPath);
            LevelStreamingOrchestrator previous = streaming.Orchestrator;
            var panel = Find<ExpeditionNextPlaythroughPanel>("Expedition next playthrough");
            panel.MarkCampaignCleared();
            VisualElement menu = panel.GetComponent<UIDocument>().rootVisualElement;
            var store = new SaveDataStore(_saveDirectory);
            Scene first = _mock;
            Scene oldEvent = default;
            bool retired = false;
            void OnOriginLoaded(Scene scene, LoadSceneMode mode)
            {
                if (mode != LoadSceneMode.Single || scene.path != k_Mock) { return; }
                _mock = scene;
                ExpeditionEvent3DScenePlayTests.UseSaveStore(scene, store);
            }
            void OnUnloaded(Scene scene) { if (scene == oldEvent) { retired = true; } }
            SceneManager.sceneLoaded += OnOriginLoaded;
            SceneManager.sceneUnloaded += OnUnloaded;
            try
            {
                Submit(menu, "next-cycle-open");
                Assert.IsTrue(streaming.RequestAreaLoad(eventPath));
                int before = SceneManager.sceneCount;
                Submit(menu, "next-cycle-confirm");
                previous.ProcessQueue();
                oldEvent = LevelStreamingController.FindNewlyAddedArea(before, eventPath);
                Assert.IsTrue(oldEvent.IsValid());
                Assert.IsTrue(previous.IsAreaLoadPending(eventPath));

                float deadline = Time.realtimeSinceStartup + 10f;
                while ((!retired || _mock == first || previous == streaming.Orchestrator) && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.AreNotEqual(first, _mock);
                Assert.AreNotSame(previous, streaming.Orchestrator);
                Assert.IsTrue(retired, "The old additive request must unload its own scene even if Single mode finishes first.");
                Assert.IsFalse(oldEvent.isLoaded);
                Assert.IsFalse(previous.IsAreaLoadPending(eventPath));
                Assert.IsFalse(streaming.Orchestrator.IsLoaded(eventPath));
                Assert.AreEqual(streaming.Orchestrator.PersistentScene, streaming.Orchestrator.ActiveScene);
            }
            finally
            {
                SceneManager.sceneLoaded -= OnOriginLoaded;
                SceneManager.sceneUnloaded -= OnUnloaded;
                if (oldEvent.isLoaded) { SceneManager.UnloadSceneAsync(oldEvent); }
            }
        }

        [UnityTest]
        public IEnumerator AuthoredAddressables_ExternalLoadDuringPreparationWinsWithoutAnExtraInstance()
        {
            yield return LoadMock();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            AddressableInitializer owner = streaming.GetComponent<AddressableInitializer>();
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            streaming.Orchestrator.ProcessQueue();
            Assert.IsTrue(streaming.Orchestrator.IsAreaLoadPending(k_PassageA));

            yield return TestSceneHelper.LoadEditorScene(k_PassageA);
            float deadline = Time.realtimeSinceStartup + 8f;
            while (streaming.Orchestrator.IsAreaLoadPending(k_PassageA) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Scene external = SceneManager.GetSceneByPath(k_PassageA);
            Assert.IsTrue(external.isLoaded);
            Assert.IsFalse(streaming.Orchestrator.IsAreaLoadPending(k_PassageA));
            Assert.IsFalse(streaming.Orchestrator.IsLoaded(k_PassageA));
            Assert.IsFalse(owner.TryGetStageMaterial("passage-a", out _));
            yield return SceneManager.UnloadSceneAsync(external);
            Assert.IsFalse(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            Assert.IsTrue(owner.TryGetStageMaterial("passage-a", out _));
        }

        [UnityTest]
        public IEnumerator AuthoredAddressables_OnlyTheOwnedSceneReleasesItsStageMaterial()
        {
            yield return LoadMock();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            AddressableInitializer owner = streaming.GetComponent<AddressableInitializer>();
            Assert.IsNotNull(owner);
            bool HasMaterial() => owner.TryGetStageMaterial("passage-a", out _);

            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            Scene owned = SceneManager.GetSceneByPath(k_PassageA);
            Assert.IsTrue(HasMaterial());

            int count = SceneManager.sceneCount;
            AsyncOperation duplicateLoad = TestSceneHelper.LoadEditorScene(k_PassageA);
            Scene duplicate = LevelStreamingController.FindNewlyAddedArea(count, k_PassageA);
            yield return duplicateLoad;
            Assert.IsTrue(duplicate.isLoaded);
            Assert.AreNotEqual(owned, duplicate);
            yield return SceneManager.UnloadSceneAsync(duplicate);
            Assert.IsTrue(HasMaterial(), "An external copy of the same passage must not release the expedition's handle.");

            yield return SceneManager.UnloadSceneAsync(owned);
            Assert.IsFalse(HasMaterial());
            Assert.IsFalse(streaming.Orchestrator.IsLoaded(k_PassageA));
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            Assert.IsTrue(HasMaterial());
        }
    }
}
#endif
