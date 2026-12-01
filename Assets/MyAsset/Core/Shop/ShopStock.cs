using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>セーブスロットごとに有限商品の購入済み数量を保持する。</summary>
    public sealed class ShopStock : ISaveableWithMissingEntry
    {
        private readonly Dictionary<string, int> _purchased = new(StringComparer.Ordinal);

        public string SaveId => "ShopStock";

        public int Remaining(string key, int limit)
            => limit == -1 ? -1 : key == null ? 0 : Math.Max(0, limit - _purchased.GetValueOrDefault(key));

        internal void RecordPurchase(string key, int limit)
        {
            if (limit >= 0) { _purchased[key] = _purchased.GetValueOrDefault(key) + 1; }
        }

        object ISaveable.Serialize() => new Dictionary<string, int>(_purchased, StringComparer.Ordinal);

        void ISaveable.Deserialize(object data)
        {
            if (data is not Dictionary<string, int> purchased)
            {
                throw new ArgumentException("店舗在庫の保存形式が不正です。", nameof(data));
            }
            foreach (KeyValuePair<string, int> entry in purchased)
            {
                if (entry.Value <= 0 || string.IsNullOrWhiteSpace(entry.Key))
                {
                    throw new ArgumentException("店舗在庫に不正な購入記録があります。", nameof(data));
                }
            }

            _purchased.Clear();
            foreach (KeyValuePair<string, int> entry in purchased) { _purchased.Add(entry.Key, entry.Value); }
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry() => _purchased.Clear();
    }
}
