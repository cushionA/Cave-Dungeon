using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>セーブスロットごとに有限商品の購入済み数量を保持する。</summary>
    public sealed class ShopStock : ISaveableWithMissingEntry, ISaveableLoadPreflight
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

        void ISaveableLoadPreflight.ValidateLoad(object data) => Read(data);

        void ISaveable.Deserialize(object data)
        {
            Dictionary<string, int> purchased = Read(data);
            _purchased.Clear();
            foreach (KeyValuePair<string, int> entry in purchased) { _purchased.Add(entry.Key, entry.Value); }
        }

        private static Dictionary<string, int> Read(object data)
        {
            if (data is Dictionary<string, int> purchased)
            {
                foreach (KeyValuePair<string, int> entry in purchased) { ValidatePurchase(entry.Key, entry.Value); }
                return purchased;
            }
            if (data is not JObject json)
            {
                throw new ArgumentException("店舗在庫の保存形式が不正です。", nameof(data));
            }

            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (JProperty entry in json.Properties())
            {
                if (entry.Value.Type != JTokenType.Integer
                    || !int.TryParse(entry.Value.ToString(Formatting.None), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out int count))
                {
                    throw new ArgumentException("店舗在庫に不正な購入記録があります。", nameof(data));
                }
                ValidatePurchase(entry.Name, count);
                result.Add(entry.Name, count);
            }
            return result;
        }

        private static void ValidatePurchase(string key, int count)
        {
            if (count <= 0 || string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("店舗在庫に不正な購入記録があります。");
            }
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry() => _purchased.Clear();
    }
}
