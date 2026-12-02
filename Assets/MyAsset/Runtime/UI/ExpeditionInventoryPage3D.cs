using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    internal sealed class ExpeditionInventoryPage3D
    {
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
            internal Label Count;
            internal Label Assignment;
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
        private PlayerCombatLoadout3D _loadout;
        private PlayerItemUse3D _itemUse;
        private ExpeditionItemPresentationCatalog3D _catalog;
        private VisualTreeAsset _rowTemplate;
        private VisualElement _page;
        private ScrollView _list;
        private Label _empty;
        private IVisualElementScheduledItem _poll;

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
        }

        private void Refresh()
        {
            _next.Clear();
            InventoryManager inventory = GameManager.Inventory;
            for (int i = 0; inventory != null && i < inventory.ItemCount; i++)
            {
                ItemEntry entry = inventory.GetEntry(i);
                if (entry.count <= 0 || entry.itemId < 0) { continue; }
                var key = (entry.category, entry.itemId);
                _next.TryGetValue(key, out Stock previous);
                _next[key] = new Stock(previous.Count + entry.count, false);
            }
            if (_loadout != null)
            {
                for (int i = 0; i < _loadout.WeaponSlotCount; i++) { MarkAssigned(ItemCategory.Weapon, _loadout.GetWeaponId(i)); }
                for (int i = 0; i < _loadout.SpellSlotCount; i++) { MarkAssigned(ItemCategory.PlayerMagic, _loadout.GetSpellId(i)); }
                MarkAssigned(ItemCategory.Core, _loadout.CurrentCoreId);
                MarkAssigned(ItemCategory.Shield, _loadout.CurrentShieldId);
                MarkAssigned(ItemCategory.CompanionMagic, _loadout.CurrentCooperationId);
            }

            ConsumableBelt belt = GameManager.ConsumableBelt;
            for (int i = 0; belt != null && i < belt.SlotCount; i++) { MarkAssigned(ItemCategory.Consumable, belt.GetItemId(i)); }
            _removed.Clear();
            foreach (var row in _rows)
            {
                if (!_next.ContainsKey(row.Key)) { _removed.Add(row.Key); }
            }
            foreach (var key in _removed)
            {
                _rows[key].Element.RemoveFromHierarchy();
                _rows.Remove(key);
            }
            foreach (var item in _next)
            {
                if (!_rows.TryGetValue(item.Key, out Row row))
                {
                    row = AddRow(item.Key.category, item.Key.id);
                    _rows.Add(item.Key, row);
                }
                if (!row.Value.Equals(item.Value)) { row.SetStock(item.Value); }
            }
            _empty.style.display = _rows.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void MarkAssigned(ItemCategory category, int id)
        {
            if (id < 0) { return; }
            var key = (category, id);
            _next.TryGetValue(key, out Stock stock);
            _next[key] = new Stock(stock.Count, true);
        }

        private Row AddRow(ItemCategory category, int id)
        {
            ConsumableDefinition consumable = category == ItemCategory.Consumable ? FindConsumable(id) : null;
            string name = null;
            if (_catalog != null && _catalog.TryGet(category, id, out var item)) { name = item.DisplayName; }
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
            row.name = $"inventory-{category}-{id}";
            row.RegisterCallback<FocusEvent>(_ => _list.ScrollTo(row));
            row.Q<Label>("inventory-name").text = name;
            Label assignment = row.Q<Label>("inventory-assignment");
            assignment.text = category == ItemCategory.Consumable ? "ベルト登録中" : "装備中";
            Label count = row.Q<Label>("inventory-count");
            string details = consumable != null ? ExpeditionItemDisplay.DescribeConsumable(consumable)
                : ExpeditionEquipmentDescription.FromLoadout(_loadout, category, id);
            ExpeditionItemDisplay.Bind(row.Q("inventory-presentation"), _catalog, category, id, name, details);
            _list.Add(instance);
            return new Row { Element = instance, Assignment = assignment, Count = count, IsConsumable = category == ItemCategory.Consumable };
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
