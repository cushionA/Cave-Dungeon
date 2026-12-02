#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        [UnityTest]
        public IEnumerator Title_ConfigChangesTheDisplayPreferenceAndReturnsToTheSlotScreen()
        {
            yield return LoadTitle();
            VisualElement root = TitleRoot();
            Button opener = root.Q<Button>("title-config-open");
            const string preference = "CaveDungeon.Items.DisplayMode";
            bool wasSaved = PlayerPrefs.HasKey(preference);
            ExpeditionItemDisplayMode original = ExpeditionItemDisplaySettings.Mode;
            bool chooseFlavor = original == ExpeditionItemDisplayMode.Details;
            string choiceId = chooseFlavor ? "config-item-flavor" : "config-item-details";
            try
            {
                ConfigPanelTestInput.Submit(opener);
                Assert.That(root.Q("config-panel"), Is.Not.Null, "The authored title must open the configuration immediately.");
                yield return null;
                Assert.That(opener.parent.style.display.value, Is.EqualTo(DisplayStyle.None));
                Button choice = root.Q<Button>(choiceId);
                using (PointerEnterEvent hover = PointerEnterEvent.GetPooled())
                {
                    hover.target = choice;
                    choice.SendEvent(hover);
                }
                Assert.That(root.Q<Label>("config-help").text, Is.EqualTo(choice.tooltip));
                root.Q<Button>("config-close").Focus();
                choice.Focus();
                Assert.That(root.Q<Label>("config-help").text, Is.EqualTo(choice.tooltip));
                ConfigPanelTestInput.Submit(choice);
                Assert.That(ExpeditionItemDisplaySettings.Mode, Is.EqualTo(chooseFlavor
                    ? ExpeditionItemDisplayMode.IconAndFlavor : ExpeditionItemDisplayMode.Details));
                Assert.That(root.Q<Button>(choiceId).text, Does.Contain("選択中"));
                ConfigPanelTestInput.Submit(root.Q<Button>("config-bindings"));
                Assert.That(root.Q<ScrollView>("config-binding-list").Q<Button>(), Is.Not.Null,
                    "The title uses the project's actual gameplay asset before a PlayerInput exists.");
                ConfigPanelTestInput.Cancel(root.Q<Button>("config-back"));
                ConfigPanelTestInput.Cancel(root.Q<Button>("config-close"));
                yield return null;
                Assert.That(root.Q("config-panel"), Is.Null);
                Assert.That(root.panel.focusController.focusedElement, Is.SameAs(opener));
                Assert.That(Slot(0).enabledInHierarchy, Is.True);
                Submit(Slot(0));
                yield return WaitFor(WorldStarted, "Closing configuration should leave slot launch operational.");
            }
            finally
            {
                ExpeditionItemDisplaySettings.Mode = original;
                if (!wasSaved) { PlayerPrefs.DeleteKey(preference); PlayerPrefs.Save(); }
            }
        }
    }

    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredExpedition_ConfigRebindsThePreparationShortcutAndReopensItWithTheNewKey()
        {
            const string preference = ExpeditionKeyBindings.k_Preference;
            string savedPreference = PlayerPrefs.HasKey(preference) ? PlayerPrefs.GetString(preference) : null;
            var overrides = new Dictionary<InputActionAsset, string>();
            void Preserve(InputActionAsset actions)
            {
                if (actions != null && !overrides.ContainsKey(actions)) { overrides.Add(actions, actions.SaveBindingOverridesAsJson()); }
            }

            InputActionAsset authored = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions");
            Preserve(authored);
            Preserve(InputSystem.actions);
            foreach (PlayerInput existing in PlayerInput.all) { Preserve(existing.actions); }
            try
            {
                PlayerPrefs.DeleteKey(preference);
                _pickupDevices = new InputTestFixture();
                _pickupDevices.Setup();
                Keyboard keys = InputSystem.AddDevice<Keyboard>();
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                yield return LoadMock();
                PlayerInput input = Find<PlayerInput>("[PLACEHOLDER] Knight");
                Preserve(InputSystem.actions);
                foreach (PlayerInput existing in PlayerInput.all) { Preserve(existing.actions); }
                _pickupActions = InputActionAsset.FromJson(authored.ToJson());
                input.actions = _pickupActions;
                input.neverAutoSwitchControlSchemes = true;
                input.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
                _pickupDevices.ScheduleFocusChangedEvent(true);
                yield return null;

                InputAction shortcut = input.actions["Player/WeaponSwitch"];
                int index = shortcut.GetBindingIndex(new InputBinding { path = "<Keyboard>/tab" });
                Assert.That(index, Is.GreaterThanOrEqualTo(0));
                string rowId = $"config-binding-{shortcut.bindings[index].id:N}";
                VisualElement root = Find<UIDocument>("Expedition loadout and growth").rootVisualElement;
                _pickupDevices.Press(keys.tabKey);
                _pickupDevices.Release(keys.tabKey);
                yield return null;
                Submit(root, "loadout-config-open");
                Submit(root, "config-bindings");
                Assert.That(root.Q<Button>(rowId).text, Does.Contain(shortcut.GetBindingDisplayString(index)));
                root.Q<Button>(rowId).Focus();
                Assert.That(root.Q<Label>("config-help").text, Does.Contain("武器・盾・連携"));
                Submit(root, rowId);
                _pickupDevices.Press(keys.kKey);
                _pickupDevices.Release(keys.kKey);
                Assert.That(shortcut.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/k").IgnoreCase);
                Assert.That(root.Q<Button>(rowId).text, Does.Contain(shortcut.GetBindingDisplayString(index)));
                Assert.That(root.Q<Label>("config-binding-status").text, Does.Contain("変更しました"));
                yield return null;

                Submit(root, "config-back");
                Submit(root, "config-close");
                Submit(root, "loadout-close");
                Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
                _pickupDevices.Press(keys.tabKey);
                _pickupDevices.Release(keys.tabKey);
                yield return null;
                Assert.That(root.Q("expedition-loadout"), Is.Null, "The old shortcut must stop opening preparation.");
                _pickupDevices.Press(keys.kKey);
                _pickupDevices.Release(keys.kKey);
                yield return null;
                Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
                Assert.That(root.Q<Button>("loadout-config-open"), Is.Not.Null);
                Submit(root, "loadout-close");
            }
            finally
            {
                foreach (var entry in overrides)
                {
                    if (entry.Key != null && entry.Key.SaveBindingOverridesAsJson() != entry.Value)
                    {
                        entry.Key.LoadBindingOverridesFromJson(entry.Value);
                    }
                }
                if (savedPreference == null) { PlayerPrefs.DeleteKey(preference); }
                else { PlayerPrefs.SetString(preference, savedPreference); }
                PlayerPrefs.Save();
            }
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_ConfigCancelsCaptureAndReturnsThroughUiToPlayerInput()
        {
            yield return LoadMock();
            ExpeditionLoadoutPanel3D loadout = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            PlayerInput input = Find<PlayerInput>("[PLACEHOLDER] Knight");
            VisualElement root = loadout.GetComponent<UIDocument>().rootVisualElement;
            loadout.Open();
            yield return null;
            Submit(root, "loadout-config-open");
            Submit(root, "config-bindings");
            Submit(root, "config-gamepad");
            Assert.That(root.Q<Button>("config-gamepad").text, Does.Contain("選択中"));
            Button row = root.Q<ScrollView>("config-binding-list").Q<Button>();
            Assert.That(row, Is.Not.Null);
            string rowId = row.name;
            string oldBinding = row.text;
            Submit(root, rowId);
            Assert.That(root.Q<Label>("config-binding-status").text, Does.Contain("押して離してください"));
            Assert.That(root.Q<Button>("config-cancel-binding").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Submit(root, "config-cancel-binding");
            Assert.That(root.Q<Button>(rowId).text, Is.EqualTo(oldBinding));
            Assert.That(root.Q<Button>("config-cancel-binding").style.display.value, Is.EqualTo(DisplayStyle.None));
            yield return null;
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(root.Q<Button>(rowId)));
            ConfigPanelTestInput.Cancel(root.Q<Button>(rowId));
            Assert.That(root.Q<Button>("config-bindings"), Is.Not.Null);
            Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
            ConfigPanelTestInput.Cancel(root.Q<Button>("config-close"));
            yield return null;
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(root.Q<Button>("loadout-config-open")));
            Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
            Submit(root, "loadout-close");
            Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
            Assert.That(input.actions.FindAction("Player/Move").enabled, Is.True);
        }
    }

    internal static class ConfigPanelTestInput
    {
        internal static void Submit(Button button)
        {
            Assert.That(button, Is.Not.Null);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        internal static void Cancel(Button button)
        {
            Assert.That(button, Is.Not.Null);
            using NavigationCancelEvent cancel = NavigationCancelEvent.GetPooled();
            cancel.target = button;
            button.SendEvent(cancel);
        }
    }
}
#endif
