using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>連携対象の周囲で、騎士が今回の遠征内に安全に立てる位置を求める。</summary>
    internal sealed class CoopWarpLanding3D
    {
        private const float k_Distance = 1.5f;
        private readonly Collider[] _overlaps = new Collider[16];

        internal bool TryWarp(CharacterActor3D knight, CharacterActor3D anchor, bool behind)
        {
            if (!TryFind(knight, anchor, behind, out Pose landing) || knight.Motor.HasPendingPlayerJump) { return false; }
            ExpeditionSavePoint3D.PlaceKnight(knight, landing.position, landing.rotation);
            return true;
        }

        internal bool TryFind(CharacterActor3D knight, CharacterActor3D anchor, bool behind, out Pose landing)
        {
            landing = default;
            if (!IsAvailable(knight) || !IsAvailable(anchor) || knight == anchor
                || (GameManager.Data.GetFlags(knight.Actor.Hash).Feature & CharacterFeature.Player) == 0) { return false; }
            Scene origin = knight.gameObject.scene;
            Scene area = anchor.gameObject.scene;
            if (!LevelStreamingController.CanUseExpeditionScene(origin, area)
                || origin.GetPhysicsScene() != area.GetPhysicsScene()) { return false; }

            // 連携入力は共有tickの外からも届くため、着地点を探す前に現在の床を反映する。
            Physics.SyncTransforms();
            Vector3 forward = Vector3.ProjectOnPlane(anchor.Motor.Facing, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.99f) { return false; }
            var ground = anchor.Motor.Ground;
            if (ground.Surface != null)
            {
                area = ground.Surface.gameObject.scene;
                if (!ground.Surface.enabled || !ground.Surface.gameObject.activeInHierarchy
                    || !LevelStreamingController.CanUseExpeditionScene(origin, area)) { return false; }
            }
            float distance = Mathf.Max(k_Distance, Radius(knight.Body) + Radius(anchor.Body) + 0.1f);
            Vector3 feet = anchor.Motor.FeetPosition;
            Vector3 right = Vector3.Cross(Vector3.up, forward) * distance;
            forward *= distance;
            if (ground.Surface != null && ground.Normal.y > 0.01f)
            {
                // 対象が坂に立っていれば、その面に沿った高さから隣の足場を探す。
                forward.y = -Vector3.Dot(ground.Normal, forward) / ground.Normal.y;
                right.y = -Vector3.Dot(ground.Normal, right) / ground.Normal.y;
            }
            if (behind) { return TryStand(knight, area, feet - forward, out landing); }
            return TryStand(knight, area, feet + right, out landing)
                || TryStand(knight, area, feet - right, out landing)
                || TryStand(knight, area, feet - forward, out landing)
                || TryStand(knight, area, feet + forward, out landing);
        }

        private bool TryStand(CharacterActor3D knight, Scene area, Vector3 feet, out Pose pose)
        {
            pose = default;
            if (!float.IsFinite(feet.sqrMagnitude)) { return false; }
            PhysicsScene world = area.GetPhysicsScene();
            float tolerance = Mathf.Max(0.22f, knight.Body.stepOffset + knight.Body.skinWidth);
            if (!TryFloor(world, area, knight, feet, tolerance, out RaycastHit support)) { return false; }

            // 中心だけが細い縁に掛かった位置や、カプセルの足元が穴にまたがる位置を除く。
            float footprint = Radius(knight.Body) * 0.5f;
            if (!HasFooting(world, area, knight, support, Vector3.right * footprint)
                || !HasFooting(world, area, knight, support, Vector3.left * footprint)
                || !HasFooting(world, area, knight, support, Vector3.forward * footprint)
                || !HasFooting(world, area, knight, support, Vector3.back * footprint)) { return false; }

            return CharacterStandingPose3D.TryPlace(knight, support, knight.transform.rotation,
                Physics.AllLayers, _overlaps, out pose);
        }

        private static bool HasFooting(PhysicsScene world, Scene area, CharacterActor3D knight, RaycastHit center, Vector3 offset)
        {
            offset.y = -Vector3.Dot(center.normal, offset) / center.normal.y;
            return TryFloor(world, area, knight, center.point + offset, 0.12f, out _);
        }

        private static bool TryFloor(PhysicsScene world, Scene area, CharacterActor3D knight, Vector3 point,
            float tolerance, out RaycastHit support)
        {
            return world.Raycast(point + Vector3.up * tolerance, Vector3.down, out support, tolerance * 2f,
                    knight.Motor.GroundLayers, QueryTriggerInteraction.Ignore)
                && support.collider.gameObject.scene == area && support.collider is not CharacterController
                && !GameManager.TryGetCharacterCollider(support.collider, out _)
                && support.normal.y >= Mathf.Max(0.01f, Mathf.Cos(knight.Body.slopeLimit * Mathf.Deg2Rad));
        }

        private static float Radius(CharacterController body)
        {
            Vector3 extents = body.bounds.extents;
            return Mathf.Min(extents.x, extents.z);
        }

        private static bool IsAvailable(CharacterActor3D actor)
        {
            if (actor == null || !actor.isActiveAndEnabled || !actor.IsAlive || actor.Body == null || !actor.Body.enabled
                || actor.Motor == null || !actor.Motor.isActiveAndEnabled) { return false; }
            ref readonly CharacterFlags flags = ref GameManager.Data.GetFlags(actor.Actor.Hash);
            return !flags.IsVanished && flags.ActState != ActState.Dead;
        }
    }
}
