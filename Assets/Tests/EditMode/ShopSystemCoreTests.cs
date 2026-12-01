using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class ShopSystemCoreTests
    {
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
    }
}
