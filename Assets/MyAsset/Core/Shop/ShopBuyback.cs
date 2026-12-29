using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 店ごとに、売った品を売値で買い戻せる記録。1店につき最新 <see cref="k_Capacity"/> 件まで持ち、古いものから消す。
    /// セーブには含めない。スロットの切り替えやロードで空にする（<see cref="Synchronize"/>）。
    /// </summary>
    public sealed class ShopBuyback
    {
        public const int k_Capacity = 10;

        /// <summary>同じ品を同じ値で売った場合も、売却ごとの参照で区別する。</summary>
        public sealed class Entry
        {
            public readonly int ItemId;
            public readonly ItemCategory Category;
            /// <summary>売ったときに受け取った額。買い戻しもこの額で行う。</summary>
            public readonly int Price;

            public Entry(int itemId, ItemCategory category, int price)
            {
                ItemId = itemId;
                Category = category;
                Price = price;
            }
        }

        private readonly Dictionary<string, List<Entry>> _byStore = new(StringComparer.Ordinal);
        private ulong _slotRevision;
        private ulong _loadRevision;

        /// <summary>セーブのスロットかロードの世代が変わっていれば、記録を空にする。</summary>
        public void Synchronize(ulong slotRevision, ulong loadRevision)
        {
            if (slotRevision == _slotRevision && loadRevision == _loadRevision) { return; }
            _slotRevision = slotRevision;
            _loadRevision = loadRevision;
            _byStore.Clear();
        }

        public int Count(string storeKey)
            => storeKey != null && _byStore.TryGetValue(storeKey, out List<Entry> entries) ? entries.Count : 0;

        /// <summary>古い順に <paramref name="index"/> 番目の記録。</summary>
        public Entry Get(string storeKey, int index) => _byStore[storeKey][index];

        /// <summary>1店の記録を消す。店IDのない店のオブジェクトが破棄されたときに使う。</summary>
        public void Clear(string storeKey)
        {
            if (storeKey != null) { _byStore.Remove(storeKey); }
        }

        public int IndexOf(string storeKey, Entry entry)
            => storeKey != null && _byStore.TryGetValue(storeKey, out List<Entry> entries) ? entries.IndexOf(entry) : -1;

        internal void Record(string storeKey, Entry entry)
        {
            if (storeKey == null) { return; }
            if (!_byStore.TryGetValue(storeKey, out List<Entry> entries))
            {
                entries = new List<Entry>(k_Capacity);
                _byStore.Add(storeKey, entries);
            }
            if (entries.Count == k_Capacity) { entries.RemoveAt(0); }
            entries.Add(entry);
        }

        internal void RemoveAt(string storeKey, int index) => _byStore[storeKey].RemoveAt(index);
    }
}
