using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 胴の中心のワールド座標と水平半径（16B）。足元からの差分で持つと丸め誤差が出るため、座標そのものを持つ。
    /// 足元と同じく Transform から求めるので、瞬間移動の直後も足元と食い違わない。
    /// </summary>
    public readonly struct ActorBody3D
    {
        public readonly Vector3 center;
        public readonly float radius;

        public ActorBody3D(Vector3 center, float radius)
        {
            this.center = center;
            this.radius = radius;
        }

        /// <summary>胴の中心と同じ時点の足元から、ワールド座標での高さを求める。</summary>
        public float HeightFromFeet(Vector3 feet) => 2f * (center.y - feet.y);
    }
}
