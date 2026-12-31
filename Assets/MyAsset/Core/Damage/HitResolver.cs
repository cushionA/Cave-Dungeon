using System;
using UnityEngine;

namespace Game.Core
{
    public struct HitContext
    {
        public ActionEffectProcessor.EffectState actionEffects;
        public CharacterStatusEffects targetEffects;
        public float attackerAttackMultiplier;
        public bool isAttackFromFront;
        /// <summary>3Dの防御者から見た攻撃原点への水平変位。Xは右、Yは前。方向がなければ既存の前後判定を使う。</summary>
        public Vector2 horizontalAttackOffset;
        public bool usesMpBarrier;
        public float currentTime;
        public SituationalBonusConfig bonusConfig;
    }

    public struct HitResolution
    {
        public DamageResult result;
        public bool ignored;
        /// <summary>行動アーマー破壊による割り込みの判定結果。3Dの反応は result.hitReaction から一度だけ開始する。</summary>
        public bool interruptAction;
        public float barrierDamage;
        /// <summary>近接を弾かれた攻撃者への削り。受け手の DamageResult には含めない。</summary>
        public float attackerArmorBreak;
        public Vector2 knockback;
    }

    public static class HitResolver
    {
        public static HitResolution Resolve(in DamageData attack, ref CharacterVitals vitals,
            in CombatStats combat, ref CharacterFlags flags, ref CharacterDefenseState defense,
            in HitContext context)
        {
            CharacterResources resources = vitals.Resources;
            HitResolution resolution = Resolve(attack, ref resources, vitals.Limits, combat.Values, ref flags, ref defense, context);
            vitals.CopyResourcesFrom(resources);
            return resolution;
        }

