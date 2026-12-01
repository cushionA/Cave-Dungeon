using System;
using Game.Core;
using UnityEngine;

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
            [SerializeField] private FlagConditionSet purchaseConditions;

            public int ItemId => itemId;
            public ItemCategory Category => category;
            public string DisplayName => displayName;
            public int BuyPrice => buyPrice;
            public int MaxStack => maxStack;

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
                this.purchaseConditions = purchaseConditions;
            }

            internal bool CanPurchase(FlagManager flags, string mapId) => purchaseConditions.IsMet(flags, mapId);

            internal bool IsValid => itemId >= 0 && buyPrice > 0 && maxStack > 0
                && !string.IsNullOrWhiteSpace(displayName) && Enum.IsDefined(typeof(ItemCategory), category);
        }

        [SerializeField] private Listing[] listings = Array.Empty<Listing>();

        internal int Count => listings?.Length ?? 0;
        internal Listing GetListing(int index) => listings[index];
    }
}
