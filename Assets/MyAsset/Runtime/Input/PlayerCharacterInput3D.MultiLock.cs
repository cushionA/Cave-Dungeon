using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private const float StickRearmThresholdSquared = 0.0625f;
        private readonly MultiLockTargeting3D _targeting3D = new MultiLockTargeting3D();
        private readonly List<int> _candidateHashes = new List<int>(64);
        private readonly List<ActorRef> _multiLockTargets = new List<ActorRef>(ActionTargetSelection.MaxTargets);
        private InputAction _look;
        // 解放を検出する元の入力と、修飾キーを反映して触媒補正を選ぶ行動を区別する。
        private InputAction _multiLockInput;
        private InputAction _multiLockAction;
        private ButtonControl _multiLockButton;
        private AttackInfo _multiLockDefinition;
        private ActorRef _multiLockOwner;
        private (SaveManager Manager, ulong Revision) _multiLockSave;
        private Dictionary<ActorRef, float> _tracking = new();
        private Dictionary<ActorRef, float> _nextTracking = new();
        private readonly List<(ActorRef actor, float distance)> _inside = new();
        private Vector3? _confirmedAim;
        private bool _ringAim;
        internal bool HasAimRing => _ringAim && _multiLockButton != null && IsMultiLockInputActive();
        internal int LockLimit => Mathf.Clamp(_multiLockDefinition.lockLimit, 1, ActionTargetSelection.MaxTargets);
        internal float RingRadius(Camera camera) => Mathf.Clamp(_multiLockDefinition.lockRadiusRatio, .01f, .5f) * camera.pixelHeight;
        internal float LockSeconds => Mathf.Max(.01f, _multiLockDefinition.lockSeconds);
        internal Dictionary<ActorRef, float> CaptureTimes => _tracking;
        private bool _multiLockReleasePending;
        private bool _multiLockRequiresGuard;
        private ulong _multiLockRevision;

        internal Camera GameplayCamera => _playerInput != null && _playerInput.camera != null
            ? _playerInput.camera : Camera.main;

        internal IReadOnlyList<ActorRef> MultiLockTargets => _multiLockButton != null && IsMultiLockInputActive()
            ? _multiLockTargets : Array.Empty<ActorRef>();

        private void BindMultiLockLook(InputAction action)
        {
            if (_look != null)
            {
                _look.performed -= CycleFromStick;
                _look.canceled -= CycleFromStick;
            }
            _look = action;
            if (_look != null)
            {
                _look.performed += CycleFromStick;
                _look.canceled += CycleFromStick;
            }
        }

        private void BeginMultiLock(InputAction.CallbackContext context, InputAction action, AttackInfo definition,
            bool requiresGuard)
        {
            SaveManager saves = GameManager.Saves;
            if (_aimingFire.Requester.IsValid || (_multiLockButton != null && _ringAim)
                || context.control is not ButtonControl button || !button.isPressed
                || saves == null || saves.IsApplyingLoad || GameManager.Data.GetStatusEffects(_actor.Actor.Hash).BlocksActions) { return; }

            CancelMultiLock();
            ClearPendingAttack();
            CancelChargingInput();
            _multiLockRevision++;
            _multiLockInput = context.action;
            _multiLockAction = action;
            _multiLockButton = button;
            _multiLockDefinition = definition;
            _multiLockRequiresGuard = requiresGuard;
            _multiLockOwner = _actor.Actor;
            _multiLockSave = (saves, saves.LoadRevision);
            _ringAim = MultiLockTargeting3D.GetRange(definition) > 0f;
            BeginCameraAim();
        }

        private void ReleaseMultiLock(InputAction.CallbackContext context)
        {
            if (_multiLockButton == null || context.action != _multiLockInput) { return; }
            if (!IsMultiLockInputActive() || _multiLockButton.isPressed || (_ringAim && _multiLockTargets.Count == 0))
            {
                CancelMultiLock();
                return;
            }

            if (!_ringAim)
            {
                if (!TryAimPoint(out Vector3 point, out _)) { CancelMultiLock(); return; }
                _confirmedAim = point;
            }
            _multiLockButton = null;
            _multiLockReleasePending = true;
        }

        private bool IsMultiLockInputActive()
        {
            return _multiLockAction?.enabled == true && _multiLockInput?.enabled == true
                && IsInputSaveCurrent(_multiLockSave)
                && _playerInput.currentActionMap == _gameplayMap
                && (_multiLockButton == null || _multiLockButton.device.added)
                && _motor.isActiveAndEnabled && _actor != null && _actor.isActiveAndEnabled
                && _actor.IsAlive && _actor.Actor == _multiLockOwner && _multiLockDefinition != null
                && !GameManager.Data.GetStatusEffects(_multiLockOwner.Hash).BlocksActions;
        }

        private void CancelMultiLock()
        {
            _multiLockButton = null;
            _multiLockInput = _multiLockAction = null;
            _multiLockDefinition = null;
            _multiLockRequiresGuard = false;
            _multiLockOwner = default;
            _multiLockSave = default;
            _multiLockReleasePending = false;
            _multiLockTargets.Clear();
            _tracking.Clear();
            _nextTracking.Clear();
            _confirmedAim = null;
            _ringAim = false;
        }

        private void UpdateCapture(float seconds)
        {
            Camera camera = GameplayCamera;
            if (camera == null) { CancelMultiLock(); return; }
            AttackInfo attack = _multiLockDefinition;
            for (int i = _multiLockTargets.Count - 1; i >= 0; i--)
            {
                if (!_targeting3D.TryGetCandidate(_actor, _multiLockTargets[i], attack.attack3D,
                    AttackTargetRelation.Hostile, MultiLockTargeting3D.GetRange(attack), false, out _))
                {
                    _multiLockTargets.RemoveAt(i);
                }
            }
            if (_multiLockTargets.Count >= LockLimit) { _tracking.Clear(); return; }
            _inside.Clear();
            float radius = RingRadius(camera);
            _candidateHashes.Clear();
            GameManager.Data.GetAllHashes(_candidateHashes);
            foreach (int hash in _candidateHashes)
            {
                if (!GameManager.Actors.TryGet(hash, out ActorRef candidate) || _multiLockTargets.Contains(candidate)
                    || !_targeting3D.TryGetCandidate(_actor, candidate, attack, out Vector3 point)
                    || !TryProjectMark(camera, point, out Vector2 screen)) { continue; }
                if (!InCaptureRing(screen, camera.pixelRect.center, radius, out float distance)
                    || Obscured(gameObject.scene.GetPhysicsScene(), camera.transform.position, point))
                {
                    continue;
                }
                _inside.Add((candidate, distance));
            }
            _nextTracking.Clear();
            _inside.Sort(static (a, b) => a.distance != b.distance
                ? a.distance.CompareTo(b.distance) : a.actor.Hash.CompareTo(b.actor.Hash));
            foreach (var (actor, _) in _inside)
            {
                _tracking.TryGetValue(actor, out float elapsed);
                elapsed += seconds;
                if (elapsed + .000001f < LockSeconds) { _nextTracking[actor] = elapsed; continue; }
                _multiLockTargets.Add(actor);
                if (_multiLockTargets.Count == LockLimit) { _nextTracking.Clear(); break; }
            }
            (_tracking, _nextTracking) = (_nextTracking, _tracking);
        }

        internal static bool TryGetMarkPosition(ActorRef target, out Vector3 position)
        {
            position = default;
            if (!GameManager.TryGetTargetSpatial(target, out _, out _, out ActorBody3D body)) { return false; }

            position = body.center;
            return true;
        }

        internal static bool InCaptureRing(Vector2 screen, Vector2 center, float radius, out float distanceSquared)
        {
            distanceSquared = (screen - center).sqrMagnitude;
            return distanceSquared <= radius * radius;
        }

        internal static bool TryProjectMark(Camera camera, Vector3 world, out Vector2 screen)
        {
            Vector3 projected = camera.WorldToScreenPoint(world);
            screen = projected;
            return projected.z > 0f && camera.pixelRect.Contains(screen);
        }
    }
}
