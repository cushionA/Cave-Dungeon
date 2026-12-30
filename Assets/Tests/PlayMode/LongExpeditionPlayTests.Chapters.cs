#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        [UnityTest]
        public IEnumerator Chapters_BellToIslands_OpensAndReturns() => CrossChapter(24, k_CompletionFlag);

        [UnityTest]
        public IEnumerator Chapters_BeaconToHighland_OpensAndReturns() => CrossChapter(48, "long-expedition.tide.complete");

        [UnityTest]
        public IEnumerator Chapters_Projector_SavesLastScene() => CrossChapter(72, "long-expedition.stars.complete");

        private IEnumerator CrossChapter(int index, string flag)
        {
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            if (index >= 48) { GameManager.Flags.SetGlobalFlag(k_CompletionFlag, true); }
            if (index == 72) { GameManager.Flags.SetGlobalFlag("long-expedition.tide.complete", true); }
            yield return LoadReach(index);
            Scene scene = SceneManager.GetSceneByPath(Reach(index));
            float edge = index * k_Length;
            Lever3D[] levers = All<Lever3D>(scene).OrderBy(item => item.transform.position.z).ToArray();
            Pull(levers[0]);
            Pull(levers[1]);
            yield return null;
            Assert.IsFalse(IsClosed(scene, "Relay gate"));
            PlaceAt(edge - 58f);
            BossEncounter3D encounter = All<BossEncounter3D>(scene).Single();
            for (int i = 0; i < 120 && !encounter.IsRunning; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(encounter.IsRunning);
            Defeat(encounter.ActiveBoss);
            yield return null;
            Assert.IsFalse(IsClosed(scene, "Warden seal"));
            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsTrue(ReadArrivalFlags().GetLocalFlag(Reach(index), k_FinalBoss));
            Assert.IsFalse(ReadArrivalFlags().GetGlobalFlag(flag));
            PlaceAt(edge - 13f);
            if (index < k_Total)
            {
                Assert.IsTrue(IsClosed(scene, "Chapter gate"));
                for (int i = 0; i < 75; i++)
                {
                    _knight.Motor.Simulate(Vector3.forward, false, Time.fixedDeltaTime);
                    yield return new WaitForFixedUpdate();
                }
                Assert.Less(_knight.Motor.FeetPosition.z, edge - 9f);
                Assert.IsFalse(_streaming.Orchestrator.IsLoaded(Reach(index + 1)));
            }
            Pull(levers[2]);
            yield return null;
            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag(flag));
            Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag(k_CompletionFlag));
            if (index == k_Total)
            {
                Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag("long-expedition.tide.complete"));
                Assert.IsFalse(ExpeditionSceneLoading.IsCatalogScene(Reach(index + 1)));
                yield break;
            }
            Assert.IsFalse(IsClosed(scene, "Chapter gate"));
            yield return WalkTo(edge + 24f, Reach(index + 1));
            yield return WaitForRelease(index);
            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag(k_Visited + $"reach-{index + 1:00}"));
            yield return WalkTo(edge - 24f, Reach(index));
            yield return WaitForRelease(index + 1);
            Scene returned = SceneManager.GetSceneByPath(Reach(index));
            Assert.IsFalse(IsClosed(returned, "Chapter gate"));
            Assert.IsFalse(IsClosed(returned, "Warden seal"));
        }

        [UnityTest]
        public IEnumerator Chapters_SecondBranchFirst_OpensPassageAndFirstAddsJournal()
        {
            yield return LoadReach(25);
            Scene scene = SceneManager.GetSceneByPath(Reach(25));
            Lever3D[] levers = All<Lever3D>(scene).OrderBy(item => item.transform.position.z).ToArray();
            GameObject journal = scene.GetRootGameObjects().Single(root => root.name == "Hidden record");
            Pull(levers[1]);
            yield return null;
            Assert.IsFalse(IsClosed(scene, "Relay gate"));
            Assert.IsFalse(journal.activeInHierarchy);
            Pull(levers[0]);
            yield return null;
            Assert.IsTrue(journal.activeInHierarchy);
            PlaceAt(journal.transform.position.z - 5);
            yield return WalkTo(journal.transform.position.z + 4, Reach(25));
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag("expedition.experience.discovery.long-expedition.25.record"));
            Assert.IsFalse(_knight.GetComponent<PlayerProgression3D>().TryAwardExploration("long-expedition.25.record", 150));
        }
    }
}
#endif
