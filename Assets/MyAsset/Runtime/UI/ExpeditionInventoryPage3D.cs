using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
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
            internal VisualElement Selector;
            internal Button Favorite;
            internal Label Count;
            internal Label Assignment;
            internal Label ShardProgress;
            internal string ShardDetail;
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
        private VisualElement _details;
        private Button _back;
        private DropdownField _category;
        private readonly Button[] _tabs = new Button[4];
        private int _group;
        private Row _selection;
        private bool _reading;
        private bool _changingGroup;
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
            _list.contentContainer.AddToClassList("inventory-grid");
            ExpeditionItemDisplay.BindModeButton(_page.Q<Button>("item-display-mode"));
            _details = _page.Q("inventory-details");
            _back = _page.Q<Button>("inventory-detail-close");
            _back.clicked += () => Back();
            VisualElement groups = _page.Q("inventory-groups");
            AddGroup(0, "all", "すべて");
            AddGroup(1, "consumables", "消耗品");
            AddGroup(2, "equipment", "装備品");
            AddGroup(3, "key", "大事なもの");
            void AddGroup(int index, string id, string title)
            {
                Button tab = new Button(() => SelectGroup(index)) { name = "inventory-tab-" + id, text = title };
                tab.AddToClassList("expedition-menu-button");
                tab.EnableInClassList("expedition-menu-tab--selected", index == _group);
                groups.Add(tab);
                _tabs[index] = tab;
            }
            BuildOrderingControls(_page.Q("inventory-toolbar"));
            Refresh();
            container.Add(_page);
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
            _details = null;
            _back = null;
            _category = null;
            _selection = null;
            _reading = false;
            Array.Clear(_tabs, 0, _tabs.Length);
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
            bool hasChanges = _removed.Count > 0 || _sorted.Count == 0;
            foreach ((ItemCategory category, int id) key in _removed)
            {
                _rows[key].Element.RemoveFromHierarchy();
                _rows.Remove(key);
            }
            foreach (KeyValuePair<(ItemCategory category, int id), Stock> item in _next)
            {
                if (!_rows.TryGetValue(item.Key, out Row row))
                {
                    hasChanges = true;
                    row = AddRow(item.Key.category, item.Key.id);
                    _rows.Add(item.Key, row);
                }
                bool hasStockChange = !row.Value.Equals(item.Value);
                if (hasStockChange) { row.SetStock(item.Value); hasChanges = true; }
                if (row.ShardProgress != null && (hasStockChange || row.ShardLevel != growth.Level))
                {
                    hasChanges = true;
                    row.ShardLevel = growth.Level;
                    string next = growth.PendingLevel > growth.Level ? $"　{ExpeditionItemDisplay.Forgiveness(growth)}" : "";
                    string progress = ExpeditionItemDisplay.ShardProgress(growth);
                    row.ShardDetail = $"加護 Lv.{growth.Level}　{progress}{next}";
                    row.ShardProgress.text = growth.NextRequiredDefeats == 0 ? "加護最大"
                        : next.Length == 0 ? progress : ExpeditionItemDisplay.Forgiveness(growth);
                }
            }
            if (hasChanges) { ApplyOrdering(); }
        }

        private void SelectGroup(int index)
        {
            _changingGroup = true;
            _category.index = 0;
            _changingGroup = false;
            _filter = null;
            SetGroup(index);
        }

        private void SetGroup(int index)
        {
            _group = index;
            for (int i = 0; i < _tabs.Length; i++) { _tabs[i].EnableInClassList("expedition-menu-tab--selected", i == index); }
            _list.scrollOffset = Vector2.zero;
            _reading = false;
            _selection?.Selector.RemoveFromClassList("inventory-selected");
            _selection = null;
            ApplyOrdering();
        }

        internal bool Back()
        {
            if (_reading)
            {
                _reading = false;
                _back.style.display = DisplayStyle.None;
                _selection?.Selector.Focus();
                return true;
            }
            if (_group == 0 && !_filter.HasValue) { return false; }
            SelectGroup(0);
            _tabs[0].Focus();
            return true;
        }

        private bool Matches(Row row) => _group switch
        {
            1 => row.IsConsumable,
            2 => row.Key.category is ItemCategory.Weapon or ItemCategory.Core or ItemCategory.Shield,
            3 => row.Key.category == ItemCategory.KeyItem,
            _ => InventoryOrdering.Matches(ToListItem(row), _filter)
        };

        private void ShowDetails(Row row, bool read)
        {
            _selection?.Selector.RemoveFromClassList("inventory-selected");
            _selection = row;
            _reading = read && row != null;
            _back.style.display = _reading ? DisplayStyle.Flex : DisplayStyle.None;
            _details.Clear();
            if (row == null) { return; }
            row.Selector.AddToClassList("inventory-selected");
            Label title = new Label(row.Name) { name = "inventory-detail-name" };
            title.AddToClassList("prep-heading");
            _details.Add(title);
            _details.Add(new Label($"{ExpeditionItemDisplay.CategoryName(row.Key.category)}　{row.Count.text}　"
                + (row.Value.Assigned ? row.Assignment.text : string.Empty)));
            if (row.ShardProgress != null)
            {
                _details.Add(new Label(row.ShardDetail));
                _details.Add(new Label(ExpeditionItemDisplay.k_ShardDescription) { name = "item-display-flavor" });
            }
            else { AddDescription(row); }
            if (_reading)
            {
                // 非表示だったボタンはレイアウトが確定してからフォーカスできる。
                _back.schedule.Execute(() =>
                {
                    if (_reading && _selection == row && _back?.panel != null) { _back.Focus(); }
                });
            }
        }

        private void AddDescription(Row row)
        {
            ConsumableDefinition consumable = row.IsConsumable ? FindConsumable(row.Key.id) : null;
            string details = consumable != null ? ExpeditionItemDisplay.DescribeConsumable(consumable)
                : ExpeditionEquipmentDescription.FromLoadout(_loadout, row.Key.category, row.Key.id);
            _details.Add(new ExpeditionItemDisplay(_catalog, row.Key.category, row.Key.id, row.Name, details));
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
            _category = filter;
            filter.RegisterValueChangedCallback(_ =>
            {
                if (_changingGroup || filter.index < 0) { return; }
                _filter = filter.index == 0 ? null : categories[filter.index - 1];
                SetGroup(0);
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
            Row first = null;
            bool canKeep = false;
            bool isReordered = _sorted.Count != _shown.Count;
            for (int i = 0; i < _sorted.Count; i++)
            {
                Row row = _sorted[i];
                bool isMatch = Matches(row);
                row.Element.style.display = isMatch ? DisplayStyle.Flex : DisplayStyle.None;
                if (isMatch) { first ??= row; canKeep |= row == _selection; }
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
            ShowDetails(canKeep ? _selection : first, canKeep && _reading);
            _empty.style.display = first == null ? DisplayStyle.Flex : DisplayStyle.None;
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
                    ItemCategory.Consumable => FindConsumable(id)?.DisplayName,
                    _ => null,
                };
            }
            if (string.IsNullOrWhiteSpace(name)) { name = $"{ExpeditionItemDisplay.CategoryName(category)} #{id}"; }

            TemplateContainer instance = _rowTemplate.Instantiate();
            instance.AddToClassList("inventory-cell");
            VisualElement row = instance.Q("inventory-row");
            row.name = shards ? "inventory-blessing-shards" : $"inventory-{category}-{id}";
            row.tooltip = name;
            row.Insert(0, ExpeditionItemDisplay.Artwork(_catalog, category, id, shards ? "◆" : null));
            row.Q<Label>("inventory-name").text = name;
            Label assignment = row.Q<Label>("inventory-assignment");
            assignment.text = category == ItemCategory.Consumable ? "ベルト登録中" : "装備中";
            Label count = row.Q<Label>("inventory-count");
            Row created = new Row
            {
                Element = instance, Key = (category, id), Name = name, Selector = row, Assignment = assignment, Count = count,
                IsConsumable = category == ItemCategory.Consumable,
            };
            row.RegisterCallback<FocusEvent>(_ =>
            {
                _list.ScrollTo(row);
                if (_selection != created || _reading) { ShowDetails(created, false); }
            });
            row.RegisterCallback<NavigationSubmitEvent>(evt =>
            {
                if (evt.target != row) { return; }
                evt.StopPropagation();
                ShowDetails(created, true);
            });
            row.RegisterCallback<ClickEvent>(evt =>
            {
                if (evt.target != created.Favorite) { ShowDetails(created, true); }
            });
            if (shards)
            {
                created.ShardProgress = new Label { name = "inventory-shard-progress", pickingMode = PickingMode.Ignore };
                row.Add(created.ShardProgress);
                return created;
            }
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
