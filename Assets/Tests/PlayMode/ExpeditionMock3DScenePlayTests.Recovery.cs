#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private ExpeditionSavePoint3D MoveToCheckpoint(CharacterActor3D knight)
        {
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            Transform anchor = point.transform.Find("Resume anchor");
            ExpeditionSavePoint3D.PlaceKnight(knight, anchor.position, anchor.rotation);
            Physics.SyncTransforms();
            return point;
        }

        private static readonly string[] s_RecoveryCases =
            { "manual-missing", "manual-empty", "manual-truncated", "auto-missing", "auto-empty", "auto-truncated" };

        [UnityTest]
        public IEnumerator CheckpointRecovery_RestoringThenSavingPreservesLastReadableGeneration(
            [ValueSource(nameof(s_RecoveryCases))] string scenario)
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D point = MoveToCheckpoint(knight);
            SaveManager saves = GameManager.Saves;
            SaveDataStore store = point.Store;
            int slot = saves.ActiveSlotIndex;
            string path = Path.Combine(_saveDirectory, "saves", $"slot_{slot}.json");
            GameManager.Flags.SetGlobalFlag("test.first", true);
            Assert.IsTrue(point.TrySaveCurrentSlot());
            string first = File.ReadAllText(path);
            GameManager.Flags.SetGlobalFlag("test.first", false);
            Assert.IsTrue(point.TrySaveCurrentSlot());
            Assert.AreEqual(first, File.ReadAllText(path + ".bak"));
            if (scenario.EndsWith("missing")) { File.Delete(path); }
            else { File.WriteAllText(path, scenario.EndsWith("empty") ? "" : "{\"entries\":"); }

            ExpeditionSlot recovered = ExpeditionLaunch.ReadSlot(store, slot, p => p == k_Mock);
            Assert.AreEqual(ExpeditionSlotStatus.Ready, recovered.Status);
            Assert.IsTrue(point.TryRestoreFromTitle(saves, recovered));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag("test.first"));
            GameManager.Flags.SetGlobalFlag("test.after", true);
            if (scenario.StartsWith("manual")) { Assert.IsTrue(point.TrySaveCurrentSlot()); }
            else
            {
                ExpeditionCheckpoint.AutosaveTicket ticket = new ExpeditionCheckpoint.AutosaveTicket(saves, store);
                ExpeditionCheckpoint.PendingWrite pending = point.BeginAutosave(knight.Actor, ticket, () => true);
                Assert.IsNotNull(pending);
                pending.Finish();
                Assert.IsTrue(pending.Succeeded);
            }

            Assert.That(File.ReadAllText(path), Does.Contain("test.after"));
            Assert.AreEqual(ExpeditionSlotStatus.Ready, ExpeditionLaunch.ReadSlot(store, slot, p => p == k_Mock).Status);
            File.Delete(path);
            Assert.AreEqual(ExpeditionSlotStatus.Ready, ExpeditionLaunch.ReadSlotSummary(store, slot, p => p == k_Mock).Status);
            ExpeditionSlot fallback = ExpeditionLaunch.ReadSlot(store, slot, p => p == k_Mock);
            Assert.AreEqual(ExpeditionSlotStatus.Ready, fallback.Status);
            Assert.AreEqual(first, File.ReadAllText(path + ".bak"));
            Assert.IsTrue(point.TryRestoreFromTitle(saves, fallback));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag("test.first"));
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag("test.after"));
        }

        private static readonly int[] s_SupplyCounts = { -5, -1, 0, 1 };

        [UnityTest]
        public IEnumerator CheckpointRecovery_PickupAfterRestoreAddsThreeUsableDraughts(
            [ValueSource(nameof(s_SupplyCounts))] int count)
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D point = MoveToCheckpoint(knight);
            SaveManager saves = GameManager.Saves;
            int slot = saves.ActiveSlotIndex;
            Assert.IsTrue(point.TrySaveCurrentSlot());
            SaveSlotData modified = point.Store.ReadFromDisk(slot);
            List<ItemEntry> entries = new List<ItemEntry>();
            for (int i = 0; i < GameManager.Inventory.ItemCount; i++)
            {
                ItemEntry item = GameManager.Inventory.GetEntry(i);
                if (item.itemId != 4101) { entries.Add(item); }
            }
            entries.Add(new ItemEntry { itemId = 4101, count = count, maxStack = 99, category = ItemCategory.Consumable });
            modified.entries[GameManager.Inventory.SaveId] = entries;
            Assert.IsTrue(point.Store.TryWriteToDisk(modified));
            ExpeditionSlot launch = ExpeditionLaunch.ReadSlot(point.Store, slot, p => p == k_Mock);
            Assert.IsTrue(point.TryRestoreFromTitle(saves, launch));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();

            ConfigurePickupKeyboard(knight, keyboard, mouse);
            NpcInteraction3D supplies = Find<NpcInteraction3D>("Healing draught supplies");
            ExpeditionSavePoint3D.PlaceKnight(knight, supplies.transform.position + Vector3.up * 0.04f, knight.transform.rotation);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(supplies.CanInteract(knight.Actor.Hash));
            Assert.AreEqual(Mathf.Max(0, count), GameManager.Inventory.GetConsumableCount(4101));
            yield return HoldPickupKey(keyboard);
            Assert.AreEqual(Mathf.Max(0, count) + 3, GameManager.Inventory.GetConsumableCount(4101));
            Assert.IsFalse(supplies != null && supplies.CanInteract(knight.Actor.Hash));
        }

        [UnityTest]
        public IEnumerator DefaultInteraction_TapGamepadEastToRestAndSaveOnce()
        {
            using ModalTestInput routing = new();
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerInput input = knight.GetComponent<PlayerInput>();
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Gamepad", pad);
            ExpeditionSavePoint3D point = MoveToCheckpoint(knight);
            PlaceKnight(knight, point.transform.position);
            yield return new WaitForFixedUpdate();
            int events = 0;
            point.Saved.AddListener(() => events++);
            Assert.That(knight.GetComponent<PlayerCharacterInput3D>().GetInteractionPrompt(out _),
                Does.StartWith("B").And.Contain("休息してセーブ"));
            GameManager.Data.GetResources(knight.Actor.Hash).currentHp = 17;
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.East));
            InputSystem.Update();
            InputSystem.QueueStateEvent(pad, new GamepadState());
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, events);
            Assert.AreEqual(100, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp);
        }

        [UnityTest]
        public IEnumerator FieldSave_MenuSavesAwayFromTheAltarWithoutHealing()
        {
            AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            ExpeditionLoadoutPanel3D menu = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            VisualElement root = menu.GetComponent<UIDocument>().rootVisualElement;
            Assert.IsFalse(point.GetComponent<NpcInteraction3D>().CanInteract(knight.Actor.Hash));
            GameManager.Data.GetResources(knight.Actor.Hash).currentHp = 42;
            menu.Open();
            ulong revision = GameManager.Saves.ActiveSlotContentRevision;
            Submit(root, "prep-save");
            Assert.Greater(GameManager.Saves.ActiveSlotContentRevision, revision);
            Assert.AreEqual(42, GameManager.Data.GetResources(knight.Actor.Hash).currentHp);
            Assert.IsNotNull(point.Store.ReadFromDisk(GameManager.Saves.ActiveSlotIndex));
            menu.Close();
        }

        [UnityTest]
        public IEnumerator CheckpointRecovery_SlotRoundTripRequiresANewLoadoutPanel()
        {
            AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            ExpeditionLoadoutPanel3D panel = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            SaveManager saves = GameManager.Saves;
            int slot = saves.ActiveSlotIndex;
            ulong selection = saves.ActiveSlotRevision;
            panel.Open();
            Assert.AreEqual(4201, loadout.CurrentWeaponId);
            saves.SetActiveSlot((slot + 1) % SaveManager.k_MaxSlots);
            saves.SetActiveSlot(slot);
            Assert.AreEqual(selection + 2, saves.ActiveSlotRevision);
            Submit(root, "loadout-weapon-4202");
            Assert.AreEqual(4201, loadout.CurrentWeaponId);
            yield return null;
            Assert.IsNull(root.Q("loadout-close"));
            Assert.AreEqual("Player", knight.GetComponent<PlayerInput>().currentActionMap.name);
            panel.Open();
            saves.SetActiveSlot(slot);
            Assert.AreEqual(selection + 2, saves.ActiveSlotRevision);
            Submit(root, "loadout-weapon-4202");
            Assert.AreEqual(4202, loadout.CurrentWeaponId);
            panel.Close();
        }

        [UnityTest]
        public IEnumerator CheckpointRecovery_SlotRoundTripRejectsStaleShopAndMapOperations()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            PlayerInput input = knight.GetComponent<PlayerInput>();
            input.actions.FindAction("Player/Map", true).Enable();
            yield return null;
            VisualElement root = Find<UIDocument>("Expedition fast travel panel").rootVisualElement;
            yield return PressMapKey(keyboard, Key.M);
            yield return WaitForMapLayout(root);
            int pins = GameManager.MapPins.Count;
            SwitchAndReturn();
            SubmitChart(root.Q("map-chart"));
            Assert.AreEqual(pins, GameManager.MapPins.Count);
            yield return null;
            Assert.IsNull(root.Q("expedition-map"));
            Assert.AreEqual("Player", input.currentActionMap.name);

            NpcInteraction3D merchant = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition mock merchant");
            PlaceKnight(knight, merchant.transform.position + new Vector3(0f, 0.05f, -0.65f));
            InventoryManager bag = GameManager.Inventory;
            Assert.AreEqual(1, bag.Add(4101, ItemCategory.Consumable, 1, 10));
            int count = bag.GetConsumableCount(4101);
            int balance = GameManager.Currency.Balance;
            Assert.IsTrue(merchant.TryInteract(knight));
            VisualElement shop = Find<UIDocument>("Expedition mock shop panel").rootVisualElement;
            SwitchAndReturn();
            Submit(shop, "shop-sell-0");
            Assert.AreEqual(count, bag.GetConsumableCount(4101));
            Assert.AreEqual(balance, GameManager.Currency.Balance);
            yield return null;
            Assert.IsNull(shop.Q("expedition-shop"));

            static void SwitchAndReturn()
            {
                SaveManager saves = GameManager.Saves;
                int slot = saves.ActiveSlotIndex;
                saves.SetActiveSlot((slot + 1) % SaveManager.k_MaxSlots);
                saves.SetActiveSlot(slot);
            }
        }

        private static readonly bool[] s_ReturnToSlot = { false, true };

        [UnityTest]
        public IEnumerator CheckpointRecovery_SlotChangeCancelsQueuedSaveAndTravelUntilNextPress(
            [ValueSource(nameof(s_ReturnToSlot))] bool returnToOriginal)
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            ExpeditionSavePoint3D point = MoveToCheckpoint(knight);
            SaveManager saves = GameManager.Saves;
            saves.SetActiveSlot(1);
            GameManager.Flags.SetGlobalFlag("test.other", true);
            Assert.IsTrue(point.TrySaveCurrentSlot());
            string path = Path.Combine(_saveDirectory, "saves", "slot_1.json");
            string other = File.ReadAllText(path);
            saves.SetActiveSlot(0);
            GameManager.Flags.SetGlobalFlag("test.other", false);
            PlaceKnight(knight, point.transform.position);
            int events = 0;
            point.Saved.AddListener(() => events++);
            yield return new WaitForFixedUpdate();
            Assert.That(knight.GetComponent<PlayerCharacterInput3D>().GetInteractionPrompt(out _), Does.Contain("セーブ"));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            InputSystem.Update();
            saves.SetActiveSlot(1);
            if (returnToOriginal) { saves.SetActiveSlot(0); }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            yield return new WaitForFixedUpdate();

            string originalPath = Path.Combine(_saveDirectory, "saves", "slot_0.json");
            Assert.AreEqual(0, events);
            Assert.IsFalse(knight.GetComponent<ExpeditionFastTravel3D>().IsOpen);
            Assert.IsFalse(File.Exists(originalPath));
            Assert.AreEqual(other, File.ReadAllText(path));
            yield return HoldPickupKey(keyboard);
            Assert.AreEqual(1, events);
            Assert.AreEqual(returnToOriginal, File.Exists(originalPath));
            Assert.AreEqual(returnToOriginal, other == File.ReadAllText(path));
        }

        [UnityTest]
        public IEnumerator BuybackFocus_FullBagDoesNotRedirectRepeatedSubmitToTheCheaperDraught()
            => CheckSecondBuyback(fullBag: true);

        [UnityTest]
        public IEnumerator BuybackFocus_InsufficientFundsAndListingRefreshKeepTheSameOffer()
            => CheckSecondBuyback(fullBag: false);

        [UnityTest]
        public IEnumerator BuybackFocus_AnotherIdenticalSaleAtCapacityMovesTheSelectionWithItsOffer()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            int quantity = ShopBuyback.k_Capacity + 1;
            Assert.AreEqual(quantity, GameManager.Inventory.Add(4101, ItemCategory.Consumable, quantity, 99));
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            NpcInteraction3D merchant = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition mock merchant");
            PlaceKnight(knight, merchant.transform.position + new Vector3(0f, 0.05f, -0.65f));
            Assert.IsTrue(merchant.TryInteract(knight));
            VisualElement shop = Find<UIDocument>("Expedition mock shop panel").rootVisualElement.Q("expedition-shop");
            yield return null;
            for (int i = 0; i < ShopBuyback.k_Capacity; i++) { Submit(shop, "shop-sell-0"); }
            shop.Q<Button>("shop-buyback-1").Focus();
            yield return null;
            Assert.AreSame(shop.Q<Button>("shop-buyback-1"), shop.focusController.focusedElement);

            Submit(shop, "shop-sell-0");
            yield return null;
            Assert.AreEqual(0, GameManager.Inventory.GetConsumableCount(4101));
            Assert.AreSame(shop.Q<Button>("shop-buyback-2"), shop.focusController.focusedElement,
                "同じ値で売った品が先頭に入り、最古の品が消えても選んだ出品を追う");
            Submit(shop, "shop-close");
        }

        private IEnumerator CheckSecondBuyback(bool fullBag)
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CurrencyManager money = GameManager.Currency;
            InventoryManager bag = GameManager.Inventory;
            Assert.AreEqual(3, bag.Add(4101, ItemCategory.Consumable, 3, 99));
            Assert.AreEqual(1, bag.Add(4103, ItemCategory.Consumable, 1, 99));
            money.Add(50);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            NpcInteraction3D merchant = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition mock merchant");
            PlaceKnight(knight, merchant.transform.position + new Vector3(0f, 0.05f, -0.65f));
            Assert.IsTrue(merchant.TryInteract(knight));
            VisualElement shop = Find<UIDocument>("Expedition mock shop panel").rootVisualElement.Q("expedition-shop");
            yield return null;
            Sell(4103);
            Sell(4101);
            Assert.AreEqual("買い戻す 1", shop.Q<Button>("shop-buyback-0").text);
            Button second = shop.Q<Button>("shop-buyback-1");
            Assert.AreEqual("買い戻す 8", second.text);
            if (fullBag)
            {
                int empty = InventoryManager.k_MaxSlotCount - bag.RegularSlotCount;
                Assert.AreEqual(empty, bag.Add(9901, ItemCategory.Consumable, empty, 1));
            }
            else { Assert.IsTrue(money.TrySpend(money.Balance - 1)); }
            int before = money.Balance;
            second.Focus();
            yield return null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                ConfigPanelTestInput.Submit(Focused());
                yield return null;
                Assert.AreEqual(before, money.Balance);
                Assert.AreEqual(2, bag.GetConsumableCount(4101));
                Assert.AreEqual(0, bag.GetConsumableCount(4103));
                Assert.AreEqual(fullBag ? "所持品に空きがありません" : "所持金が足りません",
                    shop.Q<Label>("shop-status").text);
            }

            GameManager.Flags.SetLocalFlag(k_Mock, "test.refresh.shop", true);
            yield return null;
            yield return null;
            Assert.AreEqual("買い戻す 8", Focused().text);
            if (fullBag) { Assert.AreEqual(1, bag.Remove(9901, 1)); }
            else { money.Add(8); }
            before = money.Balance;
            ConfigPanelTestInput.Submit(Focused());
            yield return null;
            Assert.AreEqual(before - 8, money.Balance);
            Assert.AreEqual(1, bag.GetConsumableCount(4103));
            Assert.AreEqual(2, bag.GetConsumableCount(4101));
            Assert.AreEqual("買い戻す 1", Focused().text);
            ConfigPanelTestInput.Submit(Focused());
            yield return null;
            Assert.AreEqual(before - 9, money.Balance);
            Assert.AreEqual(3, bag.GetConsumableCount(4101));
            Assert.AreEqual("shop-close", Focused().name);
            Submit(shop, "shop-close");

            void Sell(int itemId)
            {
                using var fields = new UnityEditor.SerializedObject(merchant.GetComponent<ExpeditionShop3D>());
                var catalog = fields.FindProperty("catalog").objectReferenceValue as ExpeditionShopCatalog3D;
                Assert.IsNotNull(catalog);
                for (int i = 0; i < catalog.Count; i++)
                {
                    if (catalog.GetListing(i).ItemId != itemId) { continue; }
                    Submit(shop, $"shop-sell-{i}");
                    return;
                }
                Assert.Fail($"店の品揃えにアイテム {itemId} が見つからない");
            }

            Button Focused()
            {
                Button button = shop.focusController.focusedElement as Button;
                Assert.IsNotNull(button, "買い戻し後も決定先を失わない");
                return button;
            }
        }

        [UnityTest]
        public IEnumerator CheckpointRecovery_SaleAtBalanceLimitShowsActualPriceOnBothButtons()
        {
            AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CurrencyManager money = GameManager.Currency;
            InventoryManager bag = GameManager.Inventory;
            Assert.AreEqual(1, bag.Add(4101, ItemCategory.Consumable, 1, 10));
            int count = bag.GetConsumableCount(4101);
            money.Add(int.MaxValue - 9 - money.Balance);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            NpcInteraction3D merchant = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition mock merchant");
            PlaceKnight(knight, merchant.transform.position + new Vector3(0f, 0.05f, -0.65f));
            Assert.IsTrue(merchant.TryInteract(knight));
            VisualElement shop = Find<UIDocument>("Expedition mock shop panel").rootVisualElement.Q("expedition-shop");
            Assert.AreEqual("売る 1", shop.Q<Button>("shop-sell-0").text);
            money.Add(8);
            GameManager.Events.FireCurrencyChanged(8, money.Balance);
            Assert.AreEqual("売る 1", shop.Q<Button>("shop-sell-0").text);
            Submit(shop, "shop-sell-0");
            Assert.AreEqual(int.MaxValue, money.Balance);
            Assert.AreEqual(count - 1, bag.GetConsumableCount(4101));
            Assert.That(shop.Q<Button>("shop-sell-0").text, Does.Contain("売る 0").And.Contain("上限"));
            Assert.AreEqual("買い戻す 1", shop.Q<Button>("shop-buyback-0").text);
            Submit(shop, "shop-buyback-0");
            StringAssert.Contains("売る 1", shop.Q<Button>("shop-sell-0").text);
            Assert.AreEqual(count, bag.GetConsumableCount(4101));
            Assert.AreEqual(int.MaxValue - 1, money.Balance);
            Submit(shop, "shop-close");
        }
    }
}
#endif
