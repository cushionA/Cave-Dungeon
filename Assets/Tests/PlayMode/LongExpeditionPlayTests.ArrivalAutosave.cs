#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        private const string k_Visited = "expedition.fast-travel.visited.";
        private ExpeditionAutosave3D ArrivalSave => All<ExpeditionAutosave3D>(_entrance).Single();

        [UnityTest]
        public IEnumerator ArrivalAutosave_WhenInputIsSuspended_RestoresBothDestinations()
        {
            SaveManager saves = GameManager.Saves;
            PlayerInput input = _knight.GetComponent<PlayerInput>();
            input.DeactivateInput();
            yield return LoadReach(1);
            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsFalse(input.inputIsActive);
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag(k_Visited + "reach-01"));
            Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag(k_Visited + "reach-01"));
            input.ActivateInput();
            yield return LoadReach(2);
            yield return ArrivalSave.WaitForPendingSave();

            int slot = saves.ActiveSlotIndex;
            saves.SetSlotData(slot, new SaveDataStore(_saveDirectory).ReadFromDisk(slot));
            Assert.IsTrue(saves.Load(slot));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            ExpeditionFastTravelPoint3D camp = All<ExpeditionFastTravelPoint3D>(_entrance).Single();
            PlaceAt(camp.transform.position.z, camp.transform.position.x + .8f);
            ExpeditionFastTravel3D travel = _knight.GetComponent<ExpeditionFastTravel3D>();
            Assert.IsTrue(travel.TryOpen(camp));
            VisualElement root = All<UIDocument>(_entrance).Single(doc => doc.name == "Expedition fast travel panel").rootVisualElement;
            Assert.IsNotNull(root.Q<Button>("fast-travel-reach-01"));
            Assert.IsNotNull(root.Q<Button>("fast-travel-reach-02"));
            travel.Close();
        }

        [UnityTest]
        public IEnumerator ArrivalAutosave_ShortNameAndFullPath_CoalescePerReach()
        {
            SaveManager saves = GameManager.Saves;
            ulong revision = saves.ActiveSlotContentRevision;
            Assert.IsTrue(_streaming.RequestAreaLoad("Reach01"));
            Assert.IsFalse(_streaming.RequestAreaLoad(Reach(1)));
            yield return new WaitUntil(() => _streaming.Orchestrator.IsAvailableArea(Reach(1)),
                System.TimeSpan.FromSeconds(10), () => Assert.Fail("短名での区画読み込みが完了しませんでした。"));
            yield return ArrivalSave.WaitForPendingSave();
            Assert.AreEqual(revision + 1, saves.ActiveSlotContentRevision);
            FlagManager first = ReadArrivalFlags();
            Assert.IsTrue(first.GetGlobalFlag(k_Visited + "reach-01"));
            Assert.IsFalse(first.GetGlobalFlag(k_Visited + "reach-02"));
            yield return LoadReach(2);
            yield return ArrivalSave.WaitForPendingSave();
            Assert.AreEqual(revision + 2, saves.ActiveSlotContentRevision);
            Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag(k_Visited + "reach-02"));
        }

        [UnityTest]
        public IEnumerator ArrivalAutosave_ChangedSlotAndUnactivatedPreload_DoNotRecordVisits()
        {
            SaveManager saves = GameManager.Saves;
            Assert.IsTrue(_streaming.RequestAreaLoad(Reach(1)));
            saves.SetActiveSlot(1);
            yield return new WaitUntil(() => _streaming.Orchestrator.IsAvailableArea(Reach(1)),
                System.TimeSpan.FromSeconds(10), () => Assert.Fail("第1区画を利用できません。"));
            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(k_Visited + "reach-01"));
            Assert.IsNotNull(_streaming.Orchestrator.RequestAreaPreload(Reach(2)));
            yield return new WaitUntil(() => _streaming.Orchestrator.IsLoaded(Reach(2)),
                System.TimeSpan.FromSeconds(10), () => Assert.Fail("第2区画を先読みできません。"));
            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(k_Visited + "reach-02"));
            Assert.IsFalse(new SaveDataStore(_saveDirectory).HasSlotFile(1));
        }

        [UnityTest]
        public IEnumerator ArrivalAutosave_LoadCompletedThenUncleared_OnlySavesANewCompletion()
        {
            const string flag = "long-expedition.complete";
            SaveManager saves = GameManager.Saves;
            SaveSlotData cleared = saves.Save(0);
            FlagManager flags = new FlagManager();
            flags.SetGlobalFlag(flag, true);
            cleared.entries[flags.SaveId] = ((ISaveable)flags).Serialize();
            Assert.IsNotNull(saves.Save(1));
            Assert.IsTrue(saves.Load(0));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag(flag));
            Assert.IsTrue(GameManager.NextPlaythrough.CanBeginNext, "旧版で鐘を鳴らしたセーブでも次周が選べる");
            GameManager.Flags.SetGlobalFlag("arrival.unrelated", true);
            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsFalse(new SaveDataStore(_saveDirectory).HasSlotFile(0));

            Assert.IsTrue(saves.Load(1));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(flag));
            Assert.IsFalse(GameManager.NextPlaythrough.CanBeginNext);
            ulong revision = saves.ActiveSlotContentRevision;
            GameManager.Flags.SetGlobalFlag(flag, true);
            yield return ArrivalSave.WaitForPendingSave();
            GameManager.Flags.SetGlobalFlag("arrival.unrelated", true);
            yield return ArrivalSave.WaitForPendingSave();
            Assert.AreEqual(revision + 1, saves.ActiveSlotContentRevision);
            Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag(flag));
        }

        [UnityTest]
        public IEnumerator ArrivalAutosave_FailedRestore_DoesNotConsumeTheNextCompletion()
        {
            SaveManager saves = GameManager.Saves;
            var participant = new RejectCompletion();
            saves.Register(participant);
            try
            {
                SaveSlotData rejected = saves.Save(1);
                rejected.entries[participant.SaveId] = true;
                LogAssert.Expect(LogType.Error, "[SaveManager] スロットの復元に失敗しました (slot=1): 踏破を巻き戻す");
                Assert.IsFalse(saves.Load(1));
            }
            finally { saves.Unregister(participant); }

            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag("long-expedition.complete"));
            Assert.IsFalse(new SaveDataStore(_saveDirectory).HasSlotFile(saves.ActiveSlotIndex));
            GameManager.Flags.SetGlobalFlag("long-expedition.complete", true);
            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag("long-expedition.complete"));
        }

        private sealed class RejectCompletion : ISaveable
        {
            public string SaveId => nameof(RejectCompletion);
            public object Serialize() => false;
            public void Deserialize(object data)
            {
                if (data is not true) { return; }
                GameManager.Flags.SetGlobalFlag("long-expedition.complete", true);
                throw new System.InvalidOperationException("踏破を巻き戻す");
            }
        }

        private FlagManager ReadArrivalFlags()
        {
            SaveSlotData saved = new SaveDataStore(_saveDirectory).ReadFromDisk(GameManager.Saves.ActiveSlotIndex);
            Assert.IsNotNull(saved);
            FlagManager flags = new FlagManager();
            ((ISaveable)flags).Deserialize(saved.entries[flags.SaveId]);
            return flags;
        }
    }
}
#endif
