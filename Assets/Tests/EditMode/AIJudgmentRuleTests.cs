using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// 判断ルール（標的選択・行動条件・判定間隔・モード切替）の意味を、共通の判断経路で検証する。
    /// 旧2DのBurst判断（AIDecisionSystem）と同じ期待値を、観測と JudgmentLoop.Tick だけで確かめる。
    /// </summary>
    public class AIJudgmentRuleTests
    {
        private SoACharaDataDic _data;
        private GameManagerCore _core;
        private AIObservationTestCapture _observations;
        private long _tick;

        [SetUp]
        public void SetUp()
        {
            _core = new GameManagerCore();
            _core.Initialize(8);
            _data = _core.Data;
            AddCharacter(1, CharacterBelong.Ally, Vector2.zero);
            AddCharacter(2, CharacterBelong.Ally, Vector2.zero);
            AddCharacter(10, CharacterBelong.Enemy, new Vector2(2f, 0f));
            AddCharacter(20, CharacterBelong.Enemy, new Vector2(8f, 0f));
            _observations = new AIObservationTestCapture(_data, _core.Actors);
        }

        [TearDown]
        public void TearDown()
        {
            _core.Dispose();
        }

        [Test]
        public void TickObserved_RequiresObservationAndWaitsForNewCaptureAfterActorReset()
        {
            RecordingBackend backend = new RecordingBackend();
            ActionExecutor executor = new ActionExecutor();
            executor.SetExecutionBackend(backend);
            using JudgmentLoop loop = new JudgmentLoop(executor, 1);
            AIMode mode = CreateMode();
            mode.judgeInterval = Vector2.one;
            loop.SetMode(mode);

            loop.TickObserved(1f);
            BeginTick(loop);
            loop.TickObserved(0.02f);
            Assert.Zero(loop.CurrentTargetHash);
            Assert.Zero(backend.Count);
            loop.TickObserved(1f);
            Assert.AreEqual(10, loop.CurrentTargetHash);
            Assert.AreEqual(1, backend.Count);

            loop.ResetActorLifetime();
            loop.TickObserved(1f);
            Assert.Zero(loop.CurrentTargetHash);
            Assert.AreEqual(1, backend.Count);
            BeginTick(loop);
            loop.TickObserved(0.02f);
            Assert.AreEqual(10, loop.CurrentTargetHash);
            Assert.AreEqual(2, backend.Count);
        }

        [Test]
        public void JudgmentRule_IntervalsAndForceEvaluate_PreservesJudgmentTiming()
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            AIMode mode = CreateMode();
            mode.judgeInterval = new Vector2(1f, 1f);
            loop.SetMode(mode);
            RunTick(loop, 0.02f);
            Assert.AreEqual(0, backend.Count);
            Assert.AreEqual(0, loop.CurrentTargetHash);
            RunTick(loop, 1f);
            Assert.AreEqual(1, backend.Count);
            RunTick(loop, 0.5f);
            Assert.AreEqual(1, backend.Count);
            loop.ForceEvaluate();
            RunTick(loop, 0.02f);
            Assert.AreEqual(2, backend.Count);
            Assert.AreEqual(10, loop.CurrentTargetHash);
        }

        [Test]
        public void JudgmentRule_FirstMatchingInvalidAction_DoesNotExecuteDefault()
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            AIMode mode = CreateMode();
            mode.actionRules = new[] { new AIRule { probability = 100, actionIndex = 99 } };
            mode.defaultActionIndex = 0;
            loop.SetMode(mode);
            RunTick(loop, 0.02f);
            Assert.AreEqual(0, backend.Count);
            Assert.AreEqual(10, loop.CurrentTargetHash);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void JudgmentRule_ResourceAmountConditions_UseCurrentAmountsWithoutRoundingOrFallback(bool observed)
        {
            AIMode mode = new AIMode
            {
                actionRules = new[] { new AIRule
                {
                    probability = 100,
                    actionIndex = 0,
                    conditions = new[]
                    {
                        new AICondition
                        {
                            conditionType = AIConditionType.StaminaAmount, compareOp = CompareOp.GreaterEqual,
                            amountOperandA = 20.5f, filter = new TargetFilter { includeSelf = true },
                        },
                        new AICondition
                        {
                            conditionType = AIConditionType.MpAmount, compareOp = CompareOp.GreaterEqual,
                            amountOperandA = 20f, filter = new TargetFilter { includeSelf = true },
                        },
                    },
                } },
                actions = new[] { new ActionSlot { execType = ActionExecType.Attack, paramId = 7 } },
                defaultActionIndex = -1,
                judgeInterval = Vector2.zero,
            };
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            loop.SetMode(mode);

            void Tick(float mp, int maxMp, float stamina, float maxStamina)
            {
                ref CharacterResources vitals = ref _data.GetResources(1);
                ref CharacterVitalLimits limits = ref _data.GetVitalLimits(1);
                vitals.currentMp = mp;
                limits.maxMp = maxMp;
                vitals.currentStamina = stamina;
                limits.maxStamina = maxStamina;
                if (observed) { BeginTick(loop); }
                loop.Tick(0.02f, null, 0f);
            }

            Tick(15f, 50, 30f, 50f);
            Assert.That(backend.Count, Is.Zero, "30% MP is below 20 MP in this pool.");
            Tick(30f, 200, 20.25f, 50f);
            Assert.That(backend.Count, Is.Zero, "20.25 stamina is below the 20.5 requirement.");
            Tick(30f, 200, 20.5f, 200f);
            Assert.That(backend.Count, Is.EqualTo(1), "15% MP and 10.25% stamina meet the absolute costs.");
            Assert.That(backend.Action, Is.EqualTo(7));
        }

        [Test]
        public void JudgmentRule_SavedResourceRatioConditions_PreservePercentSemantics()
        {
            AICondition mp = JsonUtility.FromJson<AICondition>(
                "{\"conditionType\":3,\"compareOp\":3,\"operandA\":20,\"filter\":{\"includeSelf\":true}}");
            AICondition stamina = JsonUtility.FromJson<AICondition>(
                "{\"conditionType\":4,\"compareOp\":3,\"operandA\":20,\"filter\":{\"includeSelf\":true}}");
            ref CharacterResources vitals = ref _data.GetResources(1);
            ref CharacterVitalLimits limits = ref _data.GetVitalLimits(1);
            vitals.currentMp = 15f;
            limits.maxMp = 50;
            vitals.currentStamina = 30f;
            limits.maxStamina = 200f;
            _observations.Capture(++_tick, 0f);

            Assert.IsTrue(ConditionEvaluator.Evaluate(mp, 1, 0, _observations.Observation));
            Assert.IsFalse(ConditionEvaluator.Evaluate(stamina, 1, 0, _observations.Observation));
        }

        [TestCase(AIConditionType.MpAmount)]
        [TestCase(AIConditionType.StaminaAmount)]
        public void JudgmentRule_ResourceRange_UsesObservedTargetAndRequiresFiniteValuesAndBounds(AIConditionType type)
        {
            AICondition range = new AICondition
            {
                conditionType = type, compareOp = CompareOp.InRange, amountOperandA = 20.25f, amountOperandB = 30.5f,
            };
            ref CharacterResources owner = ref _data.GetResources(1);
            owner.currentMp = owner.currentStamina = 0f;

            bool Evaluate(float amount)
            {
                ref CharacterResources target = ref _data.GetResources(10);
                target.currentMp = target.currentStamina = amount;
                _observations.Capture(++_tick, 0f);
                return ConditionEvaluator.Evaluate(range, 1, 10, _observations.Observation);
            }

            Assert.IsFalse(Evaluate(20f));
            Assert.IsTrue(Evaluate(20.25f));
            Assert.IsFalse(ConditionEvaluator.Evaluate(range, 1, 0, _observations.Observation));
            Assert.IsTrue(Evaluate(30.5f));
            Assert.IsFalse(Evaluate(30.75f));
            Assert.IsFalse(Evaluate(float.NaN));
            Assert.IsFalse(Evaluate(float.PositiveInfinity));

            range.amountOperandB = float.PositiveInfinity;
            Assert.IsFalse(Evaluate(25f));
            range.amountOperandB = 30.5f;
            range.amountOperandA = float.NaN;
            Assert.IsFalse(Evaluate(25f));
        }

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        public void JudgmentRule_ResourceGatedAction_WhenIneligibleCanUseOnlyADistinctFallback(int fallback, int firstDispatches)
        {
            AIMode mode = CreateMode();
            mode.defaultActionIndex = fallback;
            mode.actions = new[]
            {
                new ActionSlot { execType = ActionExecType.Attack, paramId = 7 },
                new ActionSlot { execType = ActionExecType.Attack, paramId = 8 },
            };
            mode.actionRules = new[] { new AIRule { probability = 100, actionIndex = 0, conditions = new[]
            {
                new AICondition { conditionType = AIConditionType.MpAmount, compareOp = CompareOp.GreaterEqual,
                    amountOperandA = 20f, filter = new TargetFilter { includeSelf = true } },
            } } };

            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            loop.SetMode(mode);
            _data.GetResources(1).currentMp = 19.5f;
            RunTick(loop, 0.02f);
            Assert.That(backend.Count, Is.EqualTo(firstDispatches));
            if (firstDispatches > 0) { Assert.That(backend.Action, Is.EqualTo(8)); }

            _data.GetResources(1).currentMp = 20f;
            RunTick(loop, 0.02f);
            Assert.That(backend.Count, Is.EqualTo(firstDispatches + 1));
            Assert.That(backend.Action, Is.EqualTo(7));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void JudgmentRule_TargetRulesExhaustedEmptySelection_ClearsTargetAndFallbackReadsPriorTarget(bool observed)
        {
            using JudgmentLoop loop = CreateLoop(1, new RecordingBackend());
            int Decide(AIMode mode, int candidate)
            {
                loop.SetMode(mode);
                if (observed) { BeginTick(loop); }
                loop.Tick(0.02f, new List<int> { candidate }, 0f);
                return loop.CurrentTargetHash;
            }

            AIMode ordinary = CreateMode();
            Assert.AreEqual(10, Decide(ordinary, 10));
            AIRule nearPreviousTarget = new AIRule { probability = 100, actionIndex = 1, conditions = new[] { new AICondition {
                conditionType = AIConditionType.Distance, compareOp = CompareOp.LessEqual, operandA = 2 } } };
            AIRule tryAlly = new AIRule { probability = 100, actionIndex = 0 };
            AIMode mode = CreateMode();
            mode.targetSelects = new[] { new AITargetSelect { continueIfEmpty = true,
                filter = new TargetFilter { belong = CharacterBelong.Ally } }, ordinary.targetSelects[0] };
            mode.targetRules = new[] { tryAlly, nearPreviousTarget };

            Assert.AreEqual(20, Decide(mode, 20), "The fallback condition reads target 10 at distance 2.");
            mode.targetRules = new[] { nearPreviousTarget };
            Assert.AreEqual(20, Decide(mode, 10), "No rule matches the prior target at distance 8.");
            mode.targetRules = new[] { tryAlly, nearPreviousTarget };
            Assert.AreEqual(0, Decide(mode, 10), "The first selection is empty and the fallback condition fails.");
            Assert.AreEqual(10, Decide(ordinary, 10));
            mode.targetRules = new[] { tryAlly };
            Assert.AreEqual(0, Decide(mode, 20), "A single exhausted preference clears the prior target.");
        }

        [Test]
        public void JudgmentRule_ModeSwitches_UsesTheRulesOfEachMode()
        {
            RecordingBackend backend = new RecordingBackend();
            ActionExecutor executor = new ActionExecutor();
            executor.SetExecutionBackend(backend);
            using JudgmentLoop loop = new JudgmentLoop(executor, _data, 1);
            ModeController modes = new ModeController(loop);
            AIMode first = CreateMode();
            AIMode second = CreateMode();
            second.actions[0] = new ActionSlot { execType = ActionExecType.Attack, paramId = 88 };
            modes.SetModes(new[] { first, second }, null);
            RunTick(loop, 0.02f);
            Assert.AreEqual(7, backend.Action);
            Assert.IsTrue(modes.TryGetModeId(1, out ushort secondId));
            int tick = (int)_tick;
            Assert.IsTrue(modes.Submit(new ModeProposal(secondId, ModeProposalSource.Forced, tick), tick));
            Assert.IsTrue(modes.Resolve(tick, canCancel: true, minDwellTicks: 0));
            RunTick(loop, 0.02f);
            Assert.AreEqual(88, backend.Action);
            Assert.IsTrue(modes.TryGetModeId(0, out ushort firstId));
            tick = (int)_tick;
            Assert.IsTrue(modes.Submit(new ModeProposal(firstId, ModeProposalSource.Forced, tick), tick));
            Assert.IsTrue(modes.Resolve(tick, canCancel: true, minDwellTicks: 0));
            RunTick(loop, 0.02f);
            Assert.AreEqual(7, backend.Action);
        }

        [TestCase(TargetSortKey.DamageScore)]
        [TestCase(TargetSortKey.LastAttacker)]
        [TestCase(TargetSortKey.TargetingCount)]
        public void JudgmentRule_ObservationHistory_SelectsTheSameTargetAsTheSelector(TargetSortKey sortKey)
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            AIMode mode = CreateMode();
            mode.targetSelects[0].sortKey = sortKey;
            mode.targetSelects[0].isDescending = true;
            loop.SetMode(mode);
            BeginTick(loop);
            AIObservationContext observation = _observations.Observation;
            Assert.IsTrue(_core.Actors.TryGet(1, out ActorRef owner));
            Assert.IsTrue(_core.Actors.TryGet(2, out ActorRef second));
            Assert.IsTrue(_core.Actors.TryGet(10, out ActorRef firstTarget));
            Assert.IsTrue(_core.Actors.TryGet(20, out ActorRef secondTarget));
            observation.RecordDamageScore(owner, firstTarget, 100f);
            observation.RecordDamageScore(owner, secondTarget, 5f);
            observation.RecordLastAttacker(owner, secondTarget);
            observation.RecordTarget(second, secondTarget);
            List<int> candidates = new List<int> { 10, 20 };
            int expected = TargetSelector.SelectTarget(mode.targetSelects[0], 1, observation, candidates);
            Assert.AreEqual(sortKey == TargetSortKey.DamageScore ? 10 : 20, expected);
            loop.Tick(0.02f, candidates, observation.Time);
            Assert.AreEqual(expected, loop.CurrentTargetHash);
        }

        [TestCase(AIConditionType.NearbyHostileProjectileCount)]
        [TestCase((AIConditionType)9)]
        [TestCase(AIConditionType.EventFired)]
        public void JudgmentRule_UnknownCondition_DoesNotMatchZero(AIConditionType conditionType)
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            AIMode mode = CreateMode();
            mode.actionRules[0].conditions = new[] { new AICondition
                { conditionType = conditionType, compareOp = CompareOp.Equal, operandA = 0 } };
            mode.actions = new[] { mode.actions[0], new ActionSlot { execType = ActionExecType.Attack, paramId = 55 } };
            mode.defaultActionIndex = 1;
            loop.SetMode(mode);
            RunTick(loop, 0.02f);
            Assert.AreEqual(55, backend.Action);
        }

        [TestCase((byte)0, 55)]
        [TestCase((byte)100, 7)]
        public void JudgmentRule_ActionRuleProbability_ZeroFallsBackAndHundredAlwaysSelects(byte probability, int expectedAction)
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            AIMode mode = CreateMode();
            mode.actionRules[0].probability = probability;
            mode.actions = new[] { mode.actions[0], new ActionSlot { execType = ActionExecType.Attack, paramId = 55 } };
            mode.defaultActionIndex = 1;
            loop.SetMode(mode);

            for (int i = 0; i < 20; i++)
            {
                RunTick(loop, 0.02f);
                Assert.AreEqual(expectedAction, backend.Action);
            }
        }

        [Test]
        public void JudgmentRule_ActionRuleProbability_MissedRollMovesToTheNextRuleNotTheDefault()
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            loop.RuleChance = new AIRuleChance(2024);
            AIMode mode = CreateMode();
            AIRule chanceRule = mode.actionRules[0];
            chanceRule.probability = 50;
            AIRule nextRule = chanceRule;
            nextRule.probability = 100;
            nextRule.actionIndex = 1;
            mode.actionRules = new[] { chanceRule, nextRule };
            mode.actions = new[]
            {
                mode.actions[0],
                new ActionSlot { execType = ActionExecType.Attack, paramId = 33 },
                new ActionSlot { execType = ActionExecType.Attack, paramId = 55 },
            };
            mode.defaultActionIndex = 2;
            loop.SetMode(mode);

            int chanceRuleCount = 0;
            int nextRuleCount = 0;
            for (int i = 0; i < 100; i++)
            {
                RunTick(loop, 0.02f);
                Assert.AreNotEqual(55, backend.Action, "外れたら既定行動ではなく次のルールへ進む");
                if (backend.Action == 7) { chanceRuleCount++; }
                if (backend.Action == 33) { nextRuleCount++; }
            }
            Assert.AreEqual(100, chanceRuleCount + nextRuleCount);
            Assert.Greater(chanceRuleCount, 0);
            Assert.Greater(nextRuleCount, 0);
        }

        [Test]
        public void JudgmentRule_ResetActorLifetime_RestartsTheOwnersRuleChanceSequence()
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            AIRuleChance injected = new AIRuleChance(2024);
            loop.RuleChance = injected;
            injected.Passes(50);

            loop.ResetActorLifetime();

            Assert.AreNotSame(injected, loop.RuleChance);
            AIRuleChance expected = AIRuleChance.ForOwner(1);
            for (int i = 0; i < 32; i++)
            {
                Assert.AreEqual(expected.Passes(50), loop.RuleChance.Passes(50), $"抽選 {i} 回目");
            }
        }

        [Test]
        public void JudgmentRule_ActionRuleProbability_UnmatchedConditionDoesNotConsumeTheRoll()
        {
            RecordingBackend withUnmatched = new RecordingBackend();
            RecordingBackend withoutUnmatched = new RecordingBackend();
            using JudgmentLoop first = CreateLoop(1, withUnmatched);
            using JudgmentLoop second = CreateLoop(2, withoutUnmatched);
            first.RuleChance = new AIRuleChance(77);
            second.RuleChance = new AIRuleChance(77);

            AIMode baseMode = CreateMode();
            baseMode.actionRules[0].probability = 50;
            baseMode.actions = new[] { baseMode.actions[0], new ActionSlot { execType = ActionExecType.Attack, paramId = 55 } };
            baseMode.defaultActionIndex = 1;
            AIRule unmatched = baseMode.actionRules[0];
            unmatched.conditions = new[] { new AICondition { conditionType = AIConditionType.HpRatio,
                compareOp = CompareOp.Less, operandA = 0 } };
            AIMode modeWithUnmatched = baseMode;
            modeWithUnmatched.actionRules = new[] { unmatched, baseMode.actionRules[0] };
            first.SetMode(modeWithUnmatched);
            second.SetMode(baseMode);

            for (int i = 0; i < 50; i++)
            {
                _observations.Capture(++_tick, 0f);
                Assert.IsTrue(first.UseObservation(_observations.Observation, _observations.Targets));
                Assert.IsTrue(second.UseObservation(_observations.Observation, _observations.Targets));
                first.Tick(0.02f, new List<int> { 10, 20 }, 0f);
                second.Tick(0.02f, new List<int> { 10, 20 }, 0f);
                Assert.AreEqual(withoutUnmatched.Action, withUnmatched.Action);
            }
        }

        [Test]
        public void JudgmentRule_TargetRuleProbability_ZeroMovesToTheNextTargetRule()
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            AIMode mode = CreateMode();
            AITargetSelect nearest = mode.targetSelects[0];
            AITargetSelect farthest = nearest;
            farthest.isDescending = true;
            mode.targetSelects = new[] { nearest, farthest };
            mode.targetRules = new[]
            {
                new AIRule { probability = 0, actionIndex = 0 },
                new AIRule { probability = 100, actionIndex = 1 },
            };
            loop.SetMode(mode);

            for (int i = 0; i < 10; i++)
            {
                loop.ForceEvaluate();
                RunTick(loop, 0.02f);
                Assert.AreEqual(20, loop.CurrentTargetHash);
            }
        }

        [TestCase(AIConditionType.Count)]
        [TestCase(AIConditionType.NearbyFaction)]
        public void JudgmentRule_PopulationCondition_UsesTheFullFilter(AIConditionType conditionType)
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            AIMode mode = CreateMode();
            mode.actionRules[0].conditions = new[] { new AICondition
            {
                conditionType = conditionType, compareOp = CompareOp.Equal, operandA = 1,
                filter = new TargetFilter { belong = CharacterBelong.Enemy, distanceRange = new Vector2(3f, 10f) }
            } };
            loop.SetMode(mode);
            RunTick(loop, 0.02f);
            Assert.AreEqual(1, backend.Count);
        }

        [Test]
        public void JudgmentRule_UnknownSort_ClearsThePreviousTarget()
        {
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            RunTick(loop, 0.02f);
            Assert.AreEqual(10, loop.CurrentTargetHash);
            AIMode mode = CreateMode();
            mode.targetSelects[0].sortKey = TargetSortKey.LastAttacker;
            loop.SetMode(mode);
            RunTick(loop, 0.02f);
            Assert.AreEqual(0, loop.CurrentTargetHash);
            Assert.AreEqual(1, backend.Count);
        }

        [Test]
        public void JudgmentRule_ProtectsTheRegisteredPlayer_WhenCountsStayEqualAndAttackersSwap()
        {
            Assert.IsTrue(_core.Actors.TryGet(1, out ActorRef sister));
            Assert.IsTrue(_core.Actors.TryGet(2, out ActorRef player));
            Assert.IsTrue(_core.Actors.TryGet(10, out ActorRef near));
            Assert.IsTrue(_core.Actors.TryGet(20, out ActorRef far));
            _observations.Targets.SetTarget(near, sister);
            _observations.Targets.SetTarget(far, player);
            _observations.Capture(++_tick, 1f);
            AIObservationContext observation = _observations.Observation;
            TargetFilter filter = new TargetFilter { belong = CharacterBelong.Enemy };
            Assert.AreEqual(near.Hash, SelectFromCurrentObservation(filter));
            filter.targetsProtectedPlayer = true;
            Assert.AreEqual(0, SelectFromCurrentObservation(filter));
            observation.SetProtectedPlayer(player);
            _observations.Targets.SetTarget(near, player);
            _observations.Targets.SetTarget(far, sister);
            Assert.IsTrue(observation.TryGetTargetingCount(player.Hash, out int before));
            Assert.AreEqual(1, before);
            Assert.AreEqual(far.Hash, SelectFromCurrentObservation(filter));

            _observations.Capture(++_tick, 2f);
            observation.SetProtectedPlayer(player);
            Assert.IsTrue(observation.TryGetTargetingCount(player.Hash, out int after));
            Assert.AreEqual(before, after);
            Assert.AreEqual(near.Hash, SelectFromCurrentObservation(filter));
            // 別の敵の長い気絶では、襲っている敵の条件を満たさない。
            filter.stunMustLastBeyondSeconds = 1f;
            observation.SetStunRemaining(near, 1f);
            observation.SetStunRemaining(far, 3f);
            Assert.AreEqual(0, SelectFromCurrentObservation(filter));
            observation.SetStunRemaining(near, 1.25f);
            Assert.AreEqual(near.Hash, SelectFromCurrentObservation(filter));
        }

        [Test]
        public void JudgmentRule_PlayerLockFilter_UsesOnlyTheMarkCapturedForThisTick()
        {
            _observations.Capture(++_tick, 0f);
            AIObservationContext observation = _observations.Observation;
            Assert.IsTrue(observation.TryGetActor(20, out AIActorObservation far));
            TargetFilter filter = new TargetFilter { lockedByPlayer = true };
            Assert.AreEqual(0, SelectFromCurrentObservation(filter));
            observation.AddActor(AIActorObservation.Capture(far.actor, _data.GetVitals(20),
                _data.GetCombatStats(20), _data.GetFlags(20), lockedByPlayer: true, planarPosition: far.position));
            Assert.AreEqual(20, SelectFromCurrentObservation(filter));

            _observations.Capture(++_tick, 0.1f);
            Assert.AreEqual(0, SelectFromCurrentObservation(filter));
            Assert.AreEqual(10, SelectFromCurrentObservation(default));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void JudgmentRule_LostPlayerLock_RechecksOnlyTheRuleThatSuppliedTheTargetBeforeTheNextAction(
            bool selectedThroughLock)
        {
            _observations.Capture(++_tick, 0f);
            AIObservationContext observation = _observations.Observation;
            Assert.IsTrue(observation.TryGetActor(20, out AIActorObservation far));
            observation.AddActor(AIActorObservation.Capture(far.actor, _data.GetVitals(20),
                _data.GetCombatStats(20), _data.GetFlags(20), lockedByPlayer: true, planarPosition: far.position));
            RecordingBackend backend = new RecordingBackend();
            using JudgmentLoop loop = CreateLoop(1, backend);
            AIMode mode = CreateMode();
            mode.judgeInterval = new Vector2(10f, 0.2f);
            AITargetSelect first = mode.targetSelects[0];
            first.filter.lockedByPlayer = selectedThroughLock;
            first.isDescending = true;
            first.continueIfEmpty = true;
            AITargetSelect fallback = mode.targetSelects[0];
            fallback.filter.lockedByPlayer = !selectedThroughLock;
            mode.targetSelects = new[] { first, fallback };
            mode.targetRules = new[] { new AIRule { probability = 100, actionIndex = 0 }, new AIRule { probability = 100, actionIndex = 1 } };
            loop.SetMode(mode);
            loop.ForceEvaluate();
            List<int> candidates = new List<int> { 10, 20 };

            void Evaluate(float deltaTime)
            {
                Assert.IsTrue(loop.UseObservation(observation, _observations.Targets));
                loop.Tick(deltaTime, candidates, observation.Time);
            }

            Evaluate(0.01f);
            Assert.AreEqual(20, backend.Target);
            int attacks = backend.Count;
            int cancellations = backend.Cancellations;
            if (!selectedThroughLock) { TestCharacterSpatial.Place(_core, 10, new Vector2(15f, 0f)); }
            _observations.Capture(++_tick, 0.21f);
            Evaluate(0.2f);
            Assert.AreEqual(attacks + 1, backend.Count);
            Assert.AreEqual(selectedThroughLock ? 10 : 20, backend.Target);
            Assert.AreEqual(cancellations, backend.Cancellations);
        }

        [Test]
        public void JudgmentRule_StunFilter_RequiresKnownTimeStrictlyBeyondTheHorizon()
        {
            _observations.Capture(++_tick, 0f);
            AIObservationContext observation = _observations.Observation;
            Assert.IsTrue(_core.Actors.TryGet(10, out ActorRef near));
            Assert.IsTrue(_core.Actors.TryGet(20, out ActorRef far));
            TargetFilter filter = new TargetFilter { belong = CharacterBelong.Enemy, stunMustLastBeyondSeconds = 1.5f };
            Assert.AreEqual(0, SelectFromCurrentObservation(filter));
            observation.SetStunRemaining(near, 1.5f);
            observation.SetStunRemaining(far, 0f);
            Assert.AreEqual(0, SelectFromCurrentObservation(filter));
            observation.SetStunRemaining(far, 1.75f);
            Assert.AreEqual(far.Hash, SelectFromCurrentObservation(filter));
            filter.stunMustLastBeyondSeconds = 0f;
            Assert.AreEqual(near.Hash, SelectFromCurrentObservation(filter));
        }

        [TestCase(AIConditionType.Count)]
        [TestCase(AIConditionType.NearbyFaction)]
        public void JudgmentRule_ZeroStunnedEnemies_RequiresEveryRelevantCandidateToBeKnown(AIConditionType countType)
        {
            AIMode mode = CreateMode();
            mode.actionRules[0].conditions = new[] { new AICondition {
                conditionType = countType, compareOp = CompareOp.Equal, operandA = 0,
                filter = new TargetFilter { belong = CharacterBelong.Enemy, stunMustLastBeyondSeconds = 1f },
            } };
            mode.actions = new[] { mode.actions[0], new ActionSlot { execType = ActionExecType.Attack, paramId = 55 } };
            mode.defaultActionIndex = 1;
            _observations.Capture(++_tick, 0f);
            AIObservationContext observation = _observations.Observation;
            Assert.IsTrue(_core.Actors.TryGet(10, out ActorRef near));
            Assert.IsTrue(_core.Actors.TryGet(20, out ActorRef far));
            observation.SetStunRemaining(near, 0f);
            DecideFromCurrentObservation(mode, out int action);
            Assert.AreEqual(55, action); // もう1体の気絶時間は未観測。
            observation.SetStunRemaining(far, 0f);
            DecideFromCurrentObservation(mode, out action);
            Assert.AreEqual(7, action); // 両方観測済みで該当0体。
            observation.SetStunRemaining(far, 2f);
            DecideFromCurrentObservation(mode, out action);
            Assert.AreEqual(55, action); // 1体該当。
        }

        [Test]
        public void JudgmentRule_TargetLineOfSight_UsesTheSelectedPairAndCannotBeBypassedByDefault()
        {
            AIMode mode = CreateMode();
            mode.actionRules[0].conditions = new[] { new AICondition
            {
                conditionType = AIConditionType.TargetLineOfSight,
                compareOp = CompareOp.Equal,
                operandA = 1,
            } };
            mode.actions = new[] { mode.actions[0], new ActionSlot { execType = ActionExecType.Attack, paramId = 55 } };
            mode.defaultActionIndex = 1;

            _observations.Capture(++_tick, 0f);
            AIObservationContext observation = _observations.Observation;
            Assert.IsTrue(_core.Actors.TryGet(1, out ActorRef owner));
            Assert.IsTrue(_core.Actors.TryGet(10, out ActorRef near));
            Assert.IsTrue(_core.Actors.TryGet(20, out ActorRef far));
            observation.SetTargetLineOfSight(owner, far, true);

            AICondition blockedRule = mode.actionRules[0].conditions[0];
            blockedRule.operandA = 0;
            Assert.IsFalse(ConditionEvaluator.Evaluate(blockedRule, owner.Hash, near.Hash, _data, 0f));
            Assert.IsFalse(ConditionEvaluator.Evaluate(blockedRule, owner.Hash, near.Hash, observation));
            CheckDecision(near.Hash, 55);
            observation.SetTargetLineOfSight(owner, near, false);
            Assert.IsTrue(observation.TryGetTargetLineOfSight(owner, near, out bool blocked));
            Assert.IsFalse(blocked);
            Assert.IsTrue(ConditionEvaluator.Evaluate(blockedRule, owner.Hash, near.Hash, observation));
            CheckDecision(near.Hash, 55);
            mode.defaultActionIndex = 0;
            CheckDecision(near.Hash, 0); // 既定行動から条件付き行動を迂回できない。
            mode.defaultActionIndex = 1;
            observation.SetTargetLineOfSight(owner, near, true);
            CheckDecision(near.Hash, 7);

            TestCharacterSpatial.Place(_core, near.Hash, new Vector2(12f, 0f));
            _observations.Capture(++_tick, 0.02f);
            Assert.IsFalse(observation.TryGetTargetLineOfSight(owner, far, out _));
            CheckDecision(far.Hash, 55);
            observation.SetTargetLineOfSight(owner, far, true);
            CheckDecision(far.Hash, 7);

            void CheckDecision(int target, int action)
            {
                Assert.AreEqual(target, DecideFromCurrentObservation(mode, out int decided));
                Assert.AreEqual(action, decided);
            }
        }

        [Test]
        public void JudgmentRule_NearbyHostileProjectileCount_DistinguishesUnknownZeroAndHostileCount()
        {
            AIMode mode = CreateMode();
            AICondition condition = new AICondition
            {
                conditionType = AIConditionType.NearbyHostileProjectileCount,
                compareOp = CompareOp.Equal,
                operandA = 0,
            };
            mode.actionRules[0].conditions = new[] { condition };
            mode.actions = new[] { mode.actions[0], new ActionSlot { execType = ActionExecType.Attack, paramId = 55 } };
            mode.defaultActionIndex = 1;

            _observations.Capture(++_tick, 0f);
            AIObservationContext observation = _observations.Observation;
            Assert.IsTrue(_core.Actors.TryGet(1, out ActorRef owner));
            Assert.IsTrue(_core.Actors.TryGet(10, out ActorRef target));
            Assert.IsFalse(ConditionEvaluator.Evaluate(condition, owner.Hash, target.Hash, observation));
            Verify(55);

            observation.SetNearbyHostileProjectileCount(owner, 0);
            observation.SetNearbyHostileProjectileCount(target, 2);
            Assert.IsTrue(ConditionEvaluator.Evaluate(condition, owner.Hash, target.Hash, observation));
            Verify(7);
            condition.compareOp = CompareOp.GreaterEqual;
            condition.operandA = 1;
            mode.actionRules[0].conditions[0] = condition;
            Verify(55);

            observation.SetNearbyHostileProjectileCount(owner, 2);
            Verify(7);

            _observations.Capture(++_tick, 0.02f);
            Assert.IsFalse(observation.TryGetNearbyHostileProjectileCount(owner, out _));
            Verify(55);

            void Verify(int action)
            {
                Assert.AreEqual(target.Hash, DecideFromCurrentObservation(mode, out int decided));
                Assert.AreEqual(action, decided);
            }
        }

        [Test]
        public void JudgmentRule_LegacyProjectileNear_WhenDeserializedAsDistance_DoesNotReuseTheProjectileCount()
        {
            const string legacySave = "{\"conditionType\":8,\"compareOp\":1,\"operandA\":3}";
            AICondition condition = JsonUtility.FromJson<AICondition>(legacySave);
            Assert.AreEqual(AIConditionType.ProjectileNear, condition.conditionType);
            Assert.AreEqual(CompareOp.LessEqual, condition.compareOp);
            Assert.AreEqual(3, condition.operandA);
            StringAssert.Contains("\"conditionType\":8", JsonUtility.ToJson(condition));
            Assert.AreEqual(13, (int)AIConditionType.TargetLineOfSight);
            Assert.AreEqual(14, (int)AIConditionType.NearbyHostileProjectileCount);

            AIMode mode = CreateMode();
            mode.actionRules[0].conditions = new[] { condition };
            mode.actions = new[] { mode.actions[0], new ActionSlot { execType = ActionExecType.Attack, paramId = 55 } };
            mode.defaultActionIndex = 1;
            using JudgmentLoop judge = CreateLoop(1, new RecordingBackend());
            judge.SetMode(mode);
            Assert.IsFalse(judge.RequiresNearbyHostileProjectileCount);

            _observations.Capture(++_tick, 0f);
            AIObservationContext observation = _observations.Observation;
            Assert.IsTrue(_core.Actors.TryGet(1, out ActorRef owner));
            observation.SetNearbyHostileProjectileCount(owner, 1);
            Assert.IsFalse(ConditionEvaluator.Evaluate(condition, owner.Hash, 10, observation));
            DecideFromCurrentObservation(mode, out int action);
            Assert.AreEqual(55, action);
        }

        [Test]
        public void JudgmentRule_NearbyHostileProjectileCountInModeTransition_RequestsObservationWithoutAnActionRule()
        {
            using JudgmentLoop judge = CreateLoop(1, new RecordingBackend());
            ModeController controller = new ModeController(judge);
            AIMode mode = CreateMode();
            AIMode[] modes = { mode, mode };
            Assert.IsFalse(judge.RequiresNearbyHostileProjectileCount);
            controller.SetModes(modes, new[] { new ModeTransitionRule
            {
                sourceModeIndex = 0,
                targetModeIndex = 1,
                conditions = new[] { new AICondition
                {
                    conditionType = AIConditionType.NearbyHostileProjectileCount,
                    compareOp = CompareOp.GreaterEqual,
                    operandA = 1,
                } },
            } });
            Assert.IsTrue(judge.RequiresNearbyHostileProjectileCount);
            _observations.Capture(++_tick, 0f);
            AIObservationContext snapshot = _observations.Observation;
            Assert.IsTrue(_core.Actors.TryGet(1, out ActorRef observer));
            int tick = (int)snapshot.Tick;
            Assert.IsFalse(controller.TryProposeAutonomous(observer.Hash, 0, snapshot, tick, out _));
            Assert.AreEqual(0, controller.CurrentModeIndex);
            snapshot.SetNearbyHostileProjectileCount(observer, 1);
            Assert.IsTrue(controller.TryProposeAutonomous(observer.Hash, 0, snapshot, tick, out ModeProposal proposal));
            Assert.IsTrue(controller.Submit(proposal, tick));
            Assert.IsTrue(controller.Resolve(tick, canCancel: true, minDwellTicks: 0));
            Assert.AreEqual(1, controller.CurrentModeIndex);
            controller.SetModes(modes, null);
            Assert.IsFalse(judge.RequiresNearbyHostileProjectileCount);
        }

        private int SelectFromCurrentObservation(TargetFilter filter)
        {
            AIMode mode = CreateMode();
            mode.targetSelects[0].filter = filter;
            return DecideFromCurrentObservation(mode, out _);
        }

        private int DecideFromCurrentObservation(AIMode mode, out int action)
        {
            ActionExecutor executor = new ActionExecutor();
            RecordingBackend backend = new RecordingBackend();
            executor.SetExecutionBackend(backend);
            using JudgmentLoop loop = new JudgmentLoop(executor, _data, 1);
            loop.SetMode(mode);
            AIObservationContext observation = _observations.Observation;
            Assert.IsTrue(loop.UseObservation(observation, _observations.Targets));
            loop.Tick(0.02f, new List<int> { 10, 20 }, observation.Time);
            action = backend.Action;
            return loop.CurrentTargetHash;
        }

        private void AddCharacter(int hash, CharacterBelong belong, Vector2 position)
        {
            _core.RegisterCharacter(hash, new CharacterVitals { currentHp = 100, maxHp = 100 },
                default, CharacterFlags.Pack(belong, 0, ActState.Neutral, AbilityFlag.None), default);
            TestCharacterSpatial.Place(_core, hash, position);
        }

        private JudgmentLoop CreateLoop(int owner, RecordingBackend backend)
        {
            ActionExecutor executor = new ActionExecutor();
            executor.SetExecutionBackend(backend);
            JudgmentLoop loop = new JudgmentLoop(executor, _data, owner);
            loop.SetMode(CreateMode());
            return loop;
        }

        private static AIMode CreateMode()
        {
            return new AIMode
            {
                targetRules = new[] { new AIRule { probability = 100, actionIndex = 0 } },
                targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.Distance,
                    filter = new TargetFilter { belong = CharacterBelong.Enemy } } },
                actionRules = new[] { new AIRule { probability = 100, actionIndex = 0, conditions = new[] {
                    new AICondition { conditionType = AIConditionType.HpRatio,
                        compareOp = CompareOp.Greater, operandA = 0 } } } },
                actions = new[] { new ActionSlot { execType = ActionExecType.Attack, paramId = 7 } },
                defaultActionIndex = -1,
                judgeInterval = Vector2.zero
            };
        }

        private void RunTick(JudgmentLoop loop, float deltaTime)
        {
            BeginTick(loop);
            loop.Tick(deltaTime, new List<int> { 10, 20 }, 0f);
        }

        private void BeginTick(JudgmentLoop loop)
        {
            _observations.Capture(++_tick, 0f);
            Assert.IsTrue(loop.UseObservation(_observations.Observation, _observations.Targets));
        }

        private sealed class RecordingBackend : IActionExecutionBackend
        {
            public int Count;
            public int Target;
            public int Cancellations;
            public int Action;
            public bool IsExecuting => false;
            public event System.Action OnActionCompleted { add { } remove { } }
            public bool Execute(int ownerHash, int targetHash, ActionSlot slot)
            {
                Count++;
                Target = targetHash;
                Action = slot.paramId;
                return true;
            }
            public void CancelCurrent() { Cancellations++; }
            public void Tick(float deltaTime) { }
        }
    }
}
