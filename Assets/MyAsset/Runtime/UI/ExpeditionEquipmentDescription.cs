using Game.Core;

namespace Game.Runtime
{
    internal static class ExpeditionEquipmentDescription
    {
        internal static string FromLoadout(PlayerCombatLoadout3D loadout, ItemCategory category, int itemId)
        {
            if (loadout == null) { return null; }
            return category switch
            {
                ItemCategory.Weapon => Describe(loadout.FindWeapon(itemId), loadout),
                ItemCategory.Shield => Describe(loadout.FindShield(itemId)),
                ItemCategory.Core => Describe(loadout.FindCore(itemId)),
                ItemCategory.PlayerMagic => Describe(loadout.FindSpell(itemId)),
                ItemCategory.CompanionMagic => Describe(loadout.FindCooperation(itemId)),
                _ => null,
            };
        }

        internal static string DescribeTechnique(AttackInfo technique)
        {
            if (technique == null) { return "現在の固有技　なし"; }
            string detail = $"現在の固有技　{technique.attackName}　消費MP {technique.mpCost}　消費スタミナ {technique.staminaCost:0.##}"
                + (technique.chargeTimeMin > 0f ? "　溜め可" : string.Empty);
            if (technique.transitions == null) { return detail; }
            foreach (ActionTransitionDefinition transition in technique.transitions)
            {
                if (!transition.onCompletion || transition.signalId != 0 || transition.next is not AttackInfo next || next == null) { continue; }
                if (transition.trigger == ActionSignalKind.LightAttackInput) { detail += $"　弱派生 {next.attackName}"; }
                if (transition.trigger == ActionSignalKind.HeavyAttackInput) { detail += $"　強派生 {next.attackName}"; }
            }
            return detail;
        }

        // 店と戦闘準備が、同じ装備・技の定義から性能を表示する。
        internal static string Describe(object option, PlayerCombatLoadout3D loadout = null) => option switch
        {
            PlayerCombatLoadout3D.WeaponOption weapon when weapon.Equipment != null =>
                DescribeWeapon(weapon, loadout),
            PlayerCombatLoadout3D.ShieldOption shield when shield.Equipment != null =>
                $"重量 {shield.Equipment.Weight}　防御補正 {shield.Equipment.StatModifiers.defenseBonus.Total:+0;-0;0}"
                + (shield.Equipment.PreferWeaponTechnique ? "　武器技を優先"
                    : shield.Technique != null ? $"　盾技 {shield.Technique.attackName}" : string.Empty),
            PlayerCombatLoadout3D.CoreOption core when core.Equipment != null =>
                $"重量 {core.Equipment.Weight}　攻撃補正 {core.Equipment.StatModifiers.attackBonus.Total:+0;-0;0}　最大MP {core.Equipment.StatModifiers.bonusMp:+0;-0;0}",
            PlayerCombatLoadout3D.SpellOption spell when spell.Attack != null =>
                $"消費MP {spell.Attack.mpCost}　消費スタミナ {spell.Attack.staminaCost:0.##}",
            PlayerCombatLoadout3D.CooperationOption cooperation => DescribeCooperation(cooperation),
            _ => null,
        };

        private static string DescribeWeapon(PlayerCombatLoadout3D.WeaponOption weapon, PlayerCombatLoadout3D loadout)
        {
            EquipmentDefinition core = loadout != null && loadout.OwnsCore(loadout.CurrentCoreId)
                ? loadout.FindCore(loadout.CurrentCoreId).Equipment : null;
            AttackInfo light = weapon.ResolveLight(core);
            return $"重量 {weapon.Equipment.Weight}　武器攻撃補正 {weapon.Equipment.StatModifiers.attackBonus.Total:+0;-0;0}"
                + (light != null ? $"　消費スタミナ {light.staminaCost:0.##}" : string.Empty);
        }

        private static string DescribeCooperation(PlayerCombatLoadout3D.CooperationOption option)
        {
            var effect = option.GetEffect();
            return effect.Kind switch
            {
                PlayerCombatLoadout3D.CooperationEffectKind.Warp => "騎士をシスターのそばか、ロックオンした敵の背後へ移す。",
                PlayerCombatLoadout3D.CooperationEffectKind.ReflectionShield =>
                    $"飛来する弾を反射する。効果時間 {effect.ShieldDuration:0.##} 秒　半径 {effect.ShieldRadius:0.##} m",
                _ => $"騎士に支援効果を付与する。効果時間 {effect.Status.duration:0.##} 秒",
            };
        }
    }
}
