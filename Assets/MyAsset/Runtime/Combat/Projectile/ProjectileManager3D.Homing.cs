using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class ProjectileManager3D
    {
        private Vector3? ResolveAutomaticHomingTarget(Shot shot)
        {
            if (shot.profile.moveType != BulletMoveType.Homing || shot.profile.homingSearchRadius3D <= 0f)
            {
                return null;
            }

            if (TryGetTargetBody(shot, shot.automaticTarget, out ActorBody3D current)
                && TryGetSearchDirection(shot, current.center, out Vector3 direction, out float distance)
                && HasSearchLineOfSight(shot, shot.automaticTarget, direction, distance))
            {
                return current.center;
            }

            Vector3? nextCenter = FindAutomaticHomingTarget(shot, out ActorRef nextTarget);
            shot.automaticTarget = nextTarget;
            return nextCenter;
        }

        private Vector3? FindAutomaticHomingTarget(Shot shot, out ActorRef best)
        {
            best = default;
            Vector3 bestCenter = default;
            float bestAlignment = float.NegativeInfinity;
            float bestDistance = float.PositiveInfinity;
            int count = QueryOverlaps(shot.world, shot.position, shot.profile.homingSearchRadius3D,
                shot.shape.targetLayers);
            for (int i = 0; i < count; i++)
            {
                Collider collider = _overlaps[i];
                _overlaps[i] = null;
                if (!GameManager.TryGetCharacterBody(collider, out ActorRef actor)
                    || !TryGetTargetBody(shot, actor, out ActorBody3D body)
                    || !TryGetSearchDirection(shot, body.center, out Vector3 direction, out float distance)) { continue; }

                float alignment = Vector3.Dot(shot.direction, direction);
                if (best.IsValid && (alignment < bestAlignment || (alignment == bestAlignment
                    && (distance > bestDistance || (distance == bestDistance && actor.Hash >= best.Hash)))))
                {
                    continue;
                }
                if (!HasSearchLineOfSight(shot, actor, direction, distance)) { continue; }

                best = actor;
                bestCenter = body.center;
                bestAlignment = alignment;
                bestDistance = distance;
            }
            return best.IsValid ? bestCenter : (Vector3?)null;
        }

        private static bool TryGetSearchDirection(Shot shot, Vector3 center,
            out Vector3 direction, out float distance)
        {
            Vector3 offset = center - shot.position;
            distance = offset.magnitude;
            if (!PositiveFinite(distance) || distance > shot.profile.homingSearchRadius3D)
            {
                direction = default;
                return false;
            }
            direction = offset / distance;
            return true;
        }

        private static bool HasSearchLineOfSight(Shot shot, ActorRef target, Vector3 direction, float distance)
            => !shot.world.Raycast(shot.position, direction, out RaycastHit hit, distance,
                shot.shape.obstructionLayers, QueryTriggerInteraction.Ignore)
                || (GameManager.TryGetCharacterBody(hit.collider, out ActorRef hitActor) && hitActor == target);

        private static void StopHoming(Shot shot)
        {
            shot.canReleaseExplicitLock = false;
            shot.explicitTarget = default;
            shot.automaticTarget = default;
            shot.profile.homingSearchRadius3D = 0f;
        }
    }
}
