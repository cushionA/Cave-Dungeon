using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class HitResolverTests
    {
        private static CharacterVitals Vitals(float armor = 100f, float stamina = 100f)
        {
            return new CharacterVitals
            {
                currentHp = 1000, maxHp = 1000,
                currentStamina = stamina, maxStamina = 100f,
                currentArmor = armor, maxArmor = 100f,
            };
        }

        private static DamageData Attack(float guardDamage = 0f, float armorDamage = 0f)
        {
            return new DamageData
            {
                damage = new ElementalStatus { slash = 20 }, motionValue = 1f,
                guardDamage = guardDamage, armorBreakValue = armorDamage,
            };
        }

        private static HitContext Context()
        {
            return new HitContext
            {
                attackerAttackMultiplier = 1f, isAttackFromFront = true,
                currentTime = 10f, bonusConfig = SituationalBonusConfig.Default,
            };
        }

        private static CombatStats Combat(float guardStrength = 0f)
        {
            return new CombatStats
            {
                guardStats = new GuardStats { guardDirection = GuardDirection.Both, guardStrength = guardStrength },
            };
        }

        [TestCase(StatusEffectId.Stun, ActState.Neutral, true, 12, SituationalBonus.StaggerHit)]
        [TestCase(StatusEffectId.Stun, ActState.Flinch, true, 12, SituationalBonus.StaggerHit)]
        [TestCase(StatusEffectId.Stun, ActState.GuardBroken, false, 12, SituationalBonus.Backstab)]
        [TestCase(StatusEffectId.Stun, ActState.Attacking, true, 13, SituationalBonus.Counter)]
        [TestCase(StatusEffectId.Freeze, ActState.Neutral, true, 10, SituationalBonus.None)]
        public void Stun_SelectsOneSituationalBonus(StatusEffectId effect, ActState state, bool front,
            int expected, SituationalBonus bonus)
        {
            CharacterVitals vitals = Vitals(20f);
            CharacterDefenseState defense = default;
            CharacterFlags flags = default;
            flags.ActState = state;
            HitContext context = Context();
            context.isAttackFromFront = front;
            StatusEffectStore store = new StatusEffectStore();
            store.Apply(1, new StatusEffectInfo { effect = effect, duration = 1f });
            context.targetEffects = store.GetSummary(1);
            DamageData hit = Attack();
            hit.damage.slash = 10;
            DamageResult result = HitResolver.Resolve(hit, ref vitals, Combat(), ref flags, ref defense, context).result;
            Assert.AreEqual(expected, result.totalDamage);
            Assert.AreEqual(bonus, result.situationalBonus);
        }

        [TestCase(false, false, false, ActState.GuardBroken)]
        [TestCase(true, false, false, ActState.Knockbacked)]
        [TestCase(true, true, false, ActState.GuardBroken)]
        [TestCase(false, false, true, ActState.Dead)]
        public void GuardBroken_FollowUpRespectsKnockbackImmunityAndDeath(bool knockback, bool immune,
            bool lethal, ActState expected)
        {
            CharacterVitals vitals = Vitals(0f);
            if (lethal) { vitals.currentHp = 1; }
            int hp = vitals.currentHp;
            CharacterFlags flags = default;
            flags.ActState = ActState.GuardBroken;
            CharacterDefenseState defense = default;
            HitContext context = Context();
            context.actionEffects.hasKnockbackImmunity = immune;
            DamageData hit = Attack();
            if (knockback) { hit.knockbackForce = Vector2.right; }
            HitResolution resolution = HitResolver.Resolve(hit, ref vitals, Combat(), ref flags, ref defense, context);
            Assert.Less(vitals.currentHp, hp);
            Assert.AreEqual(expected, flags.ActState);
            Assert.AreEqual(lethal, resolution.result.isKill);
            if (expected == ActState.GuardBroken) { Assert.AreEqual(HitReaction.None, resolution.result.hitReaction); }
        }

        [Test]
        public void ArmorRecovery_ReactionThatEndsBeforeFirstRecoveryTickStillResetsArmor()
        {
            CharacterVitals vitals = Vitals(0f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            HitResolver.Resolve(Attack(), ref vitals, Combat(), ref flags, ref defense, Context());
            Assert.AreEqual(ActState.Flinch, flags.ActState);
            HitResolver.TickRecovery(ref vitals, ActState.Neutral, ref defense, 0.5f);
            Assert.AreEqual(100f, vitals.currentArmor);
        }

        [TestCase(ActState.Neutral, false, HitReaction.None, 95f)]
        [TestCase(ActState.Neutral, true, HitReaction.Flinch, 0f)]
        [TestCase(ActState.Flinch, false, HitReaction.Flinch, 0f)]
        public void ArmorRecovery_HitBeforeRecoveryTick_ResetsOnlyAfterLastStunEnds(
            ActState state, bool stunned, HitReaction expectedReaction, float expectedArmor)
        {
            CharacterVitals vitals = Vitals(0f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            HitResolver.Resolve(Attack(), ref vitals, Combat(), ref flags, ref defense, Context());
            Assert.AreEqual(ActState.Flinch, flags.ActState);

            // 同じ固定更新で行動の経過を進めてから、回復処理より前に次の攻撃が当たる。
            flags.ActState = state;
            HitContext context = Context();
            if (stunned)
            {
                StatusEffectStore store = new StatusEffectStore();
                store.Apply(1, new StatusEffectInfo { effect = StatusEffectId.Stun, duration = 1f });
                context.targetEffects = store.GetSummary(1);
            }
            DamageResult hit = HitResolver.Resolve(Attack(armorDamage: 5f), ref vitals, Combat(),
                ref flags, ref defense, context).result;
            Assert.AreEqual(expectedReaction, hit.hitReaction);
            Assert.AreEqual(expectedArmor, vitals.currentArmor);
            HitResolver.TickRecovery(ref vitals, flags.ActState, ref defense, 0.02f);
            Assert.AreEqual(expectedArmor, vitals.currentArmor);
        }

        [TestCase(0f, GuardResult.JustGuard)]
        [TestCase(1f, GuardResult.Guarded)]
        public void GuardHand_ExplicitlyDisabledStopsManualGuardButZeroStrengthAndEmptyHandsCanGuard(
            float elapsed, GuardResult allowed)
        {
            CharacterBaseStats basis = new CharacterBaseStats { combat = Combat() };
            EquipmentStatModifiers disabled = new EquipmentStatModifiers
            {
                overridesGuard = true,
                guardStats = new GuardStats { guardDirection = GuardDirection.None, slashCut = 1f, guardStrength = 1f },
            };
            Check(default, default, GripMode.OneHanded, allowed);
            Check(disabled, default, GripMode.OneHanded, allowed);
            Check(disabled, default, GripMode.TwoHanded, GuardResult.NoGuard);
            Check(default, disabled, GripMode.OneHanded, GuardResult.NoGuard);
            disabled.overridesGuard = false;
            Check(disabled, default, GripMode.TwoHanded, allowed);
            Check(default, disabled, GripMode.OneHanded, allowed);

            void Check(EquipmentStatModifiers weapon, EquipmentStatModifiers shield, GripMode grip, GuardResult expected)
            {
                CombatStats stats = CharacterStatCalculator.CalculateDerived(basis, default, default, weapon, shield, default, grip).combat;
                CharacterVitals vitals = Vitals(stamina: 50);
                CharacterFlags flags = default;
                CharacterDefenseState defense = new CharacterDefenseState { isGuarding = true, guardElapsedTime = elapsed };
                HitResolution hit = HitResolver.Resolve(Attack(10), ref vitals, stats, ref flags, ref defense, Context());
                Assert.AreEqual(expected, hit.result.guardResult);
                Assert.AreEqual(expected == GuardResult.JustGuard ? 0 : 20, hit.result.totalDamage);
                Assert.AreEqual(expected == GuardResult.JustGuard ? 65 : expected == GuardResult.Guarded ? 40 : 50, vitals.currentStamina);
            }
        }

        [TestCase(GripMode.OneHanded, 1f, GuardResult.Guarded, 5, 2)]
        [TestCase(GripMode.TwoHanded, 1f, GuardResult.NoGuard, 20, 4)]
        [TestCase(GripMode.TwoHanded, 0f, GuardResult.GuardBreak, 20, 0)]
        public void GuardHand_UsesTheSameHandForArcCutAndGuardBreak(GripMode grip, float side,
            GuardResult expected, int damage, int remaining)
        {
            EquipmentStatModifiers weapon = new EquipmentStatModifiers
            {
                overridesGuard = true, guardStats = new GuardStats
                    { horizontalGuardAngle3D = 60f, slashCut = 0.25f, guardStrength = 0.2f },
            };
            EquipmentStatModifiers shield = new EquipmentStatModifiers
            {
                overridesGuard = true, guardStats = new GuardStats
                    { horizontalGuardAngle3D = 90f, slashCut = 0.75f, guardStrength = 0.8f },
            };
            CombatStats combat = CharacterStatCalculator.CalculateDerived(default, default, default, weapon, shield, default, grip).combat;
            HitContext context = Context();
            context.horizontalAttackOffset = new Vector2(side, 1f);
            CharacterVitals vitals = Vitals(stamina: 4f);
            CharacterDefenseState defense = new CharacterDefenseState { isGuarding = true, guardElapsedTime = 1f };
            CharacterFlags flags = default;
            DamageResult result = HitResolver.Resolve(Attack(10f), ref vitals, combat, ref flags, ref defense, context).result;
            Assert.AreEqual(expected, result.guardResult);
            Assert.AreEqual(damage, result.totalDamage);
            Assert.AreEqual(remaining, vitals.currentStamina);
        }

        [TestCase(GuardDirection.Front, 90f, 1f, 1f, true)]
        [TestCase(GuardDirection.Front, 90f, -1.01f, 1f, false)]
        [TestCase(GuardDirection.Back, 90f, -1f, -1f, true)]
        [TestCase(GuardDirection.Back, 90f, 1.01f, -1f, false)]
        [TestCase(GuardDirection.Front, 270f, 2f, -1f, true)]
        [TestCase(GuardDirection.Front, 270f, 0f, -1f, false)]
        [TestCase(GuardDirection.Front, 0f, 1f, 0f, true)]
        [TestCase(GuardDirection.Back, 0f, 1f, 0f, false)]
        [TestCase(GuardDirection.Both, 90f, 1f, 0f, true)]
        [TestCase(GuardDirection.Front, 90f, 0f, 0f, true)]
        public void HitResolver_HorizontalGuardAngle_UsesTheConfiguredArcAndLegacyFallback(
            GuardDirection direction, float degrees, float side, float forward, bool succeeds)
        {
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            CharacterDefenseState defense = new CharacterDefenseState { isGuarding = true, guardElapsedTime = 1f };
            CombatStats combat = Combat(0.2f);
            combat.guardStats.guardDirection = direction;
            combat.guardStats.horizontalGuardAngle3D = degrees;
            HitContext context = Context();
            context.isAttackFromFront = forward >= 0f;
            context.horizontalAttackOffset = new Vector2(side, forward);

            DamageResult result = HitResolver.Resolve(Attack(10f), ref vitals, in combat,
                ref flags, ref defense, context).result;

            Assert.AreEqual(succeeds ? GuardResult.Guarded : GuardResult.NoGuard, result.guardResult);
            Assert.AreEqual(succeeds ? 92f : 100f, vitals.currentStamina);
        }

        [Test]
        public void HitResolver_VanishedTarget_IgnoresDamageWithoutChangingResourcesOrGuard()
        {
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            flags.IsVanished = true;
            CharacterDefenseState defense = new CharacterDefenseState { isGuarding = true, guardElapsedTime = 1f };

            HitResolution result = HitResolver.Resolve(Attack(30f, 10f), ref vitals,
                Combat(), ref flags, ref defense, Context());

            Assert.IsTrue(result.ignored);
            Assert.AreEqual(1000, vitals.currentHp);
            Assert.AreEqual(100f, vitals.currentStamina);
            Assert.AreEqual(100f, vitals.currentArmor);
            Assert.IsTrue(defense.isGuarding);
            Assert.AreEqual(1f, defense.guardElapsedTime);
        }

        [TestCase(false, 3f, GuardResult.Guarded)]
        [TestCase(true, 3f, GuardResult.Guarded)]
        [TestCase(false, 2.99f, GuardResult.GuardBreak)]
        [TestCase(true, 2.99f, GuardResult.GuardBreak)]
        public void HitResolver_GuardStrength_UsesSameRatioForStaminaAndMp(
            bool barrier, float available, GuardResult expected)
        {
            CharacterVitals vitals = Vitals(stamina: barrier ? 100f : available);
            vitals.currentMp = barrier ? available : 100f;
            CharacterFlags flags = default;
            CharacterDefenseState defense = new() { isGuarding = !barrier, guardElapsedTime = 1f };
            HitContext context = Context();
            context.usesMpBarrier = barrier;
            HitResolution hit = HitResolver.Resolve(Attack(10f), ref vitals, Combat(0.7f),
                ref flags, ref defense, context);

            Assert.AreEqual(expected, hit.result.guardResult);
            Assert.AreEqual(available, hit.result.guardDamage);
            Assert.AreEqual(barrier ? 100f : 0f, vitals.currentStamina);
            Assert.AreEqual(barrier ? 3f : 0f, hit.barrierDamage);
        }

        [Test]
        public void HitResolver_GuardAndArmorDamage_AreIndependentChannels()
        {
            CharacterVitals vitals = Vitals(stamina: 50f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = new CharacterDefenseState { isGuarding = true, guardElapsedTime = 1f };

            HitResolution resolution = HitResolver.Resolve(Attack(40f, 5f), ref vitals,
                Combat(0.5f), ref flags, ref defense, Context());

            Assert.AreEqual(GuardResult.Guarded, resolution.result.guardResult);
            Assert.AreEqual(30f, vitals.currentStamina);
            Assert.AreEqual(95f, vitals.currentArmor);
            Assert.AreEqual(20f, resolution.result.guardDamage);
            Assert.AreEqual(5f, resolution.result.armorDamage);
            Assert.AreEqual(0f, resolution.result.actionArmorDamage);
        }

        [Test]
        public void HitResolver_ExactStaminaDrain_RemainsGuardedAtZeroStamina()
        {
            CharacterVitals vitals = Vitals(stamina: 20f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = new CharacterDefenseState { isGuarding = true, guardElapsedTime = 1f };

            HitResolution resolution = HitResolver.Resolve(Attack(40f), ref vitals,
                Combat(0.5f), ref flags, ref defense, Context());

            Assert.AreEqual(GuardResult.Guarded, resolution.result.guardResult);
            Assert.AreEqual(0f, vitals.currentStamina);
            Assert.AreEqual(20f, resolution.result.guardDamage);
        }

        [Test]
        public void HitResolver_InsufficientStamina_ReportsActualDrainAndGuardBreak()
        {
            CharacterVitals vitals = Vitals(stamina: 5f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = new CharacterDefenseState { isGuarding = true, guardElapsedTime = 1f };

            HitResolution resolution = HitResolver.Resolve(Attack(40f), ref vitals,
                Combat(0.5f), ref flags, ref defense, Context());

            Assert.AreEqual(GuardResult.GuardBreak, resolution.result.guardResult);
            Assert.AreEqual(5f, resolution.result.guardDamage);
            Assert.AreEqual(0f, vitals.currentStamina);
            Assert.AreEqual(ActState.GuardBroken, flags.ActState);
        }

        [TestCase(0f, 30f)]
        [TestCase(50f, 15f)]
        [TestCase(100f, 0f)]
        public void HitResolver_JustGuard_AttackResistanceReducesOnlyTheMeleeAttackersArmorLoss(
            float resistance, float expectedBreak)
        {
            CharacterVitals vitals = Vitals(20f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = new() { isGuarding = true };
            DamageData attack = Attack(0f, 30f);
            attack.justGuardResistance = resistance;
            HitContext context = Context();
            context.actionEffects.actionArmorValue = 5f;
            HitResolution hit = HitResolver.Resolve(attack, ref vitals, Combat(), ref flags, ref defense, context);
            Assert.AreEqual(expectedBreak, hit.attackerArmorBreak);
            Assert.AreEqual(30f, vitals.currentArmor);
            Assert.AreEqual(0f, hit.result.actionArmorDamage);
            defense.guardElapsedTime = 0.25f;
            HitResolution normal = HitResolver.Resolve(attack, ref vitals, Combat(), ref flags, ref defense, context);
            Assert.AreEqual(GuardResult.Guarded, normal.result.guardResult);
            Assert.AreEqual(0f, normal.attackerArmorBreak);
            Assert.AreEqual(5f, normal.result.actionArmorDamage);
            Assert.AreEqual(5f, vitals.currentArmor);
        }

        [Test]
        public void HitResolver_JustGuard_ReguardSkipsDelayWithoutReopeningDuringTheSameHold()
        {
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            CharacterDefenseState defense = new() { isGuarding = true };
            CombatStats combat = Combat();
            combat.guardStats.justGuardStartTime = .25f;
            combat.guardStats.justGuardDuration = .125f;
            HitContext context = Context();

            GuardResult HitAt(float time, float elapsed)
            {
                context.currentTime = time;
                defense.guardElapsedTime = elapsed;
                return HitResolver.Resolve(Attack(), ref vitals, combat, ref flags, ref defense, context).result.guardResult;
            }

            GuardJudgmentLogic.BeginGuard(ref defense, 10f);
            Assert.AreEqual(GuardResult.Guarded, HitAt(10f, 0f));
            Assert.AreEqual(GuardResult.JustGuard, HitAt(10.25f, .25f));
            Assert.AreEqual(GuardResult.JustGuard, HitAt(10.375f, .375f));
            Assert.AreEqual(GuardResult.Guarded, HitAt(10.5f, .5f));
            Assert.AreEqual(12.375f, defense.continuousJustGuardUntil);
            GuardJudgmentLogic.BeginGuard(ref defense, 12.35f);
            Assert.AreEqual(GuardResult.JustGuard, HitAt(12.4f, .05f), "構えた時点で受付が早まる");
            Assert.AreEqual(14.4f, defense.continuousJustGuardUntil, .0001f);
            Assert.AreEqual(GuardResult.Guarded, HitAt(12.6f, .25f), "元の発生時刻に二度目の判定を出さない");
            GuardJudgmentLogic.BeginGuard(ref defense, defense.continuousJustGuardUntil);
            Assert.AreEqual(GuardResult.Guarded, HitAt(14.4f, 0f));
            Assert.AreEqual(GuardResult.JustGuard, HitAt(14.65f, .25f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HitResolver_JustGuard_DoesNotDamageDefenderArmor(bool projectile)
        {
            CharacterVitals vitals = Vitals(20f, 40f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = new CharacterDefenseState { isGuarding = true };
            DamageData attack = Attack(99f, 30f);
            attack.isProjectile = projectile;
            attack.justGuardResistance = 50f;

            HitResolution resolution = HitResolver.Resolve(attack, ref vitals,
                Combat(), ref flags, ref defense, Context());

            Assert.AreEqual(GuardResult.JustGuard, resolution.result.guardResult);
            Assert.AreEqual(0, resolution.result.totalDamage);
            Assert.AreEqual(0f, resolution.result.guardDamage);
            Assert.AreEqual(55f, vitals.currentStamina);
            Assert.AreEqual(30f, vitals.currentArmor);
            Assert.AreEqual(projectile ? 0f : 15f, resolution.attackerArmorBreak);
            Assert.AreEqual(0f, resolution.result.armorDamage);
            Assert.AreEqual(12f, defense.continuousJustGuardUntil);
            Assert.IsFalse(resolution.interruptAction);
        }

        [Test]
        public void HitResolver_JustGuard_HoldingDoesNotExtendOrRefreshTheWindow()
        {
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            CharacterDefenseState defense = new() { isGuarding = true };
            HitContext context = Context();

            GuardResult HitAt(float time)
            {
                context.currentTime = time;
                return HitResolver.Resolve(Attack(), ref vitals, Combat(), ref flags, ref defense, context).result.guardResult;
            }

            Assert.AreEqual(GuardResult.JustGuard, HitAt(10f));
            defense.guardElapsedTime = .2f;
            Assert.AreEqual(GuardResult.Guarded, HitAt(10.2f));
            defense.guardElapsedTime = 1.99f;
            Assert.AreEqual(GuardResult.Guarded, HitAt(11.99f));
            Assert.AreEqual(12f, defense.continuousJustGuardUntil);
        }

        [Test]
        public void HitResolver_GuardAttack_PreventsBreakWhileConsumingAvailableStamina()
        {
            CharacterVitals vitals = Vitals(stamina: 5f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = new CharacterDefenseState { isGuarding = true, guardElapsedTime = 1f };
            HitContext context = Context();
            context.actionEffects.hasGuardAttackEffect = true;

            HitResolution resolution = HitResolver.Resolve(Attack(40f), ref vitals,
                Combat(0.5f), ref flags, ref defense, context);

            Assert.AreEqual(GuardResult.Guarded, resolution.result.guardResult);
            Assert.AreEqual(5f, resolution.result.guardDamage);
            Assert.AreEqual(0f, vitals.currentStamina);
            Assert.AreEqual(ActState.Neutral, flags.ActState);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HitResolver_ActionBlockingStatus_DisablesGuardWithoutConsumingStamina(bool guardPoint)
        {
            StatusEffectStore store = new StatusEffectStore();
            store.Apply(1, new StatusEffectInfo { effect = StatusEffectId.Stun, duration = 5f });
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            CharacterDefenseState defense = new CharacterDefenseState { isGuarding = !guardPoint };
            HitContext context = Context();
            context.actionEffects.hasGuardPoint = guardPoint;
            context.targetEffects = store.GetSummary(1);

            HitResolution resolution = HitResolver.Resolve(Attack(30f), ref vitals,
                Combat(), ref flags, ref defense, context);

            Assert.AreEqual(GuardResult.NoGuard, resolution.result.guardResult);
            Assert.AreEqual(100f, vitals.currentStamina);
            Assert.AreEqual(0f, resolution.result.guardDamage);
        }

        [TestCase(AttackFeature.None, true, 50f, GuardResult.Guarded, 20f)]
        [TestCase(AttackFeature.JustGuardImmune, true, 50f, GuardResult.Guarded, 20f)]
        [TestCase(AttackFeature.Unguardable, true, 50f, GuardResult.NoGuard, 0f)]
        [TestCase(AttackFeature.None, false, 50f, GuardResult.NoGuard, 0f)]
        [TestCase(AttackFeature.None, true, 5f, GuardResult.GuardBreak, 5f)]
        public void HitResolver_GuardPoint_UsesOrdinaryGuardRules(AttackFeature feature, bool front,
            float stamina, GuardResult expected, float drain)
        {
            CharacterVitals vitals = Vitals(stamina: stamina);
            CharacterFlags flags = default;
            CharacterDefenseState defense = new CharacterDefenseState { continuousJustGuardUntil = 12f };
            HitContext context = Context();
            context.actionEffects.hasGuardPoint = true;
            context.isAttackFromFront = front;
            DamageData attack = Attack(40f);
            attack.feature = feature;
            CombatStats combat = Combat(0.5f);
            combat.guardStats.guardDirection = GuardDirection.Front;
            combat.guardStats.slashCut = 0.5f;

            HitResolution resolution = HitResolver.Resolve(attack, ref vitals,
                combat, ref flags, ref defense, context);

            Assert.AreEqual(expected, resolution.result.guardResult);
            Assert.AreEqual(drain, resolution.result.guardDamage);
            Assert.AreEqual(stamina - drain, vitals.currentStamina);
            Assert.IsFalse(defense.isGuarding);
            Assert.AreEqual(12f, defense.continuousJustGuardUntil);
            if (expected == GuardResult.Guarded) { Assert.AreEqual(10, resolution.result.totalDamage); }
        }

        [TestCase(false, GuardResult.GuardBreak, HitReaction.GuardBreak)]
        [TestCase(true, GuardResult.Guarded, HitReaction.None)]
        public void HitResolver_GuardPointWithSuperArmor_OnlyGuardAttackPreventsStaminaBreak(
            bool guardAttack, GuardResult expectedGuard, HitReaction expectedReaction)
        {
            CharacterVitals vitals = Vitals(0f, stamina: 1f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            HitContext context = Context();
            context.actionEffects.hasGuardPoint = true;
            context.actionEffects.hasSuperArmor = true;
            context.actionEffects.hasGuardAttackEffect = guardAttack;
            HitResolution hit = HitResolver.Resolve(Attack(guardDamage: 10f), ref vitals,
                Combat(), ref flags, ref defense, context);
            Assert.AreEqual(expectedGuard, hit.result.guardResult);
            Assert.AreEqual(expectedReaction, hit.result.hitReaction);
            Assert.AreEqual(1f, hit.result.guardDamage);
        }

        [TestCase(GuardPointDirection.Back, 0f, 1f, GuardResult.Guarded)]
        [TestCase(GuardPointDirection.Back, 0f, -1f, GuardResult.Guarded)]
        [TestCase(GuardPointDirection.Back, 1f, 0f, GuardResult.NoGuard)]
        [TestCase(GuardPointDirection.Both, 1f, 0f, GuardResult.Guarded)]
        public void HitResolver_OverlappingGuardPoints_KeepEachArc(GuardPointDirection second,
            float side, float forward, GuardResult expected)
        {
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            CombatStats combat = Combat();
            combat.guardStats.horizontalGuardAngle3D = 90f;
            HitContext context = Context();
            context.horizontalAttackOffset = new Vector2(side, forward);
            context.isAttackFromFront = forward >= 0f;
            context.actionEffects = ActionEffectProcessor.Evaluate(new[]
            {
                new ActionEffect { type = ActionEffectType.GuardPoint, guardPointDirection = GuardPointDirection.Front, duration = 1f },
                new ActionEffect { type = ActionEffectType.GuardPoint, guardPointDirection = second, duration = 1f },
            }, 0f);

            HitResolution resolution = HitResolver.Resolve(Attack(), ref vitals, combat, ref flags, ref defense, context);
            Assert.AreEqual(expected, resolution.result.guardResult);
        }

        [TestCase(0f, -1f, GuardResult.JustGuard)]
        [TestCase(1f, 12f, GuardResult.Guarded)]
        [TestCase(1f, -1f, GuardResult.Guarded)]
        public void HitResolver_GuardPoint_PreservesManualJustGuardTiming(float elapsed,
            float continuousUntil, GuardResult expected)
        {
            CharacterVitals vitals = Vitals(stamina: 50f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = new CharacterDefenseState
            {
                isGuarding = true, guardElapsedTime = elapsed, continuousJustGuardUntil = continuousUntil,
            };
            HitContext context = Context();
            context.actionEffects.hasGuardPoint = true;

            HitResolution resolution = HitResolver.Resolve(Attack(30f), ref vitals,
                Combat(), ref flags, ref defense, context);

            Assert.AreEqual(expected, resolution.result.guardResult);
            Assert.AreEqual(expected == GuardResult.JustGuard ? 65f : 20f, vitals.currentStamina);
            Assert.AreEqual(elapsed, defense.guardElapsedTime);
            Assert.IsTrue(defense.isGuarding);
        }

        [TestCase(ActState.Dead, false, 0)]
        [TestCase(ActState.WakeUp, false, 1000)]
        [TestCase(ActState.Neutral, true, 1000)]
        public void HitResolver_IgnoredHit_DoesNotMutateDefenseOrVitals(ActState state, bool invincible, int hp)
        {
            CharacterVitals vitals = Vitals(20f, 40f);
            vitals.currentHp = hp;
            CharacterFlags flags = default;
            flags.ActState = state;
            CharacterDefenseState defense = new CharacterDefenseState { actionArmorConsumed = 5f, armorRecoveryTimer = 2f };
            HitContext context = Context();
            context.actionEffects.isInvincible = invincible;

            HitResolution resolution = HitResolver.Resolve(Attack(90f, 90f), ref vitals,
                Combat(), ref flags, ref defense, context);

            Assert.IsTrue(resolution.ignored);
            Assert.AreEqual(hp, vitals.currentHp);
            Assert.AreEqual(20f, vitals.currentArmor);
            Assert.AreEqual(40f, vitals.currentStamina);
            Assert.AreEqual(5f, defense.actionArmorConsumed);
            Assert.AreEqual(2f, defense.armorRecoveryTimer);
            Assert.AreEqual(state, flags.ActState);
        }

        [Test]
        public void HitResolver_ActionArmorBreak_InterruptsOnceAndFlinchRemovesArmorOnNextHit()
        {
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            HitContext context = Context();
            context.actionEffects.actionArmorValue = 10f;

            HitResolution first = HitResolver.Resolve(Attack(armorDamage: 15f), ref vitals,
                Combat(), ref flags, ref defense, context);
            HitResolution second = HitResolver.Resolve(Attack(armorDamage: 15f), ref vitals,
                Combat(), ref flags, ref defense, context);

            Assert.IsTrue(first.interruptAction);
            Assert.AreEqual(HitReaction.Flinch, first.result.hitReaction);
            Assert.AreEqual(10f, first.result.actionArmorDamage);
            Assert.AreEqual(5f, first.result.armorDamage);
            Assert.AreEqual(ActState.Flinch, flags.ActState);
            Assert.IsFalse(second.interruptAction);
            Assert.AreEqual(0f, vitals.currentArmor);
        }

        [Test]
        public void HitResolver_SuperArmor_PreventsReactionAndInterruptionButStillTakesDamage()
        {
            CharacterVitals vitals = Vitals(0f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            HitContext context = Context();
            context.actionEffects.actionArmorValue = 10f;
            context.actionEffects.hasSuperArmor = true;

            HitResolution resolution = HitResolver.Resolve(Attack(armorDamage: 15f), ref vitals,
                Combat(), ref flags, ref defense, context);

            Assert.Less(vitals.currentHp, vitals.maxHp);
            Assert.AreEqual(HitReaction.None, resolution.result.hitReaction);
            Assert.IsFalse(resolution.interruptAction);
        }

        [Test]
        public void HitResolver_ArmorBreakBonus_AppliesOnlyOnTheBreakingHit()
        {
            CharacterVitals vitals = Vitals(10f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;

            HitResolution first = HitResolver.Resolve(Attack(armorDamage: 15f), ref vitals,
                Combat(), ref flags, ref defense, Context());
            HitResolution second = HitResolver.Resolve(Attack(armorDamage: 15f), ref vitals,
                Combat(), ref flags, ref defense, Context());

            Assert.AreEqual(26, first.result.totalDamage);
            Assert.AreEqual(20, second.result.totalDamage);
        }

        [Test]
        public void HitResolver_ArmorOverkill_CannotInvalidateLaterActionArmor()
        {
            CharacterVitals vitals = Vitals(5f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            HitContext context = Context();
            HitResolution first = HitResolver.Resolve(Attack(armorDamage: 30f), ref vitals,
                Combat(), ref flags, ref defense, context);
            context.actionEffects.actionArmorValue = 10f;
            HitResolution second = HitResolver.Resolve(Attack(armorDamage: 1f), ref vitals,
                Combat(), ref flags, ref defense, context);

            Assert.AreEqual(HitReaction.None, second.result.hitReaction);
            Assert.AreEqual(1f, second.result.actionArmorDamage);
            Assert.AreEqual(5f, first.result.armorDamage);
            Assert.AreEqual(0f, vitals.currentArmor);
        }

        [Test]
        public void HitResolver_LethalOverkill_SeparatesHpLostFromAttackDamage()
        {
            CharacterVitals vitals = Vitals();
            vitals.currentHp = 3;
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            DamageResult result = HitResolver.Resolve(Attack(), ref vitals, Combat(), ref flags, ref defense, Context()).result;
            Assert.AreEqual(20, result.totalDamage);
            Assert.AreEqual(3, result.hpLost);
            Assert.AreEqual(1000, result.defenderMaxHp);
            Assert.AreEqual(0f, result.mpLost);
        }

        [TestCase(false, 10)]
        [TestCase(true, 8)]
        public void HitResolver_BuffsAndCuts_ApplyInOrderToActualHp(bool guarding, int expected)
        {
            StatusEffectStore store = new();
            store.Apply(1, new StatusEffectInfo { effect = StatusEffectId.AttackUp, modifier = 0.5f, duration = 5f });
            store.Apply(2, new StatusEffectInfo { effect = StatusEffectId.DefenseUp, modifier = 0.5f, duration = 5f });
            store.Apply(2, new StatusEffectInfo { effect = StatusEffectId.Weakness, modifier = 0.25f, duration = 5f });
            HitContext context = Context();
            context.attackerAttackMultiplier = store.GetSummary(1).AttackMultiplier;
            context.targetEffects = store.GetSummary(2);
            context.actionEffects = ActionEffectProcessor.Evaluate(new[]
            {
                new ActionEffect { type = ActionEffectType.DamageReduction, duration = 2f, value = 0.6f },
                new ActionEffect { type = ActionEffectType.DamageReduction, duration = 2f, value = 0.2f },
            }, 0.5f);
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            CharacterDefenseState defense = new() { isGuarding = guarding, guardElapsedTime = 1f };
            CombatStats combat = Combat();
            combat.defense.slash = 10;
            combat.guardStats.slashCut = 0.2f;
            // 攻30・防15で20。盾ありなら16。弱体化で×1.25、最後に強い方の軽減60%。
            DamageResult result = HitResolver.Resolve(Attack(), ref vitals, combat, ref flags, ref defense, context).result;
            Assert.AreEqual(expected, result.totalDamage);
            Assert.AreEqual(expected, result.hpLost);
            Assert.AreEqual(1000 - expected, vitals.currentHp);
        }

        [TestCase(StatusEffectId.AttackUp, false)]
        [TestCase(StatusEffectId.DefenseUp, false)]
        [TestCase(StatusEffectId.Weakness, false)]
        [TestCase(StatusEffectId.AttackUp, true)]
        [TestCase(StatusEffectId.DefenseUp, true)]
        [TestCase(StatusEffectId.Weakness, true)]
        public void HitResolver_StackedModifiers_KeepTheConfiguredPercentage(StatusEffectId effect, bool separateSources)
        {
            StatusEffectStore store = new();
            StatusEffectInfo info = new() { effect = effect, modifier = 0.4f, duration = 5f, maxStack = 2 };
            store.Apply(1, info, 10);
            store.Apply(1, info, separateSources ? 11 : 10);
            CharacterStatusEffects summary = store.GetSummary(1);
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            HitContext context = Context();
            context.attackerAttackMultiplier = summary.AttackMultiplier;
            context.targetEffects = summary;
            DamageData attack = Attack();
            CombatStats combat = Combat();
            // 25 × 1.4² = 49。防御バフの場合は攻撃48、補正後の防御49で約23.75を切り捨てる。
            bool buffDefense = effect == StatusEffectId.DefenseUp;
            attack.damage.slash = buffDefense ? 48 : 25;
            combat.defense.slash = buffDefense ? 25 : 0;
            DamageResult hit = HitResolver.Resolve(attack, ref vitals, combat, ref flags, ref defense, context).result;
            Assert.AreEqual(buffDefense ? 23 : 49, hit.hpLost);
        }

        [TestCase(10, 13)]
        [TestCase(90, 117)]
        public void HitResolver_CounterBonus_PreservesWholeDamage(int slash, int expected)
        {
            CharacterVitals vitals = Vitals();
            CharacterFlags flags = default;
            flags.ActState = ActState.AttackPrep;
            CharacterDefenseState defense = default;
            DamageData attack = Attack();
            attack.damage = new ElementalStatus { slash = slash };

            HitResolution resolution = HitResolver.Resolve(attack, ref vitals,
                Combat(), ref flags, ref defense, Context());

            Assert.AreEqual(expected, resolution.result.totalDamage);
            Assert.AreEqual(SituationalBonus.Counter, resolution.result.situationalBonus);
        }

        [Test]
        public void HitResolver_Knockback_ComputesResistanceAdjustedImpulse()
        {
            CharacterVitals vitals = Vitals(0f);
            CharacterFlags flags = default;
            CharacterDefenseState defense = default;
            CombatStats combat = Combat();
            combat.knockbackResistance = 0.25f;
            DamageData attack = Attack();
            attack.knockbackForce = new Vector2(8f, 4f);

            HitResolution resolution = HitResolver.Resolve(attack, ref vitals,
                combat, ref flags, ref defense, Context());

            Assert.AreEqual(HitReaction.Knockback, resolution.result.hitReaction);
            Assert.AreEqual(new Vector2(6f, 3f), resolution.knockback);
            Assert.AreEqual(ActState.Knockbacked, flags.ActState);
        }

        [Test]
        public void HitResolver_DefenseTick_PreservesRecoveryDelayAndRestoresArmorOnStunExit()
        {
            CharacterVitals vitals = Vitals(20f);
            CharacterDefenseState defense = new CharacterDefenseState
            {
                isGuarding = true, armorRecoveryRate = 10f, armorRecoveryTimer = 0.5f,
            };

            HitResolver.TickDefense(ref vitals, ActState.Neutral, ref defense, 1f, true);
            Assert.AreEqual(20f, vitals.currentArmor);
            Assert.AreEqual(1f, defense.guardElapsedTime);
            Assert.AreEqual(1f, defense.actionElapsedTime);
            HitResolver.TickDefense(ref vitals, ActState.Neutral, ref defense, 0.5f, false);
            Assert.AreEqual(25f, vitals.currentArmor);
            defense.previousActState = ActState.Flinch;
            HitResolver.TickDefense(ref vitals, ActState.Neutral, ref defense, 0.1f, false);
            Assert.AreEqual(100f, vitals.currentArmor);
            Assert.AreEqual(ActState.Neutral, defense.previousActState);
        }
    }
}
