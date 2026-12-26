using System;

namespace Game.Core
{
    public static class CharacterStatCalculator
    {
        /// <summary>両手持ちの間、武器の攻撃力を求めるときに STR に掛ける倍率。</summary>
        public const float k_TwoHandedStrengthMultiplier = 1.5f;

        /// <summary>
        /// 素体・成長・全装備から利用値を再導出する。前回の導出結果には加算しない。
        /// 両手持ちでは、武器の攻撃力の能力値補正だけ STR を <see cref="k_TwoHandedStrengthMultiplier"/> 倍として扱う。
        /// 状態効果倍率と重量による性能補正はここでは適用しない。攻撃速度はモーションの設定に従い、持ち方や重量では変えない。
        /// </summary>
        public static EquipmentDerivedStats CalculateDerived(in CharacterBaseStats basis, in CharacterGrowth growth,
            in CharacterVitals current, in EquipmentStatModifiers weapon, in EquipmentStatModifiers shield,
            in EquipmentStatModifiers core, GripMode grip = GripMode.OneHanded)
            => CalculateActiveStats(basis, growth, current, weapon, grip == GripMode.TwoHanded ? default : shield, core, grip);

        private static EquipmentDerivedStats CalculateActiveStats(in CharacterBaseStats basis, in CharacterGrowth growth,
            in CharacterVitals current, in EquipmentStatModifiers weapon, in EquipmentStatModifiers shield,
            in EquipmentStatModifiers core, GripMode grip)
        {
            StatModifier modifiers = AddAttributes(weapon.attributes, shield.attributes, core.attributes);
            StatModifier attributes = AddAttributes(
                CharacterStatCalculator.CalculateAttributes(basis, growth), modifiers, default);

            // 基礎VIT/MNDはbasisの最大値に含まれている。追加配分と装備の分だけ導出する。
            long unequippedMaxHp = (long)basis.maxHp + (long)growth.allocatedStats.vit * LevelUpLogic.k_HpPerVit;
            int maxHp = ClampStat(unequippedMaxHp + (long)modifiers.vit * LevelUpLogic.k_HpPerVit
                + weapon.bonusHp + (long)shield.bonusHp + core.bonusHp);
            // 装備の付け替えだけでは死亡経路を発火しない。HPを持つ個体の上限は1を保つ。
            // 未設定のHP=0と死亡中のcurrentHp=0は、この処理で復活させない。
            if (maxHp == 0 && (unequippedMaxHp > 0 || current.currentHp > 0))
            {
                maxHp = 1;
            }
            int maxMp = ClampStat((long)basis.maxMp
                + ((long)growth.allocatedStats.mnd + modifiers.mnd) * LevelUpLogic.k_MpPerMnd
                + weapon.bonusMp + (long)shield.bonusMp + core.bonusMp);
            // 基礎END込みの作者値に、配分と装備による増減だけを足す。
            long additionalEnd = (long)growth.allocatedStats.end + weapon.attributes.end
                + shield.attributes.end + core.attributes.end;
            float maxStamina = Math.Max(0f, ApplyEndGrowth(
                basis.maxStamina + weapon.bonusStamina + shield.bonusStamina + core.bonusStamina,
                basis.maxStaminaPerEnd, additionalEnd));
            float recoveryRate = ApplyEndGrowth(basis.staminaRecoveryRate, basis.staminaRecoveryRatePerEnd, additionalEnd);
            float maxArmor = Math.Max(0f, basis.maxArmor + weapon.bonusArmor + shield.bonusArmor + core.bonusArmor);

            // 基礎VIT/MNDは作者が設定した防御に含まれる。配分と装備の増減だけを導出する。
            long additionalVit = (long)growth.allocatedStats.vit + weapon.attributes.vit + shield.attributes.vit + core.attributes.vit;
            long additionalMnd = (long)growth.allocatedStats.mnd + weapon.attributes.mnd + shield.attributes.mnd + core.attributes.mnd;
            double physicalDefense = (double)Math.Max(0, basis.physicalDefensePerVit) * additionalVit;
            double elementalDefense = (double)Math.Max(0, basis.elementalDefensePerMnd) * additionalMnd;
            float statusThresholdRate = basis.statusThresholdBonusPerMnd;
            double statusThresholdBonus = statusThresholdRate > 0f && float.IsFinite(statusThresholdRate)
                ? (double)statusThresholdRate * additionalMnd : 0d;

            // 片手は空でも左手で受ける。盾の武器技優先は防御に影響しない。
            ref readonly EquipmentStatModifiers guard = ref (grip == GripMode.TwoHanded ? ref weapon : ref shield);
            CombatStats combat = new CombatStats
            {
                attack = AddChannels(basis.combat.attack,
                    ScaleAttackBonus(weapon, ApplyGripToWeaponAttributes(attributes, grip)),
                    ScaleAttackBonus(shield, attributes), ScaleAttackBonus(core, attributes)),
                defense = AddChannels(basis.combat.defense, weapon.defenseBonus, shield.defenseBonus, core.defenseBonus,
                    physicalDefense, elementalDefense),
                statusDefense = StatusEffectDefenseProfile.Combine(basis.combat.statusDefense,
                    weapon.statusDefense, shield.statusDefense, core.statusDefense, statusThresholdBonus),
                guardStats = guard.overridesGuard ? guard.guardStats : basis.combat.guardStats,
                knockbackResistance = basis.combat.knockbackResistance,
            };
            return new EquipmentDerivedStats
            {
                vitals = ApplyVitalsLimits(current, growth.level, maxHp, maxMp, maxStamina, maxArmor,
                    recoveryRate, basis.staminaRecoveryDelay),
                combat = combat,
                attributeModifiers = modifiers,
                maxWeightCapacity = CalculateWeightCapacity(basis, growth, weapon, shield, core),
            };
        }

