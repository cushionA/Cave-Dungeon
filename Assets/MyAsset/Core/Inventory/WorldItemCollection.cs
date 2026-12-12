using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>一度きりの配置ごとに、所持品へ移した個数を遠征スロットへ保存する。</summary>
    public sealed class WorldItemCollection : ISaveableWithMissingEntry, ISaveableLoadPreflight, ISaveableForNextPlaythrough
    {
        private static readonly string s_KeyCategory = ((int)ItemCategory.KeyItem).ToString(CultureInfo.InvariantCulture);

        private readonly InventoryManager _inventory;
        private Dictionary<string, int> _collected = new Dictionary<string, int>(StringComparer.Ordinal);

        public WorldItemCollection(InventoryManager inventory) =>
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));

        public string SaveId => "WorldItemCollection";

        public static bool CanPlace(in ItemEntry item) => TryValidatePlacement(item, out _);

        public static bool TryValidatePlacement(in ItemEntry item, out string error)
        {
            if (item.itemId < 0 || item.count <= 0 || item.maxStack <= 0 || item.category > ItemCategory.Flavor)
            {
                error = "must use a valid category, a non-negative item ID, a positive count and a positive stack limit.";
                return false;
            }
            if (InventoryManager.IsSingleAcquisition(item.category) && item.count > 1)
            {
                error = "cannot grant more than 1 of a single-acquisition item.";
                return false;
            }
            error = null;
            return true;
        }

        public int GetRemaining(string placementId, in ItemEntry item)
        {
            if (string.IsNullOrWhiteSpace(placementId) || !CanPlace(item)) { return 0; }
            return GetRemaining(ReceiptKey(placementId, item), item.count);
        }

        public int Collect(string placementId, in ItemEntry item)
        {
            if (string.IsNullOrWhiteSpace(placementId) || !CanPlace(item)) { return 0; }
            string key = ReceiptKey(placementId, item);
            int remaining = GetRemaining(key, item.count);
            int added = CollectTransient(item, remaining);
            if (added > 0) { _collected[key] = item.count - remaining + added; }
            return added;
        }

        /// <summary>宝箱を操作した騎士がすでに持つ装備・技・進行鍵を、所持数を変えずに受領済みにする。</summary>
        public bool TryAcknowledgeOwnedChestItem(string placementId, in ItemEntry item)
        {
            if (string.IsNullOrWhiteSpace(placementId) || !CanPlace(item)
                || !IsAlreadyOwnedUniqueItem(item)) { return false; }

            string key = ReceiptKey(placementId, item);
            if (GetRemaining(key, item.count) <= 0) { return false; }
            _collected[key] = item.count;
            return true;
        }

        public int CollectTransient(in ItemEntry item, int remaining)
        {
            if (remaining <= 0 || !CanPlace(item)) { return 0; }
            int maxStack = InventoryManager.CanStack(item.category) ? item.maxStack : 1;
            return _inventory.Add(item.itemId, item.category, Math.Min(item.count, remaining), maxStack);
        }

        /// <summary>配置した装備・技・進行鍵をすでに所持しているか。</summary>
        public bool IsAlreadyOwnedUniqueItem(in ItemEntry item) =>
            _inventory.HasOwnedSingleAcquisitionItem(item.itemId, item.category);

        /// <summary>追加されなかった配置品が、通常枠の空きを必要としているか。</summary>
        public bool RejectedByRegularCapacity(in ItemEntry item) =>
            item.category != ItemCategory.KeyItem
            && !IsAlreadyOwnedUniqueItem(item)
            && _inventory.RegularSlotCount >= InventoryManager.k_MaxSlotCount;

        private int GetRemaining(string key, int count) =>
            _collected.TryGetValue(key, out int collected) ? Math.Max(0, count - collected) : count;

        private static string ReceiptKey(string placementId, in ItemEntry item) =>
            placementId + "/" + ((int)item.category).ToString(CultureInfo.InvariantCulture) + "/"
                + item.itemId.ToString(CultureInfo.InvariantCulture);

        object ISaveable.Serialize() => new Dictionary<string, int>(_collected, StringComparer.Ordinal);

        object ISaveableForNextPlaythrough.SerializeForNextPlaythrough()
        {
            var retained = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> receipt in _collected)
            {
                if (!IsKeyItemReceipt(receipt.Key)) { retained.Add(receipt.Key, receipt.Value); }
            }
            return retained;
        }

        private static bool IsKeyItemReceipt(string key)
        {
            // 配置IDにスラッシュを含められるので、最後の2区切りだけを読む。
            int itemSeparator = key.LastIndexOf('/');
            if (itemSeparator <= 0) { return false; }
            int categorySeparator = key.LastIndexOf('/', itemSeparator - 1);
            if (categorySeparator <= 0
                || !key.AsSpan(categorySeparator + 1, itemSeparator - categorySeparator - 1).SequenceEqual(s_KeyCategory.AsSpan()))
            {
                return false;
            }
            ReadOnlySpan<char> itemId = key.AsSpan(itemSeparator + 1);
            return int.TryParse(itemId, NumberStyles.None, CultureInfo.InvariantCulture, out int numericId)
                && itemId.SequenceEqual(numericId.ToString(CultureInfo.InvariantCulture).AsSpan());
        }

        void ISaveable.Deserialize(object data) => _collected = Read(data);

        void ISaveableLoadPreflight.ValidateLoad(object data) => Read(data);

        void ISaveableWithMissingEntry.RestoreMissingEntry() => _collected.Clear();

        private static Dictionary<string, int> Read(object data)
        {
            Dictionary<string, int> result = new Dictionary<string, int>(StringComparer.Ordinal);
            if (data is Dictionary<string, int> values)
            {
                foreach (KeyValuePair<string, int> entry in values) { Add(entry.Key, entry.Value); }
            }
            else if (data is JObject json)
            {
                foreach (JProperty entry in json.Properties())
                {
                    if (entry.Value.Type != JTokenType.Integer || !int.TryParse(entry.Value.ToString(),
                        NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
                    {
                        throw new FormatException("取得済みアイテムの個数が不正です。");
                    }
                    Add(entry.Name, amount);
                }
            }
            else { throw new FormatException("取得済みアイテムの保存形式が不正です。"); }
            return result;

            void Add(string key, int amount)
            {
                if (string.IsNullOrWhiteSpace(key) || amount <= 0)
                {
                    throw new FormatException("取得済みアイテムの記録が不正です。");
                }
                result.Add(key, amount);
            }
        }
    }
}
