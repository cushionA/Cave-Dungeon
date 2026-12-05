using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class AICore_ActionExecutorTests
    {
        [Test]
        public void ActionExecutor_SharedBackend_DispatchesInstantBeforeLocalCompletion()
        {
            ActionExecutor executor = new ActionExecutor();
            RecordingActionBackend backend = new RecordingActionBackend();
            executor.SetRecordingActionBackend(backend);
            int completed = 0;
            executor.OnActionCompleted += () => completed++;
            ActionSlot slot = new ActionSlot { execType = ActionExecType.Instant, paramId = (int)InstantAction.Dodge, paramValue = 0.75f };

            Assert.IsTrue(executor.Execute(12, 34, slot));

            Assert.AreEqual(12, backend.owner);
            Assert.AreEqual(34, backend.target);
            Assert.AreEqual(slot.paramId, backend.slot.paramId);
            Assert.AreEqual(0.75f, backend.slot.paramValue);
            Assert.IsTrue(executor.IsExecuting);
            Assert.AreEqual(0, completed);
            backend.Complete();
            Assert.IsFalse(executor.IsExecuting);
            Assert.AreEqual(1, completed);
        }

        [Test]
        public void ActionExecutor_SharedBackend_RejectedRequestPreservesCurrentExecution()
        {
            ActionExecutor executor = new ActionExecutor();
            RecordingActionBackend backend = new RecordingActionBackend();
            executor.SetRecordingActionBackend(backend);
            executor.Execute(1, 2, new ActionSlot { execType = ActionExecType.Attack });
            backend.accepted = false;

            Assert.IsFalse(executor.Execute(1, 3, new ActionSlot { execType = ActionExecType.Cast }));

            Assert.IsTrue(executor.IsExecuting);
            Assert.AreEqual(0, backend.cancelCount);
        }

        [Test]
        public void ActionExecutor_SharedBackend_TickUsesSharedLifetimeAndCancelDelegates()
        {
            ActionExecutor executor = new ActionExecutor();
            RecordingActionBackend backend = new RecordingActionBackend();
            executor.SetRecordingActionBackend(backend);
            executor.Execute(1, 2, new ActionSlot { execType = ActionExecType.Sustained, paramValue = 0.1f });

            executor.Tick(10f);
            Assert.IsTrue(executor.IsExecuting);
            Assert.AreEqual(1, backend.tickCount);
            executor.CancelCurrent();

            Assert.IsFalse(executor.IsExecuting);
            Assert.AreEqual(1, backend.cancelCount);
        }

        [Test]
        public void ActionExecutor_SharedBackend_RebindingRemovesOldCompletionSubscription()
        {
            ActionExecutor executor = new ActionExecutor();
            RecordingActionBackend oldBackend = new RecordingActionBackend();
            RecordingActionBackend newBackend = new RecordingActionBackend();
            executor.SetRecordingActionBackend(oldBackend);
            int completed = 0;
            executor.OnActionCompleted += () => completed++;
            executor.SetRecordingActionBackend(newBackend);
            executor.SetRecordingActionBackend(newBackend);

            oldBackend.Complete();
            Assert.AreEqual(0, completed);
            newBackend.Complete();
            Assert.AreEqual(1, completed);
        }

        [Test]
        public void ActionExecutor_HasHandler_PlainBackendDoesNotAdvertiseKinds()
        {
            ActionExecutor executor = new ActionExecutor();
            executor.SetRecordingActionBackend(new RecordingActionBackend());

            Assert.IsFalse(executor.HasHandler(ActionExecType.Attack));
            Assert.IsFalse(executor.CanExecute(new ActionSlot { execType = ActionExecType.Attack }));
        }

        [Test]
        public void ActionExecutor_Execute_WithoutBackend_ReturnsUnsupported()
        {
            ActionExecutor executor = new ActionExecutor();

            bool result = executor.Execute(1, 2, new ActionSlot { execType = ActionExecType.Cast });

            Assert.IsFalse(result);
            Assert.IsFalse(executor.IsExecuting);
            Assert.AreEqual(ActionDispatchStatus.Unsupported, executor.LastDispatchStatus);
        }

        [Test]
        public void ActionExecutor_Execute_GimmickSlotIsRejectedBeforeBackend()
        {
            ActionExecutor executor = new ActionExecutor();
            RecordingActionBackend backend = new RecordingActionBackend();
            executor.SetRecordingActionBackend(backend);
            ActionSlot gimmick = new ActionSlot { execType = ActionExecType.Instant, paramId = (int)InstantAction.InteractObject };

            Assert.IsFalse(executor.Execute(1, 2, gimmick));

            Assert.AreEqual(0, backend.executeCount);
            Assert.AreEqual(ActionDispatchStatus.InvalidParameters, executor.LastDispatchStatus);
        }
    }
}
