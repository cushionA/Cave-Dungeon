using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>歩ける面に騎士のカプセルを置き、足元と胴体が収まるワールド姿勢を求める。</summary>
    internal static class CharacterStandingPose3D
    {
        internal static bool TryPlace(CharacterActor3D knight, RaycastHit support, Quaternion rotation,
            LayerMask blockers, Collider[] overlaps, out Pose pose)
        {
            pose = default;
            float normalY = support.normal.y;
            if (normalY <= 0f || normalY < Mathf.Cos(knight.Body.slopeLimit * Mathf.Deg2Rad)) { return false; }

            Bounds bounds = knight.Body.bounds;
            float radius = Mathf.Min(bounds.extents.x, bounds.extents.z);
            if (radius <= 0f || !float.IsFinite(radius)) { return false; }
            const float clearance = 0.025f;
            // 斜面上でもカプセルの球面と床の間に、法線方向の隙間を確保する。
            float lift = (radius + clearance) / normalY - radius;
            Vector3 bottom = support.point + Vector3.up * (radius + lift);
            Vector3 top = support.point + Vector3.up * (Mathf.Max(radius, bounds.size.y - radius) + lift);
            PhysicsScene physics = knight.gameObject.scene.GetPhysicsScene();
            int count = physics.OverlapCapsule(bottom, top, radius, overlaps, blockers, QueryTriggerInteraction.Ignore);
            bool clear = count < overlaps.Length;
            for (int i = 0; i < count; i++)
            {
                if (overlaps[i] != knight.Body) { clear = false; }
                overlaps[i] = null;
            }
            if (!clear) { return false; }

            Vector3 feetOffset = Quaternion.Inverse(knight.transform.rotation) * (knight.Motor.FeetPosition - knight.transform.position);
            pose = new Pose(support.point + Vector3.up * lift - rotation * feetOffset, rotation);
            return true;
        }
    }
}
