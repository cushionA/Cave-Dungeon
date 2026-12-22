using System;
using System.Collections.Generic;
using System.Diagnostics;
using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class DecisionTableTests
    {
        private static readonly ActorRef s_Owner = new ActorRef(1, 3);
        private static readonly ActorRef s_Target = new ActorRef(2, 7);
        private static readonly AIMode[] s_Modes = { new AIMode { modeName = "A" }, new AIMode { modeName = "B" } };

        private static AIActorObservation Actor(ActorRef actor, int hp = 100)
            => AIActorObservation.Capture(actor, new CharacterVitals { currentHp = hp, maxHp = 100 },
                default, CharacterFlags.Pack(actor.Hash == 1 ? CharacterBelong.Ally : CharacterBelong.Enemy,
                    0, ActState.Neutral, AbilityFlag.None));

        private static ModeController Controller(IModeDecider engine, params ModeTransitionRule[] rules)
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1), engine);
            controller.SetModes(s_Modes, rules);
            return controller;
        }

        private static ModeTransitionRule To(int destination, params AICondition[] conditions)
            => new ModeTransitionRule { sourceModeIndex = 0, targetModeIndex = destination, conditions = conditions };

        private static AICondition HpBelow(int threshold) => new AICondition
        {
            conditionType = AIConditionType.HpRatio, compareOp = CompareOp.Less, operandA = threshold,
            filter = new TargetFilter { includeSelf = true },
        };

        [Test]
        public void DecisionTable_Mode_ProposesFirstKnownConditionWithoutApplyingIt()
        {
            DecisionTableModeDecider engine = new DecisionTableModeDecider(new DecisionBudget(1000, () => 0));
            ModeController controller = Controller(engine, To(1, HpBelow(50)), To(0));
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(20, 0f);
            observation.AddActor(Actor(s_Owner, 35));
            Assert.IsTrue(controller.TryProposeAutonomous(1, 0, observation, 10, out ModeProposal proposal));
            Assert.AreEqual(ModeProposalSource.Autonomous, proposal.Source);
            Assert.AreEqual(0, controller.CurrentModeIndex);
            Assert.IsTrue(controller.Submit(proposal, 10));
            Assert.IsTrue(controller.Resolve(10, canCancel: true, minDwellTicks: 0));
            Assert.AreEqual(1, controller.CurrentModeIndex);
        }

        [Test]
        public void DecisionTable_Record_FreezesDeferredSightAndFirstMatchBeforeWorldChanges()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(8);
            DecisionTableModeDecider table = new DecisionTableModeDecider(new DecisionBudget(1000, () => 0));
            AICondition visible = new AICondition
            {
                conditionType = AIConditionType.TargetLineOfSight, compareOp = CompareOp.Equal, operandA = 1
            };
            ModeController modes = Controller(table, To(0, HpBelow(30)), To(1, visible), To(0));
            AIObservationContext observation = core.CreateActorObservation();
            observation.BeginSnapshot(54, 0f);
            observation.AddActor(Actor(s_Owner));
            observation.AddActor(Actor(s_Target));
            int checks = 0;
            observation.DeferCandidateSight(s_Owner, target => { checks++; return target == s_Target; });
            Assert.IsTrue(modes.TryProposeAutonomous(1, 2, observation, 10, out ModeProposal proposal, attempt: 6));
            ModeDecisionInput recorded = table.SaveLastInput();
            Assert.AreEqual(1, checks);
            Assert.AreEqual(54, recorded.ObservationTick);
            Assert.AreEqual(6, recorded.Attempt);
            Assert.AreEqual(s_Owner, recorded.Owner);
            Assert.AreEqual(s_Target, recorded.Target);
            Assert.AreEqual(modes.CurrentModeId, recorded.CurrentModeId);

            observation.BeginSnapshot(55, 0.02f);
            observation.AddActor(Actor(s_Owner, 5));
            Assert.IsFalse(modes.TryProposeAutonomous(1, 2, observation, 11, out _, attempt: 6));
            ModeDecisionInput stay = table.SaveLastInput();
            modes.SetModes(s_Modes, new[] { To(0) });
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(recorded.TryReplay(out ModeProposal replay, out int row));
                Assert.AreEqual(proposal, replay);
                Assert.AreEqual(1, row);
                Assert.IsFalse(stay.TryReplay(out _, out int unchanged));
                Assert.AreEqual(0, unchanged, "現在モードが先に一致したら後続の行へ進まない");
            }
            Assert.AreEqual(1, checks);
        }

        [TestCase("same", true)]
        [TestCase("expired", false)]
        [TestCase("generation", false)]
        [TestCase("target", false)]
        [TestCase("attempt", false)]
        [TestCase("configuration", false)]
        [TestCase("mode", false)]
        public void DecisionTable_ModeTimeout_OnlyKeepsEligibleProposal(string change, bool expected)
        {
            long clock = 0;
            bool late = false;
            DecisionTableModeDecider engine = new DecisionTableModeDecider(
                new DecisionBudget(1000, () => late ? clock += Stopwatch.Frequency : clock));
            ModeController modes = Controller(engine, To(1));
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(20, 0f);
            observation.AddActor(Actor(s_Owner));
            observation.AddActor(Actor(s_Target));
            modes.ScheduleAutonomous(15);
            Assert.IsTrue(modes.TryProposeAutonomous(1, 2, observation, 10, out ModeProposal proposed, attempt: 1));

            if (change == "configuration") { modes.SetModes(s_Modes, new[] { To(1) }); }
            if (change == "mode")
            {
                modes.Submit(proposed, 10);
                Assert.IsTrue(modes.Resolve(10, true, 0));
            }
            observation.BeginSnapshot(21, 0.1f);
            observation.AddActor(Actor(change == "generation" ? new ActorRef(1, 9) : s_Owner));
            observation.AddActor(Actor(change == "target" ? new ActorRef(2, 8) : s_Target));
            late = true;
            bool accepted = modes.TryProposeAutonomous(1, 2, observation, change == "expired" ? 20 : 15,
                out ModeProposal retained, attempt: change == "attempt" ? 2 : 1);
            Assert.IsTrue(engine.TimedOut);
            Assert.AreEqual(expected, accepted);
            if (expected) { Assert.AreEqual(proposed, retained); }
            Assert.IsFalse(modes.TryProposeAutonomous(1, 2, observation, 20, out _, attempt: 1));
        }

        private static SquadDecisionView Rally(long tick, int count = 3, uint attempt = 2,
            bool reported = true, bool occupied = false, uint generation = 3)
            => new SquadDecisionView(attempt, attempt, default, new ActorRef(1, generation), occupied, reported,
                new SquadSummary(default, 0f, count, 0, 1f), default, tick, s_Target);

        [Test]
        public void DecisionTable_Command_RequiresReportFromCurrentAttempt()
        {
            DecisionTableCommandDecider engine = new DecisionTableCommandDecider(new DecisionBudget(250, () => 0));
            List<CommandProposal> proposals = new List<CommandProposal>();
            engine.Decide(new SquadDecisionView(3, 2, s_Owner, s_Owner, false, true, default, default), proposals);
            engine.Decide(Rally(11, reported: false), proposals);
            engine.MinimumMembers = 3;
            engine.Decide(Rally(12, count: 2), proposals);
            CommandDecisionInput before = engine.LastInput;
            Assert.IsEmpty(proposals);
            engine.Decide(Rally(13), proposals);
            CommandDecisionInput after = engine.LastInput;
            Assert.AreEqual(1, proposals.Count);
            Assert.AreEqual(s_Owner, proposals[0].Source);
            Assert.AreEqual(BroadcastAction.Rally, proposals[0].Action);
            engine.Decide(Rally(14, generation: 5), proposals);
            CommandDecisionInput replacement = engine.LastInput;
            List<CommandProposal> replay = new List<CommandProposal>();
            foreach (CommandDecisionInput input in new[] { before, after, replacement })
            {
                if (input.TryReplay(out CommandProposal proposal)) { replay.Add(proposal); }
            }
            Assert.AreEqual(13, after.ObservationTick);
            Assert.AreEqual(2, after.Attempt);
            Assert.AreEqual(s_Target, after.Reporter);
            CollectionAssert.AreEqual(proposals, replay);
        }

        [TestCase("same", true)]
        [TestCase("expired", false)]
        [TestCase("generation", false)]
        [TestCase("attempt", false)]
        [TestCase("configuration", false)]
        [TestCase("occupied", false)]
        [TestCase("lostReport", false)]
        [TestCase("lostMembers", false)]
        public void DecisionTable_CommandTimeout_RejectsLateAndObsoleteResults(string change, bool expected)
        {
            long clock = 0;
            bool late = false;
            DecisionTableCommandDecider engine = new DecisionTableCommandDecider(
                new DecisionBudget(250, () => late ? clock += Stopwatch.Frequency : clock));
            engine.MinimumMembers = 2;
            List<CommandProposal> proposals = new List<CommandProposal>();
            engine.Decide(Rally(10), proposals);
            Assert.AreEqual(1, proposals.Count);
            proposals.Clear();
            late = true;
            if (change == "configuration") { engine.MinimumMembers = 1; }
            engine.Decide(Rally(change == "expired" ? 12 : 11, count: change == "lostMembers" ? 1 : 3,
                attempt: change == "attempt" ? 3u : 2u,
                generation: change == "generation" ? 4u : 3u, occupied: change == "occupied",
                reported: change != "lostReport"), proposals);
            Assert.IsTrue(engine.TimedOut);
            Assert.AreEqual(expected ? 1 : 0, proposals.Count);
            proposals.Clear();
            engine.Decide(Rally(13), proposals);
            Assert.IsEmpty(proposals, "時間切れを繰り返しても期限を更新しない");
        }

        [Test]
        public void DecisionTable_CompareWarmRuns_ReportsModeAndCommandMicroseconds()
        {
            ModeTransitionRule[] rules = { To(0, HpBelow(5)), To(0, HpBelow(10)), To(0, HpBelow(15)), To(1, HpBelow(50)) };
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(s_Owner, 35));
            foreach (bool decisionTable in new[] { false, true })
            {
                string label = decisionTable ? "table" : "rules";
                ModeController modes = Controller(decisionTable ? new DecisionTableModeDecider() : null, rules);
                ICommandDecider commands = decisionTable ? new DecisionTableCommandDecider() : RuleCommandDecider.Instance;
                List<CommandProposal> output = new List<CommandProposal>(1);
                Measure(label + " mode", tick => modes.TryProposeAutonomous(1, 0, observation, tick, out _));
                Measure(label + " command", tick =>
                {
                    output.Clear();
                    commands.Decide(Rally(tick), output);
                    return output.Count == 1;
                });
            }
        }

        private static void Measure(string label, Func<int, bool> run)
        {
            const int samples = 4096;
            long[] timings = new long[samples];
            for (int i = 0; i < 512; i++) { run(i); }
            int proposed = 0;
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < samples; i++)
            {
                long start = Stopwatch.GetTimestamp();
                if (run(i + 512)) { proposed++; }
                timings[i] = Stopwatch.GetTimestamp() - start;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            Array.Sort(timings);
            double us = 1_000_000d / Stopwatch.Frequency;
            TestContext.WriteLine($"DecisionBenchmark {label} n={samples} p50={timings[samples / 2] * us:F2}us " +
                $"p95={timings[samples * 95 / 100] * us:F2}us max={timings[samples - 1] * us:F2}us " +
                $"alloc={allocated}B issued={proposed}");
            Assert.Greater(proposed, 0);
        }
    }
}
