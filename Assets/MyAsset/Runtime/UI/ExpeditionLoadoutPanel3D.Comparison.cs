using Game.Core;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public sealed partial class ExpeditionLoadoutPanel3D
    {
        private void BindComparison(Button button, ItemCategory category, int id, int equipped, string title, bool initial)
        {
            EquipmentDefinition Gear(int key) => key < 0 ? null : category switch
            {
                ItemCategory.Weapon => loadout.FindWeapon(key)?.Equipment,
                ItemCategory.Shield => loadout.FindShield(key)?.Equipment,
                ItemCategory.Core => loadout.FindCore(key)?.Equipment,
                _ => null
            };
            EquipmentDefinition after = Gear(id);
            if (after == null) { return; }
            EquipmentDefinition before = Gear(equipped);
            EquipmentStatModifiers a = before != null ? before.StatModifiers : default;
            EquipmentStatModifiers b = after.StatModifiers;
            string oldName = category switch
            {
                ItemCategory.Weapon => WeaponName(equipped),
                ItemCategory.Shield => loadout.FindShield(equipped)?.DisplayName,
                _ => loadout.FindCore(equipped)?.DisplayName
            };
            string comparison = (id == equipped ? $"装備中　{title}" : $"{oldName ?? "空き"}　→　{title}")
                + "\n\n" + Difference("重量", before != null ? before.Weight : 0, after.Weight)
                + Difference("攻撃補正", a.attackBonus.Total, b.attackBonus.Total)
                + Difference("防御補正", a.defenseBonus.Total, b.defenseBonus.Total)
                + Difference("最大HP補正", a.bonusHp, b.bonusHp)
                + Difference("最大MP補正", a.bonusMp, b.bonusMp)
                + Difference("スタミナ補正", a.bonusStamina, b.bonusStamina)
                + Difference("アーマー補正", a.bonusArmor, b.bonusArmor);
            if (a.overridesGuard || b.overridesGuard)
            {
                comparison += $"\n受け値　{Guard(a)} → {Guard(b)}";
            }

            static string Guard(EquipmentStatModifiers stats) => stats.overridesGuard
                ? $"{stats.guardStats.guardStrength * 100:0}%" : "素体";

            void Preview()
            {
                _comparison.style.display = DisplayStyle.Flex;
                _comparison.text = comparison;
            }
            button.RegisterCallback<FocusEvent>(_ => Preview());
            button.RegisterCallback<PointerEnterEvent>(_ => Preview());
            if (initial) { Preview(); }

            static string Difference(string label, float from, float to) => from == to
                ? $"{label}　{to:0.##}\n" : $"{label}　{from:0.##} → {to:0.##} （{to-from:+0.##;-0.##;0}）\n";
        }
    }
}
