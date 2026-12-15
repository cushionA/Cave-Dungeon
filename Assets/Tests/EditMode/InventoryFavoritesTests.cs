using System;
using System.Collections.Generic;
using Game.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public class InventoryFavoritesTests
    {
        [Test]
        public void InventoryOrdering_FavoritesComeFirstAndEachOrderBreaksTiesByCategory()
        {
            InventoryListItem sword = new InventoryListItem(ItemCategory.Weapon, 5, "剣", 1, false);
            InventoryListItem herb = new InventoryListItem(ItemCategory.Material, 2, "薬草", 9, false);
            InventoryListItem ore = new InventoryListItem(ItemCategory.Material, 1, "鉱石", 3, false);
            InventoryListItem favorite = new InventoryListItem(ItemCategory.Material, 7, "羽", 1, true);
            List<InventoryListItem> items = new List<InventoryListItem> { herb, favorite, sword, ore };

            items.Sort((a, b) => InventoryOrdering.Compare(a, b, InventorySortOrder.Category));
            CollectionAssert.AreEqual(new[] { 7, 5, 1, 2 }, items.ConvertAll(item => item.ItemId));

            items.Sort((a, b) => InventoryOrdering.Compare(a, b, InventorySortOrder.Count));
            CollectionAssert.AreEqual(new[] { 7, 2, 1, 5 }, items.ConvertAll(item => item.ItemId));

            InventoryListItem sameName = new InventoryListItem(ItemCategory.Weapon, 9, "薬草", 1, false);
            Assert.Less(InventoryOrdering.Compare(sameName, herb, InventorySortOrder.Name), 0, "同じ名前なら種類順");

            Assert.IsTrue(InventoryOrdering.Matches(herb, null));
            Assert.IsTrue(InventoryOrdering.Matches(herb, ItemCategory.Material));
            Assert.IsFalse(InventoryOrdering.Matches(sword, ItemCategory.Material));
        }

        [Test]
        public void InventoryFavorites_RoundTripThroughTheSaveAndDiskForm()
        {
            InventoryFavorites favorites = new InventoryFavorites();
            favorites.SetFavorite(ItemCategory.Material, 12, true);
            favorites.SetFavorite(ItemCategory.Weapon, 3, true);
            favorites.SetFavorite(ItemCategory.Weapon, 3, false);
            favorites.SetFavorite(ItemCategory.Consumable, -1, true);
            ISaveable saveable = favorites;

            object saved = saveable.Serialize();
            InventoryFavorites restored = new InventoryFavorites();
            ((ISaveable)restored).Deserialize(JArray.FromObject(saved));

            Assert.AreEqual(1, restored.Count);
            Assert.IsTrue(restored.IsFavorite(ItemCategory.Material, 12));
            Assert.IsFalse(restored.IsFavorite(ItemCategory.Weapon, 3));
            ((ISaveableWithMissingEntry)restored).RestoreMissingEntry();
            Assert.AreEqual(0, restored.Count, "お気に入りを持たない旧セーブでは空にする");
        }

        [TestCase("[\"6:\"]")]
        [TestCase("[\"99:1\"]")]
        [TestCase("[\"262:1\"]")]
        [TestCase("[\"-1:1\"]")]
        [TestCase("[3]")]
        [TestCase("{}")]
        public void InventoryFavorites_InvalidEntry_IsRejectedBeforeAnythingChanges(string json)
        {
            InventoryFavorites favorites = new InventoryFavorites();
            favorites.SetFavorite(ItemCategory.Material, 12, true);

            Assert.Throws<ArgumentException>(() => ((ISaveableLoadPreflight)favorites).ValidateLoad(JToken.Parse(json)));
            Assert.IsTrue(favorites.IsFavorite(ItemCategory.Material, 12));
        }

        [Test]
        public void ShopLogic_TrySell_FavoriteItem_IsNotSold()
        {
            CurrencyManager currency = new CurrencyManager(0);
            InventoryManager inventory = new InventoryManager();
            InventoryFavorites favorites = new InventoryFavorites();
            ShopBuyback buyback = new ShopBuyback();
            inventory.Add(1, ItemCategory.Consumable, 1, 10);
            favorites.SetFavorite(ItemCategory.Consumable, 1, true);

            Assert.IsFalse(ShopLogic.TrySell(currency, inventory, favorites, buyback, "north", 1, ItemCategory.Consumable, 100));
            Assert.AreEqual(1, inventory.GetCount(1, ItemCategory.Consumable));
            Assert.AreEqual(0, currency.Balance);
            Assert.AreEqual(0, buyback.Count("north"));

            favorites.SetFavorite(ItemCategory.Consumable, 1, false);
            Assert.IsTrue(ShopLogic.TrySell(currency, inventory, favorites, buyback, "north", 1, ItemCategory.Consumable, 100));
        }
    }
}
