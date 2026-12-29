#if UNITY_EDITOR
using System.Collections;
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
        public IEnumerator ArrivalAutosave_NextCycle_RecordsTheFirstPassageOnceInEachCycle()
        {
            yield return LoadMock(makeActive: true);
            LevelStreamingController streaming = GameManager.LevelStreaming;
            LevelStreamingOrchestrator first = streaming.Orchestrator;
            SaveDataStore store = new SaveDataStore(_saveDirectory);
            int slot = GameManager.Saves.ActiveSlotIndex;
            yield return CheckArrival("arrival.cycle.one");

            ExpeditionNextPlaythroughPanel panel = Find<ExpeditionNextPlaythroughPanel>("Expedition next playthrough");
            panel.MarkCampaignCleared();
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            Scene previous = _mock;
            void Isolate(Scene scene, LoadSceneMode mode)
            {
                if (mode != LoadSceneMode.Single || scene.path != k_Mock) { return; }
                _mock = scene;
                ExpeditionEvent3DScenePlayTests.UseSaveStore(scene, store);
            }
            SceneManager.sceneLoaded += Isolate;
            try
            {
                Submit(root, "next-cycle-open");
                Submit(root, "next-cycle-confirm");
                yield return new WaitUntil(() => _mock != previous && streaming.Orchestrator != first,
                    System.TimeSpan.FromSeconds(15), () => Assert.Fail("次周の区画管理が始まりませんでした。"));
            }
            finally { SceneManager.sceneLoaded -= Isolate; }
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.AreSame(streaming, GameManager.LevelStreaming);
            yield return CheckArrival("arrival.cycle.two");

            IEnumerator CheckArrival(string flag)
            {
                Assert.AreEqual(slot, GameManager.Saves.ActiveSlotIndex);
                ulong revision = GameManager.Saves.ActiveSlotContentRevision;
                GameManager.Flags.SetGlobalFlag(flag, true);
                Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
                yield return WaitForArea(streaming, k_PassageA);
                yield return Find<ExpeditionAutosave3D>("[PLACEHOLDER] Expedition save point").WaitForPendingSave();
                Assert.AreEqual(revision + 1, GameManager.Saves.ActiveSlotContentRevision, flag);
                FlagManager saved = new FlagManager();
                ((ISaveable)saved).Deserialize(store.ReadFromDisk(slot).entries[saved.SaveId]);
                Assert.IsTrue(saved.GetGlobalFlag(flag));
            }
        }
    }
}
#endif
