using System;
using System.IO;
using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class ExpeditionStorageTests
    {
        private const int k_Item = 4103;

        [Test]
        public void Transfers_OnlyConsumablesAndMaterialsAndKeepsBeltAssignments()
        {
            using var world = new GameManagerCore();
            InventoryManager inventory = world.Inventory;
            foreach (ItemCategory category in Enum.GetValues(typeof(ItemCategory)))
            {
                Assert.AreEqual(1, inventory.Add(k_Item, category, 1, 1));
            }
            Assert.IsTrue(world.ConsumableBelt.TryAssign(1, k_Item));
            Assert.IsTrue(world.CombatLoadout.TryAssignWeapon(1, k_Item));
            foreach (ItemCategory category in Enum.GetValues(typeof(ItemCategory)))
            {
                int accepted = category is ItemCategory.Consumable or ItemCategory.Material ? 1 : 0;
                Assert.AreEqual(accepted, world.Storage.Deposit(k_Item, category, 1), category.ToString());
                Assert.AreEqual(accepted, world.Storage.GetCount(k_Item, category));
                Assert.AreEqual(1 - accepted, inventory.GetCount(k_Item, category));
            }
            Assert.AreEqual(k_Item, world.CombatLoadout.GetWeaponId(1));
            Assert.AreEqual(k_Item, world.ConsumableBelt.GetItemId(1));
            Assert.AreEqual(0, world.Storage.Deposit(k_Item, ItemCategory.Consumable, 1));
            Assert.AreEqual(0, world.Storage.Withdraw(k_Item, ItemCategory.Material, -1));
            Assert.AreEqual(1, world.Storage.Withdraw(k_Item, ItemCategory.Consumable, 1));
            Assert.AreEqual(1, inventory.GetConsumableCount(k_Item));
            Assert.AreEqual(1, world.Storage.GetCount(k_Item, ItemCategory.Material));
        }

        [Test]
        public void Withdraw_MovesOnlyWhatFitsAndKeepsTheRestAcrossStacks()
        {
            using var world = new GameManagerCore();
            const ItemCategory type = ItemCategory.Material;
            Assert.AreEqual(11, world.Inventory.Add(k_Item, type, 11, 4));
            Assert.AreEqual(9, world.Storage.Deposit(k_Item, type, 9));
            for (int i = 0; i < InventoryManager.k_MaxSlotCount - 1; i++)
            {
                Assert.AreEqual(1, world.Inventory.Add(i, ItemCategory.Weapon, 1, 1));
            }
            Assert.AreEqual(2, world.Storage.Withdraw(k_Item, type, 9));
            Assert.AreEqual(4, world.Inventory.GetCount(k_Item, type));
            Assert.AreEqual(0, world.Storage.Withdraw(k_Item, type, 1));
            Assert.AreEqual(7, world.Storage.GetCount(k_Item, type));
            Assert.AreEqual(1, world.Inventory.Remove(0, 1));
            Assert.AreEqual(4, world.Storage.Withdraw(k_Item, type, 7));
            Assert.AreEqual(3, world.Storage.GetCount(k_Item, type));
            Assert.AreEqual(8, world.Inventory.GetCount(k_Item, type));
        }

        [Test]
        public void Deposits_CanExceedTheBagSlotCount()
        {
            using var world = new GameManagerCore();
            for (int id = 0; id <= InventoryManager.k_MaxSlotCount; id++)
            {
                Assert.AreEqual(1, world.Inventory.Add(id, ItemCategory.Material, 1, 1));
                Assert.AreEqual(1, world.Storage.Deposit(id, ItemCategory.Material, 1));
            }
            Assert.AreEqual(InventoryManager.k_MaxSlotCount + 1, world.Storage.ItemCount);
            Assert.AreEqual(0, world.Inventory.RegularSlotCount);
        }

        [Test]
        public void StoredStacks_FollowTheirSlotAndCarryIntoTheNextPlaythrough()
        {
            string directory = Path.Combine(Path.GetTempPath(), nameof(ExpeditionStorageTests), Guid.NewGuid().ToString("N"));
            try
            {
                var disk = new SaveDataStore(directory);
                using var world = new GameManagerCore();
                Assert.AreEqual(9, world.Inventory.Add(k_Item, ItemCategory.Consumable, 9, 4));
                Assert.AreEqual(6, world.Storage.Deposit(k_Item, ItemCategory.Consumable, 6));
                world.NextPlaythrough.MarkCleared();
                Assert.IsTrue(disk.TryWriteToDisk(world.Saves.Save(0)));
                Assert.AreEqual(4, world.Storage.Withdraw(k_Item, ItemCategory.Consumable, 4));
                world.Saves.SetSlotData(0, disk.ReadFromDisk(0));
                Assert.IsTrue(world.Saves.Load(0));
                Assert.AreEqual(6, world.Storage.GetCount(k_Item, ItemCategory.Consumable));
                Assert.IsTrue(world.NextPlaythrough.TryBeginNextPlaythrough(0, world.Saves.LoadRevision, 1,
                    "Assets/Scenes/ExpeditionEntrance.unity", disk));
                Assert.AreEqual(6, world.Storage.GetCount(k_Item, ItemCategory.Consumable));
                Assert.AreEqual(3, world.Inventory.GetConsumableCount(k_Item));
                world.Saves.SetSlotData(1, new SaveSlotData(1));
                Assert.IsTrue(world.Saves.Load(1));
                Assert.AreEqual(0, world.Storage.ItemCount);
                Assert.IsTrue(world.Saves.Load(0));
                Assert.AreEqual(6, world.Storage.Withdraw(k_Item, ItemCategory.Consumable, 6));
                Assert.AreEqual(9, world.Inventory.GetConsumableCount(k_Item));
                Assert.AreEqual(3, world.Inventory.RegularSlotCount);
            }
            finally { if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }
        }
    }
}
