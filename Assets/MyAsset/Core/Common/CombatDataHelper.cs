using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 戦闘データ取得の共通ヘルパー。
    /// DamageDealer/HitBoxで重複していたロジックを一元化。
    /// </summary>
    public static partial class CombatDataHelper
    {
        private const int k_DefaultMaxHitCount = 1;

        /// <summary>
        /// AttackInfoからAttackMotionDataを構築する。
        /// ActionExecutorController等、AttackInfoベースで攻撃を駆動する箇所で使用。
        /// </summary>
        public static AttackMotionData BuildMotionData(AttackInfo info, int maxHitCount = k_DefaultMaxHitCount,
            IReadOnlyList<StatusEffectApplicationData> equipmentEffects = null)
        {
            return new AttackMotionData
            {
                actionName = info.attackName,
                targetPolicy = new AttackTargetPolicy
                {
                    overrideTargets = true,
                    targets = info.targetPolicy.Resolve(info.magicType),
                },
                motionValue = info.damageMultiplier,
                attackElement = info.ResolveAttackElement(),
                feature = info.feature,
                knockbackForce = info.knockbackInfo.hasKnockback
                    ? info.knockbackInfo.force
                    : Vector2.zero,
                armorBreakValue = info.armorBreakValue,
                guardDamage = info.guardDamage,
                maxHitCount = maxHitCount,
                repeatHits = info.repeatHits,
                staminaCost = info.staminaCost,
                mpCost = info.mpCost,
                statusEffects = StatusEffectApplicationLogic.Resolve(info.statusEffects),
                equipmentStatusEffects = equipmentEffects,
                attackMoveDistance = info.movement.speed * info.movement.duration,
                attackMoveDuration = info.movement.duration,
                contactType = info.contactType,
                isAutoChain = info.isAutoChain,
                isChainEndPoint = info.isChainEndPoint,
                inputWindow = info.inputWindow,
                justGuardResistance = info.justGuardResistance
            };
        }

        /// <summary>
        /// AttackMotionDataからDamageDataを構築する。
        /// </summary>
        public static DamageData BuildDamageData(
            int attackerHash, int defenderHash,
            in AttackMotionData motion, in ElementalStatus attackStats,
            bool isProjectile = false)
        {
            return new DamageData
            {
                actionInstanceId = motion.actionInstanceId,
                targetPolicy = motion.targetPolicy,
                attackerHash = attackerHash,
                defenderHash = defenderHash,
                damage = attackStats,
                motionValue = motion.motionValue,
                knockbackForce = motion.knockbackForce,
                attackElement = motion.attackElement,
                statusEffects = motion.statusEffects,
                equipmentStatusEffects = motion.equipmentStatusEffects,
                feature = motion.feature,
                armorBreakValue = motion.armorBreakValue,
                guardDamage = motion.guardDamage,
                justGuardResistance = motion.justGuardResistance,
                isProjectile = isProjectile
            };
        }
    }
}
