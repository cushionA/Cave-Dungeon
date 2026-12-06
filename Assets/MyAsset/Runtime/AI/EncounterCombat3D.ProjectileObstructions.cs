using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class EncounterCombat3D
    {
        private const float ObstructedShotRetry = 0.25f;
        private const float FiringPositionArrivalSquared = 0.01f;
        private const int FiringPositionProbeCount = 4;

        private ulong _projectileFeedbackGeneration;

        internal struct BlockedShot
        {
            internal EncounterCombat3D Encounter;
            internal ulong EncounterGeneration;
            internal ActorRef Target;
            internal AttackInfo Attack;
            internal AttackProfile3D Profile;
            internal AttackContext Context;
            internal float Range;
            internal float RetryAt;
            internal Vector3 FeetAtPlan;
            internal Vector3? Destination;
        }

        internal readonly struct ProjectileObstructionRecipient
        {
            private readonly EncounterCombat3D _encounter;
            private readonly EncounterCombatant3D _member;
            private readonly ulong _generation;
            private readonly AttackInfo _attack;
            private readonly Vector3 _feetAtLaunch;

            internal ProjectileObstructionRecipient(EncounterCombat3D encounter, EncounterCombatant3D member)
            {
                _encounter = encounter;
                _member = member;
                _generation = encounter._projectileFeedbackGeneration;
                _attack = member.Attack;
                _feetAtLaunch = member.Actor.Motor.FeetPosition;
            }

            internal void Report(in AttackContext context, ActorRef target, in AttackProfile3D profile, float range)
            {
                if (_encounter == null || _member == null || !target.IsValid || !float.IsFinite(range)) { return; }
                _encounter.SyncKnowledgeAttempt();
                CharacterActor3D shooter = _member.Actor;
                if (_generation != _encounter._projectileFeedbackGeneration || _member.Attack != _attack
                    || shooter.Actor != context.Owner || !_encounter.Drives(shooter)
                    || Faction(shooter) != context.Belong
                    || !CloseTo(shooter.Motor.FeetPosition, _feetAtLaunch)) { return; }

                BlockedShot previous = _member.ProjectileBlocked;
                if (previous.Encounter == _encounter && previous.EncounterGeneration == _generation
                    && previous.Context.Owner == context.Owner && previous.Target == target
                    && previous.Attack == _attack
                    && (previous.Destination.HasValue || CloseTo(previous.FeetAtPlan, _feetAtLaunch))) { return; }

                _member.ProjectileBlocked = new BlockedShot
                {
                    Encounter = _encounter,
                    EncounterGeneration = _generation,
                    Target = target,
                    Attack = _attack,
                    Profile = profile,
                    Context = context,
                    Range = range,
                    FeetAtPlan = _feetAtLaunch,
                };
            }
        }

        internal static ProjectileObstructionRecipient CaptureProjectileObstructionRecipient(CharacterActor3D shooter)
        {
            if (s_EnabledEncounters.Count == 0 || !shooter.TryGetComponent(out EncounterCombatant3D member)
                || member.Attack == null || member.Attack.attack3D.shape != AttackShape3D.Projectile) { return default; }

            EncounterCombat3D source = null;
            foreach (EncounterCombat3D encounter in s_EnabledEncounters)
            {
                if (!encounter.Drives(shooter)) { continue; }
                if (source != null) { return default; }
                source = encounter;
            }
            if (source == null) { return default; }
            source.SyncKnowledgeAttempt();
            return new ProjectileObstructionRecipient(source, member);
        }

        private bool TryMoveFromObstructedShot(EncounterCombatant3D member, in EncounterSighting3D sighting,
            ActorRef primaryTarget, GameActionRuntime actions, out Vector3 move)
        {
            move = Vector3.zero;
            BlockedShot blocked = member.ProjectileBlocked;
            if (blocked.Encounter != this) { return false; }
            CharacterActor3D shooter = member.Actor;
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            Vector3 feet = shooter.Motor.FeetPosition;
            if (blocked.EncounterGeneration != _projectileFeedbackGeneration
                || blocked.Context.Owner != shooter.Actor
                || blocked.Attack != member.Attack || Faction(shooter) != blocked.Context.Belong
                || (blocked.Target != sighting.Target && sighting.Target == primaryTarget)
                || !blocked.Destination.HasValue && !CloseTo(feet, blocked.FeetAtPlan))
            {
                member.ProjectileBlocked = default;
                return false;
            }
            if (blocked.Target != sighting.Target || projectiles == null || !TargetAtReport(sighting)) { return false; }

            if (actions.IsPrimaryExecuting(shooter.Actor.Hash)) { return true; }
            if (Time.fixedTime < blocked.RetryAt) { return false; }
            if (blocked.Destination is Vector3 destination && (feet - destination).sqrMagnitude > FiringPositionArrivalSquared)
            {
                move = EncounterApproachRoutes3D.WalkStepTowardPoint(shooter, destination, 0f,
                    approachGroundLayers, obstructionLayers);
                if (move != Vector3.zero) { return true; }
            }

            Vector3 muzzleOffset = Vector3.Scale(shooter.transform.lossyScale, blocked.Profile.localCenter);
            if (CanShootFrom(projectiles, blocked, sighting, feet, muzzleOffset))
            {
                member.ProjectileBlocked = default;
                return false;
            }

            blocked.FeetAtPlan = feet;
            blocked.Destination = FindFiringPosition(projectiles, blocked, sighting, member, feet, muzzleOffset);
            if (blocked.Destination is Vector3 next)
            {
                move = EncounterApproachRoutes3D.WalkStepTowardPoint(shooter, next, 0f, approachGroundLayers, obstructionLayers);
            }
            if (move == Vector3.zero)
            {
                // 通行できない間も従来の射撃を続け、位置の再探索は間隔を空ける。
                blocked.Destination = null;
                blocked.RetryAt = Time.fixedTime + ObstructedShotRetry;
            }
            member.ProjectileBlocked = blocked;
            return move != Vector3.zero;
        }

        private Vector3? FindFiringPosition(ProjectileManager3D projectiles, in BlockedShot blocked,
            in EncounterSighting3D sighting, EncounterCombatant3D member, Vector3 feet, Vector3 muzzleOffset)
        {
            Vector3 right = Vector3.Cross(Vector3.up, Horizontal(sighting.Position - feet)).normalized;
            if (right == Vector3.zero) { return null; }
            for (int distance = 1; distance <= FiringPositionProbeCount; distance++)
            {
                if (TryFiringPosition(projectiles, blocked, sighting, member, feet + right * distance, muzzleOffset, out Vector3 point)
                    || TryFiringPosition(projectiles, blocked, sighting, member, feet - right * distance, muzzleOffset, out point))
                {
                    return point;
                }
            }
            return null;
        }

        private bool TryFiringPosition(ProjectileManager3D projectiles, in BlockedShot blocked,
            in EncounterSighting3D sighting, EncounterCombatant3D member, Vector3 candidate, Vector3 muzzleOffset, out Vector3 point)
        {
            return EncounterApproachRoutes3D.TryGetDirectWalkDestination(member.Actor, candidate,
                    approachGroundLayers, obstructionLayers, out point)
                && (sighting.Position - point).sqrMagnitude <= member.AttackRange * member.AttackRange
                && CanShootFrom(projectiles, blocked, sighting, point, muzzleOffset);
        }

        private static bool CanShootFrom(ProjectileManager3D projectiles, in BlockedShot blocked,
            in EncounterSighting3D sighting, Vector3 feet, Vector3 muzzleOffset)
        {
            // 発射の受付と同じ向きで銃口を置き、実弾と同じ半径・接触順で標的までを調べる。
            Vector3 forward = Horizontal(sighting.Position - feet);
            if (forward.sqrMagnitude <= 0.001f) { return false; }
            Vector3 muzzle = feet + Quaternion.LookRotation(forward) * muzzleOffset;
            return projectiles.CanReachTargetFrom(sighting.World, muzzle, sighting.TargetCenter, blocked.Profile,
                blocked.Context, sighting.Target, blocked.Range);
        }
    }
}
