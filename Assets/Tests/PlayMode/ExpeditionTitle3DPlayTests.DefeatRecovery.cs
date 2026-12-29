#if UNITY_EDITOR
using System.Collections;
using System.IO;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        private static readonly bool[] s_BrokenBackup = { false, true };

        [UnityTest]
        public IEnumerator Defeat_UnreadableSave_ReturnsToOtherSlotsWithoutChangingEitherFile(
            [ValueSource(nameof(s_BrokenBackup))] bool brokenBackup)
        {
            WriteCheckpoint(0, k_Point);
            string other = File.ReadAllText(SlotFile(0));
            yield return StartSavedExpedition();
            Scene defeated = SceneManager.GetActiveScene();
            string backup = SlotFile(1) + SaveDataStore.k_BackupExtension;
            File.WriteAllText(SlotFile(1), "broken primary");
            if (brokenBackup) { File.WriteAllText(backup, "broken backup"); }
            else { File.Delete(backup); }
            VisualElement menu = TryUnreadableCheckpoint(defeated);
            ConfigPanelTestInput.Submit(menu.Q<Button>("expedition-defeat-title"));
            yield return WaitFor(() => !defeated.isLoaded && GameManager.Instance == null
                && ExpeditionSceneLoading.CanonicalPath(SceneManager.GetActiveScene().path) == k_Title, "枠選択への復帰");
            _title = SceneManager.GetActiveScene();
            yield return WaitFor(() => Slot(0)?.enabledInHierarchy == true, "別の枠を選択できること");
            Assert.IsFalse(Slot(1).enabledInHierarchy);
            Submit(Slot(0));
            yield return WaitFor(WorldStarted, "別の枠の再開");
            Assert.AreEqual(0, GameManager.Saves.ActiveSlotIndex);
            Assert.AreEqual(other, File.ReadAllText(SlotFile(0)));
            Assert.AreEqual("broken primary", File.ReadAllText(SlotFile(1)));
            Assert.AreEqual(brokenBackup ? "broken backup" : null, File.Exists(backup) ? File.ReadAllText(backup) : null);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        [UnityTest]
        public IEnumerator Defeat_UnreadableSave_CanRetryWhenTheOriginalFileIsReadableAgain()
        {
            yield return StartSavedExpedition();
            Scene defeated = SceneManager.GetActiveScene();
            byte[] original = File.ReadAllBytes(SlotFile(1));
            File.Delete(SlotFile(1) + SaveDataStore.k_BackupExtension);
            File.WriteAllText(SlotFile(1), "broken primary");
            VisualElement menu = TryUnreadableCheckpoint(defeated);
            int balance = GameManager.Currency.Balance;
            File.WriteAllBytes(SlotFile(1), original);
            ConfigPanelTestInput.Submit(menu.Q<Button>("expedition-defeat-retry"));
            yield return WaitFor(() => WorldStarted() && !defeated.isLoaded, "読めるようになった枠で再挑戦");
            Assert.AreEqual(1, GameManager.Saves.ActiveSlotIndex);
            Assert.AreEqual(balance - balance / 5, GameManager.Currency.Balance);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        [UnityTest]
        public IEnumerator Defeat_SlotRoundTrip_DoesNotRetryTheOldDefeat()
        {
            yield return StartSavedExpedition();
            Scene defeated = SceneManager.GetActiveScene();
            string saved = File.ReadAllText(SlotFile(1));
            DefeatKnight(defeated);
            Button retry = Find<UIDocument>(defeated, "Expedition next playthrough").rootVisualElement.Q<Button>("expedition-defeat-retry");
            GameManager.Saves.SetActiveSlot(0);
            GameManager.Saves.SetActiveSlot(1);
            ConfigPanelTestInput.Submit(retry);
            Assert.IsFalse(GetCatalogRetryLoad(defeated).IsValid());
            Assert.AreEqual(saved, File.ReadAllText(SlotFile(1)));
        }

        private IEnumerator StartSavedExpedition()
        {
            WriteCheckpoint(1, k_Point);
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "保存地点のある枠を開始");
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            GameManager.Currency.Add(100);
        }

        private VisualElement TryUnreadableCheckpoint(Scene defeated)
        {
            int balance = GameManager.Currency.Balance;
            DefeatKnight(defeated);
            VisualElement menu = Find<UIDocument>(defeated, "Expedition next playthrough").rootVisualElement;
            Button retry = menu.Q<Button>("expedition-defeat-retry");
            ConfigPanelTestInput.Submit(retry);
            Assert.IsTrue(retry.enabledInHierarchy);
            Button title = menu.Q<Button>("expedition-defeat-title");
            Assert.IsNotNull(title, "保存内容が読めないときは枠選択に戻れるようにする");
            Assert.IsTrue(title.enabledInHierarchy);
            Assert.AreEqual(DisplayStyle.Flex, title.style.display.value);
            Assert.AreEqual(balance, GameManager.Currency.Balance);
            Assert.AreEqual("broken primary", File.ReadAllText(SlotFile(1)));
            return menu;
        }
    }
}
#endif
