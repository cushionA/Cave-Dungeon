using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    public class InventoryManager : ISaveableWithMissingEntry, ISaveableForNextPlaythrough
    {
        /// <summary>通常スロットの上限（KeyItem を除く）</summary>
        public const int k_MaxSlotCount = 99;

        private readonly List<ItemEntry> _items;
        private readonly int _maxSlots;

        private readonly Dictionary<(int itemId, ItemCategory category), int> _categoryCounts = new();
        private bool _countsDirty = true;

        // ===== ISaveable =====
        public string SaveId { get; }

        object ISaveable.Serialize()
        {
            return new List<ItemEntry>(_items);
        }

        object ISaveableForNextPlaythrough.SerializeForNextPlaythrough()
            => _items.FindAll(item => item.category != ItemCategory.KeyItem);

        void ISaveable.Deserialize(object data)
        {
            List<ItemEntry> items = data switch
            {
                List<ItemEntry> saved => saved,
                JArray array => array.ToObject<List<ItemEntry>>(),
                _ => throw new ArgumentException("InventoryManager の保存項目には所持品の配列が必要です。"),
            };
            _items.Clear();
            foreach (ItemEntry row in items)
            {
                // 旧版の鍵は同じIDの複数行・非正数の空き行を保持し、取得時に AddKeyItem が再利用する。
                if (row.itemId < 0 || row.maxStack <= 0 || !Enum.IsDefined(typeof(ItemCategory), row.category)
                    || (row.count < 0 && row.category != ItemCategory.KeyItem)) { continue; }
                _items.Add(row);
            }
            _countsDirty = true;
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry()
        {
            _items.Clear();
            _categoryCounts.Clear();
            _countsDirty = false;
        }

        /// <summary>KeyItem を含む所持エントリの総数。</summary>
        public int ItemCount => _items.Count;

        /// <summary>所持リストの指定位置にあるスタックを値で返す。</summary>
        public ItemEntry GetEntry(int index) => _items[index];

        /// <summary>進行鍵と空き行を除いた、通常スロットの使用数。</summary>
        public int RegularSlotCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].category != ItemCategory.KeyItem && _items[i].count > 0)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public InventoryManager() : this("InventoryManager", k_MaxSlotCount) { }

        internal InventoryManager(string saveId, int maxSlots)
        {
            SaveId = saveId;
            _maxSlots = maxSlots;
            _items = new List<ItemEntry>();
        }

        /// <summary>
        /// アイテム追加。同一itemId・カテゴリの全スタックを走査して余裕があれば順次充填し、
        /// 余剰分は通常スロットの上限まで追加する。装備・技・KeyItem はカテゴリとIDごとに1個まで新規取得できる。
        /// KeyItem は通常スロットを使わない。
        /// 戻り値: 実際に追加された数量（上限到達で受け入れ切れなかった分は加算されない）。
        /// </summary>
        public int Add(int itemId, ItemCategory category, int count, int maxStack)
        {
            int added = AddItems(itemId, category, count, maxStack);
            if (added > 0) { _countsDirty = true; }
            return added;
        }

        private int AddItems(int itemId, ItemCategory category, int count, int maxStack)
        {
            if (count <= 0 || maxStack <= 0)
            {
                return 0;
            }

            if (category == ItemCategory.KeyItem)
            {
                return AddKeyItem(itemId);
            }

            if (IsUniqueEquipmentOrAbility(category))
            {
                if (HasUniqueEquipmentOrAbility(itemId, category)) { return 0; }
                count = maxStack = 1;
            }

            // 既に使っている枠を先に満たす。満杯でもスタックの残りには追加できる。
            int remaining = count;
            int firstEmpty = -1;
            for (int i = 0; i < _items.Count && remaining > 0; i++)
            {
                ItemEntry entry = _items[i];
                if (entry.itemId != itemId || entry.category != category) { continue; }
                if (entry.count == 0)
                {
                    if (firstEmpty < 0) { firstEmpty = i; }
                    continue;
                }
                int space = entry.maxStack - entry.count;
                if (space <= 0) { continue; }
                int toAdd = Math.Min(remaining, space);
                entry.count += toAdd;
                _items[i] = entry;
                remaining -= toAdd;
            }
            if (remaining == 0) { return count; }

            // 旧版の空き行も、数量が正になった時点で新しい通常枠を一つ使う。
            int availableSlots = _maxSlots - RegularSlotCount;
            for (int i = firstEmpty; i >= 0 && i < _items.Count && remaining > 0 && availableSlots > 0; i++)
            {
                ItemEntry entry = _items[i];
                if (entry.itemId != itemId || entry.category != category || entry.count != 0) { continue; }
                entry.count = Math.Min(remaining, entry.maxStack);
                _items[i] = entry;
                remaining -= entry.count;
                availableSlots--;
            }
            while (remaining > 0 && availableSlots > 0)
            {
                int toAdd = Math.Min(remaining, maxStack);
                _items.Add(new ItemEntry { itemId = itemId, category = category, count = toAdd, maxStack = maxStack });
                remaining -= toAdd;
                availableSlots--;
            }
            return count - remaining;
        }

        private int AddKeyItem(int itemId)
        {
            int reusableIndex = -1;
            for (int i = 0; i < _items.Count; i++)
            {
                ItemEntry entry = _items[i];
                if (entry.itemId != itemId || entry.category != ItemCategory.KeyItem)
                {
                    continue;
                }

                if (entry.count > 0)
                {
                    return 0;
                }

                if (reusableIndex == -1)
                {
                    reusableIndex = i;
                }
            }

            ItemEntry key = new ItemEntry { itemId = itemId, category = ItemCategory.KeyItem, count = 1, maxStack = 1 };
            if (reusableIndex >= 0)
            {
                _items[reusableIndex] = key;
            }
            else
            {
                _items.Add(key);
            }

            return 1;
        }

        /// <summary>
        /// アイテム削除。数量指定。
        /// 同一itemIdが複数スタックに分割されている場合、先頭から順に跨いで消費する。
        /// 空になったスタックはエントリごと除去する。
        /// 戻り値: 実際に削除された数量（総数不足時は削れた分だけ返る）。
        /// </summary>
        public int Remove(int itemId, int count) => RemoveMatching(itemId, count, category: null);

        /// <summary>指定したIDとカテゴリのスタックから削除し、実際に削除した数量を返す。</summary>
        internal int Remove(int itemId, ItemCategory category, int count) => RemoveMatching(itemId, count, category);

        internal bool TryRemoveConsumable(int itemId) => itemId >= 0 && Remove(itemId, ItemCategory.Consumable, 1) == 1;

        private int RemoveMatching(int itemId, int count, ItemCategory? category)
        {
            if (count <= 0)
            {
                return 0;
            }

            int remaining = count;
            int removed = 0;

            for (int i = 0; i < _items.Count && remaining > 0;)
            {
                ItemEntry entry = _items[i];
                if (entry.itemId != itemId || (category.HasValue && entry.category != category.Value))
                {
                    i++;
                    continue;
                }

                int toRemove = Math.Min(remaining, Math.Max(0, entry.count));
                entry.count -= toRemove;
                removed += toRemove;
                remaining -= toRemove;

                if (entry.count <= 0)
                {
                    _items.RemoveAt(i);
                    // RemoveAt で後続が詰まるので i は据え置き
                }
                else
                {
                    _items[i] = entry;
                    i++;
                }
            }

            if (removed > 0) { _countsDirty = true; }
            return removed;
        }

        /// <summary>
        /// カテゴリでフィルタ取得。
        /// </summary>
        public List<ItemEntry> GetByCategory(ItemCategory category)
        {
            List<ItemEntry> result = new List<ItemEntry>();
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].category == category)
                {
                    result.Add(_items[i]);
                }
            }
            return result;
        }

        /// <summary>
        /// アイテムID指定で数量取得（複数スタック分を合算）。なければ0。
        /// </summary>
        public int GetCount(int itemId)
        {
            long total = 0;
            foreach (ItemEntry entry in _items)
            {
                if (entry.itemId == itemId) { total += Math.Max(0, entry.count); }
            }
            return (int)Math.Min(total, int.MaxValue);
        }

        /// <summary>指定した消耗品の数量。同じIDの別カテゴリは数えない。</summary>
        public int GetConsumableCount(int itemId) => itemId >= 0 ? GetCount(itemId, ItemCategory.Consumable) : 0;

        /// <summary>指定カテゴリ内の数量。同じIDの別カテゴリは数えない。</summary>
        public int GetCount(int itemId, ItemCategory category)
        {
            if (_countsDirty)
            {
                _categoryCounts.Clear();
                foreach (ItemEntry entry in _items)
                {
                    if (entry.count <= 0) { continue; }
                    var key = (entry.itemId, entry.category);
                    _categoryCounts.TryGetValue(key, out int previous);
                    _categoryCounts[key] = (int)Math.Min((long)previous + entry.count, int.MaxValue);
                }
                _countsDirty = false;
            }
            return _categoryCounts.TryGetValue((itemId, category), out int count) ? count : 0;
        }

        internal bool HasUniqueEquipmentOrAbility(int itemId, ItemCategory category) =>
            IsUniqueEquipmentOrAbility(category) && GetCount(itemId, category) > 0;

        internal bool HasOwnedSingleAcquisitionItem(int itemId, ItemCategory category) =>
            IsSingleAcquisition(category) && GetCount(itemId, category) > 0;

        /// <summary>カテゴリとIDの組み合わせにつき1個まで新規取得できる品目か。</summary>
        public static bool IsSingleAcquisition(ItemCategory category) =>
            category == ItemCategory.KeyItem || IsUniqueEquipmentOrAbility(category);

        private static bool IsUniqueEquipmentOrAbility(ItemCategory category) =>
            category is ItemCategory.Weapon or ItemCategory.Shield or ItemCategory.Core
                or ItemCategory.PlayerMagic or ItemCategory.CompanionMagic;

        /// <summary>
        /// 売却可否。Consumable/Material のみ true。
        /// Weapon/Shield/Core/KeyItem/PlayerMagic/CompanionMagic/Flavor は false。
        /// </summary>
        public static bool CanSell(ItemCategory category)
        {
            return category == ItemCategory.Consumable
                || category == ItemCategory.Material;
        }

        /// <summary>
        /// スタック可否。Consumable/Material のみ true。
        /// </summary>
        public static bool CanStack(ItemCategory category)
        {
            return category == ItemCategory.Consumable
                || category == ItemCategory.Material;
        }
    }
}
