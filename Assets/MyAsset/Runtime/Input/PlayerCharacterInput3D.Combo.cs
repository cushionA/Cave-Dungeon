using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private const double k_StanceTapSeconds = .25;
        private ActorRef _stanceOwner;
        private ButtonControl _stanceButton;
        private AttackInfo _stanceArt;
        private AttackInfo _stanceQueued;
        private double _stanceStart;
        internal bool InWeaponStance => _stanceButton != null && _stanceQueued == null;

        private bool IsModified(InputAction.CallbackContext context) =>
            (context.action == _attack || context.action == _guard)
            && ModifierHeld(context.control.device);

        private bool ModifierHeld(InputDevice device)
        {
            if (device is not (Keyboard or Mouse) || _modifier?.enabled != true) { return false; }
            // 同じキーボードの状態通知で修飾キーも変化したときは、通知順にかかわらず今回の値を使う。
            foreach (InputControl control in _modifier.controls)
            {
                if (control is ButtonControl button && button.isPressed) { return true; }
            }
            return false;
        }

        private bool BeginStance(ActorRef owner, AttackInfo art, ButtonControl button, double time)
        {
            if (art == null || button == null) { return false; }
            // 同時押しで攻撃側が先に分岐を予約したときは、後から届く構えで消さない。
            if (_stanceButton == button && _stanceOwner == owner && _stanceArt == art && _stanceStart == time) { return true; }
            WeaponActions moves = _combatLoadout.ResolveWeaponActions();
            if (moves.technique != art || (moves.stanceLight == null && moves.stanceHeavy == null)) { return false; }
            if (!_motor.IsGrounded || GameManager.Data.GetStatusEffects(owner.Hash).BlocksActions
                || GameManager.Actions.IsMovementBlocked(owner.Hash)) { return true; }
            _stanceOwner = owner;
            _stanceArt = art;
            _stanceStart = time;
            _stanceButton = button;
            _stanceQueued = null;
            return true;
        }

        private bool TryStanceBranch(InputAction action, ActorRef owner, InputAction.CallbackContext context)
        {
            if (action != _attack && action != _heavyAttack) { return false; }
            if (_stanceButton == null && _weaponSkill?.enabled == true && _combatLoadout != null && _combatLoadout.isActiveAndEnabled)
            {
                InputDevice device = context.control.device;
                ButtonControl skill = PressedWith(_weaponSkill, device);
                if (skill == null && ModifierHeld(device)) { skill = PressedWith(_guard, device); }
                if (skill != null) { BeginStance(owner, ResolveTechnique(owner), skill, context.time); }
            }
            if (_stanceButton == null || _stanceOwner != owner) { return false; }
            if (_stanceQueued == null && AboveReleaseThreshold(_stanceButton))
            {
                WeaponActions moves = _combatLoadout.ResolveWeaponActions();
                _stanceQueued = action == _attack ? moves.stanceLight : moves.stanceHeavy;
            }
            return true;
        }

        private bool ReleaseStance(InputAction.CallbackContext context)
        {
            if (_stanceButton == null || !ReferenceEquals(_stanceButton, context.control)) { return false; }
            if (_stanceQueued == null)
            {
                if (context.time - _stanceStart < k_StanceTapSeconds && !AboveReleaseThreshold(_stanceButton)) { _stanceQueued = _stanceArt; }
                else { ClearStance(); }
            }
            return true;
        }

        private void UpdateStance(GameActionRuntime runtime)
        {
            if (_stanceButton == null) { return; }
            if (runtime == null || !_stanceButton.device.added || _actor.Actor != _stanceOwner || !_motor.IsGrounded
                || GameManager.Data.GetStatusEffects(_stanceOwner.Hash).BlocksActions || runtime.IsMovementBlocked(_stanceOwner.Hash)
                || !_weaponSkill.enabled || ResolveTechnique(_stanceOwner) != _stanceArt)
            {
                ClearStance();
                return;
            }
            if (_stanceQueued == null) { return; }
            AttackInfo attack = _stanceQueued;
            ClearStance();
            BeginQueuedAttack(runtime, attack, _weaponSkill, null, true, false, stanceBranch: true);
        }

        private void ClearStance()
        {
            _stanceButton = null;
            _stanceOwner = default;
            _stanceArt = null;
            _stanceQueued = null;
        }

        private ComboManager _combo;
        private AttackInfo[] _lightChain;
        private ActorRef _comboOwner;
        private long _comboInstance;
        private ActionExecutionSystem _comboExecution;
        private ActionExecutionSystem _techniqueExecution;
        private long _techniqueInstance;

        private bool TryBufferTechniqueInput(ActorRef owner, ActionSignalKind kind, ButtonControl button)
        {
            bool handled = _techniqueExecution != null && ReferenceEquals(GameManager.Actions?.Execution, _techniqueExecution)
                && !GameManager.Data.GetStatusEffects(owner.Hash).BlocksActions
                && _techniqueExecution.HandleAttackInput(_techniqueInstance, owner, kind,
                    new Vector2(_motor.Facing.x, _motor.Facing.z));
            if (handled && _backstab == _techniqueInstance && !_branchChosen
                && _techniqueExecution.TryGetInstance(_backstab, out ActionExecution slash)
                && (slash.phase == AnimationPhase.Active || slash.phase == AnimationPhase.Recovery))
            {
                _branchChosen = true;
                if (kind == ActionSignalKind.HeavyAttackInput) { _sweepButton = button; }
            }
            return handled;
        }

        private void ResetTechniqueInput()
        {
            ReleaseSweep();
            if (_counterSource != 0 && _techniqueExecution == GameManager.Actions?.Execution)
            {
                _techniqueExecution.CancelPendingFrom(_counterSource);
            }
            _counterSource = _backstab = 0;
            if (_techniqueExecution != null && ReferenceEquals(GameManager.Actions?.Execution, _techniqueExecution))
            {
                _techniqueExecution.ClearBufferedAttackInput(_techniqueInstance);
            }
            _techniqueExecution = null;
            _techniqueInstance = 0;
        }

        private AttackInfo _heavyOpener;
        private ButtonControl _followButton;
        private bool _followReleased;

        private void StartHeavyCombo(GameActionRuntime runtime, AttackInfo attack, in ActionExecution execution,
            (ButtonControl Button, bool Released) follow)
        {
            if (!runtime.TryGetAttackSettings(execution.instanceId, out AttackExecutionSettings settings)) { return; }
            _heavyOpener = attack;
            StartChain(runtime, execution, 2, settings.InputWindow);
            if (follow.Button != null)
            {
                _followButton = follow.Button;
                _followReleased = follow.Released;
                _combo.QueueChain();
            }
        }

        private bool BufferHeavy(ActorRef owner, ButtonControl button)
        {
            if (button == null) { return false; }
            // 固定更新前に初段を離してから押し直した場合も、初段とは別に二段目の解放まで覚える。
            if (_pendingAttackAction == _heavyAttack && _pendingAttackOwner == owner && _pendingAttackReleased
                && _pendingAttack != null && _pendingAttack.attack3D.shape == AttackShape3D.Melee
                && _combatLoadout != null && _motor.IsGrounded)
            {
                if (_pendingHeavyFollow.Button == null) { _pendingHeavyFollow = (button, false); }
                return true;
            }
            if (_heavyOpener == null || owner != _comboOwner) { return false; }
            // 初段を離した後は予備動作中の素早い二度押しも受け付ける。
            if (_comboInstance != 0 && (!_comboExecution.TryGetInstance(_comboInstance, out ActionExecution current)
                || (!current.released && !_chargeReleasePending
                    && current.phase is AnimationPhase.Charging or AnimationPhase.Anticipation))) { return true; }
            if (_followButton == null)
            {
                _followButton = button;
                _combo.QueueChain();
            }
            return true;
        }

        private void StartLightCombo(GameActionRuntime runtime, AttackInfo first, in ActionExecution execution)
        {
            AttackInfo[] chain = _combatLoadout.ResolveWeaponActions().lightCombo;
            if (chain == null || chain.Length < 2 || first != chain[0] || execution.ownerRef != _actor.Actor
                || !runtime.TryGetAttackSettings(execution.instanceId, out AttackExecutionSettings settings)) { return; }

            _lightChain = chain;
            StartChain(runtime, execution, chain.Length, settings.InputWindow);
        }

        private void StartChain(GameActionRuntime runtime, in ActionExecution execution, int length, float window)
        {
            if (_combo == null || _combo.MaxSteps != length) { _combo = new ComboManager(length); }
            _combo.Reset();
            _combo.Advance();
            _combo.OpenInputWindow(window);
            _comboOwner = execution.ownerRef;
            _comboInstance = execution.instanceId;
            _comboExecution = runtime.Execution;
            _comboExecution.Changed += OnComboAction;
        }

        private void OnComboAction(ActionExecutionEvent change)
        {
            if (change.execution.ownerRef != _comboOwner || change.execution.definition.motionOnly) { return; }
            if (change.execution.instanceId == _comboInstance)
            {
                if (change.kind == ActionSignalKind.Interrupted) { ResetAttackCombo(); }
                else if (change.kind == ActionSignalKind.Completed) { _comboInstance = 0; }
            }
            else if (change.kind == ActionSignalKind.Started && (change.execution.definition.resources & ActionResources.Hands) != 0)
            {
                ResetAttackCombo();
            }
        }

        private bool TryBufferLightAttack(ActorRef owner, long request = 0)
        {
            if (_lightChain == null || owner != _comboOwner) { return false; }
            if (_comboInstance != 0 && (!_comboExecution.TryGetInstance(_comboInstance, out ActionExecution current)
                || current.phase == AnimationPhase.Anticipation))
            {
                _trace?.Note(request, "Rejected", "OutsideWindow");
                return true;
            }
            bool queued = _combo.HasQueuedChain;
            _combo.QueueChain();
            if (queued || !_combo.HasQueuedChain)
                _trace?.Note(request, "Rejected", queued ? "AlreadyBuffered" : "OutsideWindow");
            else
            {
                _comboRequest = request;
                _trace?.Note(request, "Buffered", "Chain");
            }
            return true;
        }

        private void ContinueAttackCombo(GameActionRuntime runtime)
        {
            if (_comboExecution == null) { return; }
            if (runtime == null || !ReferenceEquals(runtime.Execution, _comboExecution)
                || _actor == null || _actor.Actor != _comboOwner || _combatLoadout == null
                || GameManager.Data.GetStatusEffects(_comboOwner.Hash).BlocksActions)
            {
                ResetAttackCombo();
                return;
            }
            if (_comboInstance != 0) { return; }
            // 次段は前段の自然終了後にだけ開始する。追加入力の猶予もここから進める。
            if (!_combo.TryConsumeChain())
            {
                _combo.Tick(Time.fixedDeltaTime);
                if (!_combo.InInputWindow) { ResetAttackCombo(); }
                return;
            }

            // 装備同期自体が予約を解除することがある。同期後の予約と照合する。
            if (_heavyOpener != null)
            {
                WeaponActions moves = _combatLoadout.ResolveWeaponActions();
                ButtonControl button = _followButton;
                bool released = _followReleased;
                bool valid = _heavyOpener == moves.heavy && button != null && button.device.added && _motor.IsGrounded;
                ResetAttackCombo();
                if (valid)
                {
                    BeginQueuedAttack(runtime, moves.heavyFollowUp ?? moves.heavy, _heavyAttack, button, released, false, followUp: true);
                }
                return;
            }
            AttackInfo[] current = _combatLoadout.ResolveWeaponActions().lightCombo;
            if (_comboExecution == null || !ReferenceEquals(_lightChain, current)) { ResetAttackCombo(); return; }
            AttackInfo next = current[_combo.CurrentStep - 1];
            if (next == null)
            {
                ResetAttackCombo();
                return;
            }
            _comboExecution.Changed -= OnComboAction;
            _trace?.Attempt(_comboRequest);
            _comboRequest = 0;
            bool started = runtime.ExecutePlayerAttack3D(_actor, next, false, out long id, ActionVariant.Aerial);
            _trace?.EndAttempt();
            if (!started || _comboExecution == null || !runtime.TryGetAttackSettings(id, out AttackExecutionSettings settings))
            {
                ResetAttackCombo();
                return;
            }
            TrackInputAttack(runtime, id);
            if (_combo.CurrentStep == _combo.MaxSteps)
            {
                ResetAttackCombo();
                return;
            }
            _comboInstance = id;
            _combo.OpenInputWindow(settings.InputWindow);
            _comboExecution.Changed += OnComboAction;
        }

        internal void ResetAttackCombo()
        {
            _trace?.Note(_comboRequest, "Discarded", "ComboReset");
            _comboRequest = 0;
            if (_comboExecution != null) { _comboExecution.Changed -= OnComboAction; }
            _comboExecution = null;
            _comboOwner = default;
            _comboInstance = 0;
            _lightChain = null;
            _heavyOpener = null;
            _followButton = null;
            _followReleased = false;
            _combo?.Reset();
        }
    }
}
