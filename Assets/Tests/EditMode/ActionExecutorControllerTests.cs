using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// ActionExecutorController の純ロジック部分のテスト。
    /// ActionPhaseCoordinator と ActionCostValidator を検証する。
    /// </summary>
    [TestFixture]
    public class ActionExecutorControllerTests
    {
        // ─── ActionPhaseCoordinator ───

        [Test]
        public void ActionPhaseCoordinator_Activeフェーズ_ActivateHitboxを返す()
        {
            ActionPhaseCoordinator coordinator = new ActionPhaseCoordinator();
            coordinator.BeginAction();

            ActionPhaseCoordinator.HitboxCommand cmd = coordinator.OnPhaseChanged(AnimationPhase.Active);
            Assert.AreEqual(ActionPhaseCoordinator.HitboxCommand.Activate, cmd);
        }

        [Test]
        public void ActionPhaseCoordinator_Recoveryフェーズ_DeactivateHitboxを返す()
        {
            ActionPhaseCoordinator coordinator = new ActionPhaseCoordinator();
            coordinator.BeginAction();

            ActionPhaseCoordinator.HitboxCommand cmd = coordinator.OnPhaseChanged(AnimationPhase.Recovery);
            Assert.AreEqual(ActionPhaseCoordinator.HitboxCommand.Deactivate, cmd);
        }

        [Test]
        public void ActionPhaseCoordinator_Neutralフェーズ_DeactivateHitboxを返す()
        {
            ActionPhaseCoordinator coordinator = new ActionPhaseCoordinator();
            coordinator.BeginAction();

            ActionPhaseCoordinator.HitboxCommand cmd = coordinator.OnPhaseChanged(AnimationPhase.Neutral);
            Assert.AreEqual(ActionPhaseCoordinator.HitboxCommand.Deactivate, cmd);
        }

        [Test]
        public void ActionPhaseCoordinator_行動中でない場合_Noneを返す()
        {
            ActionPhaseCoordinator coordinator = new ActionPhaseCoordinator();

            ActionPhaseCoordinator.HitboxCommand cmd = coordinator.OnPhaseChanged(AnimationPhase.Active);
            Assert.AreEqual(ActionPhaseCoordinator.HitboxCommand.None, cmd);
        }

        [Test]
        public void ActionPhaseCoordinator_NeutralでShouldCompleteActionがtrueになる()
        {
            ActionPhaseCoordinator coordinator = new ActionPhaseCoordinator();
            coordinator.BeginAction();

            ActionPhaseCoordinator.HitboxCommand cmd = coordinator.OnPhaseChanged(AnimationPhase.Neutral);
            Assert.IsTrue(coordinator.ShouldCompleteAction);
        }

        [Test]
        public void ActionPhaseCoordinator_EndAction後_行動中でなくなる()
        {
            ActionPhaseCoordinator coordinator = new ActionPhaseCoordinator();
            coordinator.BeginAction();
            coordinator.EndAction();

            Assert.IsFalse(coordinator.IsActionInProgress);
        }

        [Test]
        public void ActionPhaseCoordinator_Anticipationフェーズ_Noneを返す()
        {
            ActionPhaseCoordinator coordinator = new ActionPhaseCoordinator();
            coordinator.BeginAction();

            ActionPhaseCoordinator.HitboxCommand cmd = coordinator.OnPhaseChanged(AnimationPhase.Anticipation);
            Assert.AreEqual(ActionPhaseCoordinator.HitboxCommand.None, cmd);
        }

        // ─── コスト検証 ───

        [Test]
        public void ActionCostValidator_スタミナ不足_実行不可()
        {
            bool canExecute = ActionCostValidator.CanAfford(
                currentStamina: 5f, currentMp: 100,
                staminaCost: 10f, mpCost: 0);
            Assert.IsFalse(canExecute);
        }

        [Test]
        public void ActionCostValidator_MP不足_実行不可()
        {
            bool canExecute = ActionCostValidator.CanAfford(
                currentStamina: 100f, currentMp: 5,
                staminaCost: 0f, mpCost: 10);
            Assert.IsFalse(canExecute);
        }

        [Test]
        public void ActionCostValidator_コスト十分_実行可能()
        {
            bool canExecute = ActionCostValidator.CanAfford(
                currentStamina: 50f, currentMp: 50,
                staminaCost: 10f, mpCost: 20);
            Assert.IsTrue(canExecute);
        }

        [Test]
        public void ActionCostValidator_コストゼロ_常に実行可能()
        {
            bool canExecute = ActionCostValidator.CanAfford(
                currentStamina: 0f, currentMp: 0,
                staminaCost: 0f, mpCost: 0);
            Assert.IsTrue(canExecute);
        }

        [Test]
        public void ActionCostValidator_DeductCost_スタミナとMPを消費する()
        {
            float stamina = 50f;
            int mp = 30;
            ActionCostValidator.DeductCost(ref stamina, ref mp, 10f, 5);

            Assert.AreEqual(40f, stamina, 0.001f);
            Assert.AreEqual(25, mp);
        }

        // ─── int 型一本化後の境界値 ───

        [Test]
        public void ActionCostValidator_CanAfford_MP等しい_実行可能()
        {
            bool canExecute = ActionCostValidator.CanAfford(
                currentStamina: 100f, currentMp: 10,
                staminaCost: 0f, mpCost: 10);
            Assert.IsTrue(canExecute, "currentMp == mpCost で実行可能 (>= 判定)");
        }

        [Test]
        public void ActionCostValidator_DeductCost_MPジャスト消費_残高ゼロ()
        {
            float stamina = 20f;
            int mp = 10;
            ActionCostValidator.DeductCost(ref stamina, ref mp, 0f, 10);
            Assert.AreEqual(0, mp, "MP ぴったり消費で残高 0");
        }

        [Test]
        public void ActionCostValidator_DeductCost_MP不足時はゼロにクランプ()
        {
            float stamina = 20f;
            int mp = 5;
            ActionCostValidator.DeductCost(ref stamina, ref mp, 0f, 100);
            Assert.AreEqual(0, mp, "超過消費時は 0 にクランプ (負値にならない)");
        }
    }
}
