using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private const double k_DodgeTapSeconds = 0.25;

        private InputAction _sprint;
        private ButtonControl _dodgeButton;
        private ActorRef _dodgePressOwner;
        private double _dodgePressedAt;
        private InputDevice _pendingDodgeDevice;
        private ActorRef _pendingDodgeOwner;
        private Vector3 _pendingDodgeDirection;
        private long _bufferedDodgeSource;
        private double _bufferedDodgeDeadline;
        private bool _backstep;
        private bool _pendingBackstep;
        private ActorRef _activeDodgeOwner;
        private long _activeDodgeInstance;
        private int _dodgeInputRevision;

        private void BindDodge(InputAction action)
        {
            if (_sprint != null)
            {
                _sprint.started -= CheckPartialDodgeRelease;
                _sprint.performed -= BeginDodgePress;
                _sprint.canceled -= ReleaseDodgePress;
            }
            _sprint = action;
            if (_sprint != null)
            {
                _sprint.started += CheckPartialDodgeRelease;
                _sprint.performed += BeginDodgePress;
                _sprint.canceled += ReleaseDodgePress;
            }
        }

        private void BeginDodgePress(InputAction.CallbackContext context)
        {
            if (context.control is not ButtonControl button || !button.isPressed || !TryGetDodgeOwner(out ActorRef owner)) { return; }
            // UI が閉じた後の解放でも回避しないよう、押した時点で予約から外す。
            if (BlockedByOverlay(context)) { return; }
            if (_choosingTeam) { CancelFieldOrderPress(); }
            _dodgeButton = button;
            _dodgePressOwner = owner;
            _dodgePressedAt = context.time;
        }

        private void CheckPartialDodgeRelease(InputAction.CallbackContext context)
        {
            // トリガーは解放閾値を下回ると started に戻り、完全に戻した時点で canceled が届く。
            if (!context.action.IsPressed() && context.action.WasReleasedThisFrame()) { ReleaseDodgePress(context); }
        }

        private void ReleaseDodgePress(InputAction.CallbackContext context)
        {
            ButtonControl button = _dodgeButton;
            ActorRef pressedOwner = _dodgePressOwner;
            _dodgeButton = null;
            _dodgePressOwner = default;
            if (button == null || !ReferenceEquals(context.control, button) || !button.device.added || button.isPressed
                || !IsDodgeTap(context.time - _dodgePressedAt) || !TryGetDodgeOwner(out ActorRef owner) || owner != pressedOwner) { return; }

            _trace?.Note(_dodgeRequest, "Discarded", "Superseded");
            _dodgeRequest = TraceInput("Dodge", context.time);
            _pendingDodgeDevice = button.device;
            _pendingDodgeOwner = owner;
            _bufferedDodgeSource = 0;
            Vector3 direction = CameraRelativeDirection(_moveInput, GameplayCamera);
            _pendingBackstep = direction == Vector3.zero;
            _pendingDodgeDirection = direction == Vector3.zero ? -_motor.Facing : direction;
        }

        internal static bool IsDodgeTap(double duration) => duration >= 0 && duration < k_DodgeTapSeconds;

        private bool IsSprintHeld()
        {
            // 押し込みを緩めた後も、回避と同じ入力アクションの解放閾値まで疾走を維持する。
            return _dodgeButton != null && _dodgeButton.device.added && _sprint?.IsPressed() == true
                && ReferenceEquals(_sprint.activeControl, _dodgeButton)
                && InputState.currentTime - _dodgePressedAt >= k_DodgeTapSeconds
                && TryGetDodgeOwner(out ActorRef owner) && owner == _dodgePressOwner;
        }

        private bool TryGetDodgeOwner(out ActorRef owner)
        {
            owner = default;
            if (!isActiveAndEnabled || !_playerInput.isActiveAndEnabled || _sprint == null || !_sprint.enabled
                || _playerInput.currentActionMap != _gameplayMap || _actor == null || !_actor.isActiveAndEnabled
                || !_actor.IsAlive || !_motor.isActiveAndEnabled || !_actor.Body.enabled) { return false; }

            owner = _actor.Actor;
            return owner.IsValid;
        }

        private void TryStartDodge(GameActionRuntime runtime)
        {
            ActorRef requestedOwner = _pendingDodgeOwner;
            InputDevice device = _pendingDodgeDevice;
            Vector3 direction = _pendingDodgeDirection;
            long buffered = _bufferedDodgeSource;
            long request = _dodgeRequest;
            _dodgeRequest = 0;
            _bufferedDodgeSource = 0;
            _pendingDodgeOwner = default;
            _pendingDodgeDevice = null;
            if (!requestedOwner.IsValid || device == null || !device.added || runtime == null || !_motor.IsGrounded
                || !TryGetDodgeOwner(out ActorRef owner) || owner != requestedOwner)
            {
                _trace?.Note(request, "Rejected", "Unavailable");
                return;
            }

            Vector2 planar = new Vector2(direction.x, direction.z);
            int revision = _dodgeInputRevision;
            long attack = _inputAttackExecution == runtime.Execution ? _inputAttackInstance : 0;
            // 入力した一振りだけを待つ。怯み・別行動・操作の切替後に予約を持ち越さない。
            bool attacking = runtime.Execution.TryGetInstance(attack, out ActionExecution action)
                && action.ownerRef == owner;
            if (buffered != 0 && (!attacking || attack != buffered || Time.fixedTimeAsDouble > _bufferedDodgeDeadline))
            {
                _trace?.Note(request, "Discarded", !attacking || attack != buffered ? "SourceLost" : "Expired");
                return;
            }
            if (attacking && action.phase == AnimationPhase.Active && !action.canCancel)
            {
                float remaining = action.definition.activeDuration - action.phaseElapsed;
                float window = runtime.RecoveryDodgeWindow(action);
                if (window > 0f && remaining <= window && !GameManager.Data.GetStatusEffects(owner.Hash).BlocksActions)
                {
                    if (buffered == 0)
                    {
                        _bufferedDodgeDeadline = Time.fixedTimeAsDouble + remaining + Time.fixedDeltaTime;
                        _trace?.Note(request, "Buffered", "Recovery", _bufferedDodgeDeadline);
                    }
                    _dodgeRequest = request;
                    _bufferedDodgeSource = attack;
                    _pendingDodgeOwner = owner;
                    _pendingDodgeDevice = device;
                    return;
                }
            }
            if (planar.sqrMagnitude <= 0.0001f)
            {
                _trace?.Note(request, "Rejected", "NoDirection");
                return;
            }
            _trace?.Attempt(request);
            bool started = runtime.TryPlayerDodge3D(owner, planar, attack, out long instance);
            _trace?.EndAttempt();
            if (!started) { return; }
            if (revision != _dodgeInputRevision || !TryGetDodgeOwner(out ActorRef acceptedOwner) || acceptedOwner != owner)
            {
                runtime.CancelDodge3D(owner, instance);
                return;
            }

            _backstep = _pendingBackstep;
            _activeDodgeOwner = owner;
            _activeDodgeInstance = instance;
            ClearStance();
            ResetAttackCombo();
            ClearPendingAttack();
            CancelMultiLock();
            if (_aimingFire.Requester.IsValid) { ClearPendingCooperation(); }
        }

        private bool TryGetDodgeMovement(GameActionRuntime runtime, out Vector3 velocity)
        {
            velocity = default;
            if (_activeDodgeInstance == 0) { return false; }
            if (runtime != null && TryGetDodgeOwner(out ActorRef owner) && owner == _activeDodgeOwner
                && runtime.TryGetDodge3DMovement(owner, _activeDodgeInstance, out velocity)) { return true; }

            CancelActiveDodge();
            return false;
        }

        private void ClearDodgeInput()
        {
            _trace?.Note(_dodgeRequest, "Discarded", "InputCleared");
            _dodgeRequest = 0;
            _dodgeInputRevision++;
            _bufferedDodgeSource = 0;
            _dodgeButton = null;
            _dodgePressOwner = default;
            _pendingDodgeDevice = null;
            _pendingDodgeOwner = default;
            CancelActiveDodge();
        }

        private void CancelActiveDodge()
        {
            long instance = _activeDodgeInstance;
            ActorRef owner = _activeDodgeOwner;
            _activeDodgeInstance = 0;
            _activeDodgeOwner = default;
            if (instance != 0) { GameManager.Actions?.CancelDodge3D(owner, instance); }
        }
    }
}
