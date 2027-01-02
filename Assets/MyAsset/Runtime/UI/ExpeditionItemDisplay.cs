using System;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>所持品の操作ボタンに添える、詳細または絵と解説の表示。</summary>
    public sealed class ExpeditionItemDisplay : VisualElement
    {
        internal const string k_ShardDescription = "強敵から得た貴重品。祭壇で許しを得ても減らない。";
        internal const string k_BlessingShardName = "加護の欠片";

        internal static string ShardProgress(SisterProgression growth)
        {
            int count = growth.ShardCount;
            int next = growth.NextRequiredDefeats;
            if (next == 0) { return $"{count}個　加護最大"; }
            if (growth.PendingLevel > growth.Level) { return $"{count}個"; }
            return $"{count}/{next}　あと{next - count}個";
        }

        internal static string Forgiveness(SisterProgression growth) => growth.PendingLevel > growth.Level
            ? $"許しを得る → Lv.{growth.PendingLevel}" : "許しを得る";

        public ExpeditionItemDisplay(ExpeditionItemPresentationCatalog3D catalog, ItemCategory category,
            int itemId, string displayName, string details, bool showArtwork = true)
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("expedition-item-display");
            Add(Caption("item-display-details"));
            Image icon = new Image { name = "item-display-icon", pickingMode = PickingMode.Ignore };
            icon.AddToClassList("expedition-item-icon");
            Add(icon);
            Label fallback = Caption("item-display-fallback");
            fallback.AddToClassList("expedition-item-fallback");
            Add(fallback);
            Add(Caption("item-display-flavor"));
            Bind(this, catalog, category, itemId, displayName, details, showArtwork);
        }

        internal static void Bind(VisualElement card, ExpeditionItemPresentationCatalog3D catalog, ItemCategory category,
            int itemId, string displayName, string details, bool showArtwork = true)
        {
            ExpeditionItemPresentationCatalog3D.Entry entry = null;
            if (catalog != null) { catalog.TryGet(category, itemId, out entry); }
            string categoryName = CategoryName(category);
            string itemName = string.IsNullOrWhiteSpace(entry?.DisplayName) ? displayName : entry.DisplayName;
            string identifier = $"{categoryName} #{itemId}";
            string description = string.IsNullOrWhiteSpace(itemName) ? identifier : $"{itemName}（{identifier}）";
            card.name = $"item-display-{category}-{itemId}";
            Label numbers = card.Q<Label>("item-display-details");
            Image icon = card.Q<Image>("item-display-icon");
            Label fallback = card.Q<Label>("item-display-fallback");
            Label flavor = card.Q<Label>("item-display-flavor");
            numbers.text = string.IsNullOrWhiteSpace(details) ? description : details;
            icon.sprite = entry?.Icon;
            icon.scaleMode = ScaleMode.ScaleToFit;
            icon.tooltip = itemName;
            fallback.text = categoryName;
            flavor.text = string.IsNullOrWhiteSpace(entry?.FlavorText) ? description : entry.FlavorText;
            ObserveMode(card, mode =>
            {
                bool showFlavor = mode == ExpeditionItemDisplayMode.IconAndFlavor;
                numbers.style.display = showFlavor ? DisplayStyle.None : DisplayStyle.Flex;
                icon.style.display = showFlavor && showArtwork && icon.sprite != null ? DisplayStyle.Flex : DisplayStyle.None;
                fallback.style.display = showFlavor && showArtwork && icon.sprite == null ? DisplayStyle.Flex : DisplayStyle.None;
                flavor.style.display = showFlavor ? DisplayStyle.Flex : DisplayStyle.None;
            });
        }

        // 一覧と装備枠の絵は、詳細欄の表示設定を切り替えても残す。
        internal static VisualElement Artwork(ExpeditionItemPresentationCatalog3D catalog, ItemCategory category,
            int id, string fallback = null)
        {
            VisualElement art;
            if (catalog != null && catalog.TryGet(category, id, out var entry) && entry.Icon != null)
            {
                art = new Image { sprite = entry.Icon, scaleMode = ScaleMode.ScaleToFit };
            }
            else
            {
                art = new Label(fallback ?? CategoryName(category));
                art.AddToClassList("item-symbol");
            }
            art.pickingMode = PickingMode.Ignore;
            art.AddToClassList("item-art");
            return art;
        }

        internal static void BindModeButton(Button button)
        {
            button.clicked += () =>
            {
                ExpeditionItemDisplaySettings.Mode = ExpeditionItemDisplaySettings.Mode == ExpeditionItemDisplayMode.Details
                    ? ExpeditionItemDisplayMode.IconAndFlavor : ExpeditionItemDisplayMode.Details;
            };
            ObserveMode(button, mode => button.text = mode == ExpeditionItemDisplayMode.Details
                ? "アイテム表示：詳細" : "アイテム表示：アイコン＋フレーバー");
        }

        public static string DescribeConsumable(ConsumableDefinition item)
        {
            if (item == null) { return string.Empty; }
            string effect = item.RestoreCompanionReserve ? "シスターの予備MP回復"
                : item.UseAction is AttackInfo ? "攻撃威力" : item.UseAction != null ? "HP回復" : "基礎値";
            string power = $"{effect} {item.BasePower}";
            if (item.StatScale > 0f) { power += $" ＋ {StatName(item.ScalingStat)} × {item.StatScale:0.##}"; }
            string cost = item.ConsumeOnUse ? "消費 1個" : "繰り返し使用可";
            if (item.MpCost > 0) { cost += $"・MP {item.MpCost}"; }
            return $"{power}　{cost}";
        }

        private static Label Caption(string name)
        {
            Label label = new Label { name = name, pickingMode = PickingMode.Ignore };
            label.AddToClassList("expedition-item-caption");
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

        internal static string CategoryName(ItemCategory category) => category switch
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
