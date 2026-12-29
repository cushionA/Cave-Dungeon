using System;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    [CreateAssetMenu(menuName = "Game/Expedition Shop Catalog")]
    public sealed class ExpeditionShopCatalog3D : ScriptableObject
    {
        [Serializable]
        public struct Listing
        {
            [SerializeField, Min(0)] private int itemId;
            [SerializeField] private ItemCategory category;
            [SerializeField] private string displayName;
            [SerializeField, Min(1)] private int buyPrice;
            [SerializeField, Min(1)] private int maxStack;
            [SerializeField] private bool useConsumableDefinition;
            [SerializeField] private ConsumableDefinition consumable;
            [SerializeField] private FlagConditionSet purchaseConditions;
            [SerializeField, Tooltip("今周に報告を終えた依頼のID。別の解禁条件を使う店では参照しない。")]
            private string requiredQuestId;
            [SerializeField, Min(0), Tooltip("0なら通常の売値。正の値ならこの金額を上限とする。")]
            private int sellPriceLimit;
            [SerializeField, Tooltip("共通の商品に別の解禁条件を使う店のシーンパス。")]
            private string alternateShopMap;
            [SerializeField] private string alternateProgressMap;
            [SerializeField] private FlagConditionSet alternateConditions;

            [SerializeField] private bool hasLimitedStock;
            [SerializeField, Min(0)] private int stockLimit;
            [SerializeField] private string listingId;

            internal int StockLimit => hasLimitedStock ? stockLimit : -1;
            internal string ListingId => listingId;
            internal ConsumableDefinition Consumable => useConsumableDefinition ? Definition : null;

            private ConsumableDefinition Definition => consumable != null ? consumable : null;

            public int ItemId => useConsumableDefinition ? Definition?.ItemId ?? -1 : itemId;
            public ItemCategory Category => useConsumableDefinition ? ItemCategory.Consumable : category;
            public string DisplayName => useConsumableDefinition ? Definition?.DisplayName : displayName;
            public int BuyPrice => buyPrice;
            public int SellPriceLimit => sellPriceLimit;
            public int MaxStack => useConsumableDefinition ? Definition?.MaxStack ?? 0 : maxStack;

            public Listing(int itemId, ItemCategory category, string displayName, int buyPrice, int maxStack)
                : this(itemId, category, displayName, buyPrice, maxStack, default) { }

            public Listing(int itemId, ItemCategory category, string displayName, int buyPrice, int maxStack,
                FlagConditionSet purchaseConditions)
            {
                this.itemId = itemId;
                this.category = category;
                this.displayName = displayName;
                this.buyPrice = buyPrice;
                this.maxStack = maxStack;
                useConsumableDefinition = false;
                consumable = null;
                this.purchaseConditions = purchaseConditions;
                requiredQuestId = null;
                sellPriceLimit = 0;
                alternateShopMap = null;
                alternateProgressMap = null;
                alternateConditions = default;
                hasLimitedStock = false;
                stockLimit = 0;
                listingId = null;
            }

            internal bool CanPurchase(FlagManager flags, Scene shopScene)
            {
                string mapId = LevelStreamingController.GetFlagMapId(shopScene);
                if (!string.IsNullOrEmpty(alternateShopMap) && mapId == alternateShopMap)
                {
                    return alternateConditions.IsMet(flags, alternateProgressMap);
                }
                return purchaseConditions.IsMet(flags, mapId)
                    && (string.IsNullOrEmpty(requiredQuestId)
                        || ExpeditionQuestJournalSources.FindUnique(shopScene)?.HasCompletedQuest(requiredQuestId) == true);
            }

            internal bool IsValid => ItemId >= 0 && BuyPrice > 0 && MaxStack > 0
                && !string.IsNullOrWhiteSpace(DisplayName) && Enum.IsDefined(typeof(ItemCategory), Category);
        }

        [SerializeField] private Listing[] listings = Array.Empty<Listing>();

        internal int Count => listings?.Length ?? 0;
        internal bool HasUniqueFiniteListingId(string id)
        {
            int matches = 0;
            foreach (Listing listing in listings)
            {
                if (listing.StockLimit >= 0 && string.Equals(listing.ListingId, id, StringComparison.Ordinal))
                {
                    matches++;
                }
            }
            return matches == 1;
        }

        internal Listing GetListing(int index) => listings[index];
    }
}
