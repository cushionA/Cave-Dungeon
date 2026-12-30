#if UNITY_EDITOR
using System.Collections;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator PreparationButtons_GamepadSelectsItemsAndCancelsThenMouseClosesAfterReopening()
        {
            using ModalTestInput routing = new();
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            Keyboard keys = AddDeviceBeforeLoad<Keyboard>();
            Mouse mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock();
            var panel = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            var input = Find<PlayerInput>("[PLACEHOLDER] Knight");
            var root = panel.GetComponent<UIDocument>().rootVisualElement;
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Gamepad", pad);
            panel.Open();
            yield return null;
            Assert.AreEqual("UI", input.currentActionMap.name);
            var items = root.Q<Button>("prep-tab-items");
            Assert.IsNotNull(items);
            yield return Tap(GamepadButton.DpadRight);
            Assert.AreSame(items, root.focusController.focusedElement);
            yield return Tap(GamepadButton.South);
            Assert.IsTrue(items.ClassListContains("expedition-menu-tab--selected"));
            Assert.IsNotNull(root.Q<Button>("item-display-mode"));
            yield return Tap(GamepadButton.East);
            AssertClosed();

            input.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
            panel.Open();
            yield return null;
            Assert.AreEqual("UI", input.currentActionMap.name);
            Button close = root.Q<Button>("loadout-close");
            Assert.IsNotNull(close);
            yield return ExpeditionEvent3DScenePlayTests.ClickMouse(mouse, ExpeditionEvent3DScenePlayTests.ButtonPosition(close));
            AssertClosed();

            IEnumerator Tap(GamepadButton button)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                yield return null;
            }

            void AssertClosed()
            {
                Assert.IsNull(root.Q("expedition-loadout"));
                Assert.AreEqual("Player", input.currentActionMap.name);
            }
        }

        [UnityTest]
        public IEnumerator PreparationTabs_SwitchContentAndReturnFromSettingsToThePreviousPage()
        {
            yield return LoadMock();
            var preparation = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            var input = Find<PlayerInput>("[PLACEHOLDER] Knight");
            VisualElement root = preparation.GetComponent<UIDocument>().rootVisualElement;
            preparation.Open();
            yield return null;

            Button battle = root.Q<Button>("prep-tab-loadout");
            Button items = root.Q<Button>("prep-tab-items");
            Button settings = root.Q<Button>("prep-tab-settings");
            Assert.That(battle, Is.Not.Null);
            AddressableInitializer templates = GameManager.LevelStreaming.GetComponent<AddressableInitializer>();
            Assert.IsTrue(templates.TryGetStartupAsset(ExpeditionLoadoutPanel3D.PreparationAddress, out VisualTreeAsset tabsTemplate));
            Assert.AreSame(tabsTemplate, battle.visualTreeAssetSource);
            Assert.That(items?.parent, Is.SameAs(battle.parent));
            Assert.That(settings?.parent, Is.SameAs(battle.parent));
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(battle));
            Assert.That(battle.ClassListContains("expedition-menu-tab--selected"), Is.True);
            Button weapons = root.Q<Button>("loadout-tab-weapons");
            Button cores = root.Q<Button>("loadout-tab-cores");
            Button selectedGear = root.Q<Button>("loadout-weapon-4201");
            Button emptySlot = root.Q<Button>("loadout-weapon-slot-1");
            foreach (Button button in new[] { weapons, cores, selectedGear, emptySlot })
            {
                Assert.That(button.ClassListContains("expedition-menu-button"), Is.True, button.name);
                Assert.That(System.Math.Abs(button.resolvedStyle.color.grayscale - button.resolvedStyle.backgroundColor.grayscale),
                    Is.GreaterThan(0.45f), button.name);
            }
            Assert.That(weapons.resolvedStyle.borderBottomColor, Is.EqualTo(battle.resolvedStyle.borderBottomColor));
            Assert.That(selectedGear.resolvedStyle.borderBottomColor, Is.EqualTo(weapons.resolvedStyle.borderBottomColor));
            Assert.That(cores.resolvedStyle.borderBottomColor, Is.Not.EqualTo(weapons.resolvedStyle.borderBottomColor));
            Submit(root, "loadout-tab-cores");
            yield return null;
            Assert.That(cores.resolvedStyle.borderBottomColor, Is.EqualTo(battle.resolvedStyle.borderBottomColor));
            Assert.That(weapons.resolvedStyle.borderBottomColor, Is.Not.EqualTo(cores.resolvedStyle.borderBottomColor));

            using (NavigationMoveEvent right = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Right))
            {
                right.target = battle;
                battle.SendEvent(right);
            }
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(items));
            Submit(root, "prep-tab-items");
            yield return null;
            Assert.That(items.ClassListContains("expedition-menu-tab--selected"), Is.True);
            VisualElement itemDisplay = root.Q("prep-page-items").Q("item-display-mode");
            Assert.That(itemDisplay, Is.Not.Null);
            Assert.IsTrue(templates.TryGetStartupAsset(ExpeditionLoadoutPanel3D.InventoryPageAddress, out VisualTreeAsset pageTemplate));
            Assert.AreSame(pageTemplate, itemDisplay.visualTreeAssetSource);
            Assert.That(root.Q("prep-page-loadout").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));

            Submit(root, "prep-tab-settings");
            Submit(root, "config-bindings");
            VisualElement bindingList = root.Q("prep-page-settings").Q("config-binding-list");
            Assert.That(bindingList, Is.Not.Null);
            Assert.IsTrue(templates.TryGetStartupAsset(ExpeditionConfigPanel.TemplateAddress, out VisualTreeAsset configTemplate));
            Assert.AreSame(configTemplate, bindingList.visualTreeAssetSource);
            Assert.That(items.parent.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(settings.ClassListContains("expedition-menu-tab--selected"), Is.True);
            ConfigPanelTestInput.Cancel(root.Q<Button>("config-back"));
            ConfigPanelTestInput.Cancel(root.Q<Button>("config-close"));
            yield return null;
            Assert.That(root.Q("config-panel"), Is.Null);
            Assert.That(items.ClassListContains("expedition-menu-tab--selected"), Is.True);
            Assert.That(root.Q("prep-page-items").Q("item-display-mode"), Is.Not.Null);
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(settings));
            Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));

            Submit(root, "prep-tab-loadout");
            Assert.That(root.Q("loadout-tab-weapons"), Is.Not.Null);
            ConfigPanelTestInput.Cancel(battle);
            Assert.That(root.Q("expedition-loadout"), Is.Null);
            Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
        }
    }
}
#endif
