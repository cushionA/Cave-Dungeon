using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class UniqueItemOwnershipTests
    {
        [TestCase(ItemCategory.Weapon)]
        [TestCase(ItemCategory.Shield)]
        [TestCase(ItemCategory.Core)]
        [TestCase(ItemCategory.PlayerMagic)]
        [TestCase(ItemCategory.CompanionMagic)]
        public void Add_GrantsOnePerCategoryAndId(ItemCategory category)
        {
            const int itemId = 17;
            var inventory = new InventoryManager();
            Assert.AreEqual(1, inventory.Add(itemId, ItemCategory.Consumable, 1, 1));
            Assert.AreEqual(1, inventory.Add(itemId, category, 3, 99));
            Assert.AreEqual(0, inventory.Add(itemId, category, 1, 1));
            Assert.AreEqual(1, inventory.GetCount(itemId, category));
            Assert.AreEqual(1, inventory.GetByCategory(category)[0].maxStack);
            Assert.AreEqual(1, inventory.Add(itemId + 1, category, 1, 1));
        }

        [Test]
        public void AddAndShop_KeepExistingDuplicatesAndRejectAnotherPurchase()
        {
            const int itemId = 17;
            var inventory = new InventoryManager();
            ISaveable savedInventory = inventory;
            var legacy = new List<ItemEntry>
            {
                new ItemEntry { itemId = itemId, category = ItemCategory.Core, count = 2, maxStack = 5 },
                new ItemEntry { itemId = itemId, category = ItemCategory.Core, count = 1, maxStack = 1 },
            };
            savedInventory.Deserialize(legacy);
            var currency = new CurrencyManager(100);

            Assert.IsFalse(ShopLogic.TryBuy(currency, inventory, itemId, ItemCategory.Core, 40, 5));
            Assert.AreEqual(100, currency.Balance);
            Assert.AreEqual(0, inventory.Add(itemId, ItemCategory.Core, 2, 1));
            Assert.AreEqual(3, inventory.GetCount(itemId, ItemCategory.Core));
            CollectionAssert.AreEqual(legacy, (List<ItemEntry>)savedInventory.Serialize());

            Assert.IsTrue(ShopLogic.TryBuy(currency, inventory, itemId, ItemCategory.Shield, 40, 5));
            Assert.AreEqual(60, currency.Balance);
            Assert.AreEqual(1, inventory.GetCount(itemId, ItemCategory.Shield));
        }

        [TestCase(ItemCategory.Consumable)]
        [TestCase(ItemCategory.Material)]
        public void Add_OrdinaryStackableItemsKeepTheirCounts(ItemCategory category)
        {
            var inventory = new InventoryManager();
            Assert.AreEqual(4, inventory.Add(17, category, 4, 3));
            Assert.AreEqual(2, inventory.Add(17, category, 2, 3));
            Assert.AreEqual(6, inventory.GetCount(17, category));
            Assert.AreEqual(2, inventory.GetByCategory(category).Count);
        }

        [Test]
        public void Add_UniqueEquipmentStillNeedsARegularSlot()
        {
            var inventory = new InventoryManager();
            Assert.AreEqual(InventoryManager.k_MaxSlotCount,
                inventory.Add(17, ItemCategory.Material, InventoryManager.k_MaxSlotCount, 1));
            Assert.AreEqual(0, inventory.Add(17, ItemCategory.Weapon, 1, 1));
            Assert.AreEqual(0, inventory.GetCount(17, ItemCategory.Weapon));
        }
    }
}
