#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class LevelStreaming3DPlayTests
    {
        [UnityTest]
        public IEnumerator UndirectedBoundary_WhenOnlyLoadIsAccepted_StayingFinishesOnlyTheUnload()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(UndirectedBoundary_WhenOnlyLoadIsAccepted_StayingFinishesOnlyTheUnload));
            LevelStreamingController streaming = CreateStreaming();
            CharacterActor3D knight = CreateActor("Knight", CharacterFeature.Player, Vector3.zero);
            var loaded = new List<string>();
            var unloaded = new List<string>();
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            streaming.Orchestrator.OnAreaUnloadCompleted += unloaded.Add;
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            yield return WaitForSceneChange(loaded, k_AreaA);

            AreaBoundaryTrigger3D boundary = CreateRetryBoundary(k_AreaB, k_AreaA);
            boundary.SendMessage("OnTriggerEnter", knight.Body);
            Assert.IsTrue(streaming.Orchestrator.IsAreaLoadPending(k_AreaB));
            boundary.SendMessage("OnTriggerStay", knight.Body);
            Assert.IsEmpty(unloaded);
            yield return WaitForSceneChange(loaded, k_AreaB);

            Assert.IsTrue(streaming.Orchestrator.TryActivateLoadedArea(_origin.name));
            boundary.SendMessage("OnTriggerStay", knight.Body);
            yield return WaitForSceneChange(unloaded, k_AreaA);
            Assert.AreEqual(_origin.name, streaming.Orchestrator.ActiveScene, "The accepted load must not reactivate B.");
            Assert.AreEqual(new[] { k_AreaA, k_AreaB }, loaded);
            Assert.AreEqual(new[] { k_AreaA }, unloaded);
        }

        [UnityTest]
        public IEnumerator UndirectedBoundary_WhenAnotherAreaIsUnloading_StayingActivatesTheResidentDestination()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(UndirectedBoundary_WhenAnotherAreaIsUnloading_StayingActivatesTheResidentDestination));
            LevelStreamingController streaming = CreateStreaming();
            CharacterActor3D knight = CreateActor("Knight", CharacterFeature.Player, Vector3.zero);
            var loaded = new List<string>();
            var unloaded = new List<string>();
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            streaming.Orchestrator.OnAreaUnloadCompleted += unloaded.Add;
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            yield return WaitForSceneChange(loaded, k_AreaA);
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaB));
            yield return WaitForSceneChange(loaded, k_AreaB);
            Assert.IsTrue(streaming.Orchestrator.TryActivateLoadedArea(_origin.name));
            Assert.IsTrue(streaming.RequestAreaUnload(k_AreaB));

            AreaBoundaryTrigger3D boundary = CreateRetryBoundary(k_AreaA, k_AreaB);
            boundary.SendMessage("OnTriggerEnter", knight.Body);
            Assert.AreEqual(_origin.name, streaming.Orchestrator.ActiveScene);
            yield return WaitForSceneChange(unloaded, k_AreaB);
            boundary.SendMessage("OnTriggerStay", knight.Body);
            Assert.AreEqual(k_AreaA, streaming.Orchestrator.ActiveScene);
            Assert.AreEqual(new[] { k_AreaA, k_AreaB }, loaded, "A resident destination must not load again.");
            Assert.AreEqual(new[] { k_AreaB }, unloaded);
        }

        [UnityTest]
        public IEnumerator UndirectedBoundary_DuplicateAndFailedLoadsStayConsumedUntilExit()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(UndirectedBoundary_DuplicateAndFailedLoadsStayConsumedUntilExit));
            LevelStreamingController streaming = CreateStreaming();
            CharacterActor3D knight = CreateActor("Knight", CharacterFeature.Player, Vector3.zero);
            AreaBoundaryTrigger3D boundary = CreateRetryBoundary(k_AreaA, _origin.name);
            var loaded = new List<string>();
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            boundary.SendMessage("OnTriggerEnter", knight.Body);
            yield return WaitForSceneChange(loaded, k_AreaA);
            Assert.IsTrue(streaming.Orchestrator.TryActivateLoadedArea(_origin.name));
            boundary.SendMessage("OnTriggerStay", knight.Body);
            Assert.AreEqual(_origin.name, streaming.Orchestrator.ActiveScene, "The pending duplicate was already consumed.");

            boundary.SendMessage("OnTriggerExit", knight.Body);
            SetField(boundary, "sceneToLoad", k_NotRegistered);
            LogAssert.Expect(LogType.Error, $"[LevelStreamingController] Scene load failed for '{k_NotRegistered}'. No fallback scene configured.");
            boundary.SendMessage("OnTriggerEnter", knight.Body);
            Assert.IsTrue(streaming.Orchestrator.IsAreaLoadPending(k_NotRegistered));
            float deadline = Time.realtimeSinceStartup + 5f;
            while (streaming.Orchestrator.IsAreaLoadPending(k_NotRegistered) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(streaming.Orchestrator.IsAreaLoadPending(k_NotRegistered));
            for (int i = 0; i < 3; i++)
            {
                boundary.SendMessage("OnTriggerStay", knight.Body);
                Assert.IsFalse(streaming.Orchestrator.IsAreaLoadPending(k_NotRegistered));
            }
            Assert.AreEqual(new[] { k_AreaA }, loaded);
        }

        [UnityTest]
        public IEnumerator UndirectedBoundary_WithoutExit_ForgetsDeathAndRetirementAndAcceptsTheReusedKnight()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(UndirectedBoundary_WithoutExit_ForgetsDeathAndRetirementAndAcceptsTheReusedKnight));
            LevelStreamingController streaming = CreateStreaming();
            var loaded = new List<string>();
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            Assert.IsTrue(streaming.RequestAreaLoad(k_AreaA));
            yield return WaitForSceneChange(loaded, k_AreaA);
            CharacterActor3D knight = CreateActor("Reused knight", CharacterFeature.Player, Vector3.zero);
            AreaBoundaryTrigger3D boundary = CreateRetryBoundary(k_AreaA, null);
            ActorRef original = knight.Actor;
            boundary.SendMessage("OnTriggerEnter", knight.Body);
            Assert.IsTrue(streaming.Orchestrator.TryActivateLoadedArea(_origin.name));

            GameManager.Data.GetResources(original.Hash).currentHp = 0;
            GameManager.Data.GetFlags(original.Hash).ActState = ActState.Dead;
            GameManager.Events.FireCharacterDeath(original, default);
            Assert.AreEqual(0, TrackedBoundaryPlayers(boundary), "Death must clean up even without Stay or Exit.");
            boundary.SendMessage("OnTriggerStay", knight.Body);
            Assert.AreEqual(_origin.name, streaming.Orchestrator.ActiveScene);
            knight.gameObject.SetActive(false);
            knight.gameObject.SetActive(true);
            Assert.AreNotEqual(original, knight.Actor);
            boundary.SendMessage("OnTriggerStay", knight.Body);
            Assert.AreEqual(k_AreaA, streaming.Orchestrator.ActiveScene);

            Assert.IsTrue(streaming.Orchestrator.TryActivateLoadedArea(_origin.name));
            knight.enabled = false;
            Assert.AreEqual(0, TrackedBoundaryPlayers(boundary), "A disabled actor does not send a trigger exit.");
            knight.enabled = true;
            boundary.SendMessage("OnTriggerStay", knight.Body);
            Assert.AreEqual(k_AreaA, streaming.Orchestrator.ActiveScene);
            GameManager.Events.FireCharacterDeath(original, default);
            Assert.AreEqual(1, TrackedBoundaryPlayers(boundary), "An old generation cannot remove a new crossing.");

            Assert.IsTrue(streaming.Orchestrator.TryActivateLoadedArea(_origin.name));
            ExpeditionSavePoint3D.PlaceKnight(knight, boundary.transform.position, Quaternion.identity);
            float deadline = Time.realtimeSinceStartup + 3f;
            while (streaming.Orchestrator.ActiveScene != k_AreaA && Time.realtimeSinceStartup < deadline)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(k_AreaA, streaming.Orchestrator.ActiveScene, "A new physics contact starts another crossing after teleport.");
            Object.Destroy(knight.gameObject);
            yield return null;
            Assert.AreEqual(0, TrackedBoundaryPlayers(boundary), "Destroying the knight must release the boundary entry.");
        }

        private static int TrackedBoundaryPlayers(AreaBoundaryTrigger3D boundary)
        {
            var entries = typeof(AreaBoundaryTrigger3D).GetField("_completed",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return ((IDictionary)entries.GetValue(boundary)).Count;
        }

        private AreaBoundaryTrigger3D CreateRetryBoundary(string load, string unload)
        {
            GameObject root = NewRoot("Boundary", Vector3.right * 100f);
            root.AddComponent<BoxCollider>().isTrigger = true;
            root.AddComponent<Rigidbody>().isKinematic = true;
            AreaBoundaryTrigger3D boundary = root.AddComponent<AreaBoundaryTrigger3D>();
            SetField(boundary, "sceneToLoad", load);
            SetField(boundary, "sceneToUnload", unload);
            return boundary;
        }
    }
}
#endif
