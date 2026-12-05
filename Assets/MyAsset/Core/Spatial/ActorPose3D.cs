using UnityEngine;

namespace Game.Core
{
    /// <summary>キャラクターの足元位置と水平の向き。固定更新の最後にまとめて書く（16B）。</summary>
    public readonly struct ActorPose3D
    {
        public readonly Vector3 feet;
        /// <summary>前方向の水平角。+Z を 0、+X を正とするラジアン。</summary>
        public readonly float yawRadians;

        public ActorPose3D(Vector3 feet, float yawRadians)
        {
            this.feet = feet;
            this.yawRadians = yawRadians;
        }

        public Vector3 HorizontalForward => new Vector3(Mathf.Sin(yawRadians), 0f, Mathf.Cos(yawRadians));
    }
}
