using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class InventorySystemTests
    {
        private InventoryManager _inventory;

        [SetUp]
        public void SetUp()
        {
            _inventory = new InventoryManager();
        }

        [Test, Unity.PerformanceTesting.Performance]
        public void ProfileLoadoutOwnership_With99InventoryEntries()
        {
            var inventory = new InventoryManager();
            for (int id = 0; id < 96; id++) { inventory.Add(id, ItemCategory.Material, 1, 1); }
            inventory.Add(96, ItemCategory.Weapon, 1, 1);
            inventory.Add(97, ItemCategory.Core, 1, 1);
            inventory.Add(98, ItemCategory.Shield, 1, 1);
            Assert.AreEqual(99, inventory.ItemCount);
            int total = 0;
            Unity.PerformanceTesting.Measure.Method(() =>
            {
                total = inventory.GetCount(96, ItemCategory.Weapon) + inventory.GetCount(97, ItemCategory.Core)
                    + inventory.GetCount(98, ItemCategory.Shield);
            }).SampleGroup("Loadout.Ownership.99Entries").WarmupCount(3).MeasurementCount(15)
                .IterationsPerMeasurement(128).GC().Run();
            Assert.AreEqual(3, total);
        }

        [Test]
        public void CategoryCounts_FollowStackRemovalAcquisitionAndLegacySlotRestoration()
        {
            const int id = 14;
            var legacy = new System.Collections.Generic.List<ItemEntry>
            {
                new() { itemId = id, category = ItemCategory.Consumable, count = int.MaxValue, maxStack = int.MaxValue },
                new() { itemId = id, category = ItemCategory.Consumable, count = 3, maxStack = 5 },
                new() { itemId = id, category = ItemCategory.Consumable, count = -2, maxStack = 5 },
                new() { itemId = id, category = ItemCategory.Weapon, count = 1, maxStack = 1 },
            };
            var save = (ISaveable)_inventory;
            save.Deserialize(legacy);
            Assert.AreEqual(int.MaxValue, _inventory.GetConsumableCount(id));
            Assert.AreEqual(1, _inventory.GetCount(id, ItemCategory.Weapon));
            Assert.AreEqual(int.MaxValue, _inventory.Remove(id, int.MaxValue));
            Assert.AreEqual(3, _inventory.GetConsumableCount(id));
            Assert.AreEqual(2, _inventory.Add(id, ItemCategory.Consumable, 2, 5));
            Assert.AreEqual(5, _inventory.GetConsumableCount(id));
            ((ISaveableWithMissingEntry)_inventory).RestoreMissingEntry();
            Assert.AreEqual(0, _inventory.GetCount(id, ItemCategory.Weapon));
            save.Deserialize(Newtonsoft.Json.Linq.JArray.FromObject(legacy));
            Assert.AreEqual(int.MaxValue, _inventory.GetConsumableCount(id));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InventoryRestore_InvalidRowsCannotAbsorbPickupsOrDisplaceLegacyKeys(bool fromDisk)
        {
            System.Collections.Generic.List<ItemEntry> entries = new()
            {
                new() { itemId = 4101, category = ItemCategory.Consumable, count = -5, maxStack = 99 },
                new() { itemId = 4101, category = ItemCategory.Consumable, count = 1, maxStack = -1 },
                new() { itemId = 4101, category = (ItemCategory)255, count = 1, maxStack = 99 },
                new() { itemId = -1, category = ItemCategory.Material, count = 1, maxStack = 99 },
                default,
                new() { itemId = 42, category = ItemCategory.KeyItem, count = 1, maxStack = 1 },
                new() { itemId = 42, category = ItemCategory.KeyItem, count = 1, maxStack = 1 },
            };
            ((ISaveable)_inventory).Deserialize(fromDisk ? Newtonsoft.Json.Linq.JArray.FromObject(entries) : entries);
            Assert.AreEqual(2, _inventory.GetCount(42, ItemCategory.KeyItem));
            Assert.AreEqual(0, _inventory.RegularSlotCount);
            Assert.AreEqual(3, _inventory.Add(4101, ItemCategory.Consumable, 3, 99));
            Assert.AreEqual(3, _inventory.GetConsumableCount(4101));
        }

        [Test]
        public void InventoryRestore_EmptyWeaponsDoNotUseSlotsAndRefillWithoutDuplicatingRows()
        {
            System.Collections.Generic.List<ItemEntry> entries = new();
            for (int id = 0; id < InventoryManager.k_MaxSlotCount; id++)
            {
                entries.Add(new ItemEntry { itemId = id, category = ItemCategory.Weapon, count = 0, maxStack = 1 });
            }
            ((ISaveable)_inventory).Deserialize(entries);
            Assert.AreEqual(0, _inventory.RegularSlotCount);
            Assert.AreEqual(InventoryManager.k_MaxSlotCount, _inventory.ItemCount);
            Assert.AreEqual(1, _inventory.Add(4101, ItemCategory.Consumable, 1, 10));
            Assert.AreEqual(1, _inventory.Add(0, ItemCategory.Weapon, 2, 1));
            Assert.AreEqual(0, _inventory.Add(0, ItemCategory.Weapon, 1, 1));
            Assert.AreEqual(1, _inventory.GetEntry(0).count);
            Assert.AreEqual(2, _inventory.RegularSlotCount);
            Assert.AreEqual(entries.Count + 1, _inventory.ItemCount);
        }

        [TestCase(98, 12)]
        [TestCase(99, 2)]
        public void InventoryRestore_FillsOwnedStacksBeforeEmptyRowsAndNeverExceedsCapacity(int occupied, int accepted)
        {
            const int potion = 4101;
            System.Collections.Generic.List<ItemEntry> rows = new()
            {
                new() { itemId = potion, category = ItemCategory.Consumable, count = 0, maxStack = 10 },
                new() { itemId = potion, category = ItemCategory.Consumable, count = 0, maxStack = 10 },
                new() { itemId = potion, category = ItemCategory.Consumable, count = 8, maxStack = 10 },
                new() { itemId = 1, category = ItemCategory.KeyItem, count = -1, maxStack = 1 },
                new() { itemId = 999, category = ItemCategory.Weapon, count = 0, maxStack = 1 },
            };
            for (int id = 1; id < occupied; id++)
            {
                rows.Add(new ItemEntry { itemId = id, category = ItemCategory.Weapon, count = 1, maxStack = 1 });
            }
            ISaveable save = _inventory;
            save.Deserialize(Newtonsoft.Json.Linq.JArray.FromObject(rows));
            Assert.AreEqual(occupied, _inventory.RegularSlotCount);
            Assert.AreEqual(accepted, _inventory.Add(potion, ItemCategory.Consumable, 25, 10));
            Assert.AreEqual(10, _inventory.GetEntry(2).count);
            Assert.AreEqual(0, _inventory.Add(999, ItemCategory.Weapon, 1, 1));
            Assert.AreEqual(0, _inventory.Add(potion, ItemCategory.Consumable, 1, 10));
            Assert.AreEqual(1, _inventory.Add(1, ItemCategory.KeyItem, 1, 1));
            save.Deserialize(Newtonsoft.Json.Linq.JArray.FromObject(save.Serialize()));
            Assert.AreEqual(InventoryManager.k_MaxSlotCount, _inventory.RegularSlotCount);
            Assert.AreEqual(rows.Count, _inventory.ItemCount);
            Assert.AreEqual(1, _inventory.GetCount(1, ItemCategory.KeyItem));
            Assert.AreEqual(1, _inventory.GetCount(1, ItemCategory.Weapon));
            Assert.AreEqual(8 + accepted, _inventory.GetConsumableCount(potion));
            Assert.AreEqual(0, _inventory.Add(999, ItemCategory.Weapon, 1, 1));
        }

        [Test]
        public void InventoryManager_Add_IncreasesItemCount()
        {
            int added = _inventory.Add(1, ItemCategory.Consumable, 3, 10);

            Assert.AreEqual(3, added);
            Assert.AreEqual(3, _inventory.GetCount(1));
            Assert.AreEqual(1, _inventory.ItemCount);
        }

        [Test]
        public void InventoryManager_Remove_DecreasesCount()
        {
            _inventory.Add(1, ItemCategory.Consumable, 5, 10);

            int removed = _inventory.Remove(1, 3);

            Assert.AreEqual(3, removed);
            Assert.AreEqual(2, _inventory.GetCount(1));

            // Remove remaining - entry should be deleted
            int removedAll = _inventory.Remove(1, 5);

            Assert.AreEqual(2, removedAll);
            Assert.AreEqual(0, _inventory.GetCount(1));
            Assert.AreEqual(0, _inventory.ItemCount);
        }

        [Test]
        public void InventoryManager_GetByCategory_FiltersCorrectly()
        {
            _inventory.Add(1, ItemCategory.Consumable, 2, 10);
            _inventory.Add(2, ItemCategory.Weapon, 1, 1);
            _inventory.Add(3, ItemCategory.Consumable, 1, 10);
            _inventory.Add(4, ItemCategory.Material, 5, 99);

            System.Collections.Generic.List<ItemEntry> consumables =
                _inventory.GetByCategory(ItemCategory.Consumable);

            Assert.AreEqual(2, consumables.Count);
            Assert.IsTrue(consumables.TrueForAll(e => e.category == ItemCategory.Consumable));
        }

        [Test]
        public void InventoryManager_CanSell_ReturnsFalseForNonSellable()
        {
            // Non-sellable categories
            Assert.IsFalse(InventoryManager.CanSell(ItemCategory.Weapon));
            Assert.IsFalse(InventoryManager.CanSell(ItemCategory.Shield));
            Assert.IsFalse(InventoryManager.CanSell(ItemCategory.Core));
            Assert.IsFalse(InventoryManager.CanSell(ItemCategory.KeyItem));
            Assert.IsFalse(InventoryManager.CanSell(ItemCategory.PlayerMagic));
            Assert.IsFalse(InventoryManager.CanSell(ItemCategory.CompanionMagic));
            Assert.IsFalse(InventoryManager.CanSell(ItemCategory.Flavor));

            // Sellable categories
            Assert.IsTrue(InventoryManager.CanSell(ItemCategory.Consumable));
            Assert.IsTrue(InventoryManager.CanSell(ItemCategory.Material));
        }

        [Test]
        public void InventoryManager_Add_OverflowsToNewStack()
        {
            // maxStack=5, count=8 → 1枠目満杯(5) + 2枠目(3) で全8個格納
            int added = _inventory.Add(1, ItemCategory.Consumable, 8, 5);

            Assert.AreEqual(8, added);
            Assert.AreEqual(8, _inventory.GetCount(1));
            Assert.AreEqual(2, _inventory.ItemCount,
                "maxStack超過分は新スロットへ");
        }

        [Test]
        public void InventoryManager_Add_FillsExistingStacksBeforeCreatingNew()
        {
            // 1枠目を4まで追加（余裕1）、2枠目を3まで追加（余裕2）を事前に作る
            _inventory.Add(1, ItemCategory.Consumable, 4, 5);
            _inventory.Add(1, ItemCategory.Consumable, 3, 5);
            // この時点で 1 entry (count=5) + 1 entry (count=2) を想定

            // 5個追加: 1枠目満杯(+1)、2枠目満杯(+3)、残り1は新枠
            int added = _inventory.Add(1, ItemCategory.Consumable, 5, 5);

            Assert.AreEqual(5, added);
            Assert.AreEqual(12, _inventory.GetCount(1));
        }

        [Test]
        public void InventoryManager_Add_WhenMaxSlotReached_ReturnsPartialAdded()
        {
            // k_MaxSlotCount 個の別アイテムを事前に満載
            for (int i = 0; i < InventoryManager.k_MaxSlotCount; i++)
            {
                _inventory.Add(100 + i, ItemCategory.Consumable, 1, 1);
            }

            Assert.AreEqual(InventoryManager.k_MaxSlotCount, _inventory.ItemCount);

            // 新アイテム追加 → k_MaxSlotCount に達しているため追加不可
            int added = _inventory.Add(9999, ItemCategory.Consumable, 10, 5);

            Assert.AreEqual(0, added,
                "スロット上限到達で新規アイテム追加不可");
        }

        [Test]
        public void InventoryManager_Add_KeyItemFitsWhenNonSellableItemsFillRegularSlots()
        {
            for (int i = 0; i < InventoryManager.k_MaxSlotCount; i++)
            {
                Assert.AreEqual(1, _inventory.Add(i, ItemCategory.Weapon, 1, 1));
            }

            Assert.AreEqual(1, _inventory.Add(1000, ItemCategory.KeyItem, 1, 1));
            Assert.AreEqual(0, _inventory.Add(1001, ItemCategory.Flavor, 1, 1));
            Assert.AreEqual(1, _inventory.GetCount(1000, ItemCategory.KeyItem));
            Assert.AreEqual(InventoryManager.k_MaxSlotCount + 1, _inventory.ItemCount);
        }

        [Test]
        public void InventoryManager_Add_KeyItemCapsNewQuantityAndKeepsSameIdCategoriesSeparate()
        {
            const int sharedId = 10;
            Assert.AreEqual(2, _inventory.Add(sharedId, ItemCategory.Material, 2, 5));

            Assert.AreEqual(1, _inventory.Add(sharedId, ItemCategory.KeyItem, int.MaxValue, 1));
            Assert.AreEqual(0, _inventory.Add(sharedId, ItemCategory.KeyItem, int.MaxValue, int.MaxValue));
            Assert.AreEqual(1, _inventory.Add(11, ItemCategory.KeyItem, 5, 5));
            Assert.AreEqual(1, _inventory.GetCount(sharedId, ItemCategory.KeyItem));
            Assert.AreEqual(1, _inventory.GetCount(11, ItemCategory.KeyItem));
            Assert.AreEqual(1, _inventory.GetByCategory(ItemCategory.KeyItem)[1].maxStack);
            Assert.AreEqual(3, _inventory.Add(sharedId, ItemCategory.Material, 3, 5));
            Assert.AreEqual(5, _inventory.GetCount(sharedId, ItemCategory.Material));
            Assert.AreEqual(3, _inventory.ItemCount);

            Assert.AreEqual(1, _inventory.Remove(11, 1));
            Assert.AreEqual(1, _inventory.Add(11, ItemCategory.KeyItem, 1, 1));
        }

        [Test]
        public void InventoryManager_Remove_SpansMultipleStacks()
        {
            // Entry1(5) + Entry2(3) の2スタック状態を作る
            _inventory.Add(1, ItemCategory.Consumable, 8, 5);
            Assert.AreEqual(2, _inventory.ItemCount);

            // 7個削除 → 先頭スタック(5)が空になり削除、次スタック(3)から2個減って残1
            int removed = _inventory.Remove(1, 7);

            Assert.AreEqual(7, removed);
            Assert.AreEqual(1, _inventory.GetCount(1));
            Assert.AreEqual(1, _inventory.ItemCount,
                "空になったスタックはエントリごと除去される");
        }

        [Test]
        public void InventoryManager_Remove_WhenCountExceedsTotal_ReturnsRemovedAmount()
        {
            // 複数スタック合計8個の状態
            _inventory.Add(1, ItemCategory.Consumable, 8, 5);

            // 総数を超える10個削除要求 → 削れた分だけ返る
            int removed = _inventory.Remove(1, 10);

            Assert.AreEqual(8, removed,
                "総数を超えて削除要求された場合、実際に削除できた分のみ返す");
            Assert.AreEqual(0, _inventory.GetCount(1));
            Assert.AreEqual(0, _inventory.ItemCount,
                "全スタックが空になればエントリ全消滅");
        }
    }
}
