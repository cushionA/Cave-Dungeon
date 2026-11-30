using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class ProjectileManager3D
    {
        /// <summary>現在の構えで受けられ、指定時間内に到達する可視の直進弾を探す。</summary>
        internal bool HasIncomingGuardableShot(CharacterActor3D observer, float duration, LayerMask sightObstructions)
        {
            if (_data == null || observer == null || !PositiveFinite(duration)) { return false; }
            float step = Time.fixedDeltaTime;
            // 固定更新ではガードの終了を飛翔体の接触より先に処理する。
            float flightTime = (Mathf.Ceil(duration / step) - 1f) * step;
            if (!PositiveFinite(flightTime)) { return false; }
            ActorRef target = observer.Actor;
            if (!MultiLockTargeting3D.TryGetActor(target, out CharacterActor3D current) || current != observer) { return false; }

            Bounds body = observer.Body.bounds;
            PhysicsScene world = observer.gameObject.scene.GetPhysicsScene();
            CharacterBelong faction = _data.GetFlags(target.Hash).Belong;
            GuardDirection guardDirection = _data.GetCombatStats(target.Hash).guardStats.guardDirection;
            Vector3 facing = observer.Motor.Facing;
            _spatial.Collect(_active, world, body.center, ProjectileSpatialIndex.DefaultQueryRadius,
                _nearby, canCache: !_isTicking);
            try
            {
                foreach (Shot shot in _nearby)
                {
                    if (!CanSimulate(shot) || shot.delay > 0f || shot.groundImpact.HasValue
                        || shot.profile.moveType != BulletMoveType.Straight || shot.profile.acceleration != 0f
                        || (shot.attack.feature & AttackFeature.Unguardable) != 0
                        || !AttackTargetRules.CanAffect(shot.context.Owner, shot.context.Belong,
                            target, faction, AttackTargetRelation.Hostile)
                        || GetTarget(shot, target) != observer) { continue; }

                    Vector3 offset = shot.position - body.center;
                    if (Vector3.Dot(shot.direction, offset) >= 0f) { continue; }
                    Vector3 horizontalOffset = new Vector3(offset.x, 0f, offset.z);
                    if (!GuardJudgmentLogic.IsGuardDirectionValid(guardDirection, Vector3.Dot(facing, horizontalOffset) >= 0f))
                    {
                        continue;
                    }

                    float distance = shot.Speed * Mathf.Min(flightTime, shot.profile.lifeTime - shot.elapsed);
                    if (!PositiveFinite(distance)) { continue; }
                    float sightDistance = offset.magnitude;
                    if (world.Raycast(body.center, offset / sightDistance, sightDistance, sightObstructions, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    float castDistance = Mathf.Min(distance, sightDistance + body.extents.magnitude + shot.shape.projectileRadius);
                    if (FindFirstContact(shot, castDistance).actor == target) { return true; }
                }
                return false;
            }
            finally { _nearby.Clear(); }
        }
    }
}
