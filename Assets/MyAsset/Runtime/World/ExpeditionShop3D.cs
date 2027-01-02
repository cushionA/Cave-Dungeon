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

        internal bool Offers(ItemCategory category, int id)
        {
            for (int i = 0; catalog != null && i < catalog.Count; i++)
            {
                ExpeditionShopCatalog3D.Listing listing = catalog.GetListing(i);
                if (listing.ItemId == id && listing.Category == category && listing.IsValid) { return true; }
            }
            return false;
        }

        internal string GetStockKey(in ExpeditionShopCatalog3D.Listing listing)
        {
            if (listing.StockLimit < 0 || !IsStableId(storeId) || !IsStableId(listing.ListingId)
                || !catalog.HasUniqueFiniteListingId(listing.ListingId)) { return null; }
            return storeId + ":" + listing.ListingId;
        }

        /// <summary>
        /// 買い戻しの記録を分ける店の鍵。店IDがなければ、この店のオブジェクトが残っている間だけ使える鍵にする。
        /// </summary>
        internal string BuybackKey => IsStableId(storeId) ? storeId : _sceneBuybackKey ??= "scene:" + System.Guid.NewGuid().ToString("N");

        private static bool IsStableId(string id)
            => !string.IsNullOrWhiteSpace(id) && id == id.Trim() && !id.Contains(':');

        private NpcInteraction3D _interaction;
        private string _sceneBuybackKey;

        private void Awake() => _interaction = GetComponent<NpcInteraction3D>();

        private void OnDestroy()
        {
            // 店IDのない店の記録は、この鍵でしか引けない。破棄後に残さない。
            ShopBuyback buyback = GameManager.ShopBuyback;
            if (_sceneBuybackKey != null && buyback != null) { buyback.Clear(_sceneBuybackKey); }
        }

        internal bool TryOpen(CharacterActor3D player)
            => panel != null && IsAvailableTo(player, catalog) && panel.TryOpen(this, catalog, player);

        internal bool IsAvailableTo(CharacterActor3D player, ExpeditionShopCatalog3D expectedCatalog)
            => isActiveAndEnabled && catalog != null && catalog == expectedCatalog && catalog.Count > 0
                && _interaction != null && _interaction.InteractionType == InteractionType.Shop
                && _interaction.TryGetDistanceSquared(player, out _);
    }
}
