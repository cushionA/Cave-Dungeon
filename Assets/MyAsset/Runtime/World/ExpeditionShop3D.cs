using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NpcInteraction3D))]
    public sealed class ExpeditionShop3D : MonoBehaviour
    {
        [SerializeField] private ExpeditionShopCatalog3D catalog;
        [SerializeField] private ExpeditionShopPanel3D panel;

        [SerializeField] private string storeId;

        internal string GetStockKey(in ExpeditionShopCatalog3D.Listing listing)
        {
            if (listing.StockLimit < 0 || !IsStableId(storeId) || !IsStableId(listing.ListingId)
                || !catalog.HasUniqueFiniteListingId(listing.ListingId)) { return null; }
            return storeId + ":" + listing.ListingId;
        }

        private static bool IsStableId(string id)
            => !string.IsNullOrWhiteSpace(id) && id == id.Trim() && !id.Contains(':');

        private NpcInteraction3D _interaction;

        private void Awake() => _interaction = GetComponent<NpcInteraction3D>();

        internal bool TryOpen(CharacterActor3D player)
            => panel != null && IsAvailableTo(player, catalog) && panel.TryOpen(this, catalog, player);

        internal bool IsAvailableTo(CharacterActor3D player, ExpeditionShopCatalog3D expectedCatalog)
            => isActiveAndEnabled && catalog != null && catalog == expectedCatalog && catalog.Count > 0
                && _interaction != null && _interaction.InteractionType == InteractionType.Shop
                && _interaction.TryGetDistanceSquared(player, out _);
    }
}
