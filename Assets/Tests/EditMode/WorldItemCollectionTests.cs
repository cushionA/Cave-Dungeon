using System;
using System.IO;
using Game.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.EditMode
{
    public sealed class WorldItemCollectionTests
    {
        [Test]
        public void OneTimePlacement_StoresOnlyReceivedQuantityAndRestoresItPerSlot()
        {
            const string placement = "expedition.region.cache";
            ItemEntry item = new ItemEntry { itemId = 41, category = ItemCategory.Consumable, count = 4, maxStack = 3 };
            string directory = Path.Combine(Path.GetTempPath(), "Cave-Dungeon-loot-" + Guid.NewGuid().ToString("N"));
            try
            {
                SaveDataStore store = new SaveDataStore(directory);
                using (GameManagerCore writer = new GameManagerCore())
                {
                    writer.Inventory.Add(42, ItemCategory.Material, InventoryManager.k_MaxSlotCount - 1, 1);
                    writer.Inventory.Add(41, ItemCategory.Consumable, 2, 3);
                    Assert.That(writer.WorldItems.Collect(placement, item), Is.EqualTo(1));
                    Assert.That(writer.WorldItems.Collect(placement, item), Is.Zero);
                    Assert.That(writer.WorldItems.GetRemaining(placement, item), Is.EqualTo(3));
                    Assert.That(store.TryWriteToDisk(writer.Saves.Save(0)), Is.True);
                }

                using GameManagerCore reader = new GameManagerCore();
                reader.Saves.SetSlotData(0, store.ReadFromDisk(0));
                Assert.That(reader.Saves.Load(0), Is.True);
                Assert.That(reader.Inventory.GetConsumableCount(item.itemId), Is.EqualTo(3));
                Assert.That(reader.WorldItems.GetRemaining(placement, item), Is.EqualTo(3));
                Assert.That(reader.Inventory.Remove(42, 1), Is.EqualTo(1));
                Assert.That(reader.WorldItems.Collect(placement, item), Is.EqualTo(3));
                Assert.That(reader.WorldItems.Collect(placement, item), Is.Zero);
                Assert.That(reader.Inventory.GetConsumableCount(item.itemId), Is.EqualTo(6));

                reader.Saves.SetSlotData(1, new SaveSlotData(1));
                Assert.That(reader.Saves.Load(1), Is.True);
                Assert.That(reader.WorldItems.GetRemaining(placement, item), Is.EqualTo(4));
                Assert.That(reader.Inventory.GetConsumableCount(item.itemId), Is.Zero);
                Assert.That(reader.Saves.Load(0), Is.True);
                Assert.That(reader.WorldItems.GetRemaining(placement, item), Is.EqualTo(3));
            }
            finally
            {
                if (Directory.Exists(directory)) { Directory.Delete(directory, true); }
            }
        }

        [Test]
        public void OneTimePlacement_InvalidReceiptAbortsTheSlotWithoutChangingCurrentInventory()
        {
            using GameManagerCore world = new GameManagerCore();
            const string placement = "expedition.region.cache";
            ItemEntry item = new ItemEntry { itemId = 42, category = ItemCategory.Weapon, count = 1, maxStack = 1 };
            Assert.That(world.WorldItems.Collect(placement, item), Is.EqualTo(1));
            SaveSlotData damaged = new SaveSlotData(1);
            damaged.entries[world.WorldItems.SaveId] = JObject.Parse("{\"expedition.region.cache/0/42\":-1}");
            world.Saves.SetSlotData(1, damaged);

            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("スロットの事前検証に失敗しました"));
            Assert.That(world.Saves.Load(1), Is.False);
            Assert.That(world.Saves.ActiveSlotIndex, Is.Zero);
            Assert.That(world.WorldItems.GetRemaining(placement, item), Is.Zero);
            Assert.That(world.Inventory.GetCount(42, ItemCategory.Weapon), Is.EqualTo(1));
        }

        [Test]
        public void KeyItemPlacement_WhenRegularSlotsAreFull_CollectsSavesAndRestoresPerSlot()
        {
            const string floorPlacement = "expedition.floor.key";
            const string chestPlacement = "expedition.chest.key-and-supply";
            const int floorKeyId = 4301;
            const int chestKeyId = 4302;
            const int potionId = 4101;
            const int fillerId = 9000;
            ItemEntry floorKey = new ItemEntry { itemId = floorKeyId, category = ItemCategory.KeyItem, count = 1, maxStack = 1 };
            ItemEntry chestKey = new ItemEntry { itemId = chestKeyId, category = ItemCategory.KeyItem, count = 1, maxStack = 1 };
            ItemEntry potion = new ItemEntry { itemId = potionId, category = ItemCategory.Consumable, count = 2, maxStack = 99 };
            ItemEntry blockedWeapon = new ItemEntry { itemId = 4209, category = ItemCategory.Weapon, count = 1, maxStack = 1 };
            string directory = Path.Combine(Path.GetTempPath(), "Cave-Dungeon-key-loot-" + Guid.NewGuid().ToString("N"));
            try
            {
                SaveDataStore store = new SaveDataStore(directory);
                using (GameManagerCore writer = new GameManagerCore())
                {
                    Assert.That(
                        writer.Inventory.Add(fillerId, ItemCategory.Material, InventoryManager.k_MaxSlotCount, 1),
                        Is.EqualTo(InventoryManager.k_MaxSlotCount));
                    Assert.That(writer.Inventory.RegularSlotCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));

                    Assert.That(writer.WorldItems.RejectedByRegularCapacity(blockedWeapon), Is.True);
                    Assert.That(writer.WorldItems.Collect("expedition.floor.weapon", blockedWeapon), Is.Zero);

                    Assert.That(writer.WorldItems.RejectedByRegularCapacity(floorKey), Is.False);
                    Assert.That(writer.WorldItems.Collect(floorPlacement, floorKey), Is.EqualTo(1));
                    Assert.That(writer.WorldItems.Collect(floorPlacement, floorKey), Is.Zero);
                    Assert.That(writer.WorldItems.GetRemaining(floorPlacement, floorKey), Is.Zero);

                    Assert.That(writer.WorldItems.Collect(chestPlacement, chestKey), Is.EqualTo(1));
                    Assert.That(writer.WorldItems.Collect(chestPlacement, potion), Is.Zero);
                    Assert.That(writer.WorldItems.GetRemaining(chestPlacement, chestKey), Is.Zero);
                    Assert.That(writer.WorldItems.GetRemaining(chestPlacement, potion), Is.EqualTo(2));
                    Assert.That(writer.WorldItems.RejectedByRegularCapacity(potion), Is.True);

                    Assert.That(writer.Inventory.RegularSlotCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));
                    Assert.That(writer.Inventory.ItemCount, Is.EqualTo(InventoryManager.k_MaxSlotCount + 2));
                    Assert.That(writer.Inventory.GetCount(floorKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
                    Assert.That(writer.Inventory.GetCount(chestKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
                    Assert.That(store.TryWriteToDisk(writer.Saves.Save(0)), Is.True);
                }

                using GameManagerCore reader = new GameManagerCore();
                reader.Saves.SetSlotData(0, store.ReadFromDisk(0));
                Assert.That(reader.Saves.Load(0), Is.True);
                Assert.That(reader.Inventory.RegularSlotCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));
                Assert.That(reader.Inventory.GetCount(floorKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
                Assert.That(reader.Inventory.GetCount(chestKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
                Assert.That(reader.WorldItems.GetRemaining(floorPlacement, floorKey), Is.Zero);
                Assert.That(reader.WorldItems.GetRemaining(chestPlacement, chestKey), Is.Zero);
                Assert.That(reader.WorldItems.GetRemaining(chestPlacement, potion), Is.EqualTo(2));
                Assert.That(reader.WorldItems.Collect(floorPlacement, floorKey), Is.Zero);
                Assert.That(reader.WorldItems.Collect(chestPlacement, chestKey), Is.Zero);

                reader.Saves.SetSlotData(1, new SaveSlotData(1));
                Assert.That(reader.Saves.Load(1), Is.True);
                Assert.That(reader.Inventory.GetCount(floorKeyId, ItemCategory.KeyItem), Is.Zero);
                Assert.That(reader.Inventory.GetCount(chestKeyId, ItemCategory.KeyItem), Is.Zero);
                Assert.That(reader.WorldItems.GetRemaining(floorPlacement, floorKey), Is.EqualTo(1));
                Assert.That(reader.WorldItems.GetRemaining(chestPlacement, chestKey), Is.EqualTo(1));

                Assert.That(reader.Saves.Load(0), Is.True);
                Assert.That(reader.Inventory.Remove(fillerId, 1), Is.EqualTo(1));
                Assert.That(reader.WorldItems.Collect(chestPlacement, potion), Is.EqualTo(2));
                Assert.That(reader.WorldItems.GetRemaining(chestPlacement, potion), Is.Zero);
                Assert.That(reader.Inventory.GetCount(chestKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
                Assert.That(reader.Inventory.GetConsumableCount(potionId), Is.EqualTo(2));
            }
            finally
            {
                if (Directory.Exists(directory)) { Directory.Delete(directory, true); }
            }
        }

        [Test]
        public void KeyItemPlacement_WhenAlreadyOwned_ReportsOwnedAndAcknowledgesChestReceiptUntilNextPlaythrough()
        {
            const string floorPlacement = "expedition.floor.owned-key";
            const string chestPlacement = "expedition.chest.owned-key";
            const string startScene = "Assets/Scenes/ExpeditionEntrance.unity";
            const int keyId = 4305;
            ItemEntry keyItem = new ItemEntry { itemId = keyId, category = ItemCategory.KeyItem, count = 1, maxStack = 1 };
            string directory = Path.Combine(Path.GetTempPath(), "Cave-Dungeon-owned-key-" + Guid.NewGuid().ToString("N"));
            try
            {
                SaveDataStore store = new SaveDataStore(directory);
                using GameManagerCore world = new GameManagerCore();
                Assert.That(
                    world.Inventory.Add(9100, ItemCategory.Material, InventoryManager.k_MaxSlotCount, 1),
                    Is.EqualTo(InventoryManager.k_MaxSlotCount));
                Assert.That(world.Inventory.Add(keyId, ItemCategory.KeyItem, 1, 1), Is.EqualTo(1));

                Assert.That(world.WorldItems.IsAlreadyOwnedUniqueItem(keyItem), Is.True);
                Assert.That(world.WorldItems.RejectedByRegularCapacity(keyItem), Is.False);
                Assert.That(world.WorldItems.Collect(floorPlacement, keyItem), Is.Zero);
                Assert.That(world.WorldItems.GetRemaining(floorPlacement, keyItem), Is.EqualTo(1));

                Assert.That(world.WorldItems.TryAcknowledgeOwnedChestItem(chestPlacement, keyItem), Is.True);
                Assert.That(world.WorldItems.TryAcknowledgeOwnedChestItem(chestPlacement, keyItem), Is.False);
                Assert.That(world.WorldItems.GetRemaining(chestPlacement, keyItem), Is.Zero);
                Assert.That(world.Inventory.GetCount(keyId, ItemCategory.KeyItem), Is.EqualTo(1));

                world.NextPlaythrough.MarkCleared();
                Assert.That(store.TryWriteToDisk(world.Saves.Save(0)), Is.True);
                Assert.That(
                    world.NextPlaythrough.TryBeginNextPlaythrough(0, world.Saves.LoadRevision, 1, startScene, store),
                    Is.True);
                Assert.That(world.Inventory.GetCount(keyId, ItemCategory.KeyItem), Is.Zero);
                Assert.That(world.WorldItems.GetRemaining(chestPlacement, keyItem), Is.EqualTo(1));
                Assert.That(world.WorldItems.Collect(chestPlacement, keyItem), Is.EqualTo(1));
                Assert.That(world.WorldItems.GetRemaining(chestPlacement, keyItem), Is.Zero);
            }
            finally
            {
                if (Directory.Exists(directory)) { Directory.Delete(directory, true); }
            }
        }

        [TestCase(ItemCategory.KeyItem)]
        [TestCase(ItemCategory.Weapon)]
        [TestCase(ItemCategory.Shield)]
        [TestCase(ItemCategory.Core)]
        [TestCase(ItemCategory.PlayerMagic)]
        [TestCase(ItemCategory.CompanionMagic)]
        public void CanPlace_SingleAcquisitionCategoryWithCountAboveOne_ReturnsFalse(ItemCategory category)
        {
            ItemEntry single = new ItemEntry { itemId = 500, category = category, count = 1, maxStack = 1 };
            ItemEntry multiple = new ItemEntry { itemId = 500, category = category, count = 2, maxStack = 1 };
            ItemEntry invalidCount = new ItemEntry { itemId = 500, category = category, count = 0, maxStack = 1 };

            Assert.That(WorldItemCollection.CanPlace(single), Is.True);
            Assert.That(WorldItemCollection.TryValidatePlacement(single, out string singleError), Is.True);
            Assert.That(singleError, Is.Null);

            Assert.That(WorldItemCollection.CanPlace(multiple), Is.False);
            Assert.That(WorldItemCollection.TryValidatePlacement(multiple, out string multipleError), Is.False);
            Assert.That(multipleError, Is.EqualTo("cannot grant more than 1 of a single-acquisition item."));

            Assert.That(WorldItemCollection.TryValidatePlacement(invalidCount, out string invalidError), Is.False);
            Assert.That(invalidError, Is.EqualTo("must use a valid category, a non-negative item ID, a positive count and a positive stack limit."));
        }
    }
}
