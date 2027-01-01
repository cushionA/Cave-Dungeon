using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class GameActionRuntime
    {
        private void CaptureGroundProjectile3D(CharacterActor3D owner, ActorRef primary, CombatExecution combat)
        {
            ProjectileManager3D manager = GameManager.Projectiles3D;
            if (manager == null) { return; }

            float range = combat.magic.groundImpactRange;
            float radius = combat.magic.bulletProfile.explodeRadius;
            Vector3 origin = MultiLockTargeting3D.Origin(owner, combat.attack3D);
            GroundAttack3D impact;
            if (combat.aimPoint is Vector3 point)
            {
                if (!GroundAttack3D.TryBelow(owner, point, range, radius, out impact)) { return; }
            }
            else if (primary.IsValid)
            {
                if (!_spatialTargeting.TryGetCandidate(owner, primary, combat.attack3D, combat.attack.targetPolicy.Resolve(),
                        float.PositiveInfinity, requireSight: false, out Vector3 targetCenter)
                    || !MultiLockTargeting3D.TryGetActor(primary, out CharacterActor3D target)
                    || !GroundAttack3D.TryCreate(target, radius, out impact))
                {
                    return;
                }

                Vector3 offset = impact.Center - owner.Motor.FeetPosition;
                offset.y = 0f;
                if (offset.sqrMagnitude > range * range) { return; }
                if (combat.magic.bulletProfile.spawnAtTarget) { origin = targetCenter; }
            }
            else if (!GroundAttack3D.TryCreateAhead(owner, range, radius, out impact))
            {
                return;
            }

            Scene scene = owner.gameObject.scene;
            if (!manager.CanReachGroundImpact(scene, origin, combat.attack3D, combat.magic, impact))
            {
                return;
            }

            CaptureGroundAttack3D(owner, combat, impact);
        }

        private void ReleaseGroundProjectile3D(CharacterActor3D owner, ActorRef primary, CombatExecution combat,
            in AttackContext context)
        {
            ProjectileManager3D manager = GameManager.Projectiles3D;
            if (manager == null || !combat.groundAttack3D.IsValid)
            {
                ClearGroundWarning(combat);
                return;
            }

            GroundAttackWarning3D.Lease warning = combat.groundImpactWarning;
            combat.groundImpactWarning = default;
            Scene scene = owner.gameObject.scene;
            Vector3 origin = MultiLockTargeting3D.Origin(owner, combat.attack3D);
            if (combat.magic.bulletProfile.spawnAtTarget && primary.IsValid
                && _spatialTargeting.TryGetCandidate(owner, primary, combat.attack3D, context.TargetRelations,
                    float.PositiveInfinity, requireSight: false, out Vector3 targetCenter))
            {
                origin = targetCenter;
            }
            manager.SpawnGroundImpact(scene, origin, combat.attack3D, combat.magic, combat.attack,
                context, primary, combat.groundAttack3D, warning);
        }
    }
}
