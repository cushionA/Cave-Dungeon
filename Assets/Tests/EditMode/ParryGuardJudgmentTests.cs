using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// ガード判定ロジックのテスト。新仕様:
    /// - ダメージ軽減はGuardStats属性別カットで決まる。GetDamageReductionは廃止。
    /// - JustGuardはダメージ完全0。構え直しの補正は発生待ちだけを省略する。
    /// - 即ブレイク判定(attackPower > guardStrength)は廃止。
    ///   ブレイクは「スタミナ削り(guardDamage × (1 - guardStrength))がcurrentStaminaを超えた時」のみ。
    /// - GuardAttack効果中はスタミナ不足でもブレイクしない。
    /// </summary>
    public class ParryGuardJudgmentTests
    {
        // --- ヘルパー: 十分なスタミナで呼ぶショートカット ---
        private static GuardResult Judge(
            bool isGuarding,
            float guardTimeSinceStart,
            AttackFeature feature = AttackFeature.None,
            bool inContinuousJustGuardWindow = false,
            GuardDirection guardDirection = GuardDirection.Front,
            bool isAttackFromFront = true,
            bool hasGuardAttackEffect = false,
            float currentStamina = 100f,
            float guardStrength = 0f,
            float guardDamage = 0f)
        {
            return GuardJudgmentLogic.Judge(
                isGuarding, guardTimeSinceStart, inContinuousJustGuardWindow,
                feature, guardDirection, isAttackFromFront, hasGuardAttackEffect,
                currentStamina, guardStrength, guardDamage);
        }

        // --- 通常ガード判定 ---

        [Test]
        public void GuardJudgmentLogic_Judge_WhenNotGuarding_ReturnsNoGuard()
        {
            GuardResult result = Judge(isGuarding: false, guardTimeSinceStart: 0f);
            Assert.AreEqual(GuardResult.NoGuard, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_Unguardable_OutsideJustGuardWindow_ReturnsNoGuard()
        {
            // Unguardable 単独: 通常ガード不可、ジャスガは可能
            // タイミング窓外なので NoGuard
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.5f,
                feature: AttackFeature.Unguardable);
            Assert.AreEqual(GuardResult.NoGuard, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_Unguardable_WithinJustGuardWindow_ReturnsJustGuard()
        {
            // Unguardable 単独: ジャスガは可能。タイミング窓内なら JustGuard
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.05f,
                feature: AttackFeature.Unguardable);
            Assert.AreEqual(GuardResult.JustGuard, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_UnguardablePlusJustGuardImmune_WithinWindow_ReturnsNoGuard()
        {
            // Unguardable + JustGuardImmune の組合せ = 完全防御不能 (旧 Unparriable 相当)
            // タイミング窓内でも NoGuard
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.05f,
                feature: AttackFeature.Unguardable | AttackFeature.JustGuardImmune);
            Assert.AreEqual(GuardResult.NoGuard, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_UnguardablePlusJustGuardImmune_OutsideWindow_ReturnsNoGuard()
        {
            // Unguardable + JustGuardImmune の組合せ: タイミング外でも NoGuard
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.5f,
                feature: AttackFeature.Unguardable | AttackFeature.JustGuardImmune);
            Assert.AreEqual(GuardResult.NoGuard, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_Unguardable_HeldBeyondReguardWindow_ReturnsNoGuard()
        {
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.5f,
                inContinuousJustGuardWindow: true,
                feature: AttackFeature.Unguardable);
            Assert.AreEqual(GuardResult.NoGuard, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_WithinJustGuardWindow_ReturnsJustGuard()
        {
            GuardResult result = Judge(isGuarding: true, guardTimeSinceStart: 0.05f);
            Assert.AreEqual(GuardResult.JustGuard, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_OutsideJustGuardWindow_ReturnsGuarded()
        {
            GuardResult result = Judge(isGuarding: true, guardTimeSinceStart: 0.5f);
            Assert.AreEqual(GuardResult.Guarded, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_JustGuardImmune_OutsideWindow_ReturnsGuarded()
        {
            // JustGuardImmune: JustGuard窓内でも JustGuard 不成立
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.05f,
                feature: AttackFeature.JustGuardImmune);
            Assert.AreEqual(GuardResult.Guarded, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_ReguardDoesNotExtendDuration()
        {
            Assert.AreEqual(GuardResult.Guarded, Judge(true, 0.5f, inContinuousJustGuardWindow: true));
            Assert.AreEqual(GuardResult.Guarded, Judge(true, 0f, AttackFeature.JustGuardImmune,
                inContinuousJustGuardWindow: true));
        }

        [TestCase(11.999f, true)]
        [TestCase(12f, false)]
        [TestCase(12.01f, false)]
        public void JustGuard_ReguardChecksTheDeadlineOnlyWhenTheNewGuardStarts(float start, bool immediate)
        {
            CharacterDefenseState defense = new() { continuousJustGuardUntil = 12f };
            GuardJudgmentLogic.BeginGuard(ref defense, start);
            Assert.AreEqual(immediate, defense.skipJustGuardStartup);
            Assert.IsFalse(defense.justGuardReadySignaled);
            GuardJudgmentLogic.BeginGuard(ref defense, start);
            Assert.IsFalse(defense.skipJustGuardStartup, "構え直しに失敗した後は新たな成功が必要");
        }

        // --- スタミナ削りによるガードブレイク ---

        [Test]
        public void GuardJudgmentLogic_Judge_StaminaSufficient_ReturnsGuarded()
        {
            // 削り量 = 50 × (1 - 0.6) = 20、スタミナ100 >= 20 → Guarded
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.5f,
                currentStamina: 100f, guardStrength: 0.6f, guardDamage: 50f);
            Assert.AreEqual(GuardResult.Guarded, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_StaminaEqualsGuardDrain_ReturnsGuarded()
        {
            GuardResult result = Judge(isGuarding: true, guardTimeSinceStart: 0.5f,
                currentStamina: 20f, guardStrength: 0.6f, guardDamage: 50f);

            Assert.AreEqual(GuardResult.Guarded, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_StaminaInsufficient_ReturnsGuardBreak()
        {
            // 削り量 = 100 × (1 - 0.1) = 90、スタミナ5 < 90 → GuardBreak
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.5f,
                currentStamina: 5f, guardStrength: 0.1f, guardDamage: 100f);
            Assert.AreEqual(GuardResult.GuardBreak, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_StaminaInsufficient_WithGuardAttack_ReturnsGuarded()
        {
            // スタミナ不足でもGuardAttack効果中はGuardBreakしない
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.5f,
                hasGuardAttackEffect: true,
                currentStamina: 5f, guardStrength: 0.1f, guardDamage: 100f);
            Assert.AreEqual(GuardResult.Guarded, result);
        }

        [Test]
        public void GuardJudgmentLogic_Judge_FullGuardStrength_NoDrain()
        {
            // 削り量 0 でスタミナ不足でもガード成立(完全受け流し)
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.5f,
                currentStamina: 0f, guardStrength: 1f, guardDamage: 30f);
            Assert.AreEqual(GuardResult.Guarded, result);
        }

        [TestCase(10f, 0.7f, 3f)]
        [TestCase(20f, 0.7f, 6f)]
        [TestCase(0.5f, 0.7f, 0.15f)]
        [TestCase(10f, 0f, 10f)]
        [TestCase(10f, 1f, 0f)]
        [TestCase(10f, -0.1f, 10f)]
        [TestCase(10f, 1.1f, 0f)]
        [TestCase(-1f, 0.7f, 0f)]
        public void GuardJudgmentLogic_CalculateStaminaDrain_ReducesByClampedRatio(
            float guardDamage, float strength, float expected)
        {
            Assert.AreEqual(expected, GuardJudgmentLogic.CalculateStaminaDrain(guardDamage, strength));
        }

        // --- ガード方向 ---

        [Test]
        public void GuardJudgmentLogic_IsGuardDirectionValid_FrontAndFromFront_ReturnsTrue()
        {
            Assert.IsTrue(GuardJudgmentLogic.IsGuardDirectionValid(GuardDirection.Front, true));
        }

        [Test]
        public void GuardJudgmentLogic_IsGuardDirectionValid_FrontAndFromBehind_ReturnsFalse()
        {
            Assert.IsFalse(GuardJudgmentLogic.IsGuardDirectionValid(GuardDirection.Front, false));
        }

        [Test]
        public void GuardJudgmentLogic_IsGuardDirectionValid_Both_AlwaysTrue()
        {
            Assert.IsTrue(GuardJudgmentLogic.IsGuardDirectionValid(GuardDirection.Both, true));
            Assert.IsTrue(GuardJudgmentLogic.IsGuardDirectionValid(GuardDirection.Both, false));
        }

        [Test]
        public void GuardJudgmentLogic_Judge_WrongDirection_ReturnsNoGuard()
        {
            GuardResult result = Judge(
                isGuarding: true, guardTimeSinceStart: 0.05f,
                guardDirection: GuardDirection.Front,
                isAttackFromFront: false);
            Assert.AreEqual(GuardResult.NoGuard, result);
        }

        // --- IsGuardSucceeded ---

        [Test]
        public void GuardJudgmentLogic_IsGuardSucceeded_GuardedAndJustGuard_True()
        {
            Assert.IsTrue(GuardJudgmentLogic.IsGuardSucceeded(GuardResult.Guarded));
            Assert.IsTrue(GuardJudgmentLogic.IsGuardSucceeded(GuardResult.JustGuard));
        }

        [Test]
        public void GuardJudgmentLogic_IsGuardSucceeded_NoGuardAndBreak_False()
        {
            Assert.IsFalse(GuardJudgmentLogic.IsGuardSucceeded(GuardResult.NoGuard));
            Assert.IsFalse(GuardJudgmentLogic.IsGuardSucceeded(GuardResult.GuardBreak));
        }

        // --- JustGuard 回復 ---

        [Test]
        public void GuardJudgmentLogic_JustGuardRecovery_RestoresStaminaAndArmor()
        {
            float stamina = 50f;
            float armor = 20f;

            GuardJudgmentLogic.ApplyJustGuardRecovery(
                ref stamina, 100f, ref armor, 50f);

            Assert.AreEqual(65f, stamina, 0.01f, "スタミナ+15回復");
            Assert.AreEqual(30f, armor, 0.01f, "アーマー+10回復");
        }

        [Test]
        public void GuardJudgmentLogic_JustGuardRecovery_ClampsToMax()
        {
            float stamina = 95f;
            float armor = 45f;

            GuardJudgmentLogic.ApplyJustGuardRecovery(
                ref stamina, 100f, ref armor, 50f);

            Assert.AreEqual(100f, stamina, 0.01f, "スタミナはmaxにクランプ");
            Assert.AreEqual(50f, armor, 0.01f, "アーマーはmaxにクランプ");
        }
    }
}
