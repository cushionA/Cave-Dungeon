using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
        public IEnumerator ProjectileLaunch3D_FollowsAnchorUntilFlightWithoutEarlyContactOrLifetimeUse()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Target", Vector3.forward * 3f);
            Transform anchor = CreateShotAnchor(caster);
            yield return null;
            SynchronizeWorld(_room);

            ProjectileManager3D manager = GameManager.Projectiles3D;
            MagicDefinition magic = VisualTestMagic(null);
            magic.bulletProfile.appearDelay = 0.125f;
            magic.bulletProfile.moveStartDelay = 0.25f;
            magic.bulletProfile.lifeTime = 0.25f;
            AttackProfile3D shape = CreateProjectile(BulletMoveType.Straight).attack3D;
            Assert.IsTrue(manager.Spawn(_room, anchor.position, Vector3.forward, shape, magic, default,
                VisualTestContext(caster), target.Actor));
            GameObject shot = VisualRoots(_room).Single();
            Assert.IsFalse(shot.activeSelf);
            anchor.position = Vector3.up * 3f;
            manager.SimulationTick(0.0625f);
            Assert.AreEqual(anchor.position, shot.transform.position);
            Assert.IsFalse(shot.activeSelf);

            anchor.position = target.Body.bounds.center;
            manager.SimulationTick(0.125f);
            Assert.IsTrue(shot.activeSelf);
            Assert.AreEqual(anchor.position, shot.transform.position);
            Assert.AreEqual(0, manager.CountNearbyHostileProjectiles(target, 5f));
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            anchor.position -= Vector3.forward;
            manager.SimulationTick(0.0625f);
            manager.CollectLockWarnings(target.Actor, warnings);
            Assert.That(warnings, Is.Empty);
            Assert.AreEqual(anchor.position, shot.transform.position);
            AssertHealthy(target);

            anchor.position = Vector3.up;
            manager.SimulationTick(0.1875f);
            Vector3 launched = anchor.position + Vector3.forward * (magic.bulletProfile.speed * 0.0625f);
            Assert.AreEqual(launched, shot.transform.position);
            Assert.AreEqual(1, manager.CountNearbyHostileProjectiles(target, 5f));
            anchor.position += Vector3.right;
            manager.SimulationTick(0.0625f);
            Assert.AreEqual(launched + Vector3.forward * (magic.bulletProfile.speed * 0.0625f), shot.transform.position);
            manager.SimulationTick(0.125f);
            Assert.AreEqual(0, manager.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ProjectileLaunch3D_UsesOneCastForAnchorAndTargetShotsEvenAfterActionInterrupted()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Marked", Vector3.forward * 7f);
            Transform anchor = CreateShotAnchor(caster);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
            attack.category = AttackCategory.Magic;
            attack.mpCost = 7;
            attack.statusEffects = new[] { BuildUp(StatusEffectId.Poison, 40f) };
            attack.projectileInfo.moveStartDelay = 0.3f;
            attack.projectileInfo.additionalShots = new[]
            {
                new BulletProfile { speed = 6f, lifeTime = 2f, appearDelay = 0.12f, moveStartDelay = 0.2f, spawnAtTarget = true },
            };
            int hash = caster.Actor.Hash;
            float mp = GameManager.Data.GetVitals(hash).currentMp;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, target.Actor, out long cast));
            Step(0.19f);
            Step(k_PhysicsStep);
            Assert.AreEqual(2, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(anchor.position, VisualRoots(_room).Single(item => item.activeSelf).transform.position);
            Assert.IsFalse(GameManager.Actions.Execute3D(caster, attack, target.Actor, out _));
            Assert.AreEqual(mp - attack.mpCost, GameManager.Data.GetVitals(hash).currentMp);
            Assert.IsTrue(GameManager.Actions.Execution.Cancel(cast, force: true));

            GameManager.Projectiles3D.SimulationTick(0.15f);
            Assert.IsTrue(VisualRoots(_room).Any(item => item.activeSelf && item.transform.position == target.Body.bounds.center));
            AssertHealthy(target);
            Assert.IsFalse(GameManager.Actions.Execute3D(caster, attack, target.Actor, out _),
                "中断しても連射の待機中には次の射撃を重ねられない");
            GameManager.Projectiles3D.SimulationTick(0.2f);
            AssertSingleHit(caster, target, cast);
            Assert.AreEqual(40f, GameManager.StatusEffects.Store.GetAccumulation(target.Actor.Hash, StatusEffectId.Poison));
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(mp - attack.mpCost, GameManager.Data.GetVitals(hash).currentMp);
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, target.Actor, out _),
                "飛翔中の弾は次の射撃を妨げない");
        }

        [UnityTest]
        public IEnumerator ProjectileLaunch3D_InterruptedVolleyAlsoBlocksAIDetonationUntilLastArrowLeaves()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Enemy", new Vector3(1.2f, 0f, 4f));
            ExplosiveProp3D prop = CreateExplosiveProp(new Vector3(0f, 0.9f, 4f), out _);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo single = CreateProjectile(BulletMoveType.Straight);
            single.attack3D.targetLayers |= LayerMask.GetMask("Default");
            EncounterExplosiveAim3D.Selection aim = new(new EncounterExplosiveAim3D(), caster, target.Actor, prop, 10f);
            Assert.IsTrue(GameManager.Actions.CanAimExplosiveShot3D(caster, single, aim));

            AttackInfo volley = CreateProjectile(BulletMoveType.Straight);
            volley.projectileInfo.projectileCount = 2;
            volley.projectileInfo.moveStartDelay = 0.4f;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, volley, out long cast));
            Step(0.19f);
            Step(k_PhysicsStep);
            Assert.AreEqual(2, GameManager.Projectiles3D.ActiveCount);
            Assert.IsTrue(GameManager.Actions.Execution.Cancel(cast, force: true));
            Assert.IsFalse(GameManager.Actions.CanAimExplosiveShot3D(caster, single, aim));
            Assert.IsFalse(GameManager.Actions.TryExecuteExplosiveShot3D(caster, single, aim, out _));

            GameManager.Projectiles3D.SimulationTick(0.4f);
            Assert.IsTrue(GameManager.Actions.TryExecuteExplosiveShot3D(caster, single, aim, out _));
        }

        [UnityTest]
        public IEnumerator ProjectileLaunch3D_WithoutTargetUsesShooterAndRetiresBothDelaysOnlyOnShooterDeath()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            Transform anchor = CreateShotAnchor(caster);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
            attack.projectileInfo.spawnAtTarget = true;
            attack.projectileInfo.moveStartDelay = 0.3f;
            attack.projectileInfo.additionalShots = new[]
            {
                new BulletProfile { speed = 6f, lifeTime = 2f, appearDelay = 0.4f },
                new BulletProfile { speed = 6f, lifeTime = 2f },
            };
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, out _));
            Step(0.19f);
            Step(k_PhysicsStep);
            Assert.AreEqual(3, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(2, VisualRoots(_room).Count(root => root.activeSelf));
            Assert.IsTrue(VisualRoots(_room).Any(item => item.activeSelf && item.transform.position == anchor.position));
            GameManager.Data.GetResources(caster.Actor.Hash).currentHp = 0;
            GameManager.Projectiles3D.SimulationTick(0.5f);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(1, VisualRoots(_room).Count(root => root.activeSelf));
        }

        [UnityTest]
        public IEnumerator ProjectileLaunch3D_LostTargetFallsBackToAnchorWithoutRetargetingAReplacement()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Previous mark", Vector3.forward * 4f);
            Transform anchor = CreateShotAnchor(caster);
            yield return null;
            SynchronizeWorld(_room);
            ActorRef previous = target.Actor;
            AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
            attack.projectileInfo.spawnAtTarget = true;
            attack.projectileInfo.moveStartDelay = 0.2f;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, previous, out _));
            Step(0.19f);
            target.enabled = false;
            target.enabled = true;
            Assert.AreNotEqual(previous, target.Actor);
            Step(k_PhysicsStep);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(anchor.position, VisualRoots(_room).Single().transform.position);
            Step(0.7f);
            AssertHealthy(target);
        }

        [UnityTest]
        public IEnumerator ProjectileLaunch3D_TargetGroundBurstUsesItsActualOriginAndCancelsTheWarningWithTheCaster()
        {
            CreateAttackFloor("Floor", 0f);
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.up * 0.1f);
            CharacterActor3D target = CreateActor(_room, "Marked", new Vector3(0f, 0.1f, 5f),
                CharacterBelong.Ally, CharacterFeature.Player);
            yield return null;
            Settle(caster, target);
            AttackInfo attack = CreateGroundImpactProjectile();
            attack.projectileInfo.spawnAtTarget = true;
            attack.projectileInfo.moveStartDelay = 0.5f;
            // 射手からは届かず、標的の中心からなら床へ届く寿命にする。
            attack.projectileInfo.lifetime = 0.4f;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, target.Actor, out _));
            Step(0.22f);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(target.Body.bounds.center, VisualRoots(_room).Single().transform.position);
            AssertWarningAt(VisibleWarning(), target.Motor.Ground.Point);
            caster.enabled = false;
            Step(k_PhysicsStep);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            Assert.IsNull(VisibleWarning());
            AssertHealthy(target);
        }

        [UnityTest]
        public IEnumerator ProjectileLaunch3D_ShooterReregistrationCannotInheritOldWindup()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero);
            yield return null;
            MagicDefinition magic = VisualTestMagic(null);
            magic.bulletProfile.spawnDelay = 0.25f;
            ProjectileManager3D manager = GameManager.Projectiles3D;
            AttackProfile3D shape = new() { projectileRadius = 0.1f };
            Assert.IsTrue(manager.Spawn(_room, Vector3.up, Vector3.forward, shape, magic, default,
                VisualTestContext(caster), default));
            ActorRef original = caster.Actor;
            caster.enabled = false;
            caster.enabled = true;
            Assert.AreNotEqual(original, caster.Actor);
            manager.SimulationTick(0.05f);
            Assert.AreEqual(0, manager.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ProjectileLaunch3D_OnlyFallenMarkLosesHomingAndWarning()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D fallen = CreateActor(_room, "Fallen", new Vector3(-3f, 0f, 6f));
            CharacterActor3D survivor = CreateActor(_room, "Survivor", new Vector3(3f, 0f, 6f));
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            attack.category = AttackCategory.Magic;
            attack.projectileInfo.homingSearchRadius3D = 9f;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, new[] { fallen.Actor, survivor.Actor }, out long cast));
            Step(.19f);
            GameManager.Data.GetResources(fallen.Actor.Hash).currentHp = 0;
            GameManager.Events.FireCharacterDeath(fallen.Actor, caster.Actor);
            Step(k_PhysicsStep);
            ProjectileManager3D manager = GameManager.Projectiles3D;
            Assert.AreEqual(2, manager.ActiveCount);
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            manager.CollectLockWarnings(survivor.Actor, warnings);
            Assert.AreEqual(1, warnings.Count);
            survivor.transform.position += Vector3.right * 2f;
            SynchronizeWorld(_room);
            AdvanceProjectileFlight(85);
            AssertSingleHit(caster, survivor, cast);
            Assert.AreEqual(0, manager.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ProjectileLaunch3D_FallenAtCastUsesMovingAnchorWithoutAutomaticHoming()
            => CheckFallenMark(false);

        [UnityTest]
        public IEnumerator ProjectileLaunch3D_FallenDuringLaunchDelayUsesMovingAnchorWithoutAutomaticHoming()
            => CheckFallenMark(true);

        private IEnumerator CheckFallenMark(bool afterCast)
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D target = CreateActor(_room, "Marked", Vector3.forward * 7f);
            CharacterActor3D lure = CreateActor(_room, "Near", new Vector3(2.5f, 0f, 3.8f));
            Transform anchor = CreateShotAnchor(caster);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            attack.category = AttackCategory.Magic;
            attack.projectileInfo.appearDelay = .1f;
            attack.projectileInfo.moveStartDelay = .2f;
            attack.projectileInfo.homingSearchRadius3D = 9f;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, new[] { target.Actor }, out long cast));
            Step(.19f);
            if (afterCast) { Step(k_PhysicsStep); }
            Vector3 fallen = target.transform.position;
            GameManager.Data.GetResources(target.Actor.Hash).currentHp = 0;
            GameManager.Events.FireCharacterDeath(target.Actor, caster.Actor);
            Assert.IsFalse(target.IsAlive);
            if (!afterCast) { Step(k_PhysicsStep); }
            ProjectileManager3D manager = GameManager.Projectiles3D;
            Assert.AreEqual(1, manager.ActiveCount);
            manager.SimulationTick(.15f);
            anchor.position = new Vector3(2.5f, 1f, 1f);
            manager.SimulationTick(.2f);
            GameObject shot = VisualRoots(_room).Single();
            Vector3 trajectory = (shot.transform.position - anchor.position).normalized;
            Vector3 goal = fallen + Vector3.up * .9f;
            Assert.Greater(Vector3.Dot(trajectory, (goal - anchor.position).normalized), .995f);
            anchor.position += Vector3.right;
            for (int i = 0; i < 12; i++) { manager.SimulationTick(.02f); }
            CharacterActor3D crossing = CreateActor(_room, "Crossing", fallen);
            SynchronizeWorld(_room);
            for (int i = 0; i < 40 && manager.ActiveCount > 0; i++) { manager.SimulationTick(.02f); }
            AssertHealthy(lure);
            AssertSingleHit(caster, crossing, cast);
        }

        private static Transform CreateShotAnchor(CharacterActor3D caster)
        {
            Transform visual = new GameObject("Visual").transform;
            visual.SetParent(caster.transform, false);
            typeof(CharacterActor3D).GetField("visualRoot", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(caster, visual);
            Transform anchor = new GameObject("ShotAnchor").transform;
            anchor.SetParent(visual, false);
            anchor.localPosition = new Vector3(0.25f, 1.1f, 0.8f);
            return anchor;
        }
    }
}
