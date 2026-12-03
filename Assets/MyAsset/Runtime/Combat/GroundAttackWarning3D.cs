using UnityEngine;

namespace Game.Runtime
{
    /// <summary>床上の円を支持面に追従させ、支持面を失ったら表示を終了する。</summary>
    internal sealed class GroundAttackWarning3D : MonoBehaviour
    {
        private const float k_SurfaceOffset = 0.012f;
        private GroundAttack3D _area;

        internal void Initialize(in GroundAttack3D area)
        {
            _area = area;
            UpdatePose();
        }

        private void LateUpdate() => UpdatePose();

        private void UpdatePose()
        {
            if (!_area.IsValid)
            {
                AttackWarningPresentation.HideGroundImpact(gameObject);
                return;
            }
            Quaternion rotation = _area.Rotation;
            transform.SetPositionAndRotation(_area.Center + rotation * Vector3.forward * k_SurfaceOffset, rotation);
        }
    }
}
