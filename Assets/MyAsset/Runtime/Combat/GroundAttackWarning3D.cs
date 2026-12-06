using UnityEngine;

namespace Game.Runtime
{
    /// <summary>床上の円を支持面に追従させ、支持面を失ったら表示を終了する。</summary>
    internal sealed class GroundAttackWarning3D : MonoBehaviour
    {
        private const float k_SurfaceOffset = 0.012f;
        private GroundAttack3D _area;
        private AttackWarningPresentation.GroundWarningPool _pool;
        private ulong _generation;
        private bool _rented;

        internal readonly struct Lease
        {
            private readonly GroundAttackWarning3D _warning;
            private readonly ulong _generation;

            internal Lease(GroundAttackWarning3D warning, ulong generation)
            {
                _warning = warning;
                _generation = generation;
            }

            private bool IsCurrent => _warning != null && _warning._rented && _warning._generation == _generation;

            internal GameObject GameObject => IsCurrent ? _warning.gameObject : null;

            internal void Hide()
            {
                if (IsCurrent) { _warning.Return(); }
            }
        }

        internal void Bind(AttackWarningPresentation.GroundWarningPool pool) => _pool = pool;

        internal Lease Show(in GroundAttack3D area)
        {
            _generation++;
            _rented = true;
            _area = area;
            transform.localScale = Vector3.one * (2f * area.Radius);
            ApplyPose();
            gameObject.SetActive(true);
            return new Lease(this, _generation);
        }

        private void LateUpdate()
        {
            if (!_area.IsValid)
            {
                Return();
                return;
            }
            ApplyPose();
        }

        private void ApplyPose()
        {
            Quaternion rotation = _area.Rotation;
            transform.SetPositionAndRotation(_area.Center + rotation * Vector3.forward * k_SurfaceOffset, rotation);
        }

        private void Return()
        {
            if (!_rented) { return; }
            _rented = false;
            _area = default;
            gameObject.SetActive(false);
            _pool.Return(this);
        }
    }
}
