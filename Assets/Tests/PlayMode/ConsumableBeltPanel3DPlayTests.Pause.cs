#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ConsumableBeltPanel3DPlayTests
    {
        private const string k_ConfigTemplatePath = "Assets/MyAsset/UI/ExpeditionConfigPanel.uxml";

        [UnityTest]
        public IEnumerator PauseMenu_BeltAndSettingsReturnToThePause_AndResumeRestoresTimeAndInput()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;

            PlayerItemUse3D itemUse = CreateKnight(out _, out PlayerInput input);
            UIDocument document = CreatePanel(itemUse);
            ConsumableBeltPanel3D panel = document.GetComponent<ConsumableBeltPanel3D>();
            VisualTreeAsset configTemplate = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(k_ConfigTemplatePath);
            Assert.IsNotNull(configTemplate);
            SetField(panel, "configTemplate", configTemplate);
            Assert.AreEqual(1, GameManager.Inventory.Add(k_Potion, ItemCategory.Consumable, 1, 99));
            Time.timeScale = 0.5f;
            yield return null;

            VisualElement root = document.rootVisualElement;
            InvokeOpenPause(panel);
            Assert.IsTrue(panel.IsPaused);
            Assert.AreEqual(0f, Time.timeScale);
            Assert.AreEqual("UI", input.currentActionMap.name);
            VisualElement pause = root.Q("pause-menu");
            yield return null;
            Button resume = root.Q<Button>("pause-resume");
            ExpeditionMenuSkinPlayTests.AssertReadableMenuButton(resume, resume.parent);
            ExpeditionMenuSkinPlayTests.AssertReadableMenuButton(root.Q<Button>("pause-settings"), resume.parent);

            // ベルト編集: 登録はできるが、時間が止まっているので使わない。閉じるとポーズ画面へ戻る。
            Submit(root.Q<Button>("pause-belt"));
            Assert.AreEqual(DisplayStyle.None, pause.style.display.value);
            Assert.AreEqual(DisplayStyle.Flex, root.Q("consumable-belt-editor").style.display.value);
            yield return null;
            ExpeditionMenuSkinPlayTests.AssertReadableMenuButton(root.Q<Button>("consumable-belt-slot-1"),
                root.Q("consumable-belt"));
            Submit(root.Q<Button>($"consumable-belt-item-{k_Potion}"));
            Assert.AreEqual(k_Potion, GameManager.ConsumableBelt.ActiveItemId);
            Assert.IsFalse(root.Q<Button>("consumable-belt-use").enabledInHierarchy, "ポーズ中は使えない");
            CancelFromSlot(root);
            Assert.IsTrue(panel.IsPaused);
            Assert.AreEqual(DisplayStyle.Flex, pause.style.display.value);
            Assert.AreEqual(DisplayStyle.None, root.Q("consumable-belt-editor").style.display.value);
            Assert.AreEqual("UI", input.currentActionMap.name);
            Assert.AreEqual(0f, Time.timeScale);

            // 設定: 取消で閉じるとポーズ画面へ戻る。
            Submit(root.Q<Button>("pause-settings"));
            VisualElement config = root.Q("config-panel");
            Assert.IsNotNull(config);
            Assert.AreEqual(DisplayStyle.None, pause.style.display.value);
            Cancel(config);
            Assert.IsNull(root.Q("config-panel"));
            Assert.IsTrue(panel.IsPaused);
            Assert.AreEqual(DisplayStyle.Flex, pause.style.display.value);
            Assert.AreEqual(0f, Time.timeScale);

            Submit(root.Q<Button>("pause-resume"));
            Assert.IsFalse(panel.IsPaused);
            Assert.AreEqual(0.5f, Time.timeScale, "開く前の時間の速さに戻す");
            Assert.AreEqual("Player", input.currentActionMap.name);
            Assert.IsNull(root.Q("pause-menu"));
            Assert.AreEqual(DisplayStyle.None, root.Q("consumable-belt-editor").style.display.value);
        }

        [UnityTest]
        public IEnumerator PauseMenu_DoesNotOpenDuringConversationOrStoppedTime_AndDisableEndsThePause()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;

            PlayerItemUse3D itemUse = CreateKnight(out _, out PlayerInput input);
            UIDocument document = CreatePanel(itemUse);
            ConsumableBeltPanel3D panel = document.GetComponent<ConsumableBeltPanel3D>();
            yield return null;
            VisualElement root = document.rootVisualElement;

            ConversationState.Begin();
            InvokeOpenPause(panel);
            Assert.IsFalse(panel.IsPaused, "会話中は開かない");
            ConversationState.End();

            Time.timeScale = 0f;
            InvokeOpenPause(panel);
            Assert.IsFalse(panel.IsPaused, "ほかの画面が時間を止めているときは開かない");
            Time.timeScale = 1f;

            InvokeOpenPause(panel);
            Assert.IsTrue(panel.IsPaused);
            Assert.IsFalse(root.Q<Button>("pause-settings").enabledInHierarchy, "設定のテンプレートがなければ選べない");
            Submit(root.Q<Button>("pause-belt"));
            panel.enabled = false;
            Assert.IsFalse(panel.IsPaused);
            Assert.AreEqual(1f, Time.timeScale, "無効化で時間を戻す");
            Assert.AreEqual("Player", input.currentActionMap.name);
            Assert.IsNull(root.Q("pause-menu"));

            panel.enabled = true;
            yield return null;
            InvokeOpenPause(panel);
            Assert.IsTrue(panel.IsPaused, "再び有効にすると開ける");
            Cancel(root.Q<Button>("pause-resume"));
            Assert.AreEqual(1f, Time.timeScale);
        }

        private static void InvokeOpenPause(ConsumableBeltPanel3D panel)
            => typeof(ConsumableBeltPanel3D).GetMethod("OpenPause",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(panel, null);
    }
}
#endif
