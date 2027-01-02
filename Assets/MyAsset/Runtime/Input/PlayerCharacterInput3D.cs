using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerInput), typeof(CharacterMotor3D))]
    public sealed partial class PlayerCharacterInput3D : MonoBehaviour
    {
        [SerializeField] private AttackInfo attack3D;
        [SerializeField, Tooltip("装備変更のない検証シーンで騎士が持つ固定武器。")]
        private EquipmentDefinition fixedWeapon3D;

        private PlayerInput _playerInput;
        private CharacterMotor3D _motor;
        private CharacterActor3D _actor;
        private PlayerCombatLoadout3D _combatLoadout;
        private InputActionAsset _actions;
        private InputActionMap _gameplayMap;
        private InputAction _move;
        private InputAction _jump;
        private InputAction _guard;
        private InputAction _attack;
        private InputAction _gripSwitch;
        private ActorRef _heldGripOwner;
        private ActorRef _pendingGripSwitchOwner;
        private bool _switchWeaponSlot;
        private InputAction _heavyAttack;
        private InputAction _weaponSkill;
        private InputAction _modifier;
        private bool _pendingRequiresGuard;
        private InputAction _pendingAttackAction;
        private AttackInfo _pendingAttack;
        private ActorRef _pendingAttackOwner;
        private ButtonControl _pendingAttackButton;
        private bool _pendingAttackReleased;
        private (ButtonControl Button, bool Released) _pendingHeavyFollow;
        private GameActionRuntime _chargeRuntime;
        private InputAction _chargeAction;
        private ButtonControl _chargeButton;
        private ActorRef _chargeOwner;
        private long _chargeInstance;
        private bool _chargeReleasePending;
        private Vector2 _moveInput;
        private Vector2 _fallDirection;
        private double _resumeMovement;
        private const float k_WindupMinStick = .3f;
        private ActionExecutionSystem _inputAttackExecution;
        private long _inputAttackInstance;
        private long _windupInstance;
        private bool _canTurnWindup;
        private bool _jumpPending;
        private ActorRef _jumpOwner;
        private ActorRef _heldGuardOwner;
        private ActorRef _guardingOwner;

        private readonly List<Func<Vector2, bool>> _gameplayClickBlockers = new List<Func<Vector2, bool>>();

        internal void RegisterGameplayClickBlocker(Func<Vector2, bool> blocker) => _gameplayClickBlockers.Add(blocker);
        internal void UnregisterGameplayClickBlocker(Func<Vector2, bool> blocker) => _gameplayClickBlockers.Remove(blocker);

        private readonly List<Func<bool>> _submitBlockers = new();
        internal void RegisterSubmitBlocker(Func<bool> blocker) => _submitBlockers.Add(blocker);
        internal void UnregisterSubmitBlocker(Func<bool> blocker) => _submitBlockers.Remove(blocker);

        private bool IsGameplayClickBlocked(Vector2 position)
        {
            foreach (var blocker in _gameplayClickBlockers)
            {
                if (blocker(position)) { return true; }
            }
            return false;
        }

        internal Vector2 ReadCameraLook(out bool captureMouse) => ReadCameraLook(out captureMouse, out _);

        internal Vector2 ReadCameraLook(out bool captureMouse, out ActorRef focus)
            => ReadCameraLook(out captureMouse, out focus, out _);

        internal Vector2 ReadCameraLook(out bool captureMouse, out ActorRef focus, out bool canRotate)
        {
            focus = default;
            captureMouse = false;
            canRotate = false;
            if (!isActiveAndEnabled || _look == null || !_look.enabled || _playerInput.currentActionMap != _gameplayMap
                || !_playerInput.inputIsActive || _actor == null || !_actor.IsAlive || Time.timeScale == 0f
                || _fieldOrderIssuer.IsValid) { return Vector2.zero; }

            foreach (InputDevice device in _playerInput.devices)
            {
                if (device is not Keyboard keyboard) { continue; }
                if (keyboard.leftAltKey.isPressed) { return Vector2.zero; }
                captureMouse = true;
            }
            canRotate = true;
            Vector2 look = _look.ReadValue<Vector2>();
            if (IsAiming && look.sqrMagnitude > .0001f) { _manualAim = true; }
            focus = IsAiming && _manualAim ? default : CameraLockTarget;
            if (focus.IsValid) { return Vector2.zero; }
            // ポインターはフレーム内の移動量、スティックは倒している間の角速度として扱う。
            return _look.activeControl?.device is Pointer
                ? look * .11f
                : Vector2.Scale(look, new Vector2(180f, 120f)) * Time.deltaTime;
        }

        private void Awake()
        {
            _playerInput = GetComponent<PlayerInput>();
            _motor = GetComponent<CharacterMotor3D>();
            _actor = GetComponent<CharacterActor3D>();
            _itemUse = GetComponent<PlayerItemUse3D>();
        }

        internal void BindCombatLoadout(PlayerCombatLoadout3D loadout)
        {
            if (ReferenceEquals(_combatLoadout, loadout)) { return; }
            _combatLoadout = loadout;
            ClearPendingCooperation();
        }

        private void OnEnable()
        {
            if (_actor != null)
            {
                _actor.PlayerControls = this;
                BindCombatLoadout(_actor.CombatLoadout);
            }
            BindActions(_playerInput.actions);
            InputSystem.onActionChange += OnActionChange;
        }

        private void OnDisable()
        {
            if (_actor != null && _actor.PlayerControls == this) { _actor.PlayerControls = null; }
            InputSystem.onActionChange -= OnActionChange;
            BindActions(null);
            StopInputTrace();
            if (_motor != null)
            {
                if (_motor.Ladder != null) { _motor.Ladder.Cancel(); }
                _motor.CancelAerialAttack();
                _motor.FinishPlayerJump();
            }
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused) { return; }
            ClearInput();
        }

        private void BindActions(InputActionAsset actions)
        {
            if (_gripSwitch != null)
            {
                _gripSwitch.started -= BeginGripSwitch;
                _gripSwitch.performed -= QueueGripSwitch;
            }
            if (_move != null)
            {
                _move.performed -= CaptureMove;
                _move.canceled -= CancelMove;
            }
            if (_jump != null) { _jump.performed -= QueueJump; }
            if (_guard != null)
            {
                _guard.started -= CheckPartialRelease;
                _guard.performed -= BeginGuard;
                _guard.canceled -= CancelGuard;
            }
            UnbindAttackAction(_attack);
            UnbindAttackAction(_heavyAttack);
            UnbindAttackAction(_weaponSkill);
            ClearInput();
            ExpeditionKeyBindings.ApplySaved(actions);
            _actions = actions;
            _gameplayMap = _actions != null ? _actions.FindActionMap("Player") : null;
            _move = _gameplayMap?.FindAction("Move");
            _jump = _gameplayMap?.FindAction("Jump");
            _guard = _gameplayMap?.FindAction("Guard");
            _attack = _gameplayMap?.FindAction("Attack");
            _heavyAttack = _gameplayMap?.FindAction("HeavyAttack");
            _modifier = _gameplayMap?.FindAction("CombatModifier");
            _weaponSkill = _gameplayMap?.FindAction("WeaponSkill");
            _gripSwitch = _gameplayMap?.FindAction("GripSwitch");
            if (_gripSwitch != null)
            {
                _gripSwitch.started += BeginGripSwitch;
                _gripSwitch.performed += QueueGripSwitch;
            }
            BindCameraLock(_gameplayMap);
            BindMultiLockLook(_gameplayMap?.FindAction("Look"));
            BindFieldOrder(_gameplayMap?.FindAction("FieldOrder"));
            BindInteraction(_gameplayMap?.FindAction("Interact"));
            BindCooperation(_gameplayMap?.FindAction("Cooperation"));
            BindItemAction(ref _cooperationNext, _gameplayMap?.FindAction("CooperationNext"), CycleCooperation);
            BindItems(_gameplayMap);
            BindDodge(_gameplayMap?.FindAction("Sprint"));
            if (_move != null)
            {
                _move.performed += CaptureMove;
                _move.canceled += CancelMove;
            }
            if (_jump != null) { _jump.performed += QueueJump; }
            if (_guard != null)
            {
                _guard.started += CheckPartialRelease;
                _guard.performed += BeginGuard;
                _guard.canceled += CancelGuard;
            }
            BindAttackAction(_attack);
            BindAttackAction(_heavyAttack);
            BindAttackAction(_weaponSkill);
        }

        private void BindAttackAction(InputAction action)
        {
            if (action == null) { return; }
            action.started += CheckPartialRelease;
            action.performed += QueueAttack;
            action.canceled += ReleaseAttack;
        }

        private void UnbindAttackAction(InputAction action)
        {
            if (action == null) { return; }
            action.started -= CheckPartialRelease;
            action.performed -= QueueAttack;
            action.canceled -= ReleaseAttack;
        }

        private void CheckPartialRelease(InputAction.CallbackContext context)
        {
            // アナログ入力は解放閾値を下回っても、ゼロに戻るまでは canceled ではなく started に戻る。
            if (context.action.IsPressed() || !context.action.WasReleasedThisFrame()) { return; }
            if (context.action == _guard) { CancelGuard(context); }
            else { ReleaseAttack(context); }
        }

        private void ReleaseAttack(InputAction.CallbackContext context)
        {
            if (ReferenceEquals(context.control, _sweepButton)) { ReleaseSweep(); }
            if (ReferenceEquals(context.control, _pendingHeavyFollow.Button)) { _pendingHeavyFollow.Released = true; }
            if (ReferenceEquals(context.control, _followButton)) { _followReleased = true; }
            if (ReleaseStance(context)) { return; }
            ReleaseMultiLock(context);
            if (_pendingAttackAction != null && ReferenceEquals(context.control, _pendingAttackButton))
            {
                _pendingAttackReleased = true;
            }
            if (_chargeAction != null && ReferenceEquals(context.control, _chargeButton))
            {
                _chargeReleasePending = true;
            }
        }

        private void CaptureMove(InputAction.CallbackContext context)
        {
            if (ReadTeamArrows(context)) { return; }
            // Read the composite while the Input System is processing its input update.
            Vector2 move = context.ReadValue<Vector2>();
            if (Vector2.Dot(move.normalized, _fallDirection) > .9f) { return; }
            _fallDirection = default;
            _moveInput = move;
        }

        private void CancelMove(InputAction.CallbackContext context)
        {
            _fallDirection = default;
            _moveInput = Vector2.zero;
        }

        private void QueueJump(InputAction.CallbackContext context)
        {
            if (_playerInput.currentActionMap != context.action.actionMap
                || (_actor != null && (!_actor.isActiveAndEnabled || !_actor.IsAlive))) { return; }
            if (_motor.Ladder != null) { _motor.Ladder.Cancel(); return; }
            if (_actor == null || !IsSprintHeld() || !_motor.HasRunUp(_actor.Actor)) { return; }
            _jumpPending = true;
            _jumpOwner = _actor != null ? _actor.Actor : default;
        }

        private void BeginGuard(InputAction.CallbackContext context)
        {
            if (IsModified(context)) { QueueAttack(context); return; }
            if (_playerInput.currentActionMap != context.action.actionMap
                || _actor == null || !_actor.isActiveAndEnabled || !_actor.IsAlive) { return; }
            _heldGuardOwner = _actor.Actor;
        }

        private void CancelGuard(InputAction.CallbackContext context)
        {
            ReleaseAttack(context);
            ClearGuardInput(released: context.control is ButtonControl button && button.device.added && !AboveReleaseThreshold(button));
        }

        private void ClearGuardInput(bool released = false)
        {
            _heldGuardOwner = default;
            if (_pendingRequiresGuard && !released) { ClearPendingAttack(); }
            if (_multiLockRequiresGuard) { CancelMultiLock(); }
            StopGuarding();
        }

        private void ApplyGuardInput(GameActionRuntime runtime)
        {
            ActorRef owner = _heldGuardOwner;
            if (!owner.IsValid) { return; }
            // トリガーはゼロまで戻さずに解放すると canceled が届かない。
            if (runtime == null || _guard == null || !_guard.enabled
                || _playerInput.currentActionMap != _gameplayMap
                || _actor == null || !_actor.IsAlive || _actor.Actor != owner)
            {
                ClearGuardInput();
                return;
            }
            if (!_guard.IsPressed())
            {
                ClearGuardInput(released: true);
                return;
            }
            if (GameManager.Data.GetStatusEffects(owner.Hash).BlocksActions)
            {
                StopGuarding();
                return;
            }

            if (runtime.TrySetGuarding(owner.Hash, true, out _))
            {
                _guardingOwner = owner;
                if (_heldGuardOwner != owner || _actor == null || !_actor.IsAlive || _actor.Actor != owner)
                {
                    StopGuarding();
                }
            }
        }

        private void StopGuarding()
        {
            ActorRef owner = _guardingOwner;
            _guardingOwner = default;
            if (owner.IsValid && GameManager.Actors != null && GameManager.Actors.IsCurrent(owner))
            {
                GameManager.Actions?.TrySetGuarding(owner.Hash, false, out _);
            }
        }

        private bool BlockedByOverlay(InputAction.CallbackContext context)
        {
            if (context.control.device is Mouse mouse && ReferenceEquals(context.control, mouse.leftButton)
                && IsGameplayClickBlocked(mouse.position.ReadValue())) { return true; }
            foreach (Func<bool> blocker in _submitBlockers)
            {
                if (!blocker()) { continue; }
                // UI と騎士で割り当てが異なるため、決定を受け取る側の入力を調べる。
                InputAction submit = EventSystem.current?.currentInputModule is InputSystemUIInputModule module
                    ? module.submit?.action : _actions?.FindAction("UI/Submit");
                return submit != null && submit.GetBindingIndexForControl(context.control) >= 0;
            }
            return false;
        }

        private static bool AboveReleaseThreshold(ButtonControl button) =>
            button.ReadValue() > button.pressPointOrDefault * InputSystem.settings.buttonReleaseThreshold;

        private bool IsGuardPressedWith(InputDevice device)
        {
            if (_guard == null || !_guard.enabled || _actor == null || (_stanceButton != null && _stanceButton.device == device)) { return false; }
            // ガードの通知前に同時解放を判定できるよう、保持中も今回の入力値を確認する。
            if (_heldGuardOwner == _actor.Actor && _guard.IsPressed() && _guard.activeControl is ButtonControl held
                && AboveReleaseThreshold(held))
            {
                return true;
            }
            // 同じ状態イベントで弱攻撃やベルト操作が先に通知されても、今回のガードの押下・解放を使う。
            return !ModifierHeld(device) && PressedWith(_guard, device) != null;
        }

        private static ButtonControl PressedWith(InputAction action, InputDevice device)
        {
            if (action?.enabled != true) { return null; }
            foreach (InputControl control in action.controls)
            {
                if (control is ButtonControl button && button.device == device
                    && button.isPressed && button.wasPressedThisFrame) { return button; }
            }
            return null;
        }

        private void QueueAttack(InputAction.CallbackContext context)
        {
            if (_playerInput.currentActionMap != context.action.actionMap
                || _actor == null || !_actor.isActiveAndEnabled || !_actor.IsAlive) { return; }
            if (BlockedByOverlay(context)) { return; }
            ActorRef owner = _actor.Actor;
            InputAction action = context.action;
            if (IsModified(context)) { action = action == _guard ? _weaponSkill : _heavyAttack; }
            if (action == null || !action.enabled || TryStanceBranch(action, owner, context)) { return; }
            bool hasLoadout = _combatLoadout != null && _combatLoadout.isActiveAndEnabled;
            if ((action == _attack || action == _heavyAttack)
                && TryBufferTechniqueInput(owner, action == _attack
                    ? ActionSignalKind.LightAttackInput : ActionSignalKind.HeavyAttackInput, context.control as ButtonControl)) { return; }
            long request = action == _attack ? TraceInput("Attack", context.time) : 0;
            bool requiresGuard = false;
            AttackInfo definition;
            if (action == _weaponSkill)
            {
                definition = ResolveTechnique(owner);
                if (hasLoadout && BeginStance(owner, definition, context.control as ButtonControl, context.time)) { return; }
            }
            else if (action == _heavyAttack)
            {
                if (BufferHeavy(owner, context.control as ButtonControl)) { return; }
                definition = ResolveHeavy();
            }
            else
            {
                definition = hasLoadout && IsGuardPressedWith(context.control.device)
                    ? _combatLoadout.ResolveGuardAttack() : null;
                requiresGuard = definition != null;
                if (!requiresGuard)
                {
                    if (TryBufferLightAttack(owner, request)) { return; }
                    definition = hasLoadout ? _combatLoadout.ResolveWeaponAttack() : attack3D;
                }
            }
            if (definition == null || _actor.Actor != owner || !action.enabled
                || _playerInput.currentActionMap != action.actionMap)
            {
                _trace?.Note(request, "Rejected", "Unavailable");
                return;
            }
            // 受理された別行動の Started で連撃を切る。拒否された操作では次段の予約を失わない。
            if (MultiLockTargeting3D.GetRange(definition) > 0f
                || (CanAimShot(definition) && definition.chargeTimeMin <= 0f && GameplayCamera != null))
            {
                _trace?.Note(request, "Transferred", "Aim");
                BeginMultiLock(context, action, definition, requiresGuard);
                return;
            }
            _pendingHeavyFollow = default;
            _trace?.Note(_attackRequest, "Discarded", "Superseded");
            _attackRequest = request;
            _trace?.Note(request, "Queued", "FixedUpdate");
            _pendingAttackAction = action;
            _pendingRequiresGuard = requiresGuard;
            _pendingAttackButton = context.control as ButtonControl;
            _pendingAttackReleased = false;
            _pendingAttack = definition;
            _pendingAttackOwner = owner;
        }

        private AttackInfo ResolveTechnique(ActorRef owner)
        {
            if (_combatLoadout == null)
            {
                return PlayerCombatLoadout3D.ResolveWeaponTechnique(fixedWeapon3D, null, GripMode.OneHanded);
            }
            return _combatLoadout.isActiveAndEnabled ? _combatLoadout.ResolveTechnique(owner) : null;
        }

        private AttackInfo ResolveHeavy()
        {
            if (_combatLoadout != null)
            {
                return _combatLoadout.isActiveAndEnabled ? _combatLoadout.ResolveWeaponActions().heavy : null;
            }
            return fixedWeapon3D != null ? fixedWeapon3D.ResolveWeaponActions(null).heavy : null;
        }

        private void BeginGripSwitch(InputAction.CallbackContext context)
        {
            _heldGripOwner = _playerInput.currentActionMap == context.action.actionMap && _actor != null && _actor.IsAlive
                ? _actor.Actor : default;
        }

        private void QueueGripSwitch(InputAction.CallbackContext context)
        {
            _pendingGripSwitchOwner = _heldGripOwner;
            _heldGripOwner = default;
            _switchWeaponSlot = context.duration >= .35;
        }

        private void ConsumeGripSwitch()
        {
            ActorRef owner = _pendingGripSwitchOwner;
            _pendingGripSwitchOwner = default;
            if (owner.IsValid && _actor != null && _actor.IsAlive && _actor.Actor == owner
                && _gripSwitch?.enabled == true && _playerInput.currentActionMap == _gameplayMap)
            {
                if (_combatLoadout == null) { return; }
                if (_switchWeaponSlot)
                {
                    _combatLoadout.TrySelectWeaponSlot((_combatLoadout.ActiveWeaponSlot + 1) % _combatLoadout.WeaponSlotCount);
                }
                else { _combatLoadout.TrySwitchGrip(owner); }
            }
        }

        private void DiscardWeaponRequests(string reason)
        {
            _trace?.Note(_attackRequest, "Discarded", reason);
            _trace?.Note(_comboRequest, "Discarded", reason);
            _attackRequest = _comboRequest = 0;
        }

        internal void ClearPendingWeaponInput()
        {
            DiscardWeaponRequests("EquipmentChanged");
            _heldGripOwner = _pendingGripSwitchOwner = default;
            if (_pendingAttackAction == _attack || _pendingAttackAction == _heavyAttack || _pendingAttackAction == _weaponSkill) { ClearPendingAttack(); }
            if (_multiLockAction == _attack || _multiLockAction == _heavyAttack) { CancelMultiLock(); }
            ResetAttackCombo();
            ResetTechniqueInput();
            ClearStance();
        }

        internal void ClearLoadoutCombatInput(string reason = "EquipmentChanged")
        {
            DiscardWeaponRequests(reason);
            _heldGripOwner = _pendingGripSwitchOwner = default;
            ClearPendingAttack();
            ResetAttackCombo();
            ResetTechniqueInput();
            ClearStance();
            CancelChargingInput();
            CancelMultiLock();
        }

        private void OnActionChange(object changed, InputActionChange change)
        {
            if (change == InputActionChange.ActionMapDisabled && ReferenceEquals(changed, _gameplayMap))
            {
                ClearInput();
            }
            else if (change == InputActionChange.ActionDisabled)
            {
                if (ReferenceEquals(changed, _attack) || ReferenceEquals(changed, _heavyAttack)) { ResetAttackCombo(); }
                if (ReferenceEquals(changed, _attack) || ReferenceEquals(changed, _heavyAttack)
                    || ReferenceEquals(changed, _weaponSkill)) { ResetTechniqueInput(); }
                if (ReferenceEquals(changed, _weaponSkill) || ReferenceEquals(changed, _guard)) { ClearStance(); }
                if (ReferenceEquals(changed, _jump)) { ClearJump(); }
                if (ReferenceEquals(changed, _guard)) { ClearGuardInput(); }
                if (ReferenceEquals(changed, _lockOn)) { ClearCameraLock(); }
                if (ReferenceEquals(changed, _gripSwitch)) { _heldGripOwner = _pendingGripSwitchOwner = default; }
                if (ReferenceEquals(changed, _sprint)) { ClearDodgeInput(); }
                if (ReferenceEquals(changed, _fieldOrderAction)) { CancelFieldOrderPress(); }
                if (ReferenceEquals(changed, _interactAction)) { ClearInteraction(); }
                if (ReferenceEquals(changed, _cooperationAction)) { ClearPendingCooperation(); }
                if (ReferenceEquals(changed, _pendingAttackAction)) { ClearPendingAttack(); }
                if (ReferenceEquals(changed, _chargeAction)) { CancelChargingInput(); }
                if (ReferenceEquals(changed, _multiLockAction) || ReferenceEquals(changed, _multiLockInput))
                {
                    CancelMultiLock();
                }
                CancelItemInputIfDisabled(changed);
            }
        }

        internal void RegroupAfterTraversal(bool fell = false)
        {
            ClearInput();
            // 落水した方向を押し続けても同じ縁を踏み越えない。離すか方向を変えると再開する。
            if (fell && _move != null && _move.enabled) { _fallDirection = _move.ReadValue<Vector2>().normalized; }
            _resumeMovement = fell ? 0d : Time.fixedTimeAsDouble + .2d;
            if (explorationOrders != null) { explorationOrders.RequestRegroup(_actor); }
        }

        private void ClearInput()
        {
            _fallDirection = default;
            _moveInput = Vector2.zero;
            _canTurnWindup = false;
            ClearCameraLock();
            ClearLoadoutCombatInput("InputCleared");
            ClearJump();
            ClearGuardInput();
            ClearDodgeInput();
            CancelFieldOrderPress();
            ClearInteraction();
            ClearPendingCooperation();
            _pendingItemInputs.Clear();
        }

        private void ClearPendingAttack()
        {
            _trace?.Note(_attackRequest, "Discarded", "InputCleared");
            _attackRequest = 0;
            _pendingHeavyFollow = default;
            _pendingAttackAction = null;
            _pendingRequiresGuard = false;
            _pendingAttackButton = null;
            _pendingAttackReleased = false;
            _pendingAttack = null;
            _pendingAttackOwner = default;
        }

        private void ResolveReleasedGuardAttack()
        {
            // 即時のガード攻撃だけ、開始前に盾を下ろしたら同時解除と同じ通常弱に戻す。
            if (!_pendingRequiresGuard || _heldGuardOwner.IsValid) { return; }
            if (_combatLoadout == null || _actor == null || _actor.Actor != _pendingAttackOwner
                || _pendingAttackButton?.device.added != true || _pendingAttack != _combatLoadout.ResolveGuardAttack())
            {
                ClearPendingAttack();
                return;
            }
            AttackInfo light = _combatLoadout.ResolveWeaponAttack();
            if (!_pendingRequiresGuard || light == null || MultiLockTargeting3D.GetRange(light) > 0f
                || TryBufferLightAttack(_pendingAttackOwner))
            {
                ClearPendingAttack();
                return;
            }
            _pendingAttack = light;
            _pendingRequiresGuard = false;
        }

        private bool MatchesGuardAction(ActorRef actor, InputAction action, AttackInfo attack)
            => _heldGuardOwner == actor && _guardingOwner == actor && _combatLoadout != null
                && GameManager.Data.GetDefenseState(actor.Hash).isGuarding
                && action == _attack && attack == _combatLoadout.ResolveGuardAttack();

        private AttackEquipmentSource? TechniqueHand(InputAction action, AttackInfo attack)
        {
            if (action != _weaponSkill) { return null; }
            return attack.equipmentSource == AttackEquipmentSource.Shield
                ? AttackEquipmentSource.Shield : AttackEquipmentSource.Weapon;
        }

        private void BeginQueuedAttack(GameActionRuntime runtime, AttackInfo attack, InputAction action,
            ButtonControl button, bool released, bool requiresGuard, bool followUp = false, bool stanceBranch = false,
            (ButtonControl Button, bool Released) heavyFollow = default)
        {
            // 予約後に装備・コア・持ち方が変わった場合、別の技や古い技を発動させない。
            if (!stanceBranch && action == _weaponSkill && ResolveTechnique(_actor.Actor) != attack) { return; }
            if (!followUp && action == _heavyAttack && ResolveHeavy() != attack) { return; }
            ActionVariant airborne = requiresGuard ? ActionVariant.Default
                : action == _heavyAttack ? ActionVariant.Diving
                : action == _attack ? ActionVariant.Aerial : ActionVariant.Default;
            // 同じ跳躍中に初段を繰り返して滞空を延長できない。連撃の次段は ContinueAttackCombo が受け付ける。
            if (airborne == ActionVariant.Aerial && attack.attack3D.shape == AttackShape3D.Melee
                && _motor.HasUsedAerialLight(_actor.Actor)) { return; }
            bool isLightOpener = action == _attack && !requiresGuard;
            AttackEquipmentSource? techniqueHand = TechniqueHand(action, attack);
            if (!runtime.ExecutePlayerAttack3D(_actor, attack, button != null, out long instance, airborne, isLightOpener, techniqueHand)
                || !runtime.Execution.TryGetInstance(instance, out ActionExecution execution)) { return; }
            TrackInputAttack(runtime, instance);
            if (action == _weaponSkill)
            {
                _techniqueExecution = runtime.Execution;
                _techniqueInstance = instance;
            }
            if (!requiresGuard && action == _attack && _combatLoadout != null && !execution.holdForCharge)
            {
                StartLightCombo(runtime, attack, execution);
            }
            if (!followUp && action == _heavyAttack && _combatLoadout != null && _motor.IsGrounded
                && attack.attack3D.shape == AttackShape3D.Melee)
            {
                StartHeavyCombo(runtime, attack, execution, heavyFollow);
            }
            if (!execution.holdForCharge) { return; }
            _chargeRuntime = runtime;
            _chargeAction = action;
            _chargeButton = button;
            _chargeOwner = execution.ownerRef;
            _chargeInstance = instance;
            if (CanAimShot(attack)) { _chargeAim = attack; BeginCameraAim(); }
            _chargeReleasePending = released;
            UpdateChargingInput(runtime);
        }

        private void UpdateChargingInput(GameActionRuntime runtime)
        {
            if (_chargeInstance == 0) { return; }
            if (!ReferenceEquals(runtime, _chargeRuntime) || _actor == null || _actor.Actor != _chargeOwner
                || _chargeAction == null || !_chargeAction.enabled || _playerInput.currentActionMap != _gameplayMap
                || !_chargeButton.device.added || GameManager.Data.GetFlags(_chargeOwner.Hash).IsVanished
                || GameManager.Data.GetStatusEffects(_chargeOwner.Hash).BlocksActions)
            {
                CancelChargingInput();
                return;
            }
            if (!runtime.Execution.TryGetInstance(_chargeInstance, out ActionExecution execution)
                || execution.ownerRef != _chargeOwner || execution.released)
            {
                ClearChargingInput();
            }
            else if (_chargeReleasePending)
            {
                long instance = _chargeInstance;
                ActorRef owner = _chargeOwner;
                if (_chargeAim != null && GameplayCamera != null)
                {
                    if (!TryAimPoint(out Vector3 point, out _)) { CancelChargingInput(); return; }
                    runtime.AimCharge(instance, point);
                }
                ClearChargingInput();
                runtime.Execution.ReleaseAuthoredCharge(instance, owner);
            }
        }

        private void CancelChargingInput()
        {
            GameActionRuntime runtime = _chargeRuntime;
            long instance = _chargeInstance;
            ActorRef owner = _chargeOwner;
            ClearChargingInput();
            if (runtime != null && ReferenceEquals(runtime, GameManager.Actions)
                && runtime.Execution.TryGetInstance(instance, out ActionExecution execution) && execution.ownerRef == owner
                && !execution.released)
            {
                runtime.Execution.Cancel(instance, force: true);
            }
        }

        private void ClearChargingInput()
        {
            _chargeAim = null;
            _chargeRuntime = null;
            _chargeAction = null;
            _chargeButton = null;
            _chargeOwner = default;
            _chargeInstance = 0;
            _chargeReleasePending = false;
        }

        private void ClearJump()
        {
            _jumpPending = false;
            _jumpOwner = default;
        }

        private void FixedUpdate()
        {
            if (_trace != null && (_actor == null || !_trace.Tick(_actor.Actor))) StopInputTrace();
            InputActionAsset actions = _playerInput.actions;
            if (_actions != actions) { BindActions(actions); }
            if (!_motor.isActiveAndEnabled || (_actor != null && (!_actor.isActiveAndEnabled || !_actor.IsAlive)))
            {
                ClearJump();
                ClearCameraLock();
                ClearLoadoutCombatInput("InputCleared");
                ClearGuardInput();
                ClearDodgeInput();
                CancelFieldOrderPress();
                ClearInteraction();
                ClearPendingCooperation();
                _pendingItemInputs.Clear();
                return;
            }

            if (_motor.Ladder != null)
            {
                if (_playerInput.currentActionMap != _gameplayMap) { _motor.Ladder.Cancel(); }
                ClearInput();
                return;
            }

            if (ConsumeInteraction())
            {
                _heldGripOwner = _pendingGripSwitchOwner = default;
                return;
            }
            GameActionRuntime actionsRuntime = GameManager.Actions;
            long previousWindup = _windupInstance;
            UpdateCameraLock(actionsRuntime);
            TryStartDodge(actionsRuntime);
            UpdateStance(actionsRuntime);
            // 同時に離した溜め攻撃は転移先の位置と向きで判定する。
            if (_chargeInstance != 0 && _chargeReleasePending) { ConsumeCooperation(); }
            UpdateChargingInput(actionsRuntime);
            // ガードの自動再開で自然終了直後の連撃予約を取り消さない。
            ContinueAttackCombo(actionsRuntime);
            ApplyGuardInput(actionsRuntime);
            ResolveReleasedGuardAttack();
            if (_multiLockAction != null && !IsMultiLockInputActive()) { CancelMultiLock(); }
            if (HasAimRing) { UpdateCapture(Time.fixedDeltaTime); }
            if (_aimingFire.Requester.IsValid && (companion == null
                || !_aimingFire.IsCurrent(companion.Caster, _actor.Actor))) { ClearPendingCooperation(); }
            if (_pendingAttack != null || _multiLockReleasePending)
            {
                AttackInfo immediateAttack = _pendingAttack;
                InputAction immediateAction = _pendingAttackAction;
                ButtonControl immediateButton = _pendingAttackButton;
                bool immediateReleased = _pendingAttackReleased;
                (ButtonControl Button, bool Released) heavyFollow = _pendingHeavyFollow;
                ActorRef immediateOwner = _pendingAttackOwner;
                bool requiresGuard = _pendingRequiresGuard;
                long request = _attackRequest;
                _attackRequest = 0;
                ClearPendingAttack();
                _trace?.Attempt(request);
                if (actionsRuntime == null || _actor == null) { _trace?.EndAttempt(); }
                else
                {
                    ActorRef actor = _actor.Actor;
                    if (_multiLockReleasePending)
                    {
                        if ((!_multiLockRequiresGuard || MatchesGuardAction(actor, _multiLockAction, _multiLockDefinition))
                            && (_multiLockAction != _heavyAttack || ResolveHeavy() == _multiLockDefinition)
                            && (_multiLockAction != _weaponSkill || ResolveTechnique(actor) == _multiLockDefinition)
                            && actionsRuntime.ExecuteAimed3D(_actor, _multiLockDefinition, _confirmedAim,
                                _multiLockTargets, out long cast, TechniqueHand(_multiLockAction, _multiLockDefinition)))
                        {
                            TrackInputAttack(actionsRuntime, cast);
                            if (_multiLockAction == _weaponSkill)
                            {
                                _techniqueExecution = actionsRuntime.Execution;
                                _techniqueInstance = cast;
                            }
                        }
                    }
                    else if (actor == immediateOwner && (!requiresGuard || MatchesGuardAction(actor, immediateAction, immediateAttack)))
                    {
                        BeginQueuedAttack(actionsRuntime, immediateAttack, immediateAction, immediateButton, immediateReleased, requiresGuard,
                            heavyFollow: heavyFollow);
                    }
                    _trace?.EndAttempt();
                    if (_actor == null || !_actor.isActiveAndEnabled || !_actor.IsAlive || _actor.Actor != actor)
                    {
                        ClearInput();
                        return;
                    }
                }
                if (_multiLockReleasePending) { CancelMultiLock(); }
            }

            bool movementBlocked = _actor != null && actionsRuntime != null
                && actionsRuntime.IsMovementBlocked(_actor.Actor.Hash);
            float deltaTime = Time.fixedDeltaTime;
            Vector3 moveDirection = Vector3.zero;
            if (_move != null && _move.enabled && _playerInput.currentActionMap == _gameplayMap)
            {
                if (movementBlocked) { TurnAttackWindup(actionsRuntime, previousWindup); }
                else if (Time.fixedTimeAsDouble >= _resumeMovement)
                {
                    if (_resumeMovement > 0d)
                    {
                        _resumeMovement = 0d;
                        _moveInput = _move.ReadValue<Vector2>();
                    }
                    moveDirection = CameraRelativeDirection(_moveInput, GameplayCamera);
                }
            }

            if (_jumpPending && (_jump == null || !_jump.enabled || _playerInput.currentActionMap != _gameplayMap
                || (_actor != null && _actor.Actor != _jumpOwner)))
            {
                ClearJump();
            }

            bool jumpRequested = _jumpPending && !movementBlocked && _motor.HasRunUp(_jumpOwner)
                && Vector3.Dot(moveDirection, _motor.Velocity) > 0f;
            ClearJump();
            SimulatePlayerMovement(actionsRuntime, moveDirection, jumpRequested, deltaTime);
            ConsumeCooperation();
            ConsumeTacticPresetStep();
            ConsumeItemInput();
            ConsumeGripSwitch();
        }

        private void SimulatePlayerMovement(GameActionRuntime actionsRuntime, Vector3 moveDirection,
            bool jumpRequested, float deltaTime)
        {
            if (TryGetDodgeMovement(actionsRuntime, out Vector3 dodgeVelocity))
            {
                _motor.SimulateVelocityStep(dodgeVelocity, deltaTime, keepFacing: _backstep || _cameraTarget.IsValid);
            }
            else if (MoveSweep(actionsRuntime, deltaTime)) { return; }
            else if (_actor != null && actionsRuntime != null && _motor.IsGrounded
                && actionsRuntime.TryGetForwardAttackMotion3D(_actor.Actor, deltaTime, out Vector3 attackVelocity))
            {
                _motor.SimulateVelocityStep(attackVelocity, deltaTime, keepFacing: true);
            }
            else if (_actor != null)
            {
                bool sprint = IsSprintHeld();
                _motor.SimulatePlayerStep(moveDirection, jumpRequested, deltaTime, _actor, actionsRuntime,
                    sprint, keepFacing: _cameraTarget.IsValid);
                // 消耗後に押し続けても回復と疾走を1歩ずつ繰り返さない。
                if (sprint && _actor != null && _dodgePressOwner.IsValid && _actor.Actor == _dodgePressOwner
                    && GameManager.Data.GetResources(_dodgePressOwner.Hash).currentStamina <= 0f)
                {
                    _dodgePressOwner = default;
                }
            }
            else
            {
                _motor.Simulate(moveDirection, false, deltaTime);
            }
        }

        // 入力マップ変更後も回避キャンセルのために識別子は実行系と組で保持する。
        private void TrackInputAttack(GameActionRuntime runtime, long instance)
        {
            _inputAttackExecution = runtime.Execution;
            _inputAttackInstance = instance;
            _windupInstance = instance;
            _canTurnWindup = !_cameraTarget.IsValid && _motor.IsGrounded;
        }

        private void TurnAttackWindup(GameActionRuntime runtime, long previousWindup)
        {
            if (runtime.Execution != _inputAttackExecution) { return; }
            // 手動派生も一振りごとに旋回の可否を決める。前段の回避予約とは切り離す。
            if (_techniqueInstance != 0 && _windupInstance == _techniqueInstance
                && runtime.Execution.TryGetAttackInputFollowUp(_actor.Actor, _techniqueInstance, out ActionExecution follow))
            {
                _windupInstance = follow.instanceId;
                _canTurnWindup = _motor.IsGrounded && _techniqueInstance != _backstab;
            }
            if (_cameraTarget.IsValid) { _canTurnWindup = false; }
            // 移動キーで向きを決めるのは、踏み込みのある技を開始する固定更新だけ。
            InputDevice device = _move.activeControl?.device;
            bool isKeyboardStart = device is Keyboard && _windupInstance != previousWindup;
            if (!_canTurnWindup || !_motor.IsGrounded || !_motor.CanFaceDirection
                || (device is not Gamepad && !isKeyboardStart)
                || _moveInput.sqrMagnitude < k_WindupMinStick * k_WindupMinStick) { return; }

            // 最後の予備動作フレームでも背後を狙えるよう、途中の向きへ踏み込まない。
            Vector3 heading = CameraRelativeDirection(_moveInput, GameplayCamera).normalized;
            if (!runtime.TryTurnMeleeWindup3D(_actor.Actor, _windupInstance, heading, requireStep: isKeyboardStart)) { return; }
            _motor.FaceDirection(heading);
        }

        internal static Vector3 CameraRelativeDirection(Vector2 stick, Camera camera)
        {
            Vector2 input = InputConverter.NormalizeDirection(stick);
            if (input == Vector2.zero) { return Vector3.zero; }

            Vector3 right = camera != null ? Vector3.ProjectOnPlane(camera.transform.right, Vector3.up) : Vector3.right;
            right = right.sqrMagnitude > 0.0001f ? right.normalized : Vector3.right;
            Vector3 forward = Vector3.Cross(right, Vector3.up);
            return right * input.x + forward * input.y;
        }
    }
}
