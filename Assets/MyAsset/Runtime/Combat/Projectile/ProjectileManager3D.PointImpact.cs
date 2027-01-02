using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class ProjectileManager3D
    {
        private const float ThrowGravity = 18f;
        internal const float FireRange = 18f;
        internal const float FireRadius = 2f;
        private readonly List<(ExplosiveProp3D prop, ulong generation)> _impactProps = new();

        internal static Vector3 ThrowVelocity(Vector3 origin, Vector3 facing, float pitch, float speed, Vector3? target)
        {
            if (target is Vector3 point)
            {
                Vector3 delta = point - origin;
                // 上昇後に相手の高さを通る飛行時間を確保し、投げた瞬間の位置で固定する。
                float time = Mathf.Max(Mathf.Max(.45f, delta.magnitude / speed),
                    Mathf.Sqrt(2f * Mathf.Max(0f, delta.y) / ThrowGravity) + .3f);
                return delta / time + Vector3.up * (ThrowGravity * time * .5f);
            }
            float angle = pitch * Mathf.Deg2Rad;
            return (Vector3.ProjectOnPlane(facing, Vector3.up).normalized * Mathf.Cos(angle)
                + Vector3.up * Mathf.Sin(angle)) * speed;
        }

        internal bool LaunchImpact(CharacterActor3D owner, Vector3 origin, Vector3 velocity, bool thrown,
            in AttackProfile3D shape, in MagicDefinition magic, in AttackMotionData attack, in AttackContext context,
            Action<Vector3> present = null)
        {
            BulletProfile profile = magic.bulletProfile;
            profile.speed = velocity.magnitude;
            profile.moveType = BulletMoveType.Straight;
            profile.acceleration = profile.homingSearchRadius3D = 0f;
            Shot shot = CreateShot(owner.gameObject.scene, origin, velocity, shape, magic, profile, attack, context, default);
            if (shot == null) { return false; }
            if (thrown) { shot.throwVelocity = velocity; }
            shot.burstOnStop = true;
            shot.presentImpact = present;
            GroundAttackWarning3D.Lease warning = default;
            return ActivateShot(shot, GameManager.ResolveCombatPrefab3D(magic.projectilePrefabGuid,
                magic.projectilePrefab), ref warning);
        }

        internal static readonly AttackProfile3D FireShape = new AttackProfile3D
        {
            shape = AttackShape3D.Projectile, localCenter = Vector3.up, projectileRadius = .14f,
            targetLayers = (1 << 8) | 1, obstructionLayers = 1 << 6, // Enemy・爆発物と Ground
        };

        internal Vector3 PredictContact(CharacterActor3D shooter, in AttackProfile3D shape, Vector3 point)
        {
            Vector3 origin = MultiLockTargeting3D.Origin(shooter, shape);
            Vector3 delta = point - origin;
            if (delta.sqrMagnitude < .0001f) { return origin; }
            AttackContext context = AttackContext.Capture(shooter.Actor, default, 1f,
                _data.GetFlags(shooter.ObjectHash).Belong, null);
            var trace = new ContactTrace(shooter.gameObject.scene.GetPhysicsScene(), origin, delta.normalized,
                shape, context);
            Contact hit = FindFirstContact(trace, delta.magnitude);
            return hit.found ? origin + delta.normalized * hit.distance : point;
        }

        internal void LaunchCooperationFire(CharacterActor3D sister, Vector3 point, long actionId)
        {
            Vector3 origin = MultiLockTargeting3D.Origin(sister, FireShape);
            Vector3 delta = point - origin;
            const float speed = 14f;
            var magic = new MagicDefinition
            {
                magicType = MagicType.Attack,
                bulletProfile = new BulletProfile { lifeTime = delta.magnitude / speed, explodeRadius = FireRadius },
            };
            var attack = new AttackMotionData
            {
                actionInstanceId = actionId, motionValue = _data.GetGrowth(sister.ObjectHash).MagicMultiplier,
                attackElement = Element.Fire,
            };
            var context = AttackContext.Capture(sister.Actor, new ElementalStatus { fire = 30 }, 1f,
                _data.GetFlags(sister.ObjectHash).Belong, null);
            LaunchImpact(sister, origin, delta.normalized * speed, false, FireShape, magic, attack, context);
        }

        private void BurstAtContact(Shot shot, Vector3 center, ActorRef direct = default)
        {
            if (_data == null || !shot.world.IsValid() || !shot.scene.isLoaded) { return; }
            CollectBurstTargets(shot, direct, center);
            try
            {
                float radius = shot.profile.explodeRadius;
                int count = QueryOverlaps(shot.world, center, radius, shot.shape.targetLayers);
                for (int i = 0; i < count; i++)
                {
                    Collider hit = _overlaps[i];
                    _overlaps[i] = null;
                    ExplosiveProp3D prop = ExplosiveProp3D.FindLiveContact(hit);
                    if (prop == null || !shot.explosiveContact.Allows(hit)) { continue; }
                    Vector3 offset = hit.ClosestPoint(center) - center;
                    if (offset.sqrMagnitude > .0001f && shot.world.Raycast(center, offset.normalized, offset.magnitude,
                        shot.shape.obstructionLayers, QueryTriggerInteraction.Ignore)) { continue; }
                    _impactProps.Add((prop, prop.Generation));
                }
                shot.presentImpact?.Invoke(center);
                if (direct.IsValid) { ApplyDamage(shot, GetTarget(shot, direct), direct, center, shot.direction); }
                foreach (ActorRef actor in _impactTargets)
                {
                    ApplyDamage(shot, GetTarget(shot, actor), actor, center);
                }
                foreach (var (prop, generation) in _impactProps)
                {
                    if (prop != null && prop.Generation == generation)
                    {
                        shot.explosiveContact.TryDetonate(prop, shot.context, shot.scene, shot.world, shot.attack.actionInstanceId);
                    }
                }
            }
            finally { _impactTargets.Clear(); _impactProps.Clear(); }
        }
    }
}