        private static float? CalculateWeightCapacity(in CharacterBaseStats basis, in CharacterGrowth growth,
            in EquipmentStatModifiers weapon, in EquipmentStatModifiers shield, in EquipmentStatModifiers core)
        {
            float baseCapacity = basis.baseEquipmentWeightCapacity;
            if (!(baseCapacity > 0f) || !float.IsFinite(baseCapacity)) { return null; }

            long additionalStr = (long)growth.allocatedStats.str + weapon.attributes.str + shield.attributes.str + core.attributes.str;
            long additionalEnd = (long)growth.allocatedStats.end + weapon.attributes.end + shield.attributes.end + core.attributes.end;
            double capacity = baseCapacity + WeightGrowth(basis.equipmentWeightCapacityPerStr, additionalStr)
                + WeightGrowth(basis.equipmentWeightCapacityPerEnd, additionalEnd);
            return (float)Math.Max(0d, Math.Min(float.MaxValue, capacity));
        }

        private static double WeightGrowth(float rate, long points) =>
            rate > 0f && float.IsFinite(rate) ? (double)rate * points : 0d;

        private static StatModifier AddAttributes(in StatModifier first, in StatModifier second, in StatModifier third)
        {
            return new StatModifier
            {
                str = first.str + second.str + third.str,
                dex = first.dex + second.dex + third.dex,
                intel = first.intel + second.intel + third.intel,
                vit = first.vit + second.vit + third.vit,
                mnd = first.mnd + second.mnd + third.mnd,
                end = first.end + second.end + third.end,
            };
        }

        internal static ElementalStatus AddChannels(in ElementalStatus basis, in ElementalStatus weapon,
            in ElementalStatus shield, in ElementalStatus core, double physicalGrowth = 0, double elementalGrowth = 0)
        {
            return new ElementalStatus
            {
                slash = ClampStat((long)basis.slash + weapon.slash + shield.slash + core.slash + physicalGrowth),
                strike = ClampStat((long)basis.strike + weapon.strike + shield.strike + core.strike + physicalGrowth),
                pierce = ClampStat((long)basis.pierce + weapon.pierce + shield.pierce + core.pierce + physicalGrowth),
                fire = ClampStat((long)basis.fire + weapon.fire + shield.fire + core.fire + elementalGrowth),
                thunder = ClampStat((long)basis.thunder + weapon.thunder + shield.thunder + core.thunder + elementalGrowth),
                light = ClampStat((long)basis.light + weapon.light + shield.light + core.light + elementalGrowth),
                dark = ClampStat((long)basis.dark + weapon.dark + shield.dark + core.dark + elementalGrowth),
            };
        }

        private static int ClampStat(double value) => value <= 0 ? 0 : value >= int.MaxValue ? int.MaxValue : (int)value;

