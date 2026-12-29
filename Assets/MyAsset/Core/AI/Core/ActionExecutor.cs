using System;

namespace Game.Core
{
    public interface IActionExecutionBackend
    {
        bool IsExecuting { get; }
        bool Execute(int ownerHash, int targetHash, ActionSlot slot);
        void CancelCurrent();
        void Tick(float deltaTime);
        event Action OnActionCompleted;
    }

    public interface IModeActionCancellation
    {
        void CancelForModeChange(bool force);
    }

    /// <summary>
    /// 判断で選んだ行動を、キャラクター側の実行処理（backend）へ渡す。
    /// 実行中の行動の管理（開始・継続・中断・完了）は backend が持つ。
    /// </summary>
    public class ActionExecutor
    {
        private IActionExecutionBackend _backend;

        public bool IsExecuting => _backend != null && _backend.IsExecuting;
        public ActionDispatchStatus LastDispatchStatus { get; private set; }

        public event Action OnActionCompleted;

        public void SetExecutionBackend(IActionExecutionBackend backend)
        {
            if (ReferenceEquals(_backend, backend)) { return; }
            if (_backend != null) { _backend.OnActionCompleted -= HandleBackendCompleted; }
            CancelCurrent();
            _backend = backend;
            if (_backend != null) { _backend.OnActionCompleted += HandleBackendCompleted; }
        }

        /// <summary>
        /// 行動を backend へ渡す。backend が無い、または対応しない行動なら false。
        /// </summary>
        public bool Execute(int ownerHash, int targetHash, ActionSlot slot)
        {
            if (_backend is IActionCommandBackend commandBackend)
            {
                ActionCommand command = ActionCommand.FromLegacySlot(slot);
                return Dispatch(commandBackend, ownerHash, targetHash, command);
            }
            if (_backend != null)
            {
                bool accepted = _backend.Execute(ownerHash, targetHash, slot);
                LastDispatchStatus = accepted ? ActionDispatchStatus.Accepted : ActionDispatchStatus.Rejected;
                return accepted;
            }
            LastDispatchStatus = ActionDispatchStatus.Unsupported;
            return false;
        }

        private bool Dispatch(IActionCommandBackend backend, int ownerHash, int targetHash, in ActionCommand command)
        {
            ActionDispatchResult result = backend.ExecuteCommand(ownerHash, targetHash, command);
            LastDispatchStatus = result.Status;
            return result.Accepted;
        }

        /// <summary>
        /// Cancels the currently executing action if any.
        /// </summary>
        public void CancelCurrent()
        {
            _backend?.CancelCurrent();
        }

        internal void CancelForModeChange(bool force)
        {
            if (_backend is IModeActionCancellation backend) { backend.CancelForModeChange(force); }
            else { CancelCurrent(); }
        }

        /// <summary>
        /// Ticks the current action for sustained execution.
        /// </summary>
        public void Tick(float deltaTime)
        {
            _backend?.Tick(deltaTime);
        }

        /// <summary>
        /// backend がこの種類の行動を実行できるか。
        /// </summary>
        public bool HasHandler(ActionExecType type)
        {
            if (_backend is IActionCommandBackend backend)
            {
                switch (type)
                {
                    case ActionExecType.Attack: return backend.Supports(ActionCommandKind.Attack);
                    case ActionExecType.Cast: return backend.Supports(ActionCommandKind.Cast);
                    case ActionExecType.Instant: return backend.Supports(ActionCommandKind.Dodge);
                    case ActionExecType.Sustained: return backend.Supports(ActionCommandKind.Guard)
                        || backend.Supports(ActionCommandKind.MoveToTarget) || backend.Supports(ActionCommandKind.Idle)
                        || backend.Supports(ActionCommandKind.MpRecover);
                    default: return false;
                }
            }
            return false;
        }

        /// <summary>行動枠を backend の要求へ変換し、対応可否を照会する。</summary>
        public bool CanExecute(in ActionSlot slot)
        {
            return _backend is IActionCommandBackend backend && backend.Supports(ActionCommand.FromLegacySlot(slot).kind);
        }

        private void HandleBackendCompleted() => OnActionCompleted?.Invoke();
    }
}
