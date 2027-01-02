using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>連携対象の周囲で、騎士が今回の遠征内に安全に立てる位置を求める。</summary>
    internal sealed class CoopWarpLanding3D
    {
        private const float k_Distance = 1.5f;
        private const float k_WallClearance = .025f;
        private readonly RaycastHit[] _barriers = new RaycastHit[16];
        private readonly Collider[] _overlaps = new Collider[16];

        internal bool TryWarp(CharacterActor3D knight, CharacterActor3D anchor, bool behind)
        {
            if (!TryFind(knight, anchor, behind, out Pose landing) || knight.Motor.HasPendingPlayerJump) { return false; }
            ExpeditionSavePoint3D.PlaceKnight(knight, landing.position, landing.rotation);
            GameManager.Actions?.Execution.AlignAttackAfterWarp(knight.Actor, landing.rotation * Vector3.forward);
            return true;
        }

        internal bool TryFind(CharacterActor3D knight, CharacterActor3D anchor, bool behind, out Pose landing)
        {
            landing = default;
            if (!IsAvailable(knight) || !IsAvailable(anchor) || knight == anchor
                || (GameManager.Data.GetFlags(knight.Actor.Hash).Feature & CharacterFeature.Player) == 0) { return false; }
            return TryFindLanding(knight, anchor, behind, out landing);
        }

        internal bool TryFindFollowerLanding(CharacterActor3D follower, CharacterActor3D leader, out Pose landing,
            bool allowDiagonals = false, int summonCount = 0)
        {
            landing = default;
            if (!IsAvailable(follower) || !IsAvailable(leader) || follower == leader || !leader.Motor.IsGrounded
                || follower.gameObject.scene != leader.gameObject.scene
                || GameManager.Data.GetFlags(follower.Actor.Hash).Belong != CharacterBelong.Ally
                || (GameManager.Data.GetFlags(leader.Actor.Hash).Feature & CharacterFeature.Player) == 0) { return false; }
            return TryFindLanding(follower, leader, false, out landing, allowDiagonals, summonCount);
        }

        private bool TryFindLanding(CharacterActor3D actor, CharacterActor3D anchor, bool behind, out Pose landing,
            bool allowDiagonals = false, int summonCount = 0)
        {
            landing = default;
            Scene origin = actor.gameObject.scene;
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
            float minimum = Radius(actor.Body) + Radius(anchor.Body) + 0.1f;
            float distance = Mathf.Max(k_Distance, minimum);
            Vector3 feet = anchor.Motor.FeetPosition;
            Vector3 right = Vector3.Cross(Vector3.up, forward) * distance;
            forward *= distance;
            if (ground.Surface != null && ground.Normal.y > 0.01f)
            {
                // 対象が坂に立っていれば、その面に沿った高さから隣の足場を探す。
                forward.y = -Vector3.Dot(ground.Normal, forward) / ground.Normal.y;
                right.y = -Vector3.Dot(ground.Normal, right) / ground.Normal.y;
            }
            if (behind) { return TryStand(actor, area, feet, -forward, minimum, out landing); }
            if (TryStand(actor, area, feet, right, minimum, out landing)
                || TryStand(actor, area, feet, -right, minimum, out landing)
                || TryStand(actor, area, feet, -forward, minimum, out landing)
                || TryStand(actor, area, feet, forward, minimum, out landing)) { return true; }
            bool largeSquad = summonCount > 4;
            if (!allowDiagonals && !largeSquad) { return false; }

            // 岸際では前後の候補が両方とも使えない場合がある。傾斜に沿って同じ水平距離を保つ。
            const float k_InvSqrtTwo = .70710678f;
            Vector3 leftDiagonal = (forward - right) * k_InvSqrtTwo;
            Vector3 rightDiagonal = (forward + right) * k_InvSqrtTwo;
            if (TryStand(actor, area, feet, leftDiagonal, minimum, out landing)
                || TryStand(actor, area, feet, rightDiagonal, minimum, out landing)
                || TryStand(actor, area, feet, -leftDiagonal, minimum, out landing)
                || TryStand(actor, area, feet, -rightDiagonal, minimum, out landing)) { return true; }
            if (!largeSquad) { return false; }

            // 2周目までの24候補をシスターと共有する。大部隊だけ3周目まで広げ、壁・支持床・重なりは同じ条件で判定する。
            int lastRing = summonCount >= 24 ? 3 : 2;
            for (int ring = 2; ring <= lastRing; ring++)
            {
                for (int i = -ring; i <= ring; i++)
                {
                    if (TryStand(actor, area, feet, right * i + forward * ring, minimum, out landing)
                        || TryStand(actor, area, feet, right * i - forward * ring, minimum, out landing)) { return true; }
                    if (Mathf.Abs(i) == ring) { continue; }
                    if (TryStand(actor, area, feet, forward * i + right * ring, minimum, out landing)
                        || TryStand(actor, area, feet, forward * i - right * ring, minimum, out landing)) { return true; }
                }
            }
            return false;
        }

        // 対象の先にある扉や壁を越えないよう、騎士の体が収まる位置まで着地点を手前に寄せる。
        private bool TryLimitOffset(PhysicsScene world, CharacterActor3D knight, Vector3 origin,
            Vector3 offset, float minimum, out Vector3 feet)
        {
            feet = default;
            float length = offset.magnitude;
            if (!float.IsFinite(origin.sqrMagnitude) || !float.IsFinite(length) || length <= 0f) { return false; }

            float radius = Radius(knight.Body);
            float height = knight.Body.bounds.size.y;
            float top = Mathf.Max(radius, height - radius);
            float bottom = Mathf.Min(top, radius + knight.Body.stepOffset);
            Vector3 direction = offset / length;
            int count = world.CapsuleCast(origin + Vector3.up * bottom, origin + Vector3.up * top,
                radius, direction, _barriers, length, Physics.AllLayers, QueryTriggerInteraction.Ignore);
            if (count == _barriers.Length) { return false; }
            float travel = length;
            float walkable = Mathf.Max(.01f, Mathf.Cos(knight.Body.slopeLimit * Mathf.Deg2Rad));
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _barriers[i];
                if (hit.collider is CharacterController || GameManager.TryGetCharacterCollider(hit.collider, out _)
                    || hit.normal.y >= walkable) { continue; }
                travel = Mathf.Min(travel, hit.distance - k_WallClearance);
            }
            if (travel <= 0f) { return false; }
            Vector3 displacement = direction * travel;
            feet = origin + displacement;
            return travel >= length || Vector3.ProjectOnPlane(displacement, Vector3.up).sqrMagnitude >= minimum * minimum;
        }

        private bool TryStand(CharacterActor3D knight, Scene area, Vector3 origin, Vector3 offset, float minimum, out Pose pose)
        {
            pose = default;
            PhysicsScene world = area.GetPhysicsScene();
            if (!TryLimitOffset(world, knight, origin, offset, minimum, out Vector3 feet)) { return false; }
            Quaternion facing = Quaternion.LookRotation(Vector3.ProjectOnPlane(-offset, Vector3.up));
            return TryStandAt(knight, area, feet, facing, out pose, out _);
        }

        internal bool TryStandAt(CharacterActor3D knight, Scene area, Vector3 feet, Quaternion facing,
            out Pose pose, out Collider floor)
        {
            pose = default;
            floor = null;
            PhysicsScene world = area.GetPhysicsScene();
            if (!LevelStreamingController.CanUseExpeditionScene(knight.gameObject.scene, area)
                || world != knight.gameObject.scene.GetPhysicsScene()) { return false; }
            float tolerance = Mathf.Max(0.22f, knight.Body.stepOffset + knight.Body.skinWidth);
            if (!TryFloor(world, area, knight, feet, tolerance, out RaycastHit support)) { return false; }

            // 中心だけが細い縁に掛かった位置や、カプセルの足元が穴にまたがる位置を除く。
            float footprint = Radius(knight.Body) * 0.5f;
            if (!HasFooting(world, area, knight, support, Vector3.right * footprint)
                || !HasFooting(world, area, knight, support, Vector3.left * footprint)
                || !HasFooting(world, area, knight, support, Vector3.forward * footprint)
                || !HasFooting(world, area, knight, support, Vector3.back * footprint)) { return false; }

            floor = support.collider;
            return CharacterStandingPose3D.TryPlace(knight, support, facing,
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