        /// <summary>
        /// 武器の攻撃力の補正に使う能力値。両手持ちでは STR を 1.5 倍（端数切り捨て）として扱う。
        /// 盾・コアの補正と、技そのものの能力値係数には使わない。
        /// </summary>
        public static StatModifier ApplyGripToWeaponAttributes(in StatModifier attributes, GripMode grip)
        {
            StatModifier result = attributes;
            if (grip == GripMode.TwoHanded)
            {
                double strength = Math.Floor((double)attributes.str * k_TwoHandedStrengthMultiplier);
                result.str = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, strength));
            }
            return result;
        }

        internal static ElementalStatus ScaleAttackBonus(in EquipmentStatModifiers item, in StatModifier attributes)
        {
            return new ElementalStatus
            {
                slash = ScaleAttackChannel(item.attackBonus.slash, item, attributes),
                strike = ScaleAttackChannel(item.attackBonus.strike, item, attributes),
                pierce = ScaleAttackChannel(item.attackBonus.pierce, item, attributes),
                fire = ScaleAttackChannel(item.attackBonus.fire, item, attributes),
                thunder = ScaleAttackChannel(item.attackBonus.thunder, item, attributes),
                light = ScaleAttackChannel(item.attackBonus.light, item, attributes),
                dark = ScaleAttackChannel(item.attackBonus.dark, item, attributes),
            };
        }

        private static int ScaleAttackChannel(int bonus, in EquipmentStatModifiers item, in StatModifier attributes)
        {
            if (item.strengthScaling == 0f && item.dexterityScaling == 0f && item.intelligenceScaling == 0f)
            {
                return bonus;
            }
            // 単一能力の設定は既存APIへ渡し、演算順・端数処理も維持する。
            if (item.dexterityScaling == 0f && item.intelligenceScaling == 0f)
            {
                return EquipmentStatCalculator.CalculateScaledAttack(bonus, item.strengthScaling, attributes.str);
            }
            if (item.strengthScaling == 0f && item.intelligenceScaling == 0f)
            {
                return EquipmentStatCalculator.CalculateScaledAttack(bonus, item.dexterityScaling, attributes.dex);
            }
            if (item.strengthScaling == 0f && item.dexterityScaling == 0f)
            {
                return EquipmentStatCalculator.CalculateScaledAttack(bonus, item.intelligenceScaling, attributes.intel);
            }
            float scaling = item.strengthScaling * attributes.str
                + item.dexterityScaling * attributes.dex + item.intelligenceScaling * attributes.intel;
            float multiplier = 1.0f + scaling / 100.0f;
            return (int)(bonus * multiplier);
        }

        public static CharacterVitals CreateVitals(in CharacterBaseStats basis, in CharacterGrowth growth)
        {
            CharacterVitals result = RecalculateVitals(basis, growth, default);
            result.currentHp = result.maxHp;
            result.currentMp = result.maxMp;
            result.currentStamina = result.maxStamina;
            result.currentArmor = result.maxArmor;
            return result;
        }

        public static CharacterVitals RecalculateVitals(in CharacterBaseStats basis,
            in CharacterGrowth growth, in CharacterVitals current)
        {
            return ApplyVitalsLimits(current, growth.level,
                basis.maxHp + growth.allocatedStats.vit * LevelUpLogic.k_HpPerVit,
                basis.maxMp + growth.allocatedStats.mnd * LevelUpLogic.k_MpPerMnd,
                ApplyEndGrowth(basis.maxStamina, basis.maxStaminaPerEnd, growth.allocatedStats.end),
                basis.maxArmor, ApplyEndGrowth(basis.staminaRecoveryRate, basis.staminaRecoveryRatePerEnd, growth.allocatedStats.end),
                basis.staminaRecoveryDelay);
        }

        private static float ApplyEndGrowth(float baseline, float perPoint, long additionalEnd)
        {
            if (!(perPoint > 0f) || !float.IsFinite(perPoint)) { return baseline; }

            double value = baseline + (double)perPoint * additionalEnd;
            return (float)Math.Max(0d, Math.Min(float.MaxValue, value));
        }

        private static CharacterVitals ApplyVitalsLimits(in CharacterVitals current, int level,
            int maxHp, int maxMp, float maxStamina, float maxArmor,
            float staminaRecoveryRate, float staminaRecoveryDelay)
        {
            CharacterVitals result = current;
            result.maxHp = maxHp;
            result.maxMp = maxMp;
            result.maxStamina = maxStamina;
            result.maxArmor = maxArmor;
            result.staminaRecoveryRate = staminaRecoveryRate;
            result.staminaRecoveryDelay = staminaRecoveryDelay;
            result.level = level;
            result.currentHp = Math.Min(result.currentHp, result.maxHp);
            result.currentMp = Math.Min(result.currentMp, result.maxMp);
            result.currentStamina = Math.Min(result.currentStamina, result.maxStamina);
            result.currentArmor = Math.Min(result.currentArmor, result.maxArmor);
            return result;
        }

        public static StatModifier CalculateAttributes(in CharacterBaseStats basis, in CharacterGrowth growth) =>
            CalculateAttributes(basis.attributes, growth);

        internal static StatModifier CalculateAttributes(in StatModifier basis, in CharacterGrowth growth)
        {
            return new StatModifier
            {
                str = basis.str + growth.allocatedStats.str,
                dex = basis.dex + growth.allocatedStats.dex,
                intel = basis.intel + growth.allocatedStats.intel,
                vit = basis.vit + growth.allocatedStats.vit,
                mnd = basis.mnd + growth.allocatedStats.mnd,
                end = basis.end + growth.allocatedStats.end,
            };
        }


    }
}
