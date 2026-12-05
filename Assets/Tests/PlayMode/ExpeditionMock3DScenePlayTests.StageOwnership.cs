#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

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
        public IEnumerator AuthoredAddressables_ExternalLoadDuringPreparationWinsWithoutAnExtraInstance()
        {
            yield return LoadMock();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            AddressableInitializer owner = streaming.GetComponent<AddressableInitializer>();
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            streaming.Orchestrator.ProcessQueue();
            Assert.IsTrue(streaming.Orchestrator.IsAreaLoadPending(k_PassageA));

            yield return SceneManager.LoadSceneAsync(k_PassageA, LoadSceneMode.Additive);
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
            AsyncOperation duplicateLoad = SceneManager.LoadSceneAsync(k_PassageA, LoadSceneMode.Additive);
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
