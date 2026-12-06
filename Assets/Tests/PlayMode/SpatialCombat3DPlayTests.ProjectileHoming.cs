using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator HomingProjectile3D_WhenTheLockedDefenderIsInvincible_KeepsTheWarningAndDoesNoDamage()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero);
            CharacterActor3D defender = CreateActor(_room, "Invincible target", Vector3.forward * 5f, CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);

            GameManager.Actions.SetActionEffects(defender.Actor.Hash, new[]
            {
                new ActionEffect { type = ActionEffectType.Invincible, duration = 5f },
            });
            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            Assert.That(GameManager.Actions.Execute3D(caster, attack, new[] { defender.Actor }, out _), Is.True);
            Step(0.22f);

            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(defender.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));

            AdvanceProjectileFlight(55);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            AssertHealthy(defender);
        }

        [UnityTest]
        public IEnumerator HomingProjectile3D_WhenAutoSearchEnabled_ChoosesVisibleHostileInItsWorldWithoutWarning()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 0f));
            CharacterActor3D visible = CreateActor(_room, "Visible", new Vector3(2.8f, 1.8f, 6f), CharacterBelong.Ally);
            CharacterActor3D occluded = CreateActor(_room, "Behind cover", new Vector3(0f, 0.1f, 4f), CharacterBelong.Ally);
            CharacterActor3D friendly = CreateActor(_room, "Same faction", new Vector3(0f, 0.1f, 2f));
            CharacterActor3D distant = CreateActor(_room, "Outside radius", new Vector3(-2.8f, 0.1f, 9.5f), CharacterBelong.Ally);
            CharacterActor3D remote = CreateActor(_otherRoom, "Other world", new Vector3(-0.9f, 0.1f, 3f), CharacterBelong.Ally);
            CreateSurface("Cover", new Vector3(0f, 1f, 2.8f), new Vector3(0.55f, 2f, 0.15f));
            yield return null;
            SynchronizeWorld(_room);
            SynchronizeWorld(_otherRoom);

            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            attack.multiLockRange = 0f;
            attack.projectileInfo.homingSearchRadius3D = 8f;
            Assert.That(GameManager.Actions.Execute3D(caster, attack, out long shot), Is.True);
            Step(0.22f);
            AdvanceProjectileFlight(8);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(visible.Actor, warnings);
            Assert.That(warnings, Is.Empty);

            AdvanceProjectileFlight(55);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            AssertSingleHit(caster, visible, shot);
            AssertHealthy(occluded, friendly, distant, remote);
        }

        [UnityTest]
        public IEnumerator HomingProjectile3D_WhenExplicitTargetGenerationEnds_ReacquiresWithoutAWarning()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 0f));
            CharacterActor3D original = CreateActor(_room, "Original aim", new Vector3(0f, 0.1f, 8f), CharacterBelong.Ally);
            CharacterActor3D fallback = CreateActor(_room, "Fallback", new Vector3(-3f, 0.1f, 6f), CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            attack.multiLockRange = 0f;
            attack.projectileInfo.homingSearchRadius3D = 9f;
            ActorRef originalGeneration = original.Actor;
            Assert.That(GameManager.Actions.Execute3D(caster, attack, originalGeneration, out long shot), Is.True);
            Step(0.22f);
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(originalGeneration, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));

            original.gameObject.SetActive(false);
            original.gameObject.SetActive(true);
            Assert.That(original.Actor, Is.Not.EqualTo(originalGeneration));
            SynchronizeWorld(_room);
            AdvanceProjectileFlight(8);
            GameManager.Projectiles3D.CollectLockWarnings(original.Actor, warnings);
            Assert.That(warnings, Is.Empty);
            GameManager.Projectiles3D.CollectLockWarnings(fallback.Actor, warnings);
            Assert.That(warnings, Is.Empty);

            AdvanceProjectileFlight(55);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            AssertSingleHit(caster, fallback, shot);
            AssertHealthy(original);
        }

        [UnityTest]
        public IEnumerator HomingProjectile3D_WhenAutoTargetLosesSight_ReacquiresOnTheNextFlightTick()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 0f));
            CharacterActor3D original = CreateActor(_room, "First candidate", new Vector3(0f, 0.1f, 7f), CharacterBelong.Ally);
            CharacterActor3D fallback = CreateActor(_room, "Still visible", new Vector3(3f, 0.1f, 6f), CharacterBelong.Ally);
            BoxCollider cover = CreateSurface("Moved into the path", new Vector3(0f, 1f, 4f), new Vector3(0.55f, 2f, 0.15f));
            cover.enabled = false;
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            attack.multiLockRange = 0f;
            attack.projectileInfo.homingSearchRadius3D = 9f;
            Assert.That(GameManager.Actions.Execute3D(caster, attack, out long shot), Is.True);
            // 発射したtickの時間で弾も進むので、初回の飛翔を固定tick一回分にそろえる。
            Step(0.19f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Step(k_PhysicsStep);
            AdvanceProjectileFlight(8);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));

            cover.enabled = true;
            SynchronizeWorld(_room);
            AdvanceProjectileFlight(55);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            AssertSingleHit(caster, fallback, shot);
            AssertHealthy(original);
        }

        [UnityTest]
        public IEnumerator HomingProjectile3D_WhenExplicitLockIsReleased_DoesNotAcquireAnotherTarget()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 0f));
            CharacterActor3D original = CreateActor(_room, "Explicit target", new Vector3(0f, 0.1f, 8f), CharacterBelong.Ally);
            CharacterActor3D fallback = CreateActor(_room, "Automatic candidate", new Vector3(2.5f, 0.1f, 6f), CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            attack.multiLockRange = 0f;
            attack.projectileInfo.homingSearchRadius3D = 9f;
            Assert.That(GameManager.Actions.Execute3D(caster, attack, original.Actor, out _), Is.True);
            Step(0.19f);
            Step(k_PhysicsStep);
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            projectiles.CollectLockWarnings(original.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));
            ulong lease = warnings[0].LeaseId;
            Assert.That(projectiles.ReleaseExplicitLock(lease), Is.True);
            Assert.That(projectiles.ReleaseExplicitLock(lease), Is.False);
            projectiles.CollectLockWarnings(original.Actor, warnings);
            Assert.That(warnings, Is.Empty);

            original.transform.position += Vector3.left * 4f;
            SynchronizeWorld(_room);
            AdvanceProjectileFlight(40);
            Assert.That(projectiles.ActiveCount, Is.EqualTo(1));
            Assert.That(_hits, Is.Empty);
            AdvanceProjectileFlight(40);
            Assert.That(projectiles.ActiveCount, Is.Zero);
            AssertHealthy(original, fallback);
        }

        [UnityTest]
        public IEnumerator HomingProjectile3D_WhenExplicitTargetDies_ReportedLeaseStillStopsAutomaticHoming()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 0f));
            CharacterActor3D original = CreateActor(_room, "Explicit target", new Vector3(0f, 0.1f, 8f), CharacterBelong.Ally);
            CharacterActor3D fallback = CreateActor(_room, "Automatic candidate", new Vector3(2.5f, 0.1f, 6f), CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            attack.multiLockRange = 0f;
            attack.projectileInfo.homingSearchRadius3D = 9f;
            Assert.That(GameManager.Actions.Execute3D(caster, attack, original.Actor, out _), Is.True);
            Step(0.19f);
            Step(k_PhysicsStep);
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            projectiles.CollectLockWarnings(original.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));
            ulong lease = warnings[0].LeaseId;

            GameManager.Data.GetResources(original.Actor.Hash).currentHp = 0;
            Assert.That(original.IsAlive, Is.False);
            Step(k_PhysicsStep);
            Assert.That(projectiles.ActiveCount, Is.EqualTo(1));
            projectiles.CollectLockWarnings(fallback.Actor, warnings);
            Assert.That(warnings, Is.Empty);
            Assert.That(projectiles.ReleaseExplicitLock(lease), Is.True);
            Assert.That(projectiles.ReleaseExplicitLock(lease), Is.False);

            // 解除時の進路から標的を外し、再追尾がなければ当たらない状態にする。
            fallback.transform.position += Vector3.left * 5f;
            SynchronizeWorld(_room);
            AdvanceProjectileFlight(40);
            Assert.That(projectiles.ActiveCount, Is.EqualTo(1));
            AdvanceProjectileFlight(40);
            Assert.That(projectiles.ActiveCount, Is.Zero);
            Assert.That(_hits, Is.Empty);
            AssertHealthy(fallback);
        }

        [UnityTest]
        public IEnumerator HomingProjectile3D_WhenSearchRadiusIsOmitted_PreservesUnaimedStraightFlight()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 0f));
            CharacterActor3D offAxis = CreateActor(_room, "Off axis", new Vector3(3f, 0.1f, 6f), CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            attack.multiLockRange = 0f;
            Assert.That(GameManager.Actions.Execute3D(caster, attack, out _), Is.True);
            Step(0.22f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            AdvanceProjectileFlight(80);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(_hits, Is.Empty);
            AssertHealthy(offAxis);
        }
    }
}
