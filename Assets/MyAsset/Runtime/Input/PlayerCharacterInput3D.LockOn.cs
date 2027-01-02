using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        [Header("カメラロックオン")]
        [SerializeField, Min(0f)] private float lockRange = 15f;
        [SerializeField, Min(0f)] private float lockReleaseMargin = 3f;
        [SerializeField, Min(0f)] private float lockOcclusionGrace = .35f;
        [SerializeField] private LayerMask lockObstructions = 1 << 6; // Ground
        private InputAction _lockOn;
        private InputAction _lockCycle;
        private ActorRef _lockOwner;
        private ActorRef _cameraTarget;
        private (SaveManager Manager, ulong Revision) _lockSave;
        private float _occludedSeconds;
        private bool _lockStickReady;
        private ulong _cameraLockRevision;

        internal ActorRef CameraLockTarget => _cameraTarget.IsValid && LockInputActive()
            && _actor.Actor == _lockOwner && IsInputSaveCurrent(_lockSave) ? _cameraTarget : default;

        private void BindCameraLock(InputActionMap map)
        {
            if (_lockOn != null) { _lockOn.performed -= ToggleCameraLock; }
            if (_lockCycle != null) { _lockCycle.performed -= CycleFromWheel; }
            _lockOn = map?.FindAction("LockOn");
            _lockCycle = map?.FindAction("LockCycle");
            if (_lockOn != null) { _lockOn.performed += ToggleCameraLock; }
            if (_lockCycle != null) { _lockCycle.performed += CycleFromWheel; }
        }

        private bool LockInputActive() => isActiveAndEnabled && _lockOn != null && _lockOn.enabled
            && _playerInput.inputIsActive && _playerInput.currentActionMap == _gameplayMap
            && _motor.isActiveAndEnabled && _actor != null && _actor.isActiveAndEnabled
            && _actor.IsAlive && _actor.Body.enabled && Time.timeScale > 0f;

        private void ClearCameraLock()
        {
            _cameraTarget = default;
            _lockOwner = default;
            _lockSave = default;
            _occludedSeconds = 0f;
            _lockStickReady = false;
        }

        private void ToggleCameraLock(InputAction.CallbackContext context)
        {
            if (IsAiming || BlockedByOverlay(context)) { return; }
            if (_cameraTarget.IsValid) { ClearCameraLock(); return; }
            SaveManager saves = GameManager.Saves;
            if (!LockInputActive() || saves == null || saves.IsApplyingLoad || _fieldOrderIssuer.IsValid
                || _multiLockButton != null) { return; }
            SelectCameraTarget(0);
        }

        private void CycleFromWheel(InputAction.CallbackContext context)
        {
            float delta = context.ReadValue<float>();
            if (delta != 0f && CanChooseTeam(context.time))
            {
                ChooseOrder(delta > 0f ? -1 : 1, 0);
                return;
            }
            if (delta == 0f || !CanCycleLock()) { return; }
            SelectCameraTarget(delta > 0f ? 1 : -1);
        }

        private bool CanCycleLock() => !IsAiming && CameraLockTarget.IsValid && _multiLockButton == null
            && !_fieldOrderIssuer.IsValid;

        private void CycleFromStick(InputAction.CallbackContext context)
        {
            if (ReadTeamStick(context)) { return; }
            if (!_cameraTarget.IsValid || context.control.device is not Gamepad) { return; }
            Vector2 stick = context.ReadValue<Vector2>();
            if (stick.sqrMagnitude <= StickRearmThresholdSquared) { _lockStickReady = true; return; }
            if (!_lockStickReady || Mathf.Abs(stick.x) < .6f) { return; }
            _lockStickReady = false;
            if (CanCycleLock()) { SelectCameraTarget(stick.x > 0f ? 1 : -1); }
        }

        private void SelectCameraTarget(int step)
        {
            Camera camera = GameplayCamera;
            if (camera == null) { return; }
            Vector2 origin = camera.pixelRect.center;
            if (step != 0)
            {
                if (!TryGetMarkPosition(_cameraTarget, out Vector3 current)) { return; }
                origin = camera.WorldToScreenPoint(current);
            }

            Vector3 eye = camera.transform.position;
            Vector3 center = _actor.Body.bounds.center;
            PhysicsScene world = _actor.gameObject.scene.GetPhysicsScene();
            float best = float.PositiveInfinity;
            ActorRef chosen = default;
            _candidateHashes.Clear();
            GameManager.Data.GetAllHashes(_candidateHashes);
            foreach (int hash in _candidateHashes)
            {
                if (!GameManager.Actors.TryGet(hash, out ActorRef candidate) || candidate == _cameraTarget
                    || !TryLockPoint(candidate, world, center, lockRange, out Vector3 point)
                    || !TryProjectMark(camera, point, out Vector2 screen)) { continue; }
                Vector2 offset = screen - origin;
                if (step != 0 && step * offset.x <= 0f) { continue; }
                // 最初は画面中央を優先。切替時は今の印から左右に近い敵を選ぶ。
                float score = offset.sqrMagnitude;
                if (step == 0)
                {
                    float depth = (point - center).sqrMagnitude / Mathf.Max(.01f, lockRange * lockRange);
                    score += camera.pixelHeight * camera.pixelHeight * .04f * depth;
                }
                if (score > best || (score == best && candidate.Hash >= chosen.Hash)
                    || Obscured(world, center, point) || Obscured(world, eye, point)) { continue; }
                chosen = candidate;
                best = score;
            }
            if (!chosen.IsValid) { return; }
            _cameraTarget = chosen;
            _lockOwner = _actor.Actor;
            _lockSave = (GameManager.Saves, GameManager.Saves.LoadRevision);
            _cameraLockRevision++;
            _occludedSeconds = 0f;
            _lockStickReady = _look == null || _look.ReadValue<Vector2>().sqrMagnitude <= StickRearmThresholdSquared;
        }

        private bool TryLockPoint(ActorRef target, PhysicsScene world, Vector3 center, float range, out Vector3 point)
        {
            point = default;
            if (target == _actor.Actor || !GameManager.TryGetTargetSpatial(target, out _, out ActorMotion3D motion,
                    out ActorBody3D body) || !GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene scene)
                || scene != world || !AttackTargetRules.CanAffect(_actor.Actor, GameManager.Data.GetFlags(_actor.ObjectHash).Belong,
                    target, GameManager.Data.GetFlags(target.Hash).Belong, AttackTargetRelation.Hostile)) { return false; }
            point = body.center;
            return (point - center).sqrMagnitude <= range * range;
        }

        private bool Obscured(PhysicsScene world, Vector3 origin, Vector3 point)
        {
            Vector3 delta = point - origin;
            float distance = delta.magnitude;
            return distance > .001f && world.Raycast(origin, delta / distance, distance,
                lockObstructions, QueryTriggerInteraction.Ignore);
        }

        // ロック解除の猶予中も、壁越しのワープや号令は許可しない。
        internal bool IsVisibleCameraTarget(ActorRef target, float maxRange = float.PositiveInfinity)
        {
            if (!target.IsValid || target != CameraLockTarget || !(maxRange > 0f)) { return false; }
            PhysicsScene world = _actor.gameObject.scene.GetPhysicsScene();
            Vector3 center = _actor.Body.bounds.center;
            return TryLockPoint(target, world, center, Mathf.Min(lockRange + lockReleaseMargin, maxRange), out Vector3 point)
                && !Obscured(world, center, point);
        }

        private void UpdateCameraLock(GameActionRuntime actions)
        {
            if (!_cameraTarget.IsValid) { return; }
            Camera camera = GameplayCamera;
            if (!CameraLockTarget.IsValid || camera == null) { ClearCameraLock(); return; }
            PhysicsScene world = _actor.gameObject.scene.GetPhysicsScene();
            Vector3 center = _actor.Body.bounds.center;
            if (!TryLockPoint(_cameraTarget, world, center, lockRange + lockReleaseMargin, out Vector3 point))
            {
                ClearCameraLock();
                return;
            }
            if (Obscured(world, center, point))
            {
                _occludedSeconds += Time.fixedDeltaTime;
                if (_occludedSeconds >= lockOcclusionGrace) { ClearCameraLock(); }
                return;
            }
            _occludedSeconds = 0f;
            // 攻撃の踏み込み・被弾の硬直中は実行中の向きを優先する。
            if (actions != null && actions.IsMovementBlocked(_lockOwner.Hash)) { return; }
            Vector3 facing = point - center;
            facing.y = 0f;
            if (facing.sqrMagnitude > .0001f) { _motor.FaceDirection(facing); }
        }
    }
}
