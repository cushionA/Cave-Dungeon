using Game.Core;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public sealed partial class ExpeditionLoadoutPanel3D
    {
        private void BindComparison(Button button, ItemCategory category, int id, int equipped, string title,
            string description, bool initial)
        {
            VisualElement stats = null;
            VisualElement art = null;
            Label heading = null;
            string comparison = null;
            void Preview()
            {
                if (_preview == null || stats?.parent == _previewDetail) { return; }
                if (stats == null)
                {
                    stats = new VisualElement { pickingMode = PickingMode.Ignore };
                    comparison = BuildComparison(stats, category, id, equipped, title);
                    stats.Add(new ExpeditionItemDisplay(itemPresentation, category, id, title, description, showArtwork: false));
                    art = ExpeditionItemDisplay.Artwork(itemPresentation, category, id);
                    heading = new Label(title) { pickingMode = PickingMode.Ignore };
                    heading.AddToClassList("prep-heading");
                }
                _preview.style.display = DisplayStyle.Flex;
                _preview.scrollOffset = UnityEngine.Vector2.zero;
                _previewHeader.Clear();
                _previewHeader.Add(art);
                _previewHeader.Add(heading);
                _comparison.text = comparison;
                _previewDetail.Clear();
                _previewDetail.Add(stats);
            }
            button.RegisterCallback<FocusEvent>(_ => Preview());
            button.RegisterCallback<PointerEnterEvent>(_ => Preview());
            if (initial) { Preview(); }
        }

        private string BuildComparison(VisualElement stats, ItemCategory category, int id, int equipped, string title)
        {
            EquipmentDefinition Gear(int key) => key < 0 ? null : category switch
            {
                ItemCategory.Weapon => loadout.FindWeapon(key)?.Equipment,
                ItemCategory.Shield => loadout.FindShield(key)?.Equipment,
                ItemCategory.Core => loadout.FindCore(key)?.Equipment,
                _ => null
            };
            EquipmentDefinition after = Gear(id);
            if (after == null) { return id == equipped ? "装備中" : "交換候補"; }
            EquipmentDefinition before = Gear(equipped);
            EquipmentStatModifiers a = before != null ? before.StatModifiers : default;
            EquipmentStatModifiers b = after.StatModifiers;
            string oldName = category switch
            {
                ItemCategory.Weapon => WeaponName(equipped),
                ItemCategory.Shield => loadout.FindShield(equipped)?.DisplayName,
                _ => loadout.FindCore(equipped)?.DisplayName
            };
            Difference("重量", before != null ? before.Weight : 0, after.Weight);
            Difference("攻撃補正", a.attackBonus.Total, b.attackBonus.Total);
            Difference("防御補正", a.defenseBonus.Total, b.defenseBonus.Total);
            Bonus("最大HP補正", a.bonusHp, b.bonusHp);
            Bonus("最大MP補正", a.bonusMp, b.bonusMp);
            Bonus("スタミナ補正", a.bonusStamina, b.bonusStamina);
            Bonus("アーマー補正", a.bonusArmor, b.bonusArmor);
            if (a.overridesGuard || b.overridesGuard)
            {
                string oldGuard = Guard(a);
                string newGuard = Guard(b);
                Stat("受け値", oldGuard == newGuard ? newGuard : $"{oldGuard} → {newGuard}", oldGuard != newGuard);
            }
            return id == equipped ? "装備中" : $"{oldName ?? "空き"}　→　{title}";

            static string Guard(EquipmentStatModifiers values) => values.overridesGuard
                ? $"{values.guardStats.guardStrength * 100:0}%" : "素体";

            // 重量と攻防は固定。追加補正は外した時に失う効果も残す。
            void Bonus(string label, float from, float to)
            {
                if (from != 0 || to != 0) { Difference(label, from, to); }
            }

            void Difference(string label, float from, float to) => Stat(label, from == to
                ? $"{to:0.##}" : $"{from:0.##} → {to:0.##} （{to-from:+0.##;-0.##;0}）", from != to);

            void Stat(string label, string value, bool changed)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("gear-stat");
                row.EnableInClassList("gear-stat-changed", changed);
                row.Add(new Label(label) { pickingMode = PickingMode.Ignore });
                row.Add(new Label(value) { pickingMode = PickingMode.Ignore });
                stats.Add(row);
            }
        }
    }
}
