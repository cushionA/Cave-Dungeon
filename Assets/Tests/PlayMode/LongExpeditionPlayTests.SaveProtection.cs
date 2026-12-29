#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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
        private const string k_SavedProgress = "long-expedition.test.restored-progress";

        [UnityTest]
        public IEnumerator DirectCamp_BodyUnavailableAtActivation_RestoresProgressBeforeTwoArrivals()
            => CheckReadyCamp(delayKnight: true);

        [UnityTest]
        public IEnumerator DirectCamp_ReadyAtActivation_RestoresProgressOnce()
            => CheckReadyCamp(delayKnight: false);

        private IEnumerator CheckReadyCamp(bool delayKnight)
        {
            ExpeditionSavePoint3D point = WriteReadyCamp();
            SaveManager saves = GameManager.Saves;
            ulong revision = saves.LoadRevision;
            Scene active = SceneManager.GetActiveScene();
            try
            {
                _knight.Body.enabled = !delayKnight;
                Assert.IsTrue(SceneManager.SetActiveScene(_entrance));
                _knight.Body.enabled = true;
                if (delayKnight)
                {
                    Assert.IsNull(saves.LastLoadedSlot);
                    Assert.IsFalse(point.TryAutosaveCurrentSlot(_knight.Actor), "再試行より先に到着保存できた");
                }
                else { Assert.AreEqual(revision + 1, saves.LoadRevision); }

                yield return new WaitUntil(() => saves.LoadRevision > revision, System.TimeSpan.FromSeconds(3),
                    () => Assert.Fail("騎士の準備が済んでも野営地の進捗を復元できませんでした。"));
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
                Assert.IsTrue(GameManager.Flags.GetGlobalFlag(k_SavedProgress));
                for (int reach = 1; reach <= 2; reach++)
                {
                    yield return LoadReach(reach);
                    yield return ArrivalSave.WaitForPendingSave();
                    FlagManager flags = ReadArrivalFlags();
                    Assert.IsTrue(flags.GetGlobalFlag(k_SavedProgress));
                    Assert.IsTrue(flags.GetGlobalFlag(k_Visited + $"reach-{reach:00}"));
                }
                Assert.AreEqual(revision + 1, saves.LoadRevision);
            }
            finally
            {
                _knight.Body.enabled = true;
                SceneManager.SetActiveScene(active);
            }
        }

        [UnityTest]
        public IEnumerator DirectCamp_SlotChangedAndBackWhileWaiting_DiscardsRestoreAndProtectsBothFiles()
            => CheckCancelledCampRestore(changeCycle: false);

        [UnityTest]
        public IEnumerator DirectCamp_CycleChangedWhileWaiting_DiscardsRestoreAndProtectsBothFiles()
            => CheckCancelledCampRestore(changeCycle: true);

        [UnityTest]
        public IEnumerator DirectCamp_SlotChangedAndBackBeforeActivation_DiscardsRestoreAndProtectsBothFiles()
            => CheckCancelledCampRestore(changeCycle: false, beforeActivation: true);

        [UnityTest]
        public IEnumerator DirectCamp_CycleChangedBeforeActivation_DiscardsRestoreAndProtectsBothFiles()
            => CheckCancelledCampRestore(changeCycle: true, beforeActivation: true);

        private IEnumerator CheckCancelledCampRestore(bool changeCycle, bool beforeActivation = false)
        {
            ExpeditionSavePoint3D point = WriteReadyCamp();
            SaveManager saves = GameManager.Saves;
            int slot = saves.ActiveSlotIndex;
            string path = Path.Combine(_saveDirectory, "saves", $"slot_{slot}.json");
            string backup = path + SaveDataStore.k_BackupExtension;
            byte[] original = File.ReadAllBytes(path);
            byte[] previous = File.ReadAllBytes(backup);
            Scene active = SceneManager.GetActiveScene();
            try
            {
                if (!beforeActivation)
                {
                    _knight.Body.enabled = false;
                    Assert.IsTrue(SceneManager.SetActiveScene(_entrance));
                    yield return null;
                }
                if (changeCycle) { Assert.IsTrue(GameManager.Playthrough.TryBeginNextPlaythrough(1)); }
                else
                {
                    saves.SetActiveSlot(1);
                    saves.SetActiveSlot(slot);
                }
                if (beforeActivation) { Assert.IsTrue(SceneManager.SetActiveScene(_entrance)); }
                _knight.Body.enabled = true;
                Assert.IsFalse(point.TryAutosaveCurrentSlot(_knight.Actor));
                yield return null;
                yield return null;
                Assert.IsNull(saves.LastLoadedSlot);
                Assert.IsFalse(GameManager.Flags.GetGlobalFlag(k_SavedProgress));
                Transform anchor = point.transform.Find("Resume anchor");
                ExpeditionSavePoint3D.PlaceKnight(_knight, anchor.position, anchor.rotation);
                Assert.IsTrue(point.GetComponent<NpcInteraction3D>().CanInteract(_knight.ObjectHash));
                Assert.IsFalse(point.TrySaveCurrentSlot());
                for (int reach = 1; reach <= 2; reach++)
                {
                    yield return LoadReach(reach);
                    yield return ArrivalSave.WaitForPendingSave();
                    CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
                    CollectionAssert.AreEqual(previous, File.ReadAllBytes(backup));
                }
            }
            finally
            {
                _knight.Body.enabled = true;
                SceneManager.SetActiveScene(active);
            }
        }

        [UnityTest]
        public IEnumerator DirectCamp_EmptySlotWithDelayedKnight_AllowsFirstArrivalSave()
        {
            Scene active = SceneManager.GetActiveScene();
            try
            {
                _knight.Body.enabled = false;
                Assert.IsTrue(SceneManager.SetActiveScene(_entrance));
                _knight.Body.enabled = true;
                yield return LoadReach(1);
                yield return ArrivalSave.WaitForPendingSave();
                Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag(k_Visited + "reach-01"));
                Assert.IsNull(GameManager.Saves.LastLoadedSlot);
            }
            finally
            {
                _knight.Body.enabled = true;
                SceneManager.SetActiveScene(active);
            }
        }

        private ExpeditionSavePoint3D WriteReadyCamp()
        {
            var point = All<ExpeditionSavePoint3D>(_entrance).Single();
            int slot = GameManager.Saves.ActiveSlotIndex;
            using var source = new GameManagerCore();
            source.Saves.SetActiveSlot(slot);
            source.Flags.SetGlobalFlag(k_SavedProgress, true);
            var vitals = new CharacterVitals { currentHp = 30, maxHp = 30, maxMp = 12, maxStamina = 20f };
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(source.Saves, point.Store, k_Entrance, point.SavePointId, vitals, out _));
            source.Flags.SetGlobalFlag("long-expedition.test.second-write", true);
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(source.Saves, point.Store, k_Entrance, point.SavePointId, vitals, out _));
            Assert.AreEqual(ExpeditionSlotStatus.Ready,
                ExpeditionLaunch.ReadSlot(point.Store, slot, path => path == k_Entrance).Status);
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(k_SavedProgress));
            return point;
        }

        [UnityTest]
        public IEnumerator DirectCamp_FutureSaveSurvivesManualSaveAndTwoArrivals()
        {
            ExpeditionSavePoint3D point = All<ExpeditionSavePoint3D>(_entrance).Single();
            ExpeditionAutosave3D autosave = All<ExpeditionAutosave3D>(_entrance).Single();
            SaveManager saves = GameManager.Saves;
            int slot = saves.ActiveSlotIndex;
            string path = Path.Combine(_saveDirectory, "saves", $"slot_{slot}.json");
            string backup = path + SaveDataStore.k_BackupExtension;
            Assert.IsTrue(point.Store.TryWriteToDisk(new SaveSlotData(slot)));
            File.Move(path, backup);
            File.WriteAllText(path, "{\"version\":99}");
            byte[] original = File.ReadAllBytes(path);
            byte[] previous = File.ReadAllBytes(backup);
            Scene active = SceneManager.GetActiveScene();
            try
            {
                LogAssert.Expect(LogType.Error, new Regex("SaveDataStore.*新しい版"));
                Assert.IsTrue(SceneManager.SetActiveScene(_entrance));
                yield return null;
                Assert.IsNull(saves.LastLoadedSlot);
                Transform anchor = point.transform.Find("Resume anchor");
                ExpeditionSavePoint3D.PlaceKnight(_knight, anchor.position, anchor.rotation);
                Assert.IsTrue(point.GetComponent<NpcInteraction3D>().CanInteract(_knight.ObjectHash));
                Assert.IsFalse(point.TrySaveCurrentSlot());
                for (int reach = 1; reach <= 2; reach++)
                {
                    yield return LoadReach(reach);
                    yield return autosave.WaitForPendingSave();
                    CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
                    CollectionAssert.AreEqual(previous, File.ReadAllBytes(backup));
                    Assert.IsFalse(saves.HasSaveData(slot));
                }
            }
            finally { SceneManager.SetActiveScene(active); }
        }
    }
}
#endif
