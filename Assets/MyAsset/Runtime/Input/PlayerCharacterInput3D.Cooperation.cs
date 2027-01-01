using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        [SerializeField] private CompanionController3D companion;

        internal CompanionController3D Companion => companion;
        private InputAction _cooperationAction;
        private CooperationPress _pendingCooperation;
        private CooperationPress _aimingFire;
        private InputAction _cooperationNext;
        private int _pendingTacticPresetStep;
        private ActorRef _pendingTacticPresetOwner;
        private ulong _cooperationRevision;

        internal readonly struct CooperationPress
        {
            private readonly PlayerCharacterInput3D _input;
            internal readonly ActorRef Requester;
            internal readonly Vector3? Point;
            private readonly ActorRef _caster;
            private readonly ActorRef _lockedEnemy;
            private readonly ulong _inputRevision;
            private readonly ulong _lockRevision;
            private readonly bool _fromCamera;
            private readonly ulong? _settingsRevision;
            private readonly SaveManager _saves;
            private readonly ulong _loadRevision;

            internal CooperationPress(PlayerCharacterInput3D input, ActorRef requester, Vector3? point = null)
            {
                Point = point;
                _input = input;
                Requester = requester;
                _caster = input.companion.Caster;
                _inputRevision = input._cooperationRevision;
                _fromCamera = input._multiLockButton == null;
                _lockRevision = _fromCamera ? input._cameraLockRevision : input._multiLockRevision;
                _lockedEnemy = _fromCamera ? input.CameraLockTarget : input.FirstCooperationMark();
                var settings = GameManager.CombatLoadout;
                _settingsRevision = settings?.IsCooperationInitialized == true ? settings.CooperationSettingsRevision : null;
                _saves = GameManager.Saves;
                _loadRevision = _saves?.LoadRevision ?? 0;
            }

            // 入力を伴わない直接の支援要求も受け付ける。敵へのワープには別途、有効な押下時のマークが必要。
            internal bool IsCurrent(ActorRef caster, ActorRef recipient) => !Requester.IsValid ||
                (_input != null && caster == _caster && recipient == Requester && _inputRevision == _input._cooperationRevision
                && (!_settingsRevision.HasValue || _settingsRevision == GameManager.CombatLoadout?.CooperationSettingsRevision)
                && ReferenceEquals(_saves, GameManager.Saves) && _loadRevision == (_saves?.LoadRevision ?? 0)
                && _input.TryGetCooperationRequester(out ActorRef current) && current == Requester);

            internal bool TryGetLockedEnemy(out CharacterActor3D enemy)
            {
                enemy = null;
                if (_input == null || !_lockedEnemy.IsValid) { return false; }
                if (_fromCamera)
                {
                    return _lockRevision == _input._cameraLockRevision && _input.IsVisibleCameraTarget(_lockedEnemy)
                        && MultiLockTargeting3D.TryGetActor(_lockedEnemy, out enemy);
                }
                return _lockRevision == _input._multiLockRevision
                    && _input._multiLockButton != null && _input.IsMultiLockInputActive()
                    && _input._multiLockTargets.Contains(_lockedEnemy)
                    && _input._targeting3D.TryGetCandidate(_input._actor, _lockedEnemy, _input._multiLockDefinition, out _)
                    && MultiLockTargeting3D.TryGetActor(_lockedEnemy, out enemy);
            }
        }

        private ActorRef FirstCooperationMark()
        {
            if (_multiLockButton == null || !IsMultiLockInputActive()) { return default; }
            foreach (ActorRef mark in _multiLockTargets)
            {
                if (_targeting3D.TryGetCandidate(_actor, mark, _multiLockDefinition, out _)) { return mark; }
            }
            return default;
        }

        private void BindCooperation(InputAction action)
        {
            if (_cooperationAction != null)
            {
                _cooperationAction.performed -= QueueCooperation;
                _cooperationAction.canceled -= ConfirmFire;
            }
            _cooperationAction = action;
            if (_cooperationAction != null)
            {
                _cooperationAction.performed += QueueCooperation;
                _cooperationAction.canceled += ConfirmFire;
            }
        }

        internal CooperationPress CaptureCooperationPress(CompanionController3D caster) => companion == caster
            && TryGetCooperationRequester(out ActorRef requester) ? new CooperationPress(this, requester) : default;

        private void QueueCooperation(InputAction.CallbackContext context)
        {
            CooperationPress press = CaptureCooperationPress(companion);
            if (press.Requester.IsValid && companion.UsesFireAim)
            {
                if (IsAiming || GameplayCamera == null) { return; }
                _aimingFire = press;
                BeginCameraAim();
            }
            else { _pendingCooperation = press; }
        }

        private void ConfirmFire(InputAction.CallbackContext context)
        {
            CooperationPress press = _aimingFire;
            if (!press.Requester.IsValid) { return; }
            if (companion != null && press.IsCurrent(companion.Caster, press.Requester)
                && companion.UsesFireAim && TryAimPoint(out Vector3 point, out _))
            {
                _pendingCooperation = new CooperationPress(this, press.Requester, point);
            }
            _aimingFire = default;
        }

        private void CycleCooperation(InputAction.CallbackContext context)
        {
            if (_combatLoadout == null || !TryGetCooperationRequester(out _) || GameManager.Saves?.IsApplyingLoad == true) { return; }
            _combatLoadout.TryCycleCooperation();
        }

        internal void ClearPendingCooperation()
        {
            _pendingCooperation = default;
            _aimingFire = default;
            _cooperationRevision++;
            ClearPendingTacticPresetStep();
        }

        /// <summary>ガードを押している間の前後入力を、戦術プリセットの切り替えとして受け取る。</summary>
        private bool TryQueueTacticPresetStep(int step, InputDevice device)
        {
            // 仲間のいない場面では、ガード中も従来どおり消耗品ベルトを動かす。
            if (companion == null || !companion.isActiveAndEnabled || !IsGuardPressedWith(device)) { return false; }
            // 仲間がいれば、ガード中の前後入力は切り替えられないときも消耗品ベルトへ流さない。
            if (TryGetCooperationRequester(out ActorRef requester))
            {
                _pendingTacticPresetStep = step;
                _pendingTacticPresetOwner = requester;
            }
            return true;
        }

        private void ClearPendingTacticPresetStep()
        {
            _pendingTacticPresetStep = 0;
            _pendingTacticPresetOwner = default;
        }

        private void ConsumeTacticPresetStep()
        {
            int step = _pendingTacticPresetStep;
            ActorRef owner = _pendingTacticPresetOwner;
            ClearPendingTacticPresetStep();
            if (step == 0 || companion == null || _actor == null || _actor.Actor != owner) { return; }
            companion.TryStepTacticPreset(_actor, step);
        }

        private void ConsumeCooperation()
        {
            if (!_pendingCooperation.Requester.IsValid) { return; }
            CooperationPress pressed = _pendingCooperation;
            _pendingCooperation = default;
            if (companion != null && _actor != null && pressed.IsCurrent(companion.Caster, _actor.Actor))
            {
                companion.TryCooperate(_actor, pressed);
            }
        }

        private bool TryGetCooperationRequester(out ActorRef requester)
        {
            requester = default;
            if (!isActiveAndEnabled || _cooperationAction == null || !_cooperationAction.enabled
                || _playerInput.currentActionMap != _gameplayMap || companion == null || !companion.isActiveAndEnabled
                || _actor == null || !_actor.isActiveAndEnabled || !_actor.IsAlive) { return false; }
            requester = _actor.Actor;
            return !GameManager.Data.GetStatusEffects(requester.Hash).BlocksActions;
        }
    }
}
