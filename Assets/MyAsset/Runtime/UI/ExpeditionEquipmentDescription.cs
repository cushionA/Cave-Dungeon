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
                ItemCategory.Core => Describe(loadout.FindCore(itemId), loadout),
                ItemCategory.PlayerMagic => Describe(loadout.FindSpell(itemId), loadout),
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
                else if (transition.trigger == ActionSignalKind.HeavyAttackInput) { detail += $"　強派生 {next.attackName}"; }
                else { continue; }
                if (next.mpCost > 0) { detail += $" MP {next.mpCost}"; }
                if (next.staminaCost > 0f) { detail += $" ST {next.staminaCost:0.##}"; }
            }
            return detail;
        }

        // 店と戦闘準備が、同じ装備・技の定義から性能を表示する。
        internal static string Describe(object option, PlayerCombatLoadout3D loadout = null) => option switch
        {
            PlayerCombatLoadout3D.WeaponOption weapon when weapon.Equipment != null =>
                DescribeWeapon(weapon, loadout),
            PlayerCombatLoadout3D.ShieldOption shield when shield.Equipment != null =>
                DescribeShield(shield),
            PlayerCombatLoadout3D.CoreOption core when core.Equipment != null =>
                DescribeCore(core.Equipment, loadout),
            PlayerCombatLoadout3D.SpellOption spell when spell.Attack != null =>
                DescribeSpell(spell.Attack, loadout),
            PlayerCombatLoadout3D.CooperationOption cooperation => DescribeCooperation(cooperation),
            _ => null,
        };

        private static string DescribeWeapon(PlayerCombatLoadout3D.WeaponOption weapon, PlayerCombatLoadout3D loadout)
        {
            EquipmentDefinition core = loadout != null && loadout.OwnsCore(loadout.CurrentCoreId)
                ? loadout.FindCore(loadout.CurrentCoreId).Equipment : null;
            GripMode grip = loadout != null && weapon.ItemId == loadout.CurrentWeaponId
                ? loadout.CurrentGrip : GripMode.OneHanded;
            AttackInfo light = weapon.ResolveLight(core, grip);
            EquipmentStatModifiers stats = weapon.Equipment.StatModifiers;
            return $"重量 {weapon.Equipment.Weight}　武器攻撃補正 {stats.attackBonus.Total:+0;-0;0}"
                + Scaling(stats.strengthScaling, stats.dexterityScaling, stats.intelligenceScaling)
                + (stats.strengthScaling != 0f ? "（両手持ちは筋力1.5倍）" : string.Empty)
                + (light != null && light != weapon.ResolveLight(null) ? $"　初段 {light.attackName}" : string.Empty)
                + (light != null ? $"　消費スタミナ {light.staminaCost:0.##}" : string.Empty)
                + (stats.overridesGuard ? $"　両手ガード　{DescribeGuard(stats.guardStats)}" : string.Empty)
                + DescribeMoves(weapon.Equipment.ResolveWeaponActions(core, grip))
                + DescribeTwoHandedMoves(weapon.Equipment, core);
        }

        private static string DescribeMoves(WeaponActions moves)
        {
            string text = moves.heavy != null ? $"　強攻撃 {moves.heavy.attackName}" : string.Empty;
            if (moves.heavy?.companionProjectile != null)
            {
                text += $"　溜め追加 {moves.heavy.companionProjectile.attackName}（MP {moves.heavy.projectileExtraMp}）";
            }
            if (moves.stanceLight != null) { text += $"　構え＋弱 {moves.stanceLight.attackName}（MP {moves.stanceLight.mpCost}）"; }
            if (moves.stanceHeavy != null) { text += $"　構え＋強 {moves.stanceHeavy.attackName}（MP {moves.stanceHeavy.mpCost}）"; }
            return text;
        }

        private static string DescribeTwoHandedMoves(EquipmentDefinition weapon, EquipmentDefinition core, bool coreOnly = false)
        {
            WeaponActions single = weapon.ResolveWeaponActions(core);
            WeaponActions both = weapon.ResolveWeaponActions(core, GripMode.TwoHanded);
            WeaponActions baseline = coreOnly ? weapon.ResolveWeaponActions(null, GripMode.TwoHanded) : default;
            string changes = string.Empty;
            if (both.lightCombo != null && both.lightCombo != single.lightCombo && both.lightCombo != baseline.lightCombo)
            {
                if (both.lightCombo.Length != (single.lightCombo?.Length ?? 0))
                {
                    changes += $"　弱連撃 {both.lightCombo.Length}段";
                }
                for (int i = 0; i < both.lightCombo.Length; i++)
                {
                    AttackInfo swing = both.lightCombo[i];
                    if (swing == null || (single.lightCombo != null && i < single.lightCombo.Length && single.lightCombo[i] == swing)) { continue; }
                    changes += $"　弱{i + 1} {swing.attackName} ST {swing.staminaCost:0.##}";
                }
            }
            if (!weapon.IsCatalyst && both.heavy != null && both.heavy != single.heavy && both.heavy != baseline.heavy)
            {
                AttackInfo heavy = both.heavy;
                changes += $"　強 {heavy.attackName} ST {heavy.staminaCost:0.##}"
                    + (heavy.chargeTimeMin > 0f ? " 溜め可" : string.Empty)
                    + $"　踏み込み {heavy.movement.speed * heavy.movement.duration:0.##} m"
                    + $"　ガード削り {heavy.guardDamage:0.##}／アーマー削り {heavy.armorBreakValue:0.##}";
            }
            if (both.technique != null && both.technique != single.technique && both.technique != baseline.technique)
            {
                changes += $"　固有技 {both.technique.attackName}";
            }
            return changes.Length == 0 ? string.Empty : $"　両手持ち{changes}";
        }

        private static string DescribeShield(PlayerCombatLoadout3D.ShieldOption shield)
        {
            EquipmentStatModifiers stats = shield.Equipment.StatModifiers;
            string detail = $"重量 {shield.Equipment.Weight}　防御補正 {stats.defenseBonus.Total:+0;-0;0}";
            detail += stats.overridesGuard ? $"　{DescribeGuard(stats.guardStats)}" : "　素体のガード性能";
            return detail + (shield.Equipment.PreferWeaponTechnique ? "　武器技を優先"
                : shield.Technique != null ? $"　盾技 {shield.Technique.attackName}" : string.Empty);
        }

        internal static string DescribeActiveGuard(PlayerCombatLoadout3D loadout, in GuardStats guard)
        {
            bool isTwoHanded = loadout.CurrentGrip == GripMode.TwoHanded;
            string item = isTwoHanded ? loadout.FindWeapon(loadout.CurrentWeaponId)?.DisplayName
                : loadout.OwnsShield(loadout.CurrentShieldId) ? loadout.FindShield(loadout.CurrentShieldId).DisplayName : null;
            string hand = isTwoHanded ? "両手" : "左手";
            return $"現在のガード　{hand}（{item ?? "素体"}）　{DescribeGuard(guard)}";
        }

        private static string DescribeGuard(in GuardStats guard)
        {
            if (guard.guardDirection == GuardDirection.None) { return "ガード不可"; }
            string direction = guard.guardDirection switch
            {
                GuardDirection.Both => "全周",
                GuardDirection.Back => "後方",
                _ => "前方",
            };
            if (guard.guardDirection != GuardDirection.Both && guard.horizontalGuardAngle3D > 0f)
            {
                direction += $" {guard.horizontalGuardAngle3D:0.##}°";
            }
            string detail = $"{direction}　受け値 {guard.guardStrength:0.##}　ガード時の軽減";
            detail += guard.slashCut == guard.strikeCut && guard.slashCut == guard.pierceCut
                ? $"　物理 {guard.slashCut * 100f:0.##}%"
                : $"　斬 {guard.slashCut * 100f:0.##}%　打 {guard.strikeCut * 100f:0.##}%　突 {guard.pierceCut * 100f:0.##}%";
            detail += guard.fireCut == guard.thunderCut && guard.fireCut == guard.lightCut && guard.fireCut == guard.darkCut
                ? $"　炎・雷・聖・闇 {guard.fireCut * 100f:0.##}%"
                : $"　炎 {guard.fireCut * 100f:0.##}%　雷 {guard.thunderCut * 100f:0.##}%"
                    + $"　聖 {guard.lightCut * 100f:0.##}%　闇 {guard.darkCut * 100f:0.##}%";
            return detail;
        }

        private static string DescribeCore(EquipmentDefinition core, PlayerCombatLoadout3D loadout)
        {
            EquipmentStatModifiers stats = core.StatModifiers;
            string attack = stats.attackBonus.fire != 0 && stats.attackBonus.fire == stats.attackBonus.Total
                ? $"炎 {stats.attackBonus.fire:+0;-0}" : $"攻撃補正 {stats.attackBonus.Total:+0;-0;0}";
            string detail = $"重量 {core.Weight}　{attack}" + Scaling(stats.strengthScaling, stats.dexterityScaling, stats.intelligenceScaling)
                + (stats.attributes.intel != 0 ? $"　知力 {stats.attributes.intel:+0;-0}" : string.Empty)
                + $"　最大MP {stats.bonusMp:+0;-0;0}";
            if (loadout == null || loadout.Weapons == null) { return detail; }
            foreach (PlayerCombatLoadout3D.WeaponOption weapon in loadout.Weapons)
            {
                if (weapon?.Equipment == null || !loadout.OwnsWeapon(weapon.ItemId)) { continue; }
                AttackInfo art = weapon.Equipment.ResolveWeaponActions(core).technique;
                bool changesArt = art != null && art != weapon.Equipment.ResolveWeaponActions(null).technique;
                string moves = DescribeTwoHandedMoves(weapon.Equipment, core, coreOnly: true);
                if (!changesArt && moves.Length == 0) { continue; }
                detail += $"　{weapon.DisplayName}" + (changesArt ? $"の武器技「{art.attackName}」" : string.Empty) + moves;
            }
            return detail;
        }

        private static string DescribeSpell(AttackInfo spell, PlayerCombatLoadout3D loadout)
        {
            EquipmentDefinition weapon = loadout?.ActiveWeapon;
            bool canCast = weapon != null && weapon.IsCatalyst;
            CatalystModifiers modifiers = canCast ? weapon.EvaluateCatalyst(loadout.Intelligence) : CatalystModifiers.Identity;
            string detail = canCast ? "強攻撃で発動" : "発動には触媒武器が必要";
            detail += $"　消費MP {spell.mpCost * modifiers.ManaCost:0.###}　消費スタミナ {spell.staminaCost:0.##}"
                + $"　詠唱 {spell.GetMotion().preMotionDuration * modifiers.CastTime:0.###} 秒";
            if (spell.magicType == MagicType.Recover)
            {
                detail += $"　味方のHP {modifiers.HealAmount(spell.healAmount)} 回復";
                if (spell.projectileInfo.homingSearchRadius3D > 0f)
                {
                    detail += $"　追尾範囲 {spell.projectileInfo.homingSearchRadius3D:0.##} m";
                }
            }
            if (spell.attack3D.shape == AttackShape3D.GroundArea)
            {
                detail += $"　半径 {spell.attack3D.radius:0.##} m";
            }
            AttackAttributeScaling scaling = spell.attributeScaling;
            return detail + Scaling(scaling.strength, scaling.dexterity, scaling.intelligence);
        }

        private static string Scaling(float strength, float dexterity, float intelligence)
        {
            return PerPoint("筋力", strength) + PerPoint("技量", dexterity) + PerPoint("知力", intelligence);
            static string PerPoint(string stat, float rate) =>
                rate == 0f ? string.Empty : $"　{stat}1ごとに{rate:+0.##;-0.##}%";
        }

        private static string DescribeCooperation(PlayerCombatLoadout3D.CooperationOption option)
        {
            var effect = option.GetEffect();
            return effect.Kind switch
            {
                PlayerCombatLoadout3D.CooperationEffectKind.Fireball =>
                    $"連携ボタンを押して狙い、離すとシスターが火球を放つ。半径{ProjectileManager3D.FireRadius:0.#}mの炎で火薬を起爆できる。",
                PlayerCombatLoadout3D.CooperationEffectKind.Warp => "騎士をシスターのそばか、ロックオンした敵の背後へ移す。",
                PlayerCombatLoadout3D.CooperationEffectKind.ReflectionShield =>
                    $"飛来する弾を反射する。効果時間 {effect.ShieldDuration:0.##} 秒　半径 {effect.ShieldRadius:0.##} m",
                PlayerCombatLoadout3D.CooperationEffectKind.StatusEffect when effect.IsValid =>
                    $"選択した味方の{(effect.Status.effect == StatusEffectId.DefenseUp ? "防御力" : "攻撃力")}を"
                    + $"{effect.Status.duration:0.###}秒間{1f + effect.Status.modifier:0.###}倍にする。未設定時は騎士が対象。",
                _ => "支援効果が未設定です。",
            };
        }
    }
}
