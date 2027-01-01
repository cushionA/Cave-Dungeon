using UnityEngine;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    public sealed class RotatingBridge3D : TwoStopMechanism3D
    {
        [SerializeField] private Transform pivot;
        [SerializeField, Tooltip("支点の初期姿勢からの回転角。跳ね橋は X、水平回転橋は Y。")]
        private Vector3 secondAngles = new(0f, 90f, 0f);
        [SerializeField, Tooltip("可動床。移動中は通行不可。")]
        private Collider deck;
        private Quaternion _first;

        protected override bool HasMovingPart => pivot != null;
        private void Awake()
        {
            if (pivot != null) { _first = pivot.localRotation; }
        }

        protected override void Restore()
        {
            FallRecovery3D.SetUnstable(deck, true);
            base.Restore();
        }

        protected override void Release()
        {
            FallRecovery3D.SetUnstable(deck, false);
            base.Release();
        }

        protected override void SetPose(float position)
        {
            pivot.localRotation = _first * Quaternion.Euler(secondAngles * position);
            if (deck != null) { deck.enabled = !IsMoving; }
        }
    }
}
