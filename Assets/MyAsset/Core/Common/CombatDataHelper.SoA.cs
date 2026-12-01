namespace Game.Core
{
    public static partial class CombatDataHelper
    {
        /// <summary>近接判定の開始時に、発生元と対象条件を同じ時点で捕捉する。</summary>
        public static bool TryCaptureAttack(int ownerHash, in AttackMotionData motion,
            SoACharaDataDic data, ActorRegistry actors, out AttackContext context)
            => TryCaptureAttack(ownerHash, motion, default, data, actors, out context);

        public static bool TryCaptureAttack(int ownerHash, in AttackMotionData motion, in ElementalStatus authoredBase,
            SoACharaDataDic data, ActorRegistry actors, out AttackContext context)
        {
            context = default;
            if (data == null || actors == null || !actors.TryGet(ownerHash, out ActorRef owner)
                || !data.TryGetValue(ownerHash, out int _)) { return false; }
            ElementalStatus attack = data.GetCombatStats(ownerHash).attack;
            if (UsesAuthoredAttackChannels(authoredBase))
            {
                attack = ComposeAuthoredAttack(authoredBase, attack, data.GetBaseStats(ownerHash).combat.attack);
            }

            context = AttackContext.Capture(owner, attack,
                data.GetStatusEffects(ownerHash).AttackMultiplier, data.GetFlags(ownerHash).Belong,
                motion.equipmentStatusEffects, motion.statusEffects, motion.targetPolicy.Resolve());
            return true;
        }

        public static bool UsesAuthoredAttackChannels(in ElementalStatus attack)
            => attack.slash > 0 || attack.strike > 0 || attack.pierce > 0 || attack.fire > 0
                || attack.thunder > 0 || attack.light > 0 || attack.dark > 0;

        private static ElementalStatus ComposeAuthoredAttack(in ElementalStatus authoredBase,
            in ElementalStatus derived, in ElementalStatus intrinsic)
            => new ElementalStatus
            {
                slash = ComposeAttackChannel(authoredBase.slash, derived.slash, intrinsic.slash),
                strike = ComposeAttackChannel(authoredBase.strike, derived.strike, intrinsic.strike),
                pierce = ComposeAttackChannel(authoredBase.pierce, derived.pierce, intrinsic.pierce),
                fire = ComposeAttackChannel(authoredBase.fire, derived.fire, intrinsic.fire),
                thunder = ComposeAttackChannel(authoredBase.thunder, derived.thunder, intrinsic.thunder),
                light = ComposeAttackChannel(authoredBase.light, derived.light, intrinsic.light),
                dark = ComposeAttackChannel(authoredBase.dark, derived.dark, intrinsic.dark),
            };

        private static int ComposeAttackChannel(int authoredBase, int derived, int intrinsic)
        {
            if (authoredBase <= 0) { return 0; }
            long value = (long)authoredBase + derived - intrinsic;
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
            return data.GetCombatStats(ownerHash).attack;
        }
    }
}
