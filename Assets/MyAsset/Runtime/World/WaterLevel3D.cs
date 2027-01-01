using UnityEngine;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    public sealed class WaterLevel3D : TwoStopMechanism3D
    {
        [SerializeField, Tooltip("初期位置が満水面。岸や水跡を子に含めない。")] private Transform water;
        [SerializeField, Min(.01f)] private float drop = 3f;
        private Vector3 _full;

        protected override bool HasMovingPart => water != null && drop > 0f && float.IsFinite(drop);
        private void Awake()
        {
            if (water != null) { _full = water.localPosition; }
        }

        protected override void SetPose(float position) => water.localPosition = _full - Vector3.up * (drop * position);
    }
}
