using NUnit.Framework;
using UnityEngine;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class AICore_ModeControllerTests
    {
        [Test]
        public void ModeController_SetModes_InitializesToFirstMode()
        {
            SoACharaDataDic data = new SoACharaDataDic();
            ActionExecutor executor = new ActionExecutor();
            JudgmentLoop loop = new JudgmentLoop(executor, data, 1);
            ModeController controller = new ModeController(loop);

            AIMode[] modes = new AIMode[]
            {
                new AIMode { modeName = "Normal", judgeInterval = new Vector2(1f, 1f) },
                new AIMode { modeName = "Aggressive", judgeInterval = new Vector2(0.5f, 0.5f) }
            };
            controller.SetModes(modes, null);

            Assert.AreEqual(0, controller.CurrentModeIndex);
            Assert.AreEqual("Normal", controller.CurrentMode.modeName);

            data.Dispose();
        }

        [Test]
        public void ModeController_MatchingCondition_ProposesThenResolvesTransition()
        {
            SoACharaDataDic data = new SoACharaDataDic();
            data.Add(1, new CharacterVitals { currentHp = 20, maxHp = 100 }, default, default, default);
            data.Add(2, default, default, default, default);

            ActionExecutor executor = new ActionExecutor();
            JudgmentLoop loop = new JudgmentLoop(executor, data, 1);
            ModeController controller = new ModeController(loop);

            AIMode[] modes = new AIMode[]
            {
                new AIMode { modeName = "Normal", judgeInterval = Vector2.one },
                new AIMode { modeName = "Flee", judgeInterval = Vector2.one }
            };
            ModeTransitionRule[] rules = new ModeTransitionRule[]
            {
                new ModeTransitionRule
                {
                    conditions = new AICondition[]
                    {
                        new AICondition { conditionType = AIConditionType.HpRatio, compareOp = CompareOp.Less, operandA = 30, filter = new TargetFilter { includeSelf = true } }
                    },
                    targetModeIndex = 1
                }
            };

            controller.SetModes(modes, rules);
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(AIActorObservation.Capture(new ActorRef(1, 1), data.GetVitals(1), default, default));
            Assert.IsTrue(controller.TryProposeAutonomous(1, 2, observation, 1, out ModeProposal proposal));
            Assert.AreEqual(0, controller.CurrentModeIndex);
            Assert.IsTrue(controller.Submit(proposal, 1));
            Assert.IsTrue(controller.Resolve(1, canCancel: true, minDwellTicks: 0));

            Assert.AreEqual(1, controller.CurrentModeIndex);
            Assert.AreEqual("Flee", controller.CurrentMode.modeName);

            data.Dispose();
        }

        [Test]
        public void ModeController_NoMatchingTransition_StaysCurrentMode()
        {
            SoACharaDataDic data = new SoACharaDataDic();
            data.Add(1, new CharacterVitals { currentHp = 80, maxHp = 100 }, default, default, default);
            data.Add(2, default, default, default, default);

            ActionExecutor executor = new ActionExecutor();
            JudgmentLoop loop = new JudgmentLoop(executor, data, 1);
            ModeController controller = new ModeController(loop);

            AIMode[] modes = new AIMode[]
            {
                new AIMode { modeName = "Normal", judgeInterval = Vector2.one },
                new AIMode { modeName = "Flee", judgeInterval = Vector2.one }
            };
            ModeTransitionRule[] rules = new ModeTransitionRule[]
            {
                new ModeTransitionRule
                {
                    conditions = new AICondition[]
                    {
                        new AICondition { conditionType = AIConditionType.HpRatio, compareOp = CompareOp.Less, operandA = 30, filter = new TargetFilter { includeSelf = true } }
                    },
                    targetModeIndex = 1
                }
            };

            controller.SetModes(modes, rules);
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(AIActorObservation.Capture(new ActorRef(1, 1), data.GetVitals(1), default, default));
            Assert.IsFalse(controller.TryProposeAutonomous(1, 2, observation, 1, out _));
            Assert.IsFalse(controller.Resolve(1, canCancel: true, minDwellTicks: 0));

            Assert.AreEqual(0, controller.CurrentModeIndex);

            data.Dispose();
        }

        [Test]
        public void ModeController_ForcedProposal_NotifiesOnResolve()
        {
            SoACharaDataDic data = new SoACharaDataDic();
            ActionExecutor executor = new ActionExecutor();
            JudgmentLoop loop = new JudgmentLoop(executor, data, 1);
            ModeController controller = new ModeController(loop);

            AIMode[] modes = new AIMode[]
            {
                new AIMode { modeName = "A", judgeInterval = Vector2.one },
                new AIMode { modeName = "B", judgeInterval = Vector2.one }
            };
            controller.SetModes(modes, null);

            int firedIndex = -1;
            controller.OnModeChanged += (idx) => firedIndex = idx;
            Assert.IsTrue(controller.TryGetModeId(1, out ushort modeId));
            Assert.IsTrue(controller.Submit(new ModeProposal(modeId, ModeProposalSource.Forced), 1));
            Assert.AreEqual(-1, firedIndex);
            Assert.IsTrue(controller.Resolve(1, canCancel: true, minDwellTicks: 0));

            Assert.AreEqual(1, firedIndex);

            data.Dispose();
        }

        [Test]
        public void ModeController_ProposalWaitsForDwellAndCancellation_OnlyAppliesAndNotifiesOnce()
        {
            ActionExecutor executor = new ActionExecutor();
            RecordingActionBackend backend = new RecordingActionBackend();
            executor.SetExecutionBackend(backend);
            JudgmentLoop loop = new JudgmentLoop(executor, null, 1);
            ModeController controller = new ModeController(loop);
            AIMode normal = new AIMode
            {
                actionRules = System.Array.Empty<AIRule>(),
                actions = new[] { new ActionSlot { execType = ActionExecType.Attack, paramId = 10 } },
                defaultActionIndex = 0,
            };
            AIMode flee = new AIMode
            {
                actionRules = System.Array.Empty<AIRule>(),
                actions = new[] { new ActionSlot { execType = ActionExecType.Attack, paramId = 20 } },
                defaultActionIndex = 0,
            };
            controller.SetModes(new[] { normal, flee }, null, tick: 10);
            Assert.IsTrue(controller.TryGetModeId(1, out ushort fleeId));
            loop.EvaluateAction(0f);
            Assert.AreEqual(10, backend.slot.paramId);
            int cancellationsAtStart = backend.cancelCount;
            int notifications = 0;
            controller.OnModeChanged += _ => notifications++;

            Assert.IsTrue(controller.Submit(new ModeProposal(fleeId, ModeProposalSource.Autonomous, 15), 11));
            Assert.IsFalse(controller.Resolve(11, canCancel: true, minDwellTicks: 2));
            Assert.AreEqual(fleeId, controller.State.PendingModeId);
            Assert.IsFalse(controller.Resolve(12, canCancel: false, minDwellTicks: 2));
            Assert.IsTrue(executor.IsExecuting);
            Assert.AreEqual(0, notifications);
            Assert.AreEqual(cancellationsAtStart, backend.cancelCount);

            Assert.IsTrue(controller.Resolve(12, canCancel: true, minDwellTicks: 2));
            Assert.IsFalse(executor.IsExecuting);
            Assert.AreEqual(1, notifications);
            Assert.AreEqual(12, controller.State.ModeSinceTick);
            loop.EvaluateAction(0f);
            Assert.AreEqual(20, backend.slot.paramId);
            Assert.IsFalse(controller.Resolve(13, canCancel: true, minDwellTicks: 2));
            Assert.IsTrue(executor.IsExecuting);
            Assert.AreEqual(1, notifications);
            Assert.AreEqual(cancellationsAtStart + 1, backend.cancelCount);
        }

        [Test]
        public void ModeController_CompetingProposals_ForcedOverridesLocksAndExpiredManualReleasesOrder()
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            controller.SetModes(new AIMode[4], null, tick: 10);
            Assert.IsTrue(controller.TryGetModeId(1, out ushort orderId));
            Assert.IsTrue(controller.TryGetModeId(2, out ushort manualId));
            Assert.IsTrue(controller.TryGetModeId(3, out ushort forcedId));

            Assert.IsTrue(controller.Submit(new ModeProposal(orderId, ModeProposalSource.Order), 10));
            Assert.IsTrue(controller.Submit(new ModeProposal(manualId, ModeProposalSource.Manual, 11), 10));
            Assert.IsFalse(controller.Resolve(10, canCancel: false, minDwellTicks: 100));
            Assert.AreEqual(ModeProposalSource.Manual, controller.State.PendingSource);

            Assert.IsTrue(controller.Submit(new ModeProposal(forcedId, ModeProposalSource.Forced, 10), 10));
            Assert.IsTrue(controller.Resolve(10, canCancel: false, minDwellTicks: 100));
            Assert.AreEqual(forcedId, controller.CurrentModeId);
            Assert.IsTrue(controller.Resolve(11, canCancel: true, minDwellTicks: 100));
            Assert.AreEqual(manualId, controller.CurrentModeId);
            Assert.IsTrue(controller.Resolve(12, canCancel: true, minDwellTicks: 100));
            Assert.AreEqual(orderId, controller.CurrentModeId);
            Assert.AreEqual(ModeProposalSource.Order, controller.State.Source);
        }

        [Test]
        public void ModeController_WithdrawnAndReplacedRequests_DoNotApplyStaleModes()
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            controller.SetModes(new AIMode[3], null);
            Assert.IsTrue(controller.TryGetModeId(1, out ushort oldId));
            Assert.IsTrue(controller.TryGetModeId(2, out ushort replacementId));

            controller.Submit(new ModeProposal(oldId, ModeProposalSource.Order), 1);
            controller.Resolve(1, canCancel: false, minDwellTicks: 0);
            controller.Submit(new ModeProposal(replacementId, ModeProposalSource.Order, 2), 2);
            controller.Resolve(2, canCancel: false, minDwellTicks: 0);
            Assert.AreEqual(replacementId, controller.State.PendingModeId);
            Assert.IsFalse(controller.Resolve(3, canCancel: true, minDwellTicks: 0));

            controller.Submit(new ModeProposal(oldId, ModeProposalSource.Order), 4);
            controller.Resolve(4, canCancel: false, minDwellTicks: 0);
            controller.Withdraw(ModeProposalSource.Order);
            Assert.AreEqual(0, controller.State.PendingModeId);
            Assert.IsFalse(controller.Resolve(5, canCancel: true, minDwellTicks: 0));
            Assert.AreEqual(0, controller.CurrentModeIndex);
        }

        [Test]
        public void ModeController_SameModeProposal_UpdatesSourceWithoutRestartingAction()
        {
            ActionExecutor executor = new ActionExecutor();
            RecordingActionBackend backend = new RecordingActionBackend();
            executor.SetExecutionBackend(backend);
            ModeController controller = new ModeController(new JudgmentLoop(executor, null, 1));
            controller.SetModes(new AIMode[1], null, tick: 5);
            executor.Execute(1, 0, new ActionSlot { execType = ActionExecType.Attack });
            int cancellationsAtStart = backend.cancelCount;
            int notifications = 0;
            controller.OnModeChanged += _ => notifications++;

            controller.Submit(new ModeProposal(controller.CurrentModeId, ModeProposalSource.Order, reason: 7), 6);

            Assert.IsFalse(controller.Resolve(6, canCancel: false, minDwellTicks: 20));
            Assert.AreEqual(ModeProposalSource.Order, controller.State.Source);
            Assert.AreEqual(7, controller.State.Reason);
            Assert.AreEqual(5, controller.State.ModeSinceTick);
            Assert.IsTrue(executor.IsExecuting);
            Assert.AreEqual(cancellationsAtStart, backend.cancelCount);
            Assert.AreEqual(0, notifications);
        }

        [Test]
        public void ModeController_SameModeOrderRequiringBoundary_StaysPendingUntilSafe()
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            controller.SetModes(new AIMode[1], null, tick: 5);
            ushort modeId = controller.CurrentModeId;
            controller.Submit(new ModeProposal(modeId, ModeProposalSource.Order), 6);

            Assert.IsFalse(controller.Resolve(6, canCancel: false, minDwellTicks: 0, waitForBoundaryWhenUnchanged: true));
            Assert.AreEqual(modeId, controller.State.PendingModeId);
            Assert.AreEqual(ModeProposalSource.Order, controller.State.PendingSource);
            Assert.AreEqual(ModeProposalSource.None, controller.State.Source);

            Assert.IsFalse(controller.Resolve(7, canCancel: true, minDwellTicks: 0, waitForBoundaryWhenUnchanged: true));
            Assert.AreEqual(0, controller.State.PendingModeId);
            Assert.AreEqual(ModeProposalSource.Order, controller.State.Source);
            Assert.AreEqual(5, controller.State.ModeSinceTick);
        }

        [Test]
        public void ModeController_ReorderedConfigurationPreservesIdentityAndRejectsRemovedProposal()
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            AIMode[] modes = AIConfigurationCopy.Clone(new CompanionAIConfig { modes = new AIMode[3] }).modes;
            controller.SetModes(modes, null);
            ushort retainedId = controller.CurrentModeId;
            Assert.IsTrue(controller.TryGetModeId(1, out ushort removedId));
            controller.Submit(new ModeProposal(removedId, ModeProposalSource.Order), 1);
            controller.Resolve(1, canCancel: false, minDwellTicks: 0);

            controller.SetModes(new[] { modes[2], modes[0] }, null, tick: 2, preserveCurrentMode: true);

            Assert.AreEqual(retainedId, controller.CurrentModeId);
            Assert.AreEqual(1, controller.CurrentModeIndex);
            Assert.IsFalse(controller.Submit(new ModeProposal(removedId, ModeProposalSource.Order), 2));
            Assert.IsFalse(controller.Resolve(2, canCancel: true, minDwellTicks: 0));
        }

        [Test]
        public void ModeController_RuleDeciderOnlyProposes_FirstMatchingRuleWins()
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            controller.SetModes(new AIMode[3], new[]
            {
                new ModeTransitionRule { sourceModeIndex = 0, targetModeIndex = 2 },
                new ModeTransitionRule { sourceModeIndex = 0, targetModeIndex = 1 },
            });
            Assert.IsTrue(controller.TryGetModeId(2, out ushort firstMatch));
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(5, 0f);

            Assert.IsTrue(controller.TryProposeAutonomous(1, 0, observation, 5, out ModeProposal proposal));

            Assert.AreEqual(firstMatch, proposal.ModeId);
            Assert.AreEqual(0, controller.CurrentModeIndex);
            Assert.IsTrue(controller.Submit(proposal, 5));
            Assert.IsTrue(controller.Resolve(5, canCancel: true, minDwellTicks: 0));
            Assert.AreEqual(2, controller.CurrentModeIndex);
        }

        // ushort の実行時IDを使い切る回数（65,534）を超えて戦術を入れ替える。
        private const int k_TacticSwapsBeyondIdLimit = 66000;

        [Test]
        public void ModeController_AlternatingTactics_ReusesIdsBeyondRuntimeLimit()
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            AIMode[] tacticA = { new AIMode { decisionModeId = "a-1" }, new AIMode { decisionModeId = "a-2" } };
            AIMode[] tacticB = { new AIMode { decisionModeId = "b-1" }, new AIMode { decisionModeId = "b-2" } };
            controller.SetModes(tacticA, null);
            Assert.IsTrue(controller.TryGetModeId("a-2", out ushort firstA));

            for (int i = 0; i < k_TacticSwapsBeyondIdLimit; i++)
            {
                controller.SetModes(i % 2 == 0 ? tacticB : tacticA, null, tick: i);
            }

            Assert.IsTrue(controller.TryGetModeId("a-2", out ushort laterA));
            Assert.AreEqual(firstA, laterA);
            Assert.IsFalse(controller.TryGetModeId("b-1", out _));
        }

        [Test]
        public void ModeController_NewModesBeyondRuntimeLimit_ReclaimIdsWithoutTouchingCurrentMode()
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            AIMode kept = new AIMode { decisionModeId = "kept" };
            controller.SetModes(new[] { kept }, null);
            ushort keptId = controller.CurrentModeId;

            for (int i = 0; i < k_TacticSwapsBeyondIdLimit; i++)
            {
                AIMode fresh = new AIMode { decisionModeId = "fresh-" + i };
                controller.SetModes(new[] { kept, fresh }, null, tick: i, preserveCurrentMode: true);

                Assert.IsTrue(controller.TryGetModeId(1, out ushort freshId));
                Assert.AreNotEqual(keptId, freshId);
                Assert.AreNotEqual(0, freshId);
            }

            Assert.AreEqual(keptId, controller.CurrentModeId);
            Assert.AreEqual(0, controller.CurrentModeIndex);
        }

        [TestCase(ushort.MaxValue - 1)]
        [TestCase(ushort.MaxValue)]
        public void ModeController_ConfigurationExceedsAvailableIds_KeepsExistingModeIds(int count)
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            AIMode first = new AIMode { decisionModeId = "first" };
            AIMode second = new AIMode { decisionModeId = "second" };
            controller.SetModes(new[] { first, second }, null);
            ushort firstId = controller.CurrentModeId;
            Assert.IsTrue(controller.TryGetModeId(second.decisionModeId, out ushort secondId));
            AIMode[] tooMany = new AIMode[count];
            for (int i = 0; i < tooMany.Length; i++)
            {
                tooMany[i] = new AIMode { decisionModeId = "fresh-" + i };
            }

            Assert.Throws<System.InvalidOperationException>(() => controller.SetModes(tooMany, null));
            controller.SetModes(new[] { second, first }, null, preserveCurrentMode: true);

            Assert.AreEqual(firstId, controller.CurrentModeId);
            Assert.AreEqual(first.decisionModeId, controller.CurrentMode.decisionModeId);
            Assert.IsTrue(controller.TryGetModeId(second.decisionModeId, out ushort reorderedSecondId));
            Assert.AreEqual(secondId, reorderedSecondId);
        }

        [Test]
        public void ModeController_ConfigurationFitsAtCapacity_CountsProtectedModesOnlyOnce()
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            AIMode current = new AIMode { decisionModeId = "current" };
            AIMode pending = new AIMode { decisionModeId = "pending" };
            controller.SetModes(new[] { current, pending }, null);
            ushort currentId = controller.CurrentModeId;
            Assert.IsTrue(controller.TryGetModeId(pending.decisionModeId, out ushort pendingId));
            Assert.IsTrue(controller.Submit(new ModeProposal(pendingId, ModeProposalSource.Order), 1));
            Assert.IsFalse(controller.Resolve(1, canCancel: false, minDwellTicks: 0));
            Assert.AreEqual(pendingId, controller.State.PendingModeId);

            AIMode[] atCapacity = new AIMode[ushort.MaxValue - 1];
            atCapacity[0] = pending;
            atCapacity[1] = current;
            for (int i = 2; i < atCapacity.Length; i++)
            {
                atCapacity[i] = new AIMode { decisionModeId = "fresh-" + i };
            }

            controller.SetModes(atCapacity, null, tick: 2, preserveCurrentMode: true);

            Assert.AreEqual(currentId, controller.CurrentModeId);
            Assert.AreEqual(1, controller.CurrentModeIndex);
            Assert.IsTrue(controller.TryGetModeId(pending.decisionModeId, out ushort retainedPendingId));
            Assert.AreEqual(pendingId, retainedPendingId);
            Assert.AreEqual(0, controller.State.PendingModeId);
        }

        [Test]
        public void ModeController_ReclaimedIds_ProtectModesRemovedWhileCurrentOrPending()
        {
            ModeController controller = new ModeController(new JudgmentLoop(new ActionExecutor(), null, 1));
            AIMode current = new AIMode { decisionModeId = "current" };
            AIMode retired = new AIMode { decisionModeId = "retired" };
            AIMode pending = new AIMode { decisionModeId = "pending" };
            AIMode[] initialModes = { current, retired, pending };
            controller.SetModes(initialModes, null);
            ushort currentId = controller.CurrentModeId;
            Assert.IsTrue(controller.TryGetModeId(retired.decisionModeId, out ushort retiredId));
            Assert.IsTrue(controller.TryGetModeId(pending.decisionModeId, out ushort pendingId));

            const int lastRuntimeModeId = ushort.MaxValue - 1;
            int remainingIds = lastRuntimeModeId - initialModes.Length;
            for (int i = 0; i < remainingIds; i++)
            {
                controller.SetModes(new[] { current, pending, new AIMode { decisionModeId = "fresh-" + i } }, null,
                    tick: i + 1, preserveCurrentMode: true);
            }

            int orderTick = remainingIds + 1;
            Assert.IsTrue(controller.Submit(new ModeProposal(pendingId, ModeProposalSource.Order), orderTick));
            Assert.IsFalse(controller.Resolve(orderTick, canCancel: false, minDwellTicks: 0));
            Assert.AreEqual(pendingId, controller.State.PendingModeId);
            Assert.AreEqual(ModeProposalSource.Order, controller.State.PendingSource);

            AIMode replacement = new AIMode { decisionModeId = "replacement" };
            AIMode other = new AIMode { decisionModeId = "other" };
            int replacementTick = orderTick + 1;
            controller.SetModes(new[] { replacement, other }, null, tick: replacementTick, preserveCurrentMode: true);

            Assert.IsFalse(controller.TryGetModeId(retired.decisionModeId, out _));
            Assert.IsTrue(controller.TryGetModeId(replacement.decisionModeId, out ushort replacementId));
            Assert.AreEqual(retiredId, replacementId);
            Assert.IsFalse(controller.TryGetModeIndex(currentId, out _));
            Assert.IsFalse(controller.TryGetModeIndex(pendingId, out _));
            Assert.AreEqual(0, controller.State.PendingModeId);
            Assert.IsFalse(controller.Resolve(replacementTick, canCancel: true, minDwellTicks: 0));
            Assert.AreEqual(replacement.decisionModeId, controller.CurrentMode.decisionModeId);
        }
    }
}
