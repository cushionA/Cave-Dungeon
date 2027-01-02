using System;

namespace Game.Core
{
    /// <summary>祭壇の倉庫。通常の所持枠を使わず、所持品と同じスタック・セーブ・次周引き継ぎ規則を使う。</summary>
    public sealed class ExpeditionStorage
    {
        private readonly InventoryManager _bag;
        private readonly InventoryManager _stored = new(nameof(ExpeditionStorage), int.MaxValue);

        internal ExpeditionStorage(InventoryManager inventory) => _bag = inventory;

        internal ISaveable SaveData => _stored;
        public int ItemCount => _stored.ItemCount;
        public int GetCount(int id, ItemCategory category) => _stored.GetCount(id, category);
        public ItemEntry GetEntry(int index) => _stored.GetEntry(index);
        public static bool Accepts(ItemCategory category) => category is ItemCategory.Consumable or ItemCategory.Material;

        public int Deposit(int id, ItemCategory category, int count) => Move(_bag, _stored, id, category, count);
        public int Withdraw(int id, ItemCategory category, int count) => Move(_stored, _bag, id, category, count);

        private static int Move(InventoryManager source, InventoryManager target, int id, ItemCategory category, int count)
        {
            if (id < 0 || !Accepts(category) || count <= 0) { return 0; }

            // 保存済みのスタック上限を引き継ぎ、空き枠や既存スタックに実際に入った分だけ元から取り除く。
            int moved = 0;
            for (int i = 0; i < source.ItemCount && moved < count; i++)
            {
                ItemEntry row = source.GetEntry(i);
                if (row.itemId != id || row.category != category || row.count <= 0) { continue; }
                int requested = Math.Min(count - moved, row.count);
                int added = target.Add(id, category, requested, row.maxStack);
                moved += added;
                if (added < requested) { break; }
            }
            return source.Remove(id, category, moved);
        }
    }
}
