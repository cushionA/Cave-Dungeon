#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator BlessingShards_ItemsTabUsesSavedPlacementsEvenWhenInventoryIsFull()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            NpcInteraction3D table = Find<NpcInteraction3D>("Expedition equipment table");
            VisualElement preparation = Find<UIDocument>("Expedition loadout and growth").rootVisualElement;
            InventoryManager inventory = GameManager.Inventory;
            int fill = InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount;
            Assert.AreEqual(fill, inventory.Add(97899, ItemCategory.Material, fill, 1));
            int slots = inventory.ItemCount;
            SisterProgression growth = GameManager.SisterProgression;
            Assert.IsTrue(growth.RecordDefeat("captain/3"));
            growth.AdvanceAtAltar();
            for (int i = 0; i < 3; ++i) { Assert.IsTrue(growth.RecordDefeat($"boss/{i}")); }
            Assert.IsFalse(growth.RecordDefeat("boss/2"));
            PlaceKnight(knight, table.transform.position + new Vector3(0f, 0.05f, -0.65f));
            Assert.IsTrue(table.TryInteract(knight));
            Submit(preparation, "prep-tab-items");
            VisualElement page = preparation.Q("prep-page-items");
            VisualElement row = page.Q("inventory-blessing-shards");
            Assert.NotNull(row, "貴重品に加護の欠片がない");
            Assert.AreEqual("加護の欠片", row.Q<Label>("inventory-name").text);
            Assert.AreEqual("×4", row.Q<Label>("inventory-count").text);
            Assert.That(row.Q<Label>("inventory-shard-progress").text, Does.Contain("4/5　あと1個"));
            DropdownField filter = page.Q<DropdownField>("inventory-filter");
            filter.value = "素材";
            Assert.AreEqual(DisplayStyle.None, row.parent.style.display.value);
            filter.value = "貴重品";
            Assert.AreEqual(DisplayStyle.Flex, row.parent.style.display.value);
            Assert.IsTrue(growth.RecordDefeat("boss/3"));
            yield return new WaitUntil(() => row.Q<Label>("inventory-count").text == "×5",
                System.TimeSpan.FromSeconds(4), () => Assert.Fail("一覧に反映されませんでした。"));
            Assert.That(row.Q<Label>("inventory-shard-progress").text, Does.Contain("許しを得る → Lv.3"));
            Assert.AreEqual(2, growth.Level);
            Assert.AreEqual(slots, inventory.ItemCount);
            Submit(preparation, "loadout-close");
        }

        [UnityTest]
        public IEnumerator AuthoredItemsTab_ListsEquippedAndStackedItemsByCategoryAndTracksInventoryChanges()
        {
            yield return LoadMock();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var table = Find<NpcInteraction3D>("Expedition equipment table");
            var preparation = Find<UIDocument>("Expedition loadout and growth").rootVisualElement;
            var loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            int sword = loadout.CurrentWeaponId;
            Assert.GreaterOrEqual(sword, 0);
            InventoryManager inventory = GameManager.Inventory;
            int occupied = inventory.RegularSlotCount;
            ISaveable save = inventory;
            System.Collections.Generic.List<ItemEntry> old = (System.Collections.Generic.List<ItemEntry>)save.Serialize();
            for (int i = 0; i < InventoryManager.k_MaxSlotCount; i++)
            {
                old.Add(new ItemEntry { itemId = 98000 + i, category = ItemCategory.Weapon, count = 0, maxStack = 1 });
            }
            const int restoredId = 97913;
            old.Add(new ItemEntry { itemId = restoredId, category = ItemCategory.Material, count = 0, maxStack = 2 });
            old.Add(new ItemEntry { itemId = restoredId, category = ItemCategory.Material, count = 1, maxStack = 2 });
            save.Deserialize(old);
            Assert.AreEqual(occupied + 1, inventory.RegularSlotCount);
            const int sharedId = 97912;
            const int potion = 4101;
            Assert.AreEqual(1, inventory.Add(potion, ItemCategory.Consumable, 1, 99));
            Assert.IsTrue(GameManager.ConsumableBelt.TryAssign(0, potion));
            int beforeMaterial = inventory.RegularSlotCount;
            Assert.AreEqual(5, inventory.Add(sharedId, ItemCategory.Material, 5, 2));
            Assert.AreEqual(1, inventory.Add(sharedId, ItemCategory.KeyItem, 1, 1));

            PlaceKnight(knight, table.transform.position + new Vector3(0f, 0.05f, -0.65f));
            Assert.IsTrue(table.TryInteract(knight));
            Submit(preparation, "prep-tab-items");
            VisualElement page = preparation.Q("prep-page-items");
            VisualElement list = page.Q<ScrollView>("prep-items-list");
            Assert.IsNotNull(page.Q<Button>("item-display-mode"));
            Assert.IsNull(list.Q("inventory-Weapon-98000"));
            Assert.AreEqual(beforeMaterial + 3, inventory.RegularSlotCount);
            string material = $"inventory-Material-{sharedId}";
            Assert.AreEqual(1, list.Query(name: material).ToList().Count);
            VisualElement materialRow = list.Q(material);
            AddressableInitializer templates = GameManager.LevelStreaming.GetComponent<AddressableInitializer>();
            Assert.IsTrue(templates.TryGetStartupAsset(ExpeditionLoadoutPanel3D.InventoryRowAddress, out VisualTreeAsset rowTemplate));
            Assert.AreSame(rowTemplate, materialRow.visualTreeAssetSource);
            Assert.AreEqual("×5", materialRow.Q<Label>("inventory-count").text);
            Assert.AreEqual("×1", list.Q($"inventory-KeyItem-{sharedId}").Q<Label>("inventory-count").text);
            StringAssert.Contains(sharedId.ToString(), list.Q(material).Q<Label>("inventory-name").text);
            Assert.AreEqual("装備中", list.Q($"inventory-Weapon-{sword}").Q<Label>("inventory-assignment").text);

            Assert.AreEqual("ベルト登録中", list.Q($"inventory-Consumable-{potion}").Q<Label>("inventory-assignment").text);
            int potions = inventory.GetConsumableCount(potion);
            Assert.AreEqual(potions, inventory.Remove(potion, potions));
            Assert.AreEqual(3, inventory.Remove(sharedId, 3));
            float deadline = Time.realtimeSinceStartup + 3f;
            while (list.Q(material).Q<Label>("inventory-count").text != "×2" && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.AreEqual("在庫なし", list.Q($"inventory-Consumable-{potion}").Q<Label>("inventory-count").text);
            Assert.AreEqual(potion, GameManager.ConsumableBelt.GetItemId(0));
            Assert.AreSame(materialRow, list.Q(material));
            Assert.AreEqual("×2", materialRow.Q<Label>("inventory-count").text);

            int filler = InventoryManager.k_MaxSlotCount - 1 - inventory.RegularSlotCount;
            Assert.AreEqual(filler, inventory.Add(97914, ItemCategory.Material, filler, 1));
            Assert.AreEqual(98, inventory.RegularSlotCount);
            Assert.AreEqual(3, inventory.Add(restoredId, ItemCategory.Material, 4, 2));
            save.Deserialize(save.Serialize());
            Assert.AreEqual(99, inventory.RegularSlotCount);
            Assert.AreEqual(0, inventory.Add(restoredId, ItemCategory.Material, 1, 2));
            Label restored = list.Q($"inventory-Material-{restoredId}").Q<Label>("inventory-count");
            deadline = Time.realtimeSinceStartup + 3f;
            while (restored.text != "×4" && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.AreEqual("×4", restored.text);
            Assert.AreEqual(sword, loadout.CurrentWeaponId);
            Submit(preparation, "loadout-close");
        }

        [UnityTest]
        public IEnumerator AuthoredItemsTab_SortsFiltersAndKeepsSavedFavoritesFirst()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            NpcInteraction3D table = Find<NpcInteraction3D>("Expedition equipment table");
            VisualElement preparation = Find<UIDocument>("Expedition loadout and growth").rootVisualElement;
            int sword = knight.GetComponent<PlayerCombatLoadout3D>().CurrentWeaponId;
            InventoryManager inventory = GameManager.Inventory;
            const int few = 97921;
            const int many = 97922;
            Assert.AreEqual(1, inventory.Add(few, ItemCategory.Material, 1, 99));
            Assert.AreEqual(7, inventory.Add(many, ItemCategory.Material, 7, 99));

            PlaceKnight(knight, table.transform.position + new Vector3(0f, 0.05f, -0.65f));
            Assert.IsTrue(table.TryInteract(knight));
            Submit(preparation, "prep-tab-items");
            VisualElement page = preparation.Q("prep-page-items");
            ScrollView list = page.Q<ScrollView>("prep-items-list");
            string fewRow = $"inventory-Material-{few}";
            string manyRow = $"inventory-Material-{many}";
            int IndexOf(string name) => list.contentContainer.IndexOf(list.Q(name).parent);
            Assert.Less(IndexOf(fewRow), IndexOf(manyRow), "種類順では、同じ種類の中でIDの小さい順");
            Assert.Less(IndexOf($"inventory-Weapon-{sword}"), IndexOf(fewRow), "武器は素材より前");

            page.Q<DropdownField>("inventory-sort").index = (int)InventorySortOrder.Count;
            Assert.Less(IndexOf(manyRow), IndexOf(fewRow), "所持数の多い順");

            DropdownField filter = page.Q<DropdownField>("inventory-filter");
            filter.value = "素材";
            Assert.AreEqual(DisplayStyle.None, list.Q($"inventory-Weapon-{sword}").parent.style.display.value);
            Assert.AreEqual(DisplayStyle.Flex, list.Q(fewRow).parent.style.display.value);

            Submit(preparation, $"inventory-favorite-Material-{few}");
            Assert.IsTrue(GameManager.InventoryFavorites.IsFavorite(ItemCategory.Material, few));
            Assert.AreEqual(0, IndexOf(fewRow), "お気に入りは並び順によらず先頭");
            Assert.AreEqual("★", list.Q<Button>($"inventory-favorite-Material-{few}").text);
            filter.index = 0;
            Assert.AreEqual(DisplayStyle.Flex, list.Q($"inventory-Weapon-{sword}").parent.style.display.value);
            Submit(preparation, "loadout-close");

            Assert.IsNotNull(GameManager.Saves.Save(0));
            GameManager.InventoryFavorites.SetFavorite(ItemCategory.Material, few, false);
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.IsTrue(GameManager.InventoryFavorites.IsFavorite(ItemCategory.Material, few), "お気に入りはスロットに保存する");
        }
    }
}
#endif
