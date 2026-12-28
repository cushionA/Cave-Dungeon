using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class ShopSystemCoreTests
    {
        [Test]
        public void ShopStock_DiskFallbackJsonRestoresThePurchasedCount()
        {
            string directory = Path.Combine(Path.GetTempPath(), "ShopStockFallback-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new SaveDataStore(directory);
                const string listing = "merchant:potion";
                using var core = new GameManagerCore();
                var slot = new SaveSlotData(1);
                // 型が解決できないエントリーを読むと、保存層がJSONオブジェクトを返す。
                slot.entries[core.ShopStock.SaveId] = new JObject { [listing] = 2 };
                Assert.IsTrue(store.TryWriteToDisk(slot));
                SaveSlotData saved = store.ReadFromDisk(1);
                Assert.IsNotNull(saved);
                Assert.IsInstanceOf<JObject>(saved.entries[core.ShopStock.SaveId]);
                core.Saves.SetSlotData(1, saved);
                Assert.IsTrue(core.Saves.Load(1));
                Assert.AreEqual(1, core.Saves.ActiveSlotIndex);
                Assert.AreEqual(1, core.ShopStock.Remaining(listing, 3));
            }
            finally
            {
                if (Directory.Exists(directory)) { Directory.Delete(directory, recursive: true); }
            }
        }

        [Test]
        public void ShopStock_NextPlaythroughCarriesFinitePurchasesInTheSameSlotAndBackup()
        {
            const string listing = "merchant:potion";
            const string scenePath = "Assets/Scenes/ExpeditionEntrance.unity";
            // EditModeにはゲーム起動時の許可リスト初期化がない。
            SaveTypeRegistry.PrePopulatePrimitives();
            string directory = Path.Combine(Path.GetTempPath(), "ShopStockNextCycle-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new SaveDataStore(directory);
                using var current = new GameManagerCore();
                current.Currency.Add(40);
                Assert.IsTrue(ShopLogic.TryBuy(current.Currency, current.Inventory, current.ShopStock, listing,
                    2, 7, ItemCategory.Consumable, 10, 3));
                current.NextPlaythrough.MarkCleared();
                Assert.IsTrue(store.TryWriteToDisk(current.Saves.Save(0)));
                Assert.IsTrue(current.NextPlaythrough.TryBeginNextPlaythrough(0, current.Saves.LoadRevision, 1,
                    scenePath, store));

                using var next = new GameManagerCore();
                Assert.IsTrue(next.NextPlaythrough.TryRestoreStartSlot(0, scenePath, store));
                Assert.AreEqual(2, next.Playthrough.CycleNumber);
                Assert.AreEqual(1, next.ShopStock.Remaining(listing, 2));
                next.Saves.SetSlotData(1, new SaveSlotData(1));
                Assert.IsTrue(next.Saves.Load(1));
                Assert.AreEqual(2, next.ShopStock.Remaining(listing, 2));

                File.WriteAllText(Path.Combine(directory, "saves", "slot_0.json"), "{");
                LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\] セーブデータの読み込みに失敗しました"));
                LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\] \.bak からフォールバック復元しました"));
                SaveSlotData backup = store.ReadFromDisk(0);
                Assert.IsNotNull(backup);
                Assert.IsInstanceOf<Dictionary<string, int>>(backup.entries[next.ShopStock.SaveId]);
                next.Saves.SetSlotData(0, backup);
                Assert.IsTrue(next.Saves.Load(0));
                Assert.AreEqual(1, next.Playthrough.CycleNumber);
                Assert.AreEqual(1, next.ShopStock.Remaining(listing, 2));
            }
            finally
            {
                if (Directory.Exists(directory)) { Directory.Delete(directory, recursive: true); }
            }
        }

        [TestCase(null)]
        [TestCase("0")]
        [TestCase("-1")]
        [TestCase("1.25")]
        [TestCase("\"1\"")]
        [TestCase("2147483648")]
        public void ShopStock_InvalidCountIsRejectedBeforeAnotherSaveEntryIsApplied(string invalidJson)
        {
            const string listing = "merchant:potion";
            var stock = new ShopStock();
            var observer = new SaveApplyProbe();
            var saves = new SaveManager();
            saves.Register(observer);
            saves.Register(stock);
            ((ISaveable)stock).Deserialize(new Dictionary<string, int> { [listing] = 1 });
            SaveSlotData original = saves.Save(0);
            Assert.IsTrue(saves.Load(0));
            ulong revision = saves.LoadRevision;
            int before = observer.ApplyCount;
            var candidate = new SaveSlotData(1);
            candidate.entries[observer.SaveId] = 90;
            candidate.entries[stock.SaveId] = invalidJson == null
                ? new Dictionary<string, int> { [listing] = 0 }
                : (object)new JObject { [listing] = JToken.Parse(invalidJson) };

            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveManager\].+失敗しました"));
            saves.SetSlotData(1, candidate);
            Assert.IsFalse(saves.Load(1));
            Assert.AreEqual(before, observer.ApplyCount);
            Assert.AreEqual(0, saves.ActiveSlotIndex);
            Assert.AreEqual(revision, saves.LoadRevision);
            Assert.AreSame(original, saves.LastLoadedSlot);
            Assert.AreEqual(2, stock.Remaining(listing, 3));
        }

        private sealed class SaveApplyProbe : ISaveable
        {
            public string SaveId => "ShopStockApplyProbe";
            public int ApplyCount { get; private set; }
            public object Serialize() => 1;
            public void Deserialize(object data) => ApplyCount++;
        }

        [Test]
        public void ShopLogic_TryBuy_Success_DeductsCurrencyAndAddsItem()
        {
            CurrencyManager currency = new CurrencyManager(100);
            InventoryManager inventory = new InventoryManager();
            int itemId = 1;
            ItemCategory category = ItemCategory.Consumable;
            int price = 50;
            int maxStack = 10;

            bool result = ShopLogic.TryBuy(currency, inventory, itemId, category, price, maxStack);

            Assert.IsTrue(result);
            Assert.AreEqual(50, currency.Balance);
            Assert.AreEqual(1, inventory.GetCount(itemId));
        }

        [Test]
        public void ShopLogic_TryBuy_InsufficientFunds_ReturnsFalse()
        {
            CurrencyManager currency = new CurrencyManager(10);
            InventoryManager inventory = new InventoryManager();
            int itemId = 1;
            ItemCategory category = ItemCategory.Consumable;
            int price = 50;
            int maxStack = 10;

            bool result = ShopLogic.TryBuy(currency, inventory, itemId, category, price, maxStack);

            Assert.IsFalse(result);
            Assert.AreEqual(10, currency.Balance);
            Assert.AreEqual(0, inventory.GetCount(itemId));
        }

        [Test]
        public void ShopLogic_TryBuy_FullInventory_RestoresCurrencyAndKeepsOtherCategory()
        {
            const int itemId = 1;
            CurrencyManager currency = new CurrencyManager(100);
            InventoryManager inventory = new InventoryManager();
            Assert.AreEqual(InventoryManager.k_MaxSlotCount,
                inventory.Add(itemId, ItemCategory.Material, InventoryManager.k_MaxSlotCount, 1));

            Assert.IsFalse(ShopLogic.TryBuy(currency, inventory, itemId, ItemCategory.Consumable, 50, 10));

            Assert.AreEqual(100, currency.Balance);
            Assert.AreEqual(0, inventory.GetCount(itemId, ItemCategory.Consumable));
            Assert.AreEqual(InventoryManager.k_MaxSlotCount, inventory.GetCount(itemId, ItemCategory.Material));
            Assert.AreEqual(InventoryManager.k_MaxSlotCount, inventory.ItemCount);
        }

        [Test]
        public void ShopLogic_TrySell_AddsCurrencyAndRemovesItem()
        {
            CurrencyManager currency = new CurrencyManager(0);
            InventoryManager inventory = new InventoryManager();
            int itemId = 1;
            ItemCategory category = ItemCategory.Consumable;
            int buyPrice = 100;
            int maxStack = 10;
            inventory.Add(itemId, category, 1, maxStack);

            bool result = ShopLogic.TrySell(currency, inventory, itemId, category, buyPrice);

            Assert.IsTrue(result);
            int expectedSellPrice = ShopLogic.CalculateSellPrice(buyPrice);
            Assert.AreEqual(40, expectedSellPrice);
            Assert.AreEqual(40, currency.Balance);
            Assert.AreEqual(0, inventory.GetCount(itemId));
        }

        [TestCase(ItemCategory.KeyItem)]
        [TestCase(ItemCategory.Material)]
        public void ShopLogic_TrySell_MatchingIdInTwoCategories_RemovesOnlyRequestedStack(ItemCategory otherCategory)
        {
            const int itemId = 1;
            CurrencyManager currency = new CurrencyManager(10);
            InventoryManager inventory = new InventoryManager();
            inventory.Add(itemId, otherCategory, 1, 1);
            inventory.Add(itemId, ItemCategory.Consumable, 2, 1);

            Assert.IsTrue(ShopLogic.TrySell(currency, inventory, itemId, ItemCategory.Consumable, 99));

            Assert.AreEqual(1, inventory.GetCount(itemId, otherCategory));
            Assert.AreEqual(1, inventory.GetCount(itemId, ItemCategory.Consumable));
            Assert.AreEqual(2, inventory.ItemCount);
            Assert.AreEqual(49, currency.Balance);
        }

        [Test]
        public void ShopLogic_TrySell_IdExistsOnlyInAnotherCategory_KeepsInventoryAndCurrency()
        {
            const int itemId = 1;
            CurrencyManager currency = new CurrencyManager(10);
            InventoryManager inventory = new InventoryManager();
            inventory.Add(itemId, ItemCategory.KeyItem, 1, 1);

            Assert.IsFalse(ShopLogic.TrySell(currency, inventory, itemId, ItemCategory.Material, 100));

            Assert.AreEqual(1, inventory.GetCount(itemId, ItemCategory.KeyItem));
            Assert.AreEqual(0, inventory.GetCount(itemId, ItemCategory.Material));
            Assert.AreEqual(1, inventory.ItemCount);
            Assert.AreEqual(10, currency.Balance);
        }

        [Test]
        public void ShopLogic_TrySell_NonSellableItem_ReturnsFalse()
        {
            CurrencyManager currency = new CurrencyManager(0);
            InventoryManager inventory = new InventoryManager();
            int itemId = 1;
            ItemCategory category = ItemCategory.KeyItem;
            int buyPrice = 100;
            int maxStack = 1;
            inventory.Add(itemId, category, 1, maxStack);

            bool result = ShopLogic.TrySell(currency, inventory, itemId, category, buyPrice);

            Assert.IsFalse(result);
            Assert.AreEqual(0, currency.Balance);
            Assert.AreEqual(1, inventory.GetCount(itemId));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(4)]
        [TestCase(7)]
        [TestCase(8)]
        [TestCase(9)]
        public void ShopBuyback_AtBalanceLimit_SaleAndBuybackCannotLoseMoney(int room)
        {
            int balance = int.MaxValue - room;
            CurrencyManager currency = new CurrencyManager(balance);
            InventoryManager inventory = new InventoryManager();
            ShopBuyback buyback = new ShopBuyback();
            inventory.Add(4101, ItemCategory.Consumable, 2, 99);
            bool sold = ShopLogic.TrySell(currency, inventory, new InventoryFavorites(), buyback,
                "mine", 4101, ItemCategory.Consumable, 20);
            Assert.IsTrue(sold);
            int credited = System.Math.Min(room, 8);
            Assert.AreEqual(balance + credited, currency.Balance);
            Assert.AreEqual(credited, buyback.Get("mine", 0).Price);
            Assert.AreEqual(BuybackResult.Bought, ShopLogic.BuyBack(currency, inventory, buyback, "mine", 0, 99));
            Assert.AreEqual(0, buyback.Count("mine"));
            Assert.AreEqual(balance, currency.Balance);
            Assert.AreEqual(2, inventory.GetConsumableCount(4101));
        }

        [Test]
        public void ShopBuyback_SoldItem_IsBoughtBackAtTheSalePriceAndLeavesTheRecord()
        {
            CurrencyManager currency = new CurrencyManager(0);
            InventoryManager inventory = new InventoryManager();
            ShopBuyback buyback = new ShopBuyback();
            inventory.Add(1, ItemCategory.Consumable, 2, 10);

            Assert.IsTrue(ShopLogic.TrySell(currency, inventory, new InventoryFavorites(), buyback, "north", 1, ItemCategory.Consumable, 100));
            Assert.AreEqual(1, buyback.Count("north"));
            Assert.AreEqual(0, buyback.Count("south"), "別の店では買い戻せない");
            Assert.AreEqual(40, buyback.Get("north", 0).Price);

            Assert.AreEqual(BuybackResult.Bought, ShopLogic.BuyBack(currency, inventory, buyback, "north", 0, 10));
            Assert.AreEqual(0, currency.Balance, "売値と同じ額で買い戻す");
            Assert.AreEqual(2, inventory.GetCount(1, ItemCategory.Consumable));
            Assert.AreEqual(0, buyback.Count("north"));
            Assert.AreEqual(BuybackResult.NoEntry, ShopLogic.BuyBack(currency, inventory, buyback, "north", 0, 10));
        }

        [Test]
        public void ShopBuyback_WhenFundsOrSpaceAreShort_ChangesNothing()
        {
            CurrencyManager currency = new CurrencyManager(0);
            InventoryManager inventory = new InventoryManager();
            ShopBuyback buyback = new ShopBuyback();
            inventory.Add(1, ItemCategory.Material, 1, 1);
            Assert.IsTrue(ShopLogic.TrySell(currency, inventory, new InventoryFavorites(), buyback, "north", 1, ItemCategory.Material, 100));
            currency.TrySpend(1);

            Assert.AreEqual(BuybackResult.NotEnoughFunds, ShopLogic.BuyBack(currency, inventory, buyback, "north", 0, 1));
            Assert.AreEqual(39, currency.Balance);
            Assert.AreEqual(1, buyback.Count("north"));

            currency.Add(1);
            Assert.AreEqual(InventoryManager.k_MaxSlotCount,
                inventory.Add(2, ItemCategory.Material, InventoryManager.k_MaxSlotCount, 1));
            Assert.AreEqual(BuybackResult.NoSpace, ShopLogic.BuyBack(currency, inventory, buyback, "north", 0, 1), "所持品に空きがなければ戻せない");
            Assert.AreEqual(40, currency.Balance, "払った額は返す");
            Assert.AreEqual(0, inventory.GetCount(1, ItemCategory.Material));
            Assert.AreEqual(1, buyback.Count("north"));
        }

        [Test]
        public void ShopBuyback_KeepsTheLatestTenAndClearsWhenTheSlotOrLoadChanges()
        {
            CurrencyManager currency = new CurrencyManager(0);
            InventoryManager inventory = new InventoryManager();
            ShopBuyback buyback = new ShopBuyback();
            buyback.Synchronize(1, 1);
            for (int price = 1; price <= ShopBuyback.k_Capacity + 2; price++)
            {
                inventory.Add(price, ItemCategory.Consumable, 1, 10);
                Assert.IsTrue(ShopLogic.TrySell(currency, inventory, new InventoryFavorites(), buyback, "north", price, ItemCategory.Consumable, price * 10));
            }

            Assert.AreEqual(ShopBuyback.k_Capacity, buyback.Count("north"));
            Assert.AreEqual(3, buyback.Get("north", 0).ItemId, "古い2件が消える");
            Assert.AreEqual(ShopBuyback.k_Capacity + 2, buyback.Get("north", ShopBuyback.k_Capacity - 1).ItemId);

            buyback.Synchronize(1, 1);
            Assert.AreEqual(ShopBuyback.k_Capacity, buyback.Count("north"), "同じ世代では残る");
            buyback.Synchronize(1, 2);
            Assert.AreEqual(0, buyback.Count("north"), "ロードすると消える");
            Assert.IsFalse(ShopLogic.TrySell(currency, inventory, new InventoryFavorites(), buyback, "north", 1, ItemCategory.Consumable, 10), "売った品はもう所持していない");
            inventory.Add(1, ItemCategory.Consumable, 1, 10);
            Assert.IsTrue(ShopLogic.TrySell(currency, inventory, new InventoryFavorites(), buyback, "north", 1, ItemCategory.Consumable, 10));
            buyback.Synchronize(2, 2);
            Assert.AreEqual(0, buyback.Count("north"), "スロットを替えると消える");
        }

        [Test]
        public void ShopBuyback_ItemSoldForNothing_IsReturnedWithoutPayment()
        {
            CurrencyManager currency = new CurrencyManager(0);
            InventoryManager inventory = new InventoryManager();
            ShopBuyback buyback = new ShopBuyback();
            inventory.Add(1, ItemCategory.Consumable, 1, 10);
            Assert.IsTrue(ShopLogic.TrySell(currency, inventory, new InventoryFavorites(), buyback, "north", 1, ItemCategory.Consumable, 1));
            Assert.AreEqual(0, buyback.Get("north", 0).Price);

            Assert.AreEqual(BuybackResult.Bought, ShopLogic.BuyBack(currency, inventory, buyback, "north", 0, 10));
            Assert.AreEqual(1, inventory.GetCount(1, ItemCategory.Consumable));
        }

        [Test]
        public void ShopBuyback_Clear_RemovesOnlyThatStore()
        {
            CurrencyManager currency = new CurrencyManager(0);
            InventoryManager inventory = new InventoryManager();
            ShopBuyback buyback = new ShopBuyback();
            inventory.Add(1, ItemCategory.Consumable, 2, 10);
            Assert.IsTrue(ShopLogic.TrySell(currency, inventory, new InventoryFavorites(), buyback, "scene:a", 1, ItemCategory.Consumable, 100));
            Assert.IsTrue(ShopLogic.TrySell(currency, inventory, new InventoryFavorites(), buyback, "north", 1, ItemCategory.Consumable, 100));

            buyback.Clear("scene:a");
            buyback.Clear(null);

            Assert.AreEqual(0, buyback.Count("scene:a"));
            Assert.AreEqual(1, buyback.Count("north"));
            Assert.AreEqual(BuybackResult.NoEntry, ShopLogic.BuyBack(currency, inventory, buyback, "scene:a", 0, 10));
        }
    }
}
