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
    }
}
