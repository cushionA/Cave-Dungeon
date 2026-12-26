namespace Game.Core
{
    public static partial class CombatDataHelper
    {
        /// <summary>近接判定の開始時に、発生元と対象条件を同じ時点で捕捉する。</summary>
        public static bool TryCaptureAttack(int ownerHash, in AttackMotionData motion,
            SoACharaDataDic data, ActorRegistry actors, out AttackContext context)
            => TryCaptureAttack(ownerHash, motion, default, data, actors, out context);

        public static bool TryCaptureAttack(int ownerHash, in AttackMotionData motion, in ElementalStatus authoredBase,
            SoACharaDataDic data, ActorRegistry actors, out AttackContext context,
            EquipmentStore equipment = null, AttackEquipmentSource? equipmentDamageSource = null,
            AttackAttributeScaling attributeScaling = default, AttackEquipmentSource? techniqueHand = null)
        {
            context = default;
            if (data == null || actors == null || !actors.TryGet(ownerHash, out ActorRef owner)
                || !data.TryGetValue(ownerHash, out int _)) { return false; }
            ElementalStatus attack = data.GetCombatValues(ownerHash).attack;
            bool hasAuthoredChannels = UsesAuthoredAttackChannels(authoredBase);
            if (hasAuthoredChannels || techniqueHand.HasValue)
            {
                // 技の基礎値に、発動時の能力値で技の係数を掛けてから装備の補正を加える。
                StatModifier attributes = data.GetAttributes(ownerHash);
                ElementalStatus scaledBase = hasAuthoredChannels ? attributeScaling.Apply(authoredBase, attributes) : data.GetBaseAttack(ownerHash);
                AttackEquipmentSource? source = techniqueHand ?? equipmentDamageSource;
                if (source.HasValue && equipment != null)
                {
                    equipment.CaptureAttackBonuses(ownerHash, source.Value, attributes,
                        data.GetEquipmentStatus(ownerHash).gripMode, out ElementalStatus selectedBonus, out ElementalStatus coreBonus);
                    // 基礎値が全て0の固有技も、反対の手の攻撃加算を混ぜずに素体から組み立てる。
                    attack = hasAuthoredChannels ? ComposeAuthoredAttack(scaledBase, selectedBonus, coreBonus, secondSign: 1)
                        : CharacterStatCalculator.AddChannels(scaledBase, selectedBonus, default, coreBonus);
                }
                else if (hasAuthoredChannels)
                {
                    attack = ComposeAuthoredAttack(scaledBase, attack, data.GetBaseAttack(ownerHash), secondSign: -1);
                }
            }

            context = AttackContext.Capture(owner, attack,
                data.GetStatusEffects(ownerHash).AttackMultiplier, data.GetFlags(ownerHash).Belong,
                motion.equipmentStatusEffects, motion.statusEffects, motion.targetPolicy.Resolve());
            return true;
        }

        /// <summary>正の値を持つ属性を属性フラグにまとめる。</summary>
        public static Element ElementsOf(in ElementalStatus attack)
        {
            Element result = Element.None;
            if (attack.slash > 0) { result |= Element.Slash; }
            if (attack.strike > 0) { result |= Element.Strike; }
            if (attack.pierce > 0) { result |= Element.Pierce; }
            if (attack.fire > 0) { result |= Element.Fire; }
            if (attack.thunder > 0) { result |= Element.Thunder; }
            if (attack.light > 0) { result |= Element.Light; }
            if (attack.dark > 0) { result |= Element.Dark; }
            return result;
        }

        public static bool UsesAuthoredAttackChannels(in ElementalStatus attack)
            => attack.slash > 0 || attack.strike > 0 || attack.pierce > 0 || attack.fire > 0
                || attack.thunder > 0 || attack.light > 0 || attack.dark > 0;

        private static ElementalStatus ComposeAuthoredAttack(in ElementalStatus authoredBase,
            in ElementalStatus first, in ElementalStatus second, int secondSign)
            => new ElementalStatus
            {
                slash = ComposeAttackChannel(authoredBase.slash, first.slash, second.slash, secondSign),
                strike = ComposeAttackChannel(authoredBase.strike, first.strike, second.strike, secondSign),
                pierce = ComposeAttackChannel(authoredBase.pierce, first.pierce, second.pierce, secondSign),
                fire = ComposeAttackChannel(authoredBase.fire, first.fire, second.fire, secondSign),
                thunder = ComposeAttackChannel(authoredBase.thunder, first.thunder, second.thunder, secondSign),
                light = ComposeAttackChannel(authoredBase.light, first.light, second.light, secondSign),
                dark = ComposeAttackChannel(authoredBase.dark, first.dark, second.dark, secondSign),
            };

        private static int ComposeAttackChannel(int authoredBase, int first, int second, int secondSign)
        {
            if (authoredBase <= 0) { return 0; }
            long value = (long)authoredBase + first + (long)second * secondSign;
            return (int)System.Math.Max(0L, System.Math.Min(int.MaxValue, value));
        }

        /// <summary>対象の現在世代・陣営と、発生時に捕捉した攻撃条件を照合する。</summary>
        public static bool CanAffectTarget(in AttackContext context, ActorRef target,
            SoACharaDataDic data, ActorRegistry actors)
        {
            if (data == null || actors == null || !actors.IsCurrent(target)
                || !data.TryGetValue(target.Hash, out int _)) { return false; }
            CharacterFlags flags = data.GetFlags(target.Hash);
            return !flags.IsVanished && AttackTargetRules.CanAffect(context, target, flags.Belong);
        }

        /// <summary>存在するキャラクターの攻撃力をSoAから取得する。</summary>
        public static ElementalStatus GetAttackStats(SoACharaDataDic data, int ownerHash)
        {
            if (data == null || !data.TryGetValue(ownerHash, out int _))
            {
                return default;
            }
            return data.GetCombatValues(ownerHash).attack;
        }
    }
}
