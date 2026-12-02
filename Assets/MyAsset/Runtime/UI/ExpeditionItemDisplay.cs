using System;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>所持品の操作ボタンに添える、詳細または絵と解説の表示。</summary>
    public sealed class ExpeditionItemDisplay : VisualElement
    {
        private readonly Label _details;
        private readonly Image _icon;
        private readonly Label _fallback;
        private readonly Label _flavor;

        public ExpeditionItemDisplay(ExpeditionItemPresentationCatalog3D catalog, ItemCategory category,
            int itemId, string displayName, string details)
        {
            ExpeditionItemPresentationCatalog3D.Entry entry = null;
            if (catalog != null) { catalog.TryGet(category, itemId, out entry); }
            string categoryName = CategoryName(category);
            string itemName = string.IsNullOrWhiteSpace(entry?.DisplayName) ? displayName : entry.DisplayName;
            string identifier = $"{categoryName} #{itemId}";
            string description = string.IsNullOrWhiteSpace(itemName) ? identifier : $"{itemName}（{identifier}）";

            name = $"item-display-{category}-{itemId}";
            pickingMode = PickingMode.Ignore;
            style.flexDirection = FlexDirection.Row;
            style.alignItems = Align.Center;
            style.flexShrink = 0;
            style.paddingLeft = style.paddingRight = 5f;
            style.paddingBottom = 3f;

            _details = Caption("item-display-details", string.IsNullOrWhiteSpace(details) ? description : details);
            _icon = new Image
            {
                name = "item-display-icon", sprite = entry?.Icon, scaleMode = ScaleMode.ScaleToFit,
                pickingMode = PickingMode.Ignore, tooltip = itemName,
            };
            _icon.style.width = _icon.style.height = 40f;
            _icon.style.marginRight = 6f;
            _icon.style.flexShrink = 0;
            _fallback = Caption("item-display-fallback", categoryName);
            _fallback.style.flexGrow = 0;
            _fallback.style.marginRight = 6f;
            _flavor = Caption("item-display-flavor", string.IsNullOrWhiteSpace(entry?.FlavorText) ? description : entry.FlavorText);

            Add(_details);
            Add(_icon);
            Add(_fallback);
            Add(_flavor);
            ObserveMode(this, Refresh);
        }

        public static Button CreateModeButton()
        {
            Button button = new Button(() =>
            {
                ExpeditionItemDisplaySettings.Mode = ExpeditionItemDisplaySettings.Mode == ExpeditionItemDisplayMode.Details
                    ? ExpeditionItemDisplayMode.IconAndFlavor : ExpeditionItemDisplayMode.Details;
            }) { name = "item-display-mode", tooltip = "アイテムの表示を切り替える" };
            ObserveMode(button, mode => button.text = mode == ExpeditionItemDisplayMode.Details
                ? "アイテム表示：詳細" : "アイテム表示：アイコン＋フレーバー");
            return button;
        }

        public static string DescribeConsumable(ConsumableDefinition item)
        {
            if (item == null) { return string.Empty; }
            string effect = item.UseAction is AttackInfo ? "攻撃威力" : item.UseAction != null ? "HP回復" : "基礎値";
            string power = $"{effect} {item.BasePower}";
            if (item.StatScale > 0f) { power += $" ＋ {StatName(item.ScalingStat)} × {item.StatScale:0.##}"; }
            string cost = item.ConsumeOnUse ? "消費 1個" : "繰り返し使用可";
            if (item.MpCost > 0) { cost += $"・MP {item.MpCost}"; }
            return $"{power}　{cost}";
        }

        private void Refresh(ExpeditionItemDisplayMode mode)
        {
            bool showFlavor = mode == ExpeditionItemDisplayMode.IconAndFlavor;
            _details.style.display = showFlavor ? DisplayStyle.None : DisplayStyle.Flex;
            _icon.style.display = showFlavor && _icon.sprite != null ? DisplayStyle.Flex : DisplayStyle.None;
            _fallback.style.display = showFlavor && _icon.sprite == null ? DisplayStyle.Flex : DisplayStyle.None;
            _flavor.style.display = showFlavor ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static Label Caption(string name, string text)
        {
            Label label = new Label(text) { name = name, pickingMode = PickingMode.Ignore };
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.flexGrow = label.style.flexShrink = 1f;
            label.style.minWidth = 0f;
            return label;
        }

        private static void ObserveMode(VisualElement view, Action<ExpeditionItemDisplayMode> refresh)
        {
            refresh(ExpeditionItemDisplaySettings.Mode);
            view.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                ExpeditionItemDisplaySettings.Changed += refresh;
                refresh(ExpeditionItemDisplaySettings.Mode);
            });
            view.RegisterCallback<DetachFromPanelEvent>(_ => ExpeditionItemDisplaySettings.Changed -= refresh);
        }

        private static string CategoryName(ItemCategory category) => category switch
        {
            ItemCategory.Weapon => "武器", ItemCategory.Shield => "盾", ItemCategory.Core => "コア",
            ItemCategory.Consumable => "消耗品", ItemCategory.PlayerMagic => "騎士の魔法",
            ItemCategory.CompanionMagic => "連携", ItemCategory.Material => "素材",
            ItemCategory.KeyItem => "貴重品", ItemCategory.Flavor => "収集品", _ => "アイテム",
        };

        private static string StatName(StatType stat) => stat switch
        {
            StatType.Str => "筋力", StatType.Dex => "技量", StatType.Intel => "知力",
            StatType.Vit => "生命力", StatType.Mnd => "精神力", StatType.End => "持久力", _ => stat.ToString(),
        };
    }
}
