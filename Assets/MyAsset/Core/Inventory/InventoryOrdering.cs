using System;

namespace Game.Core
{
    /// <summary>所持品の一覧の並べ方。</summary>
    public enum InventorySortOrder : byte
    {
        /// <summary>種類順（武器→盾→…→収集品）。同じ種類ではIDの小さい順。</summary>
        Category,
        /// <summary>名前順。同じ名前では種類順。</summary>
        Name,
        /// <summary>所持数の多い順。同じ数では種類順。</summary>
        Count,
    }

    /// <summary>所持品の一覧の1行。並べ替えと絞り込みに使う値だけを持つ。</summary>
    public readonly struct InventoryListItem
    {
        public readonly ItemCategory Category;
        public readonly int ItemId;
        public readonly string Name;
        public readonly long Count;
        public readonly bool IsFavorite;

        public InventoryListItem(ItemCategory category, int itemId, string name, long count, bool isFavorite)
        {
            Category = category;
            ItemId = itemId;
            Name = name ?? string.Empty;
            Count = count;
            IsFavorite = isFavorite;
        }
    }

    /// <summary>所持品の一覧の並べ替え。お気に入りは常に先頭に並べる。</summary>
    public static class InventoryOrdering
    {
        public static int Compare(in InventoryListItem a, in InventoryListItem b, InventorySortOrder order)
        {
            if (a.IsFavorite != b.IsFavorite) { return a.IsFavorite ? -1 : 1; }
            int primary = order switch
            {
                InventorySortOrder.Name => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture),
                InventorySortOrder.Count => b.Count.CompareTo(a.Count),
                _ => 0,
            };
            return primary != 0 ? primary : CompareByCategory(a, b);
        }

        /// <summary>
        /// 種類での絞り込み。<paramref name="filter"/> が null ならすべて通す。
        /// </summary>
        public static bool Matches(in InventoryListItem item, ItemCategory? filter)
            => filter == null || item.Category == filter.Value;

        private static int CompareByCategory(in InventoryListItem a, in InventoryListItem b)
        {
            int category = a.Category.CompareTo(b.Category);
            return category != 0 ? category : a.ItemId.CompareTo(b.ItemId);
        }
    }
}