        public static HitResolution Resolve(in DamageData attack, ref CharacterResources vitals,
            in CharacterVitalLimits limits, in CombatValues combat, ref CharacterFlags flags,
            ref CharacterDefenseState defense, in HitContext context)
        {
            if (attack.attackContext.IsCaptured && !AttackTargetRules.CanAffect(
                attack.attackContext, attack.defenderRef, flags.Belong))
            {
                return new HitResolution { ignored = true };
            }
            ActState currentState = flags.ActState;
            ActionEffectProcessor.EffectState effects = context.actionEffects;
            if (vitals.currentHp <= 0 || currentState == ActState.Dead || flags.IsVanished
                || effects.isInvincible || WakeUpLogic.IsWakeUpState(currentState))
            {
                return new HitResolution { ignored = true };
            }

            // 同じ固定更新で硬直が終わった場合は、次の被弾で削る前にアーマーを戻す。
            SyncArmorStun(ref vitals, limits.maxArmor, currentState, ref defense,
                context.targetEffects.IsActive(StatusEffectId.Stun));
            bool wasInFlinch = currentState == ActState.Flinch;
            if (wasInFlinch)
            {
                effects.actionArmorValue = 0f;
                defense.actionArmorConsumed = 0f;
                vitals.currentArmor = 0f;
            }

            bool canGuard = !context.targetEffects.BlocksActions;
            // シスターのバリアは行動枠を使わない。自動防御でジャストガードの受付を開始しない。
            GuardPointCoverage coverage = canGuard ? effects.guardPoints : GuardPointCoverage.None;
            if (context.usesMpBarrier) { coverage |= GuardPointCoverage.Both; }
            GuardEvaluation guard = GuardJudgmentLogic.Evaluate(
                defense.isGuarding && canGuard,
                defense.guardElapsedTime,
                defense.skipJustGuardStartup,
                attack.feature, combat.guardStats, context.isAttackFromFront,
                effects.hasGuardAttackEffect, context.usesMpBarrier ? vitals.currentMp : vitals.currentStamina,
                attack.guardDamage, coverage, context.horizontalAttackOffset);

            bool justGuard = guard.result == GuardResult.JustGuard;
            if (justGuard)
            {
                GuardJudgmentLogic.ApplyJustGuardRecovery(ref vitals.currentStamina, limits.maxStamina,
                    ref vitals.currentArmor, limits.maxArmor);
                defense.continuousJustGuardUntil = context.currentTime + GuardJudgmentLogic.k_ContinuousJustGuardWindow;
            }
            float guardLoss = Math.Min(guard.staminaDrain, vitals.currentMp);
            if (!context.usesMpBarrier)
            {
                float staminaBefore = vitals.currentStamina;
                vitals.currentStamina = Math.Max(0f, staminaBefore - guard.staminaDrain);
                guardLoss = staminaBefore - vitals.currentStamina;
            }

            int damage = CalculateDamage(attack, combat, currentState, guard.result, effects, context,
                out SituationalBonus bonus);
            float actionArmor = Math.Max(0f, effects.actionArmorValue - defense.actionArmorConsumed);
            float actionArmorBefore = actionArmor;
            float armorBefore = vitals.currentArmor;
            float armorBreak = justGuard ? 0f : attack.armorBreakValue;
            float attackerArmorBreak = justGuard && !attack.isProjectile
                ? attack.armorBreakValue * (1f - Math.Clamp(attack.justGuardResistance, 0f, 100f) / 100f) : 0f;

            int hpBefore = vitals.currentHp;
            (int actualDamage, bool isKill, bool _) = HpArmorLogic.ApplyDamage(
                ref vitals.currentHp, ref vitals.currentArmor, damage, armorBreak, ref actionArmor,
                applyHpDamage: !context.usesMpBarrier);
            float actionArmorDamage = actionArmorBefore - actionArmor;
            defense.actionArmorConsumed += actionArmorDamage;
            // バリア枯渇で消滅するときは、受理済みの行動を被弾リアクションで置き換えない。
            float barrierDamage = 0f;
            if (context.usesMpBarrier)
            {
                // 防御不能時のみ従来の被ダメージを使う。ガード成立時は削りが0でも上乗せしない。
                barrierDamage = guard.result == GuardResult.NoGuard ? actualDamage : guard.staminaDrain;
                // 整数の通知では小数の被弾を欠落させない。MPの精算は元の小数値で一度だけ行う。
                actualDamage = (int)Math.Min(int.MaxValue, Math.Ceiling(barrierDamage));
            }
            bool depletesBarrier = barrierDamage > 0f && barrierDamage >= vitals.currentMp;
            bool interrupt = !depletesBarrier && currentState != ActState.GuardBroken
                && actionArmorBefore > 0f && actionArmorDamage > 0f && actionArmor <= 0f
                && !effects.hasSuperArmor && !GuardJudgmentLogic.IsGuardSucceeded(guard.result);
            bool hasKnockback = attack.knockbackForce.sqrMagnitude > 0.01f;
            HitReaction reaction = depletesBarrier ? HitReaction.None : HitReactionLogic.Determine(effects.hasSuperArmor,
                effects.hasKnockbackImmunity, armorBefore + actionArmorBefore,
                hasKnockback, guard.result, currentState);
            if (interrupt && reaction == HitReaction.None)
            {
                reaction = hasKnockback && !effects.hasKnockbackImmunity ? HitReaction.Knockback : HitReaction.Flinch;
            }
            ApplyReaction(ref flags, reaction, isKill, wasInFlinch);
            // 長い更新で反応終了まで進んでも、最初の回復判定で復帰を見落とさない。
            if (HitReactionLogic.IsArmorResetStun(flags.ActState)) { defense.previousActState = flags.ActState; }
            if (damage > 0)
            {
                defense.armorRecoveryTimer = defense.armorRecoveryDelay;
            }

            return new HitResolution
            {
                barrierDamage = barrierDamage,
                attackerArmorBreak = attackerArmorBreak,
                result = new DamageResult
                {
                    actionInstanceId = attack.actionInstanceId,
                    totalDamage = actualDamage, guardResult = guard.result,
                    hpLost = hpBefore - vitals.currentHp, defenderMaxHp = limits.maxHp,
                    hitReaction = reaction, situationalBonus = bonus, isKill = isKill,
                    armorDamage = armorBefore - vitals.currentArmor,
                    actionArmorDamage = actionArmorDamage, guardDamage = guardLoss,
                },
                interruptAction = interrupt && !isKill,
                knockback = hasKnockback && reaction == HitReaction.Knockback
                    ? HpArmorLogic.CalculateKnockback(attack.knockbackForce, combat.knockbackResistance) : default,
            };
        }

        public static void TickDefense(ref CharacterVitals vitals, ActState currentState,
            ref CharacterDefenseState defense, float deltaTime, bool hasActionEffects)
        {
            if (defense.isGuarding)
            {
                defense.guardElapsedTime += deltaTime;
            }
            if (hasActionEffects)
            {
                defense.actionElapsedTime += deltaTime;
            }
            TickRecovery(ref vitals, currentState, ref defense, deltaTime);
        }

