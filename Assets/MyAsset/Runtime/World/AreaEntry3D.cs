using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>判定箱のローカル座標で見た進入面。Back は手前（−Z）。</summary>
    public enum EntryDirection3D : byte
    {
        Any, FromBack, FromFront, FromLeft, FromRight, FromAbove, FromBelow,
    }

    /// <summary>指定した個体が判定箱の外から入ったときだけ、区画の仕掛けを作動させる。</summary>
    [DisallowMultipleComponent]
    public sealed class AreaEntry3D : AreaMechanism3D
    {
        [SerializeField] private BoxCollider volume;
        [SerializeField] private MechanismTargets targets = MechanismTargets.Knight;
        [SerializeField, Tooltip("箱のローカル座標で、どの面から入ったかを判定する。")]
        private EntryDirection3D direction;
        [SerializeField] private bool once;
        [SerializeField, Tooltip("一度だけ作動する場合の保存ID。空なら区画の再読込で初期化。")]
        private string flagId;
        [SerializeField] private UnityEvent onEnter = new();

        private Dictionary<ActorRef, Vector3> _previous = new();
        private Dictionary<ActorRef, Vector3> _current = new();
        private bool _entered;

        public UnityEvent OnEnter => onEnter;
        internal bool HasEntered => EnsureReady() && _entered;

        protected override void Restore()
        {
            _previous.Clear();
            _entered = once && ReadFlag(flagId);
        }

        protected override void Tick(float deltaTime)
        {
            if (once && _entered) { return; }
            if (volume == null || !volume.enabled || !volume.gameObject.activeInHierarchy
                || volume.gameObject.scene != gameObject.scene)
            {
                _previous.Clear();
                return;
            }

            _current.Clear();
            Bounds box = new Bounds(Vector3.zero, volume.size);
            for (int i = 0; i < MechanismActors3D.Count; i++)
            {
                if (!MechanismActors3D.TryGet(i, gameObject.scene, targets, out CharacterActor3D actor)) { continue; }
                Vector3 point = volume.transform.InverseTransformPoint(actor.transform.position) - volume.center;
                _current[actor.Actor] = point;
                if (!_previous.TryGetValue(actor.Actor, out Vector3 before)
                    || !Crossed(box, before, point, actor, deltaTime)) { continue; }

                _entered = true;
                if (once) { WriteFlag(flagId, true); }
                onEnter.Invoke();
                if (once || !isActiveAndEnabled) { return; }
            }
            (_previous, _current) = (_current, _previous);
        }

        private bool Crossed(Bounds box, Vector3 before, Vector3 point, CharacterActor3D actor, float deltaTime)
        {
            if (box.Contains(before)) { return false; }
            if (!box.Contains(point))
            {
                // 薄い範囲を一歩で通過した場合は、転移を除き実際の移動線分と照合する。
                Vector3 step = point - before;
                Vector3 travel = volume.transform.InverseTransformVector(actor.Motor.Velocity * deltaTime);
                if (step.sqrMagnitude < 1e-8f || (step - travel).sqrMagnitude > 1e-6f
                    || !box.IntersectRay(new Ray(before, step), out float distance)
                    || distance * distance > step.sqrMagnitude) { return false; }
            }
            if (direction == EntryDirection3D.Any) { return true; }

            // 斜めに進入したときは、最後に箱の内側へ入った軸が進入面を決める。
            Vector3 half = box.extents;
            float x = EntryTime(before.x, point.x, half.x);
            float y = EntryTime(before.y, point.y, half.y);
            float z = EntryTime(before.z, point.z, half.z);
            return direction switch
            {
                EntryDirection3D.FromBack => before.z < -half.z && z >= x && z >= y,
                EntryDirection3D.FromFront => before.z > half.z && z >= x && z >= y,
                EntryDirection3D.FromLeft => before.x < -half.x && x >= z && x >= y,
                EntryDirection3D.FromRight => before.x > half.x && x >= z && x >= y,
                EntryDirection3D.FromAbove => before.y > half.y && y >= x && y >= z,
                EntryDirection3D.FromBelow => before.y < -half.y && y >= x && y >= z,
                _ => false,
            };
        }

        private static float EntryTime(float before, float point, float half)
            => Mathf.Abs(before) <= half ? 0f : (Mathf.Sign(before) * half - before) / (point - before);
    }
}
