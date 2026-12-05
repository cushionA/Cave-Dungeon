#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        [UnityTest]
        public IEnumerator Title_ConfigOffersDeviceAndControlSettingsAndReturnsToTheSlotScreen()
        {
            yield return LoadTitle();
            VisualElement root = TitleRoot();
            Button opener = root.Q<Button>("title-config-open");
            ConfigPanelTestInput.Submit(opener);
            VisualElement settings = root.Q("config-panel");
            Assert.That(settings, Is.Not.Null);
            AddressableInitializer templates = Find<AddressableInitializer>(_title, "Expedition title");
            Assert.IsTrue(templates.TryGetStartupAsset(ExpeditionConfigPanel.TemplateAddress, out VisualTreeAsset template));
            Assert.AreSame(template, settings.Q("config-home").visualTreeAssetSource);
            yield return null;
            Assert.That(opener.parent.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(settings.Q("config-home").Query<Button>().ToList().ConvertAll(button => button.name),
                Is.EquivalentTo(new[] { "config-bindings", "config-audio", "config-display", "config-close" }));
            Button keys = settings.Q<Button>("config-bindings");
            Assert.That(keys.resolvedStyle.fontSize, Is.GreaterThanOrEqualTo(24f));
            Assert.That(keys.resolvedStyle.color.grayscale - keys.resolvedStyle.backgroundColor.grayscale,
                Is.GreaterThan(0.45f), "The control needs legible light text on its dark background.");
            using (PointerEnterEvent hover = PointerEnterEvent.GetPooled())
            {
                hover.target = keys;
                keys.SendEvent(hover);
            }
            Assert.That(settings.Q<Label>("config-help").text, Is.EqualTo(keys.tooltip));
            settings.Q<Button>("config-close").Focus();
            keys.Focus();
            Assert.That(settings.Q<Label>("config-help").text, Is.EqualTo(keys.tooltip));
            ConfigPanelTestInput.Submit(keys);
            Assert.That(settings.Q<ScrollView>("config-binding-list").Q<Button>(), Is.Not.Null,
                "The title uses gameplay bindings before a PlayerInput exists.");
            ConfigPanelTestInput.Cancel(settings.Q<Button>("config-back"));
            Assert.That(settings.Q("config-home").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            ConfigPanelTestInput.Cancel(settings.Q<Button>("config-close"));
            yield return null;
            Assert.That(root.Q("config-panel"), Is.Null);
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(opener));
            Submit(Slot(0));
            yield return WaitFor(WorldStarted, "Closing configuration should leave slot launch operational.");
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
            Keyboard keys = null;
            Mouse mouse = null;
            InputSettings settings = InputSystem.settings;
            var previousRouting = settings.editorInputBehaviorInPlayMode;
            var previousFocus = settings.backgroundBehavior;
            bool previousBackground = Application.runInBackground;
            try
            {
                PlayerPrefs.DeleteKey(preference);
                // バッチ実行にフォーカスされたGame Viewはない。仮想キーボードをPlayerに配送する。
                Application.runInBackground = true;
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                keys = InputSystem.AddDevice<Keyboard>();
                mouse = InputSystem.AddDevice<Mouse>();
                yield return LoadMock();
                PlayerInput input = Find<PlayerInput>("[PLACEHOLDER] Knight");
                Preserve(InputSystem.actions);
                foreach (PlayerInput existing in PlayerInput.all) { Preserve(existing.actions); }
                _pickupActions = InputActionAsset.FromJson(authored.ToJson());
                input.actions = _pickupActions;
                input.neverAutoSwitchControlSchemes = true;
                input.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
                input.SwitchCurrentActionMap("Player");
                yield return null;

                InputAction shortcut = input.actions["Player/WeaponSwitch"];
                Assert.That(input.currentActionMap, Is.SameAs(shortcut.actionMap));
                Assert.That(shortcut.controls, Does.Contain(keys.tabKey));
                int presses = 0;
                shortcut.performed += _ => presses++;
                int index = shortcut.GetBindingIndex(new InputBinding { path = "<Keyboard>/tab" });
                Assert.That(index, Is.GreaterThanOrEqualTo(0));
                string rowId = $"config-binding-{shortcut.bindings[index].id:N}";
                VisualElement root = Find<UIDocument>("Expedition loadout and growth").rootVisualElement;
                ConfigPanelTestInput.Tap(keys, Key.Tab);
                Assert.That(presses, Is.EqualTo(1), "The simulated Tab must reach the preparation shortcut.");
                yield return null;
                Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
                Submit(root, "prep-tab-settings");
                Submit(root, "config-bindings");
                Assert.That(root.Q<Button>(rowId).text, Does.Contain(shortcut.GetBindingDisplayString(index)));
                root.Q<Button>(rowId).Focus();
                Assert.That(root.Q<Label>("config-help").text, Does.Contain("武器・盾・連携"));
                Submit(root, rowId);
                ConfigPanelTestInput.Tap(keys, Key.K);
                Assert.That(shortcut.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/k").IgnoreCase);
                Assert.That(root.Q<Button>(rowId).text, Does.Contain(shortcut.GetBindingDisplayString(index)));
                Assert.That(root.Q<Label>("config-binding-status").text, Does.Contain("変更しました"));
                yield return null;

                Submit(root, "config-back");
                Submit(root, "config-close");
                Submit(root, "loadout-close");
                Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
                ConfigPanelTestInput.Tap(keys, Key.Tab);
                yield return null;
                Assert.That(root.Q("expedition-loadout"), Is.Null, "The old shortcut must stop opening preparation.");
                ConfigPanelTestInput.Tap(keys, Key.K);
                yield return null;
                Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
                Assert.That(root.Q<Button>("prep-tab-settings"), Is.Not.Null);
                Submit(root, "loadout-close");
            }
            finally
            {
                if (keys != null && keys.added) { InputSystem.RemoveDevice(keys); }
                if (mouse != null && mouse.added) { InputSystem.RemoveDevice(mouse); }
                settings.editorInputBehaviorInPlayMode = previousRouting;
                settings.backgroundBehavior = previousFocus;
                Application.runInBackground = previousBackground;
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
            Submit(root, "prep-tab-settings");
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
            Assert.That(root.Q<Button>("prep-tab-items").enabledInHierarchy, Is.False);
            Submit(root, "config-cancel-binding");
            Assert.That(root.Q<Button>("prep-tab-items").enabledInHierarchy, Is.True);
            Assert.That(root.Q<Button>(rowId).text, Is.EqualTo(oldBinding));
            Assert.That(root.Q<Button>("config-cancel-binding").style.display.value, Is.EqualTo(DisplayStyle.None));
            yield return null;
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(root.Q<Button>(rowId)));
            ConfigPanelTestInput.Cancel(root.Q<Button>(rowId));
            Assert.That(root.Q<Button>("config-bindings"), Is.Not.Null);
            Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
            ConfigPanelTestInput.Cancel(root.Q<Button>("config-close"));
            yield return null;
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(root.Q<Button>("prep-tab-settings")));
            Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
            Submit(root, "loadout-close");
            Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
            Assert.That(input.actions.FindAction("Player/Move").enabled, Is.True);
        }
    }

    internal static class ConfigPanelTestInput
    {
        internal static void Tap(Keyboard keyboard, Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
        }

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
