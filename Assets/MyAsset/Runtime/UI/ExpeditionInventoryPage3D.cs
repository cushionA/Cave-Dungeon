using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    internal sealed class ExpeditionInventoryPage3D
    {
        // 負の ID は実在アイテムと衝突しない表示専用のキー。売買、倉庫、お気に入りの対象にはしない。
        private const int k_ShardRow = -1;

        private readonly struct Stock : IEquatable<Stock>
        {
            internal readonly long Count;
            internal readonly bool Assigned;

            internal Stock(long count, bool assigned)
            {
                Count = count;
                Assigned = assigned;
            }

            public bool Equals(Stock other) => Count == other.Count && Assigned == other.Assigned;
        }

        private sealed class Row
        {
            internal VisualElement Element;
            internal (ItemCategory category, int id) Key;
            internal string Name;
            internal Button Favorite;
            internal Label Count;
            internal Label Assignment;
            internal Label ShardProgress;
            internal int ShardLevel;
            internal bool IsConsumable;
            internal Stock Value;

            internal void SetStock(Stock stock)
            {
                Count.text = stock.Count == 0 ? "在庫なし" : $"×{stock.Count}";
                Count.style.display = stock.Count == 0 && stock.Assigned && !IsConsumable ? DisplayStyle.None : DisplayStyle.Flex;
                Assignment.style.display = stock.Assigned ? DisplayStyle.Flex : DisplayStyle.None;
                Value = stock;
            }
        }

        private readonly Dictionary<(ItemCategory category, int id), Row> _rows = new();
        private readonly Dictionary<(ItemCategory category, int id), Stock> _next = new();
        private readonly List<(ItemCategory category, int id)> _removed = new();
        private readonly List<Row> _sorted = new();
        private readonly List<Row> _shown = new();
        private readonly Comparison<Row> _compare;
        private InventorySortOrder _sortOrder = InventorySortOrder.Category;
        private ItemCategory? _filter;
        private PlayerCombatLoadout3D _loadout;
        private PlayerItemUse3D _itemUse;
        private ExpeditionItemPresentationCatalog3D _catalog;
        private VisualTreeAsset _rowTemplate;
        private VisualElement _page;
        private ScrollView _list;
        private Label _empty;
        private IVisualElementScheduledItem _poll;

        internal ExpeditionInventoryPage3D() => _compare = CompareRows;

        internal void Show(VisualElement container, PlayerCombatLoadout3D loadout, ExpeditionItemPresentationCatalog3D catalog,
            VisualTreeAsset pageTemplate, VisualTreeAsset rowTemplate)
        {
            Close();
            if (pageTemplate == null || rowTemplate == null) { return; }
            _rowTemplate = rowTemplate;
            _loadout = loadout;
            _itemUse = loadout != null ? loadout.GetComponent<PlayerItemUse3D>() : null;
            _catalog = catalog;
            _page = pageTemplate.Instantiate();
            _page.AddToClassList("expedition-inventory-page-host");
            _empty = _page.Q<Label>("inventory-empty");
            _list = _page.Q<ScrollView>("prep-items-list");
            ExpeditionItemDisplay.BindModeButton(_page.Q<Button>("item-display-mode"));
            BuildOrderingControls(_page.Q("inventory-toolbar"));
            container.Add(_page);
            Refresh();
            _poll = _page.schedule.Execute(Refresh).Every(250);
        }

        internal void Close()
        {
            _poll?.Pause();
            _poll = null;
            _page?.RemoveFromHierarchy();
            _page = null;
            _list = null;
            _empty = null;
            _loadout = null;
            _itemUse = null;
            _catalog = null;
            _rowTemplate = null;
            _rows.Clear();
            _removed.Clear();
            _next.Clear();
            _sorted.Clear();
            _shown.Clear();
        }

        private void Refresh()
        {
            _next.Clear();
            InventoryManager inventory = GameManager.Inventory;
            for (int i = 0; inventory != null && i < inventory.ItemCount; i++)
            {
                ItemEntry entry = inventory.GetEntry(i);
                if (entry.count <= 0 || entry.itemId < 0) { continue; }
                (ItemCategory category, int id) key = (entry.category, entry.itemId);
                _next.TryGetValue(key, out Stock previous);
                _next[key] = new Stock(previous.Count + entry.count, false);
            }
            SisterProgression growth = GameManager.SisterProgression;
            if (growth != null && growth.ShardCount > 0)
            {
                _next[(ItemCategory.KeyItem, k_ShardRow)] = new Stock(growth.ShardCount, false);
            }
            if (_loadout != null)
            {
                for (int i = 0; i < _loadout.WeaponSlotCount; i++) { MarkAssigned(ItemCategory.Weapon, _loadout.GetWeaponId(i)); }
                MarkAssigned(ItemCategory.Core, _loadout.CurrentCoreId);
                MarkAssigned(ItemCategory.Shield, _loadout.CurrentShieldId);
                MarkAssigned(ItemCategory.CompanionMagic, _loadout.CurrentCooperationId);
            }

            ConsumableBelt belt = GameManager.ConsumableBelt;
            for (int i = 0; belt != null && i < belt.SlotCount; i++) { MarkAssigned(ItemCategory.Consumable, belt.GetItemId(i)); }
            _removed.Clear();
            foreach (KeyValuePair<(ItemCategory category, int id), Row> row in _rows)
            {
                if (!_next.ContainsKey(row.Key)) { _removed.Add(row.Key); }
            }
            foreach ((ItemCategory category, int id) key in _removed)
            {
                _rows[key].Element.RemoveFromHierarchy();
                _rows.Remove(key);
            }
            foreach (KeyValuePair<(ItemCategory category, int id), Stock> item in _next)
            {
                if (!_rows.TryGetValue(item.Key, out Row row))
                {
                    row = AddRow(item.Key.category, item.Key.id);
                    _rows.Add(item.Key, row);
                }
                bool changed = !row.Value.Equals(item.Value);
                if (changed) { row.SetStock(item.Value); }
                if (row.ShardProgress != null && (changed || row.ShardLevel != growth.Level))
                {
                    row.ShardLevel = growth.Level;
                    string next = growth.PendingLevel > growth.Level ? $"　{ExpeditionItemDisplay.Forgiveness(growth)}" : "";
                    row.ShardProgress.text = $"加護 Lv.{growth.Level}　{ExpeditionItemDisplay.ShardProgress(growth)}{next}";
                }
            }
            ApplyOrdering();
        }

        private void BuildOrderingControls(VisualElement toolbar)
        {
            if (toolbar == null) { return; }
            List<string> orders = new List<string> { "種類", "名前", "所持数" };
            DropdownField sort = new DropdownField("並び順", orders, (int)_sortOrder)
                { name = "inventory-sort", tooltip = "お気に入りは常に先頭に並びます。" };
            sort.RegisterValueChangedCallback(_ =>
            {
                if (sort.index < 0) { return; }
                _sortOrder = (InventorySortOrder)sort.index;
                ApplyOrdering();
            });
            toolbar.Add(sort);

            ItemCategory[] categories = (ItemCategory[])Enum.GetValues(typeof(ItemCategory));
            List<string> filters = new List<string>(categories.Length + 1) { "すべて" };
            foreach (ItemCategory category in categories) { filters.Add(ExpeditionItemDisplay.CategoryName(category)); }
            int selected = _filter.HasValue ? Array.IndexOf(categories, _filter.Value) + 1 : 0;
            DropdownField filter = new DropdownField("種類", filters, selected) { name = "inventory-filter" };
            filter.RegisterValueChangedCallback(_ =>
            {
                if (filter.index < 0) { return; }
                _filter = filter.index == 0 ? null : categories[filter.index - 1];
                ApplyOrdering();
            });
            toolbar.Add(filter);
        }

        /// <summary>並び順と絞り込みを一覧に反映する。並びが変わったときだけ要素を並べ直す。</summary>
        private void ApplyOrdering()
        {
            if (_list == null) { return; }
            _sorted.Clear();
            _sorted.AddRange(_rows.Values);
            _sorted.Sort(_compare);
            int visible = 0;
            bool isReordered = _sorted.Count != _shown.Count;
            for (int i = 0; i < _sorted.Count; i++)
            {
                Row row = _sorted[i];
                bool matches = InventoryOrdering.Matches(ToListItem(row), _filter);
                row.Element.style.display = matches ? DisplayStyle.Flex : DisplayStyle.None;
                if (matches) { visible++; }
                if (!isReordered && !ReferenceEquals(row, _shown[i])) { isReordered = true; }
            }
            if (isReordered)
            {
                _shown.Clear();
                foreach (Row row in _sorted)
                {
                    _list.Add(row.Element);
                    _shown.Add(row);
                }
            }
            _empty.text = _rows.Count == 0 ? "所持しているアイテムがありません" : "この種類のアイテムはありません";
            _empty.style.display = visible == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private int CompareRows(Row a, Row b) => InventoryOrdering.Compare(ToListItem(a), ToListItem(b), _sortOrder);

        private static InventoryListItem ToListItem(Row row)
            => new InventoryListItem(row.Key.category, row.Key.id, row.Name, row.Value.Count, IsFavorite(row.Key));

        private static bool IsFavorite((ItemCategory category, int id) key)
            => key.id != k_ShardRow && GameManager.InventoryFavorites != null && GameManager.InventoryFavorites.IsFavorite(key.category, key.id);

        private void ToggleFavorite(Row row)
        {
            InventoryFavorites favorites = GameManager.InventoryFavorites;
            if (favorites == null) { return; }
            favorites.SetFavorite(row.Key.category, row.Key.id, !favorites.IsFavorite(row.Key.category, row.Key.id));
            ShowFavorite(row);
            ApplyOrdering();
        }

        private static void ShowFavorite(Row row)
        {
            bool isFavorite = IsFavorite(row.Key);
            row.Favorite.text = isFavorite ? "★" : "☆";
            row.Favorite.tooltip = isFavorite ? "お気に入りから外す" : "お気に入りにする（先頭に並び、店で売れなくなる）";
        }

        private void MarkAssigned(ItemCategory category, int id)
        {
            if (id < 0) { return; }
            (ItemCategory category, int id) key = (category, id);
            _next.TryGetValue(key, out Stock stock);
            _next[key] = new Stock(stock.Count, true);
        }

        private Row AddRow(ItemCategory category, int id)
        {
            ConsumableDefinition consumable = category == ItemCategory.Consumable ? FindConsumable(id) : null;
            bool shards = id == k_ShardRow;
            string name = shards ? ExpeditionItemDisplay.k_BlessingShardName : null;
            if (!shards && _catalog != null && _catalog.TryGet(category, id, out ExpeditionItemPresentationCatalog3D.Entry item)) { name = item.DisplayName; }
            if (string.IsNullOrWhiteSpace(name))
            {
                name = category switch
                {
                    ItemCategory.Weapon => _loadout?.FindWeapon(id)?.DisplayName,
                    ItemCategory.Shield => _loadout?.FindShield(id)?.DisplayName,
                    ItemCategory.Core => _loadout?.FindCore(id)?.DisplayName,
                    ItemCategory.PlayerMagic => _loadout?.FindSpell(id)?.DisplayName,
                    ItemCategory.CompanionMagic => _loadout?.FindCooperation(id)?.DisplayName,
                    _ => consumable?.DisplayName,
                };
            }
            if (string.IsNullOrWhiteSpace(name)) { name = $"{ExpeditionItemDisplay.CategoryName(category)} #{id}"; }

            TemplateContainer instance = _rowTemplate.Instantiate();
            VisualElement row = instance.Q("inventory-row");
            row.name = shards ? "inventory-blessing-shards" : $"inventory-{category}-{id}";
            row.RegisterCallback<FocusEvent>(_ => _list.ScrollTo(row));
            row.Q<Label>("inventory-name").text = name;
            Label assignment = row.Q<Label>("inventory-assignment");
            assignment.text = category == ItemCategory.Consumable ? "ベルト登録中" : "装備中";
            Label count = row.Q<Label>("inventory-count");
            VisualElement presentation = row.Q("inventory-presentation");
            Label progress = null;
            if (shards) { progress = ExpeditionItemDisplay.BindShards(presentation); }
            else
            {
                string details = consumable != null ? ExpeditionItemDisplay.DescribeConsumable(consumable)
                    : ExpeditionEquipmentDescription.FromLoadout(_loadout, category, id);
                ExpeditionItemDisplay.Bind(presentation, _catalog, category, id, name, details);
            }
            _list.Add(instance);
            Row created = new Row
            {
                Element = instance, Key = (category, id), Name = name, Assignment = assignment, Count = count,
                IsConsumable = category == ItemCategory.Consumable, ShardProgress = progress,
            };
            if (shards) { return created; }
            created.Favorite = new Button(() => ToggleFavorite(created)) { name = $"inventory-favorite-{category}-{id}" };
            created.Favorite.AddToClassList("expedition-inventory-favorite");
            row.Add(created.Favorite);
            ShowFavorite(created);
            return created;
        }

        private ConsumableDefinition FindConsumable(int id)
        {
            if (_itemUse == null) { return null; }
            foreach (ConsumableDefinition definition in _itemUse.Items)
            {
                if (definition != null && definition.ItemId == id) { return definition; }
            }
            return null;
        }
    }
}
