#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        private const string k_CompletionFlag = "long-expedition.complete";
        private ExpeditionSavePoint3D CompletionPoint => All<ExpeditionSavePoint3D>(_entrance).Single();
        private VisualElement CyclePanel => All<ExpeditionNextPlaythroughPanel>(_entrance).Single()
            .GetComponent<UIDocument>().rootVisualElement;

        [UnityTest]
        public IEnumerator VictoryRetry_FourthReach_RetriesWithoutUnlockingCycle() => CheckVictoryRetry(4);

        [UnityTest]
        public IEnumerator VictoryRetry_FinalReach_RetriesWithoutUnlockingCycle() => CheckVictoryRetry(24);

        [UnityTest]
        public IEnumerator VictoryRetry_AfterBell_RetriesHighlandBoss()
        {
            GameManager.Flags.SetGlobalFlag(k_CompletionFlag, true);
            yield return CheckVictoryRetry(52);
        }

        [UnityTest]
        public IEnumerator VictoryRetry_BellSavedBeforeRetry_ClearsWarning() => CheckVictoryRetry(24, shouldRing: true);

        [UnityTest]
        public IEnumerator VictoryRetry_SlotRoundTrip_CancelsRetry() => CheckVictoryRetry(4, cancel: CancelVictory.Slot);

        [UnityTest]
        public IEnumerator VictoryRetry_Reload_CancelsRetry() => CheckVictoryRetry(4, cancel: CancelVictory.Reload);

        [UnityTest]
        public IEnumerator VictoryRetry_CycleChange_CancelsRetry() => CheckVictoryRetry(4, cancel: CancelVictory.Cycle);

        private enum CancelVictory : byte { None, Slot, Reload, Cycle }

        private IEnumerator CheckVictoryRetry(int reach, bool shouldRing = false, CancelVictory cancel = CancelVictory.None)
        {
            yield return LoadReach(reach);
            yield return ArrivalSave.WaitForPendingSave();
            SaveDataStore store = CompletionPoint.Store;
            store.AutosavePreparedForTest = () =>
            {
                store.AutosavePreparedForTest = null;
                throw new IOException("撃破の保存失敗");
            };
            LogAssert.Expect(LogType.Error, "[ExpeditionCheckpoint] オートセーブに失敗しました (slot=0): 撃破の保存失敗");
            GameManager.Flags.SetLocalFlag(Reach(reach), k_FinalBoss, true);
            yield return ArrivalSave.WaitForPendingSave();
            yield return null;
            Label status = CyclePanel.Q<Label>("next-cycle-status");
            Assert.That(status.text, Does.Contain("未保存").And.Contain("自動"));
            Assert.IsFalse(ArrivalSave.CanRetryCompletion);
            Assert.IsFalse(ReadArrivalFlags().GetLocalFlag(Reach(reach), k_FinalBoss));
            if (shouldRing) { GameManager.Flags.SetGlobalFlag(k_CompletionFlag, true); }
            if (cancel == CancelVictory.Slot)
            {
                GameManager.Saves.SetActiveSlot(1);
                GameManager.Saves.SetActiveSlot(0);
            }
            else if (cancel == CancelVictory.Reload) { Assert.IsTrue(GameManager.Saves.Load(0)); }
            else if (cancel == CancelVictory.Cycle) { Assert.IsTrue(GameManager.Playthrough.TryBeginNextPlaythrough(1)); }
            yield return new WaitUntil(() => !status.text.Contains("未保存"), System.TimeSpan.FromSeconds(8),
                () => Assert.Fail("撃破記録の未保存表示が消えませんでした。"));
            yield return ArrivalSave.WaitForPendingSave();
            AssertNoRetry();
            FlagManager flags = ReadArrivalFlags();
            Assert.AreEqual(cancel == CancelVictory.None, flags.GetLocalFlag(Reach(reach), k_FinalBoss));
            Assert.AreEqual(shouldRing || reach > 24, flags.GetGlobalFlag(k_CompletionFlag));
            Assert.AreEqual(shouldRing || reach > 24, GameManager.NextPlaythrough.CanBeginNext);
            Assert.IsFalse(store.HasSlotFile(1));
        }

        [UnityTest]
        public IEnumerator CompletionRetry_WriteFailsOnce_RetriesAndRestoresTheCompletedSlot()
        {
            int slot = GameManager.Saves.ActiveSlotIndex;
            yield return FailCompletionOnce();
            yield return RetryAndRestore(slot);
        }

        [UnityTest]
        public IEnumerator CompletionRetry_CaptureThrowsOnce_ShowsRetryAndRestoresTheCompletedSlot()
        {
            var broken = new BrokenCompletionEntry();
            GameManager.Saves.Register(broken);
            try
            {
                LogAssert.Expect(LogType.Error, "[ExpeditionCheckpoint] オートセーブの取得に失敗しました: 保存項目 'BrokenCompletionEntry' を取得できませんでした: 取得失敗");
                GameManager.Flags.SetGlobalFlag(k_CompletionFlag, true);
                yield return ArrivalSave.WaitForPendingSave();
                yield return null;
                Assert.IsFalse(CompletionPoint.Store.HasSlotFile(0));
                AssertRetryVisible();
            }
            finally { GameManager.Saves.Unregister(broken); }
            yield return RetryAndRestore(GameManager.Saves.ActiveSlotIndex);
        }

        private sealed class BrokenCompletionEntry : ISaveable
        {
            public string SaveId => nameof(BrokenCompletionEntry);
            public object Serialize() => throw new IOException("取得失敗");
            public void Deserialize(object data) { }
        }

        [UnityTest]
        public IEnumerator CompletionRetry_PanelReenabledAfterFailure_RetriesAndRestoresTheCompletedSlot()
        {
            yield return FailCompletionOnce(disablePanel: true);
            yield return RetryAndRestore(GameManager.Saves.ActiveSlotIndex);
        }

        private IEnumerator RetryAndRestore(int slot)
        {
            SubmitRetry();
            yield return ArrivalSave.WaitForPendingSave();
            yield return null;
            AssertNoRetry();
            using var resumed = new GameManagerCore();
            resumed.Saves.SetActiveSlot(slot);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves,
                new SaveDataStore(_saveDirectory), k_Entrance, CompletionPoint.SavePointId, out _));
            Assert.IsTrue(resumed.Flags.GetGlobalFlag(k_CompletionFlag));
        }

        [UnityTest]
        public IEnumerator CompletionRetry_AfterSlotChange_RejectsThePreviousButton()
        {
            yield return FailCompletionOnce();
            GameManager.Saves.SetActiveSlot(1);
            SubmitRetry();
            yield return ArrivalSave.WaitForPendingSave();
            yield return null;
            AssertNoRetry();
            Assert.IsFalse(CompletionPoint.Store.HasSlotFile(0));
            Assert.IsFalse(CompletionPoint.Store.HasSlotFile(1));
        }

        [UnityTest]
        public IEnumerator CompletionRetry_AfterCycleChange_RejectsThePreviousButton()
        {
            yield return FailCompletionOnce();
            Assert.IsTrue(GameManager.Playthrough.TryBeginNextPlaythrough(1));
            SubmitRetry();
            yield return ArrivalSave.WaitForPendingSave();
            yield return null;
            AssertNoRetry();
            Assert.IsFalse(CompletionPoint.Store.HasSlotFile(0));
        }

        [UnityTest]
        public IEnumerator CompletionRetry_CancelledRequest_DoesNotReportAWriteFailure()
        {
            GameManager.Flags.SetGlobalFlag(k_CompletionFlag, true);
            GameManager.Saves.SetActiveSlot(1);
            yield return ArrivalSave.WaitForPendingSave();
            yield return null;
            AssertNoRetry();
            Assert.IsFalse(CompletionPoint.Store.HasSlotFile(0));
            Assert.IsFalse(CompletionPoint.Store.HasSlotFile(1));
        }

        private IEnumerator FailCompletionOnce(bool disablePanel = false)
        {
            var panel = All<ExpeditionNextPlaythroughPanel>(_entrance).Single();
            if (disablePanel) { panel.enabled = false; }
            SaveDataStore store = CompletionPoint.Store;
            store.AutosavePreparedForTest = () =>
            {
                store.AutosavePreparedForTest = null;
                throw new IOException("空き容量が不足しています。");
            };
            LogAssert.Expect(LogType.Error, "[ExpeditionCheckpoint] オートセーブに失敗しました (slot=0): 空き容量が不足しています。");
            GameManager.Flags.SetGlobalFlag(k_CompletionFlag, true);
            yield return ArrivalSave.WaitForPendingSave();
            yield return null;
            Assert.IsFalse(store.HasSlotFile(0));
            if (disablePanel)
            {
                Assert.IsTrue(ArrivalSave.CanRetryCompletion);
                panel.enabled = true;
                yield return null;
            }
            AssertRetryVisible();
        }

        private void AssertRetryVisible()
        {
            Assert.IsTrue(ArrivalSave.CanRetryCompletion);
            Assert.That(CyclePanel.Q<Label>("next-cycle-status").text, Does.Contain("未保存"));
            Button retry = CyclePanel.Q<Button>("completion-save-retry");
            Assert.IsNotNull(retry);
            Assert.AreEqual(DisplayStyle.Flex, retry.style.display.value);
            Assert.IsTrue(retry.enabledInHierarchy);
        }

        private void SubmitRetry()
        {
            Button retry = CyclePanel.Q<Button>("completion-save-retry");
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = retry;
            retry.SendEvent(submit);
        }

        private void AssertNoRetry()
        {
            Assert.That(CyclePanel.Q<Label>("next-cycle-status").text, Does.Not.Contain("未保存"));
            Button retry = CyclePanel.Q<Button>("completion-save-retry");
            Assert.IsTrue(retry == null || retry.style.display.value == DisplayStyle.None);
        }
    }
}
#endif
