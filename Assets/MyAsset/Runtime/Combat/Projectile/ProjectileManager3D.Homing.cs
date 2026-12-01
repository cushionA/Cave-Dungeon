using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class ProjectileManager3D
    {
        private CharacterActor3D ResolveAutomaticHomingTarget(Shot shot)
        {
            ActorRegistry actors = GameManager.Actors;
            if (actors == null || shot.profile.moveType != BulletMoveType.Homing
                || shot.profile.homingSearchRadius3D <= 0f)
            {
                return null;
            }

            CharacterActor3D current = GetTarget(shot, shot.automaticTarget);
            if (current != null && TryGetSearchDirection(shot, current, out Vector3 direction, out float distance)
                && HasSearchLineOfSight(shot, current, direction, distance))
            {
                return current;
            }

            CharacterActor3D target = FindAutomaticHomingTarget(shot, actors);
            shot.automaticTarget = target != null ? target.Actor : default;
            return target;
        }

        private CharacterActor3D FindAutomaticHomingTarget(Shot shot, ActorRegistry actors)
        {
            CharacterActor3D best = null;
            float bestAlignment = float.NegativeInfinity;
            float bestDistance = float.PositiveInfinity;
            int count = QueryOverlaps(shot.world, shot.position, shot.profile.homingSearchRadius3D,
                shot.shape.targetLayers);
            for (int i = 0; i < count; i++)
            {
                Collider collider = _overlaps[i];
                _overlaps[i] = null;
                if (collider == null || collider is not CharacterController
                    || !actors.TryGet(collider.gameObject.GetHashCode(), out ActorRef actor)) { continue; }
                CharacterActor3D candidate = GetTarget(shot, actor);
                if (candidate == null || candidate.Body != collider
                    || !TryGetSearchDirection(shot, candidate, out Vector3 direction, out float distance)) { continue; }

                float alignment = Vector3.Dot(shot.direction, direction);
                if (best != null && (alignment < bestAlignment || (alignment == bestAlignment
                    && (distance > bestDistance || (distance == bestDistance && actor.Hash >= best.ObjectHash)))))
                {
                    continue;
                }
                if (!HasSearchLineOfSight(shot, candidate, direction, distance)) { continue; }

                best = candidate;
                bestAlignment = alignment;
                bestDistance = distance;
            }
            return best;
        }

        private static bool TryGetSearchDirection(Shot shot, CharacterActor3D candidate,
            out Vector3 direction, out float distance)
        {
            Vector3 offset = candidate.Body.bounds.center - shot.position;
            distance = offset.magnitude;
            if (!PositiveFinite(distance) || distance > shot.profile.homingSearchRadius3D)
            {
                direction = default;
                return false;
            }
            direction = offset / distance;
            return true;
        }

        private static bool HasSearchLineOfSight(Shot shot, CharacterActor3D target, Vector3 direction, float distance)
            => !shot.world.Raycast(shot.position, direction, out RaycastHit hit, distance,
                shot.shape.obstructionLayers, QueryTriggerInteraction.Ignore) || hit.collider == target.Body;

        private static void StopHoming(Shot shot)
        {
            shot.canReleaseExplicitLock = false;
            shot.explicitTarget = default;
            shot.automaticTarget = default;
            shot.profile.homingSearchRadius3D = 0f;
        }
    }
}
