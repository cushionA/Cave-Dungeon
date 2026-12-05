using System;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// ActionExecutor から渡された行動を記録するテスト用の実行処理。
    /// 受理すると完了通知まで実行中になる。旧2Dの行動ハンドラの代わりに使う（#271）。
    /// </summary>
    internal sealed class RecordingActionBackend : IActionExecutionBackend
    {
        public bool accepted = true;
        public bool completeImmediately;
        public int executeCount;
        public int owner;
        public int target;
        public ActionSlot slot;
        public int cancelCount;
        public int tickCount;

        public bool IsExecuting { get; private set; }

        public event Action OnActionCompleted;

        public bool Execute(int ownerHash, int targetHash, ActionSlot action)
        {
            executeCount++;
            owner = ownerHash;
            target = targetHash;
            slot = action;
            if (!accepted) { return false; }
            IsExecuting = true;
            if (completeImmediately) { Complete(); }
            return true;
        }

        public void CancelCurrent()
        {
            cancelCount++;
            IsExecuting = false;
        }

        public void Tick(float deltaTime) { tickCount++; }

        public void Complete()
        {
            IsExecuting = false;
            OnActionCompleted?.Invoke();
        }
    }
}
