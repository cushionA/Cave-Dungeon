#if UNITY_EDITOR
using System.Collections;
using Game.Runtime;
using Game.Core;
using UnityEngine;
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
        public IEnumerator DawnMenu_IconsGroupEquipmentBySlotAndAlignInventoryByRow()
        {
            yield return LoadMock();
            var panel = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            panel.Open();
            yield return null;
            yield return null;

            Button slot = root.Q<Button>("loadout-weapon-slot-0");
            Button sword = root.Q<Button>("loadout-weapon-4201");
            Image icon = sword.Q<Image>();
            Assert.IsNotNull(icon?.sprite);
            Assert.AreEqual(PickingMode.Ignore, icon.pickingMode);
            Assert.AreEqual("＋", root.Q("loadout-weapon-slot-1").Q<Label>(className: "item-symbol").text);
            Assert.AreSame(icon.sprite, slot.Q<Image>().sprite);
            Assert.That(sword.worldBound.width, Is.InRange(sword.worldBound.height * 0.8f, sword.worldBound.height * 1.3f));
            Button core = root.Q<Button>("loadout-core-slot");
            Assert.Less(slot.worldBound.xMax, core.worldBound.xMin);
            Assert.Less(root.Q<Button>("loadout-shield-slot").worldBound.xMax, core.worldBound.xMin);
            Assert.Less(core.worldBound.xMax, root.Q<Button>("loadout-cooperation-slot").worldBound.xMin);
            Assert.Less(slot.worldBound.yMax, sword.worldBound.yMin);
            Submit(root, "loadout-core-slot");
            Assert.IsNotNull(root.Q<Button>("loadout-core-clear"));

            Submit(root, "prep-tab-items");
            Submit(root, "inventory-tab-all");
            yield return null;
            yield return null;
            VisualElement list = root.Q("prep-items-list");
            Assert.AreSame(icon.sprite, list.Q("inventory-Weapon-4201").Q<Image>().sprite);
            Assert.IsNotNull(list.Q("inventory-Weapon-4206").Q<Image>()?.sprite, "短剣の絵");
            var items = list.Query(className: "expedition-inventory-row").ToList();
            Assert.That(items.Count, Is.GreaterThan(2));
            Assert.That(items[1].worldBound.y, Is.EqualTo(items[0].worldBound.y).Within(1f));
            Assert.Greater(items[1].worldBound.xMin, items[0].worldBound.xMax);
            // バッチ実行の縮小パネルでは実画面の 1 px がレイアウト上の約 3 px に相当する。
            Assert.That(items[1].worldBound.width, Is.EqualTo(items[0].worldBound.width).Within(4f));
            Assert.That(items[1].worldBound.height, Is.EqualTo(items[0].worldBound.height).Within(4f));
            var weapon = list.Q("inventory-Weapon-4201");
            Assert.Less(weapon.Q("inventory-assignment").worldBound.yMax, weapon.worldBound.yMax);
            Assert.Less(weapon.Q("inventory-name").worldBound.yMax, weapon.Q("inventory-assignment").worldBound.yMin);
            panel.Close();
        }

        [UnityTest]
        public IEnumerator DawnMenu_EscapeEditsBeltAndInspectsStockWithoutUsingIt()
        {
            using ModalTestInput routing = new();
            Keyboard keyboard = AddDeviceBeforeLoad<Keyboard>();
            Mouse mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock();
            PlayerInput input = Find<PlayerInput>("[PLACEHOLDER] Knight");
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            VisualElement root = Find<UIDocument>("Expedition consumable belt").rootVisualElement;
            GameManager.Inventory.Add(4101, ItemCategory.Consumable, 3, 99);
            int count = GameManager.Inventory.GetConsumableCount(4101);
            float previous = Time.timeScale;
            try
            {
                Time.timeScale = 0.5f;
                yield return PressMapKey(keyboard, Key.Escape);
                yield return null;
                Assert.Zero(Time.timeScale);
                Assert.IsNotNull(root.Q("prep-tab-status"));
                Submit(root, "loadout-tab-belt");
                Submit(root, "consumable-belt-slot-1");
                Submit(root, "consumable-belt-item-4101");
                Assert.AreEqual(4101, GameManager.ConsumableBelt.GetItemId(1));
                Image potion = root.Q("consumable-belt-item-4101").Q<Image>();
                Assert.IsNotNull(potion?.sprite);
                Assert.AreSame(potion.sprite, root.Q("consumable-belt-slot-1").Q<Image>().sprite);
                Submit(root, "prep-tab-items");
                Submit(root, "inventory-tab-consumables");
                VisualElement row = root.Q("inventory-Consumable-4101");
                Assert.AreEqual("ベルト登録中", row.Q<Label>("inventory-assignment").text);
                Assert.AreEqual(DisplayStyle.Flex, row.Q<Label>("inventory-assignment").style.display.value);
                Assert.IsNull(root.Q("prep-page-items").Q("consumable-belt-use"));
                row.Focus();
                using (NavigationSubmitEvent detail = NavigationSubmitEvent.GetPooled())
                {
                    detail.target = row;
                    row.SendEvent(detail);
                }
                yield return null;
                ConfigPanelTestInput.Cancel(root.Q<Button>("inventory-detail-close"));
                yield return null;
                Assert.AreSame(row, root.focusController.focusedElement);
                Assert.AreEqual(count, GameManager.Inventory.GetConsumableCount(4101));
                Submit(root, "prep-tab-loadout");
                Submit(root, "consumable-belt-clear");
                Submit(root, "prep-tab-items");
                Assert.AreEqual(DisplayStyle.None, root.Q("inventory-Consumable-4101").Q<Label>("inventory-assignment").style.display.value);
                Submit(root, "prep-tab-status");
                StringAssert.Contains("加護", root.Q<Label>("status-sister").text);
                Submit(root, "prep-tab-settings");
                ConfigPanelTestInput.Cancel(root.Q<Button>("config-close"));
                Assert.Zero(Time.timeScale);
                Assert.AreEqual("UI", input.currentActionMap.name);
                Submit(root, "pause-resume");
                yield return null;
                Assert.AreEqual(0.5f, Time.timeScale);
                Assert.AreEqual("Player", input.currentActionMap.name);
                Assert.AreEqual(count, GameManager.Inventory.GetConsumableCount(4101));
            }
            finally { Time.timeScale = previous; }
        }

        [UnityTest]
        public IEnumerator DawnMenu_BlessingAndAcquiredLinksFollowTheLoadedSlot()
        {
            yield return LoadMock();
            yield return new WaitForFixedUpdate();
            ExpeditionLoadoutPanel3D menu = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            VisualElement root = menu.GetComponent<UIDocument>().rootVisualElement;
            SisterProgression blessing = GameManager.SisterProgression;
            Assert.IsTrue(blessing.RecordDefeat("reach03/captain"));
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Inspect(false);
            Assert.AreEqual(1, blessing.Level);
            blessing.AdvanceAtAltar();
            Assert.AreEqual(1, GameManager.Inventory.Add(4244, ItemCategory.CompanionMagic, 1, 1));
            Assert.IsNotNull(GameManager.Saves.Save(1));
            Inspect(true);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return new WaitForFixedUpdate();
            Inspect(false);
            Assert.IsTrue(GameManager.Saves.Load(1));
            yield return new WaitForFixedUpdate();
            Inspect(true);

            void Inspect(bool advanced)
            {
                menu.Open();
                Submit(root, "prep-tab-status");
                string sister = root.Q<Label>("status-sister").text;
                StringAssert.Contains("加護の欠片", sister);
                StringAssert.Contains(advanced ? "1/5　あと4個" : "1個", sister);
                StringAssert.Contains(advanced ? "祈る　使用可" : "祭壇で確定可能　Lv. 2", sister);
                StringAssert.Contains(advanced ? " / 280" : " / 175", sister);
                Submit(root, "status-topic-magic");
                Assert.AreEqual(advanced ? 1 : 0, root.Query("status-link-4244").ToList().Count);
                StringAssert.Contains(advanced ? "予備MP" : "解放予定", root.Q<Label>("status-pray").text);
                Submit(root, "prep-tab-items");
                Submit(root, "inventory-tab-key");
                Assert.AreEqual("×1", root.Q("inventory-blessing-shards").Q<Label>("inventory-count").text);
                Assert.AreEqual("加護の欠片", root.Q<Label>("inventory-detail-name").text);
                menu.Close();
            }
        }

        [UnityTest]
        public IEnumerator DawnMenu_MousePreviewsAndEquipsThenInspectsKeyWithoutChangingIt()
        {
            using ModalTestInput routing = new();
            Keyboard keys = AddDeviceBeforeLoad<Keyboard>();
            Mouse mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock();
            PlayerInput input = Find<PlayerInput>("[PLACEHOLDER] Knight");
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
            VisualElement root = Find<UIDocument>("Expedition consumable belt").rootVisualElement;
            const int keyId = 97912;
            Assert.AreEqual(1, GameManager.Inventory.Add(keyId, ItemCategory.KeyItem, 1, 1));
            float previous = Time.timeScale;
            try
            {
                yield return PressMapKey(keys, Key.Escape);
                yield return null;
                Button bow = root.Q<Button>("loadout-weapon-4202");
                bow.Focus();
                yield return null;
                StringAssert.Contains("→", root.Q<Label>("prep-comparison").text);
                Assert.IsNotNull(root.Q(className: "gear-stat-changed"));
                Assert.AreSame(bow.Q<Image>().sprite, root.Q("prep-preview-header").Q<Image>().sprite);
                yield return Click("loadout-weapon-4202");
                PlayerCombatLoadout3D gear = input.GetComponent<PlayerCombatLoadout3D>();
                Assert.AreEqual(4202, gear.CurrentWeaponId);
                yield return Click("prep-tab-items");
                yield return Click("inventory-tab-equipment");
                VisualElement weapon = root.Q("inventory-Weapon-4202");
                Assert.AreEqual(DisplayStyle.Flex, weapon.Q("inventory-assignment").style.display.value);
                yield return Click("inventory-tab-key");
                VisualElement key = root.Q("inventory-KeyItem-" + keyId);
                Assert.AreEqual("貴重品", key.Q<Label>(className: "item-symbol").text);
                key.Focus();
                yield return null;
                Assert.AreSame(key, root.focusController.focusedElement);
                yield return Tap(Key.Enter);
                Button back = root.Q<Button>("inventory-detail-close");
                Assert.AreEqual(DisplayStyle.Flex, back.resolvedStyle.display, "Enter で詳細を開く");
                Assert.AreSame(back, root.focusController.focusedElement);
                yield return Tap(Key.Escape);
                Assert.AreSame(key, root.focusController.focusedElement);
                yield return Click("pause-resume");
                Assert.AreEqual(1, GameManager.Inventory.GetCount(keyId, ItemCategory.KeyItem));
                Assert.AreEqual(4202, gear.CurrentWeaponId);
                Assert.AreEqual("Player", input.currentActionMap.name);
            }
            finally { Time.timeScale = previous; }

            IEnumerator Tap(Key key)
            {
                InputSystem.QueueStateEvent(keys, new KeyboardState(key));
                yield return null;
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                yield return null;
                yield return null;
            }

            IEnumerator Click(string name)
            {
                Button button = root.Q<Button>(name);
                Assert.IsNotNull(button, name);
                // 一時停止中は FixedUpdate を待たず、描画フレームをまたいで押下・解放する。
                int clicks = 0;
                button.clicked += () => clicks++;
                MouseState state = new MouseState { position = ExpeditionEvent3DScenePlayTests.ButtonPosition(button) };
                InputSystem.QueueStateEvent(mouse, state);
                InputSystem.Update();
                yield return null;
                InputSystem.QueueStateEvent(mouse, state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                InputSystem.Update();
                yield return null;
                InputSystem.QueueStateEvent(mouse, state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left, false));
                InputSystem.Update();
                yield return null;
                yield return null;
                Assert.AreEqual(1, clicks, name);
            }
        }

        [UnityTest]
        public IEnumerator DawnMenu_StartAndShouldersKeepOneClockAcrossTacticsAndCooperation()
        {
            using ModalTestInput routing = new();
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock();
            PlayerInput input = Find<PlayerInput>("[PLACEHOLDER] Knight");
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Gamepad", pad);
            VisualElement root = Find<UIDocument>("Expedition consumable belt").rootVisualElement;
            float scale = Time.timeScale;
            try
            {
                yield return Tap(GamepadButton.Start);
                Assert.Zero(Time.timeScale);
                Assert.AreSame(root.Q("pause-resume"), root.focusController.focusedElement);
                yield return Tap(GamepadButton.RightShoulder);
                Assert.IsNotNull(root.Q("inventory-tab-key"));
                yield return Tap(GamepadButton.RightShoulder);
                StringAssert.Contains("予備MP", root.Q<Label>("status-sister").text);
                Submit(root, "status-topic-tactics");
                Assert.IsNotNull(root.Q("status-mode"));
                Assert.IsTrue(root.Q<Button>("status-edit").enabledInHierarchy);
                Submit(root, "status-edit");
                yield return null;
                VisualElement editor = Find<UIDocument>("Expedition companion AI settings").rootVisualElement;
                Assert.IsNotNull(editor.Q("back-button"));
                Assert.Zero(Time.timeScale);
                Submit(editor, "back-button");
                yield return null;
                yield return null;
                Assert.AreSame(root.Q("status-edit"), root.focusController.focusedElement);
                Submit(root, "status-topic-cooperation");
                Submit(root, "status-edit");
                yield return null;
                yield return Tap(GamepadButton.East);
                Assert.AreSame(root.Q("status-edit"), root.focusController.focusedElement);
                Assert.IsNotNull(root.Q("status-cooperation"));
                yield return Tap(GamepadButton.RightShoulder);
                Assert.IsNotNull(root.Q("config-panel"));
                yield return Tap(GamepadButton.East);
                Assert.Zero(Time.timeScale);
                Assert.IsNotNull(root.Q("status-cooperation"));
                yield return Tap(GamepadButton.East);
                Assert.IsNull(root.Q("pause-menu"));
                Assert.AreEqual("Player", input.currentActionMap.name);
                Assert.AreEqual(scale, Time.timeScale);
            }
            finally { Time.timeScale = scale; }

            IEnumerator Tap(GamepadButton button)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                yield return null;
            }
        }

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
