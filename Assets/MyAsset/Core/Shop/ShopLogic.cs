namespace Game.Core
{
    /// <summary>
    /// ショップ購入/売却ロジック。通貨チェック+インベントリ追加/削除。
    /// </summary>
    public static class ShopLogic
    {
        public const float k_SellPriceRatio = 0.4f;

        /// <summary>購入数が1個までの装備・技をすでに所持しているか。</summary>
        public static bool IsAlreadyOwnedUniqueItem(InventoryManager inventory, int itemId, ItemCategory category)
            => inventory.HasUniqueEquipmentOrAbility(itemId, category);

        /// <summary>
        /// 購入。所持済みの装備・技を除外し、通貨を消費してインベントリへ追加する。
        /// 戻り値: 購入成功か。
        /// </summary>
        public static bool TryBuy(CurrencyManager currency, InventoryManager inventory,
            int itemId, ItemCategory category, int price, int maxStack)
        {
            if (IsAlreadyOwnedUniqueItem(inventory, itemId, category) || !currency.TrySpendInShop(price))
            {
                return false;
            }

            int added = inventory.Add(itemId, category, 1, maxStack);
            if (added <= 0)
            {
                // スタック上限等で追加できなかった場合、通貨を返却
                currency.AddFromShop(price);
                return false;
            }

            return true;
        }

        public static bool TryBuy(CurrencyManager currency, InventoryManager inventory, ShopStock stock,
            string stockKey, int stockLimit, int itemId, ItemCategory category, int price, int maxStack)
        {
            if (stock.Remaining(stockKey, stockLimit) == 0
                || !TryBuy(currency, inventory, itemId, category, price, maxStack))
            {
                return false;
            }

            stock.RecordPurchase(stockKey, stockLimit);
            return true;
        }

        /// <summary>
        /// 売却。売却可否チェック→インベントリから削除→通貨追加。
        /// 戻り値: 売却成功か。
        /// </summary>
        public static bool TrySell(CurrencyManager currency, InventoryManager inventory,
            int itemId, ItemCategory category, int buyPrice, int sellPriceLimit = 0)
        {
            if (!InventoryManager.CanSell(category))
            {
                return false;
            }

            int removed = inventory.Remove(itemId, category, 1);
            if (removed <= 0)
            {
                return false;
            }

            int sellPrice = CalculateSellPrice(buyPrice, sellPriceLimit);
            currency.AddFromShop(sellPrice);
            return true;
        }

        /// <summary>お気に入りの品を除いて売却し、その店の買い戻しの記録に実入金額で残す。</summary>
        public static bool TrySell(CurrencyManager currency, InventoryManager inventory, InventoryFavorites favorites,
            ShopBuyback buyback, string storeKey, int itemId, ItemCategory category, int buyPrice, int sellPriceLimit = 0)
        {
            int before = currency.Balance;
            if (favorites.IsFavorite(category, itemId) || !TrySell(currency, inventory, itemId, category, buyPrice, sellPriceLimit)) { return false; }
            buyback.Record(storeKey, new ShopBuyback.Entry(itemId, category, currency.Balance - before));
            return true;
        }

        /// <summary>
        /// 買い戻し。売値を支払って品を所持品へ戻し、記録から消す。
        /// 所持金が足りないか所持品に空きがなければ、何も変えずにその理由を返す。
        /// </summary>
        public static BuybackResult BuyBack(CurrencyManager currency, InventoryManager inventory, ShopBuyback buyback,
            string storeKey, int index, int maxStack)
        {
            if (index < 0 || index >= buyback.Count(storeKey)) { return BuybackResult.NoEntry; }
            ShopBuyback.Entry entry = buyback.Get(storeKey, index);
            // 入金0の品（安い品の端数切り捨て・所持金上限）は、支払いなしで戻す。
            if (entry.Price > 0 && !currency.TrySpendInShop(entry.Price)) { return BuybackResult.NotEnoughFunds; }
            if (inventory.Add(entry.ItemId, entry.Category, 1, maxStack) <= 0)
            {
                if (entry.Price > 0) { currency.AddFromShop(entry.Price); }
                return BuybackResult.NoSpace;
            }
            buyback.RemoveAt(storeKey, index);
            return BuybackResult.Bought;
        }

        /// <summary>売値は買値の4割を切り捨て、個別の上限があれば適用する。</summary>
        public static int CalculateSellPrice(int buyPrice, int sellPriceLimit = 0)
        {
            int price = (int)(buyPrice * k_SellPriceRatio);
            return sellPriceLimit > 0 ? System.Math.Min(sellPriceLimit, price) : price;
        }
    }
}
