using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class TotalWarPurificationModelTests
    {
        [Test]
        public void Step_AdvancesThroughFourPhasesAndTriggersRoutOnSourceDestruction()
        {
            TotalWarPurificationConfig config = new TotalWarPurificationConfig
            {
                victoryKind = TotalWarVictoryKind.SourceOrPurification,
                requiredPurificationSeconds = 20f,
                pressurePhaseElapsedSeconds = 6f,
                pressurePhasePurificationRatio = 0.4f,
                breakthroughPurificationRatio = 0.7f,
                shouldPausePurificationWhenContested = true
            };
            TotalWarPurificationLogic logic = new TotalWarPurificationLogic(config);

            Assert.That(logic.Phase, Is.EqualTo(TotalWarPhase.Formation));

            // 浄化圏に敵が侵入している間は浄化進捗が止まるが、時間経過で圧力フェーズへ進む
            TotalWarStepResult contested = logic.Step(new TotalWarTickInput(
                deltaTime: 6f,
                isKnightAlive: true,
                hasSourceTarget: true,
                isSourceAlive: true,
                hasCommanderTarget: false,
                isCommanderAlive: false,
                isEliteDefeated: false,
                isPurifierActive: true,
                isPurificationZoneContested: true));
            Assert.That(contested.PurificationProgress, Is.Zero);
            Assert.That(contested.Phase, Is.EqualTo(TotalWarPhase.Pressure));
            Assert.That(contested.PhaseChanged, Is.True);
            Assert.That(contested.IsVictory, Is.False);

            // 敵精鋭を撃破すると反撃・突破フェーズへ移行し、浄化も再開する
            TotalWarStepResult breakthrough = logic.Step(new TotalWarTickInput(
                deltaTime: 4f,
                isKnightAlive: true,
                hasSourceTarget: true,
                isSourceAlive: true,
                hasCommanderTarget: false,
                isCommanderAlive: false,
                isEliteDefeated: true,
                isPurifierActive: true,
                isPurificationZoneContested: false));
            Assert.That(breakthrough.Phase, Is.EqualTo(TotalWarPhase.Breakthrough));
            Assert.That(breakthrough.PhaseChanged, Is.True);
            Assert.That(breakthrough.PurificationProgress, Is.EqualTo(0.2f).Within(0.001f));

            // 奥の発生源を破壊した瞬間に勝利し、残党霧散フラグが1回だけ立つ
            TotalWarStepResult victory = logic.Step(new TotalWarTickInput(
                deltaTime: 0.5f,
                isKnightAlive: true,
                hasSourceTarget: true,
                isSourceAlive: false,
                hasCommanderTarget: false,
                isCommanderAlive: false,
                isEliteDefeated: true,
                isPurifierActive: true,
                isPurificationZoneContested: false));
            Assert.That(victory.IsVictory, Is.True);
            Assert.That(victory.Phase, Is.EqualTo(TotalWarPhase.Routed));
            Assert.That(victory.ShouldRoutRemainingEnemies, Is.True);
            Assert.That(victory.AchievedVictory, Is.EqualTo(TotalWarVictoryKind.SourceDestroyed));

            // 勝利後の追加ステップでは統率崩壊フラグを再発火しない
            TotalWarStepResult afterVictory = logic.Step(new TotalWarTickInput(
                deltaTime: 1f,
                isKnightAlive: true,
                hasSourceTarget: true,
                isSourceAlive: false,
                hasCommanderTarget: false,
                isCommanderAlive: false,
                isEliteDefeated: true,
                isPurifierActive: true,
                isPurificationZoneContested: false));
            Assert.That(afterVictory.IsVictory, Is.True);
            Assert.That(afterVictory.ShouldRoutRemainingEnemies, Is.False);
        }

        [Test]
        public void Step_SupportsPurificationAndCommanderDefeatVictoryKindsAndKnightDefeat()
        {
            TotalWarPurificationConfig purifyOnly = TotalWarPurificationConfig.Default;
            purifyOnly.victoryKind = TotalWarVictoryKind.PurificationCompleted;
            purifyOnly.requiredPurificationSeconds = 10f;
            TotalWarPurificationLogic purifyLogic = new TotalWarPurificationLogic(purifyOnly);

            // 発生源が消えてもPurificationCompletedモードでは浄化完了まで勝たない
            TotalWarStepResult mid = purifyLogic.Step(new TotalWarTickInput(
                5f, true, true, false, false, false, false, true, false));
            Assert.That(mid.IsVictory, Is.False);
            Assert.That(mid.PurificationProgress, Is.EqualTo(0.5f).Within(0.001f));

            TotalWarStepResult done = purifyLogic.Step(new TotalWarTickInput(
                5f, true, true, false, false, false, false, true, false));
            Assert.That(done.IsVictory, Is.True);
            Assert.That(done.AchievedVictory, Is.EqualTo(TotalWarVictoryKind.PurificationCompleted));
            Assert.That(done.ShouldRoutRemainingEnemies, Is.True);

            // 指揮官撃破モード
            TotalWarPurificationConfig commanderConfig = TotalWarPurificationConfig.Default;
            commanderConfig.victoryKind = TotalWarVictoryKind.CommanderDefeated;
            TotalWarPurificationLogic commanderLogic = new TotalWarPurificationLogic(commanderConfig);
            TotalWarStepResult commanderWin = commanderLogic.Step(new TotalWarTickInput(
                1f, true, false, false, true, false, false, false, false));
            Assert.That(commanderWin.IsVictory, Is.True);
            Assert.That(commanderWin.AchievedVictory, Is.EqualTo(TotalWarVictoryKind.CommanderDefeated));

            // 騎士死亡で敗北
            TotalWarPurificationLogic defeatLogic = new TotalWarPurificationLogic(TotalWarPurificationConfig.Default);
            TotalWarStepResult defeat = defeatLogic.Step(new TotalWarTickInput(
                1f, false, true, true, false, false, false, true, false));
            Assert.That(defeat.IsDefeat, Is.True);
            Assert.That(defeat.IsVictory, Is.False);
            Assert.That(defeat.ShouldRoutRemainingEnemies, Is.False);
        }

        [Test]
        public void Step_SanitizesNonFiniteConfigAndDeltaTime()
        {
            TotalWarPurificationConfig malformed = new TotalWarPurificationConfig
            {
                victoryKind = TotalWarVictoryKind.PurificationCompleted,
                requiredPurificationSeconds = float.NaN,
                pressurePhaseElapsedSeconds = float.PositiveInfinity,
                pressurePhasePurificationRatio = float.NaN,
                breakthroughPurificationRatio = float.PositiveInfinity,
                shouldPausePurificationWhenContested = true
            };
            TotalWarPurificationLogic logic = new TotalWarPurificationLogic(malformed);

            TotalWarStepResult step = logic.Step(new TotalWarTickInput(
                float.PositiveInfinity, true, false, false, false, false, false, true, false));
            Assert.That(step.PurificationProgress, Is.Zero);
            Assert.That(step.IsVictory, Is.False);
            Assert.That(logic.ElapsedSeconds, Is.Zero);
        }

        [Test]
        public void StageBlueprint_ValidatesPrototypeRequirementsAndRejectsFlatArena()
        {
            Assert.That(TotalWarStageBlueprint.DefaultPurificationStage.IsValidPrototypeLayout(), Is.True);

            TotalWarStageBlueprint flatArena = new TotalWarStageBlueprint(
                chokepointCount: 0,
                hasCentralPlaza: true,
                hasHighGround: false,
                hasRearSource: false,
                allyCapacity: 12,
                enemyCount: 24);
            Assert.That(flatArena.IsValidPrototypeLayout(), Is.False);

            TotalWarStageBlueprint oversized = new TotalWarStageBlueprint(
                chokepointCount: 2,
                hasCentralPlaza: true,
                hasHighGround: true,
                hasRearSource: true,
                allyCapacity: 20,
                enemyCount: 24);
            Assert.That(oversized.IsValidPrototypeLayout(), Is.False);
        }

        [Test]
        public void BalanceEvaluator_ThreeConditionTest_RequiresBothOrdersAndKnightAction()
        {
            TotalWarStageBlueprint blueprint = TotalWarStageBlueprint.DefaultPurificationStage;
            TotalWarPurificationConfig config = TotalWarPurificationConfig.Default;

            TotalWarBalanceReport actionOnly = TotalWarBalanceEvaluator.SimulateCondition(
                TotalWarBalanceCondition.ActionOnly, blueprint, config);
            TotalWarBalanceReport ordersOnly = TotalWarBalanceEvaluator.SimulateCondition(
                TotalWarBalanceCondition.OrdersOnly, blueprint, config);
            TotalWarBalanceReport combined = TotalWarBalanceEvaluator.SimulateCondition(
                TotalWarBalanceCondition.Combined, blueprint, config);

            Assert.That(actionOnly.IsVictory, Is.False, "号令なし（騎士アクションのみ）は戦線崩壊で敗北する");
            Assert.That(ordersOnly.IsVictory, Is.False, "アクションなし（号令のみ）は敵精鋭を止められず敗北する");
            Assert.That(combined.IsVictory, Is.True, "号令と騎士アクションの両方で勝利する");
            Assert.That(combined.FinalPhase, Is.EqualTo(TotalWarPhase.Routed));
            Assert.That(combined.MopUpSeconds, Is.Zero, "目標達成後の残党掃討時間は原則0秒");
            Assert.That(combined.RoutedEnemies, Is.GreaterThan(0));
            Assert.That(combined.SurvivingAllies, Is.GreaterThan(0));

            TotalWarPurificationConfig commanderConfig = TotalWarPurificationConfig.Default;
            commanderConfig.victoryKind = TotalWarVictoryKind.CommanderDefeated;
            TotalWarBalanceReport commanderCombined = TotalWarBalanceEvaluator.SimulateCondition(
                TotalWarBalanceCondition.Combined, blueprint, commanderConfig);
            Assert.That(commanderCombined.IsVictory, Is.True, "指揮官撃破モードでも両方使用で勝利する");
            Assert.That(commanderCombined.MopUpSeconds, Is.Zero);
        }
    }
}
