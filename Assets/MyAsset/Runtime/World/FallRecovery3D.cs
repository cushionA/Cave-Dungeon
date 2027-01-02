using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>落下高度では判定しない。配置された危険範囲だけで、同じ区画内の安全な床へ戻す。</summary>
    [DisallowMultipleComponent]
    public sealed partial class FallRecovery3D : AreaMechanism3D
    {
        [AutoStaticsCleanup]
        private static readonly HashSet<FallRecovery3D> s_Active = new();

        // 昇降機や可動橋の制御本体が床の親とは限らないため、対象の面そのものを登録する。
        [AutoStaticsCleanup]
        private static readonly HashSet<Collider> s_Unstable = new();

        internal static void SetUnstable(Collider floor, bool unstable)
        {
            if (ReferenceEquals(floor, null)) { return; }
            if (unstable) { s_Unstable.Add(floor); }
            else { s_Unstable.Remove(floor); }
        }

        [SerializeField] private BoxCollider volume;
        [SerializeField] private RecoveryPoint3D[] fallback = Array.Empty<RecoveryPoint3D>();
        [SerializeField] private UnityEvent onRecovered = new();
        private readonly CoopWarpLanding3D _landing = new();
        private ActorRef _owner;
        private Vector3 _previous;
        private Pose _last;
        private Collider _surface;
        private Matrix4x4 _frame;
        private bool _pending;

        protected override void Restore()
        {
            s_Active.Add(this);
            _owner = default;
            _surface = null;
            _pending = false;
        }

        protected override void Release() => s_Active.Remove(this);

        internal static bool Unsafe(Scene scene, Vector3 feet)
        {
            foreach (FallRecovery3D zone in s_Active)
            {
                if (zone.gameObject.scene == scene && MechanismActors3D.Contains(zone.volume, feet)) { return true; }
            }
            return false;
        }

        protected override void Tick(float deltaTime)
        {
            if (volume == null || !volume.enabled || !volume.gameObject.activeInHierarchy) { return; }
            for (int i = 0; i < MechanismActors3D.Count; i++)
            {
                if (!MechanismActors3D.TryGet(i, gameObject.scene, MechanismTargets.Knight, out CharacterActor3D knight))
                {
                    continue;
                }
                Observe(knight);
                return;
            }
            _owner = default;
        }

        private void Observe(CharacterActor3D knight)
        {
            Vector3 feet = knight.Motor.FeetPosition;
            if (_owner != knight.Actor)
            {
                _owner = knight.Actor;
                _previous = feet;
                _surface = null;
                _pending = false;
            }
            Vector3 step = feet - _previous;
            // 高速落下で薄い水面を通り抜けても、上から横切った一歩を拾う。
            bool crossed = step.y < 0f && step.sqrMagnitude > 1e-8f && knight.Motor.Velocity.y < 0f
                && volume.Raycast(new Ray(_previous, step), out _, step.magnitude);
            _previous = feet;
            if (!crossed && !MechanismActors3D.Contains(volume, feet)
                && (!_pending || knight.Motor.IsGrounded))
            {
                _pending = false;
                Collider ground = knight.Motor.Ground.Surface;
                if (ground == null || ground.gameObject.scene != gameObject.scene || !CanRecord(feet)
                    || !MechanismActors3D.IsStanding(knight, ground)
                    || !IsFixed(ground)) { return; }
                // 足先しか残っていない崖際で、直前の安全な位置を上書きしない。
                if (_surface == ground && _last.position == feet && _last.rotation == knight.transform.rotation) { return; }
                if (!TryPoint(knight, feet, knight.transform.rotation, out _, out Collider support) || support != ground) { return; }
                _last = new Pose(feet, knight.transform.rotation);
                _surface = ground;
                _frame = ground.transform.localToWorldMatrix;
                return;
            }

            _pending = true;
            Physics.SyncTransforms();
            if (!TryRecover(knight, out Pose pose)) { return; }
            _pending = false;
            ExpeditionSavePoint3D.PlaceKnight(knight, pose.position, pose.rotation);
            _previous = knight.Motor.FeetPosition;
            if (knight.PlayerControls != null) { knight.PlayerControls.RegroupAfterTraversal(fell: true); }
            onRecovered.Invoke();
        }

        private bool TryRecover(CharacterActor3D knight, out Pose pose)
        {
            if (_surface != null && _surface.enabled && _surface.gameObject.activeInHierarchy
                && IsFixed(_surface) && _frame == _surface.transform.localToWorldMatrix && CanRecord(_last.position)
                && TryPoint(knight, _last.position, _last.rotation, out pose, out Collider floor) && floor == _surface)
            {
                return true;
            }
            foreach (RecoveryPoint3D point in fallback)
            {
                if (point == null || point.gameObject.scene != gameObject.scene || !point.Available(MapId)) { continue; }
                if (TryPoint(knight, point.transform.position, point.transform.rotation, out pose, out floor)
                    && IsFixed(floor)) { return true; }
            }
            pose = default;
            return false;
        }

        private bool TryPoint(CharacterActor3D knight, Vector3 feet, Quaternion rotation, out Pose pose, out Collider floor)
            => _landing.TryStandAt(knight, gameObject.scene, feet, rotation, out pose, out floor)
                && !Unsafe(gameObject.scene, feet) && !Unsafe(gameObject.scene,
                    pose.position + rotation * (Quaternion.Inverse(knight.transform.rotation)
                        * (knight.Motor.FeetPosition - knight.transform.position)));

        private bool CanRecord(Vector3 feet)
        {
            bool restricted = false;
            foreach (RecoveryPoint3D point in fallback)
            {
                if (point == null || point.gameObject.scene != gameObject.scene || !point.HasArea) { continue; }
                restricted = true;
                if (point.Available(MapId) && point.Contains(feet)) { return true; }
            }
            return !restricted;
        }

        private static bool IsFixed(Collider floor)
            => floor.attachedRigidbody == null && !s_Unstable.Contains(floor) && !PushCrate3D.TryGet(floor, out _);
    }
}