        public static void TickRecovery(ref CharacterVitals vitals, ActState currentState,
            ref CharacterDefenseState defense, float deltaTime)
        {
            CharacterResources resources = vitals.Resources;
            TickRecovery(ref resources, vitals.maxArmor, currentState, ref defense, deltaTime);
            vitals.CopyResourcesFrom(resources);
        }

        public static void TickRecovery(ref CharacterResources vitals, float maxArmor, ActState currentState,
            ref CharacterDefenseState defense, float deltaTime, bool statusStunned = false)
        {
            if (vitals.currentHp > 0 && defense.armorRecoveryRate > 0f)
            {
                if (defense.armorRecoveryTimer > 0f)
                {
                    defense.armorRecoveryTimer -= deltaTime;
                }
                else
                {
                    HpArmorLogic.RecoverArmor(ref vitals.currentArmor, maxArmor,
                        defense.armorRecoveryRate, deltaTime);
                }
            }
            SyncArmorStun(ref vitals, maxArmor, currentState, ref defense, statusStunned);
        }

        internal static void SyncArmorStun(ref CharacterResources vitals, float maxArmor, ActState currentState,
            ref CharacterDefenseState defense, bool statusStunned)
        {
            // 状態異常と被弾反応のどちらも終わったときだけ全快。実際の行動や死亡状態には書き戻さない。
            bool alive = vitals.currentHp > 0 && currentState != ActState.Dead;
            ActState recoveryState = alive && statusStunned && !HitReactionLogic.IsArmorResetStun(currentState)
                ? ActState.Stunned : currentState;
            if (alive && HitReactionLogic.ShouldResetArmorOnStunExit(defense.previousActState, recoveryState))
            {
                vitals.currentArmor = maxArmor;
            }
            defense.previousActState = recoveryState;
        }

        private static int CalculateDamage(in DamageData attack, in CombatValues combat, ActState currentState,
            GuardResult guard, in ActionEffectProcessor.EffectState effects, in HitContext context,
            out SituationalBonus bonus)
        {
            bonus = SituationalBonus.None;
            if (guard == GuardResult.JustGuard)
            {
                return 0;
            }
            bool guardSucceeded = GuardJudgmentLogic.IsGuardSucceeded(guard);
            ElementalStatus attackStats = DamageCalculator.ScaleStats(attack.damage, context.attackerAttackMultiplier);
            ElementalStatus defenseStats = DamageCalculator.ScaleStats(combat.defense, context.targetEffects.DefenseMultiplier);
            int damage = DamageCalculator.CalculateTotalDamageWithElementalCut(attackStats, attack.motionValue,
                defenseStats, combat.guardStats, guardSucceeded);
            if (!guardSucceeded)
            {
                (float multiplier, SituationalBonus selected) = SituationalBonusLogic.Evaluate(
                    SituationalBonusLogic.IsTargetAttacking(currentState), !context.isAttackFromFront,
                    HitReactionLogic.IsInHitstun(currentState) || context.targetEffects.IsActive(StatusEffectId.Stun),
                    context.bonusConfig);
                if (multiplier > 1f)
                {
                    damage = ScaleDamage(damage, multiplier);
                    bonus = selected;
                }
            }
            damage = ScaleDamage(damage, context.targetEffects.DamageTakenMultiplier);
            return effects.damageReduction > 0f ? ScaleDamage(damage, 1f - effects.damageReduction) : damage;
        }

        private static int ScaleDamage(int damage, float multiplier)
        {
            return (int)Math.Max(0d, Math.Min(int.MaxValue, (double)MathF.Floor(damage * multiplier)));
        }

        private static void ApplyReaction(ref CharacterFlags flags, HitReaction reaction, bool isKill, bool wasInFlinch)
        {
            if (isKill)
            {
                flags.ActState = ActState.Dead;
                return;
            }
            switch (reaction)
            {
                case HitReaction.Knockback:
                    flags.ActState = ActState.Knockbacked;
                    break;
                case HitReaction.Flinch:
                    if (!wasInFlinch)
                    {
                        flags.ActState = ActState.Flinch;
                    }
                    break;
                case HitReaction.GuardBreak:
                    flags.ActState = ActState.GuardBroken;
                    break;
            }
        }
    }
}
