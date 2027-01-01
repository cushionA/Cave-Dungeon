using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        private static readonly string[] FireCases = { "area", "air", "barrel", "wall" };

        [UnityTest]
        public IEnumerator FireCooperation_StopsAtFirstContactAndBurstsInTheCorrectWorld(
            [ValueSource(nameof(FireCases))] string mode)
        {
            var sister = CreateActor(_room, "Sister", Vector3.zero, CharacterBelong.Ally);
            Vector3 point = new(0f, mode == "air" ? 4f : 1f, 5f);
            var enemy = CreateActor(_room, "Enemy", point + Vector3.right - Vector3.up * .9f);
            var foreign = CreateActor(_otherRoom, "Other room", enemy.transform.position);
            ExplosiveProp3D prop = null;
            if (mode is "barrel" or "wall") { prop = CreateExplosiveProp(point, out _); }
            if (mode == "wall") { CreateSurface("Cover", new Vector3(0f, 1f, 4f), new Vector3(5f, 4f, .2f)); }
            yield return null;
            SynchronizeWorld(_room);
            GameManager.Projectiles3D.LaunchCooperationFire(sister, point, 0);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            GameManager.Projectiles3D.SimulationTick(.5f);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            if (prop != null) { Assert.AreEqual(mode == "barrel", prop.HasDetonated); }
            if (mode == "wall") { AssertHealthy(enemy); }
            else { Assert.IsTrue(_hits.Exists(h => h.attacker == sister.Actor.Hash && h.defender == enemy.Actor.Hash)); }
            AssertHealthy(foreign);
        }

        private static readonly string[] ThrowCases = { "air", "moving", "up", "down", "wall" };

        [UnityTest]
        public IEnumerator Throw3D_UsesLaunchVelocityAndNeverSteersAfterRelease(
            [ValueSource(nameof(ThrowCases))] string mode)
        {
            var owner = CreateActor(_room, "Knight", Vector3.zero, CharacterBelong.Ally);
            var enemy = CreateActor(_room, "Target", new Vector3(mode == "up" ? .8f : 0f, mode == "air" ? 3f : .1f, mode == "up" ? 2f : 6f));
            if (mode == "wall") { CreateSurface("Wall", new Vector3(0f, 2f, 2f), new Vector3(5f, 6f, .2f)); }
            CreateSurface("Floor", Vector3.down * .5f, new Vector3(40f, 1f, 40f));
            yield return null;
            SynchronizeWorld(_room);
            var shape = new AttackProfile3D { shape = AttackShape3D.Projectile, projectileRadius = .1f,
                targetLayers = LayerMask.GetMask("Enemy"), obstructionLayers = LayerMask.GetMask("Ground") };
            MagicDefinition magic = VisualTestMagic(null);
            magic.bulletProfile.lifeTime = 3f;
            magic.bulletProfile.explodeRadius = 1f;
            var context = AttackContext.Capture(owner.Actor, new ElementalStatus { fire = 30 }, 1f, CharacterBelong.Ally, null);
            Vector3 origin = Vector3.up;
            Vector3? target = mode is "up" or "down" ? null : enemy.Body.bounds.center;
            Vector3 velocity = ProjectileManager3D.ThrowVelocity(origin, Vector3.forward, mode == "up" ? 35f : -35f, 10f, target);
            Vector3? impact = null;
            Assert.IsTrue(GameManager.Projectiles3D.LaunchImpact(owner, origin, velocity, true, shape, magic,
                new AttackMotionData { motionValue = 1f, attackElement = Element.Fire }, context, p => impact = p));
            if (mode == "moving") { enemy.transform.position += Vector3.right * 4f; SynchronizeWorld(_room); }
            GameManager.Projectiles3D.SimulationTick(2f);
            Assert.IsTrue(impact.HasValue);
            if (mode == "air") { Assert.Greater(impact.Value.y, 3f); Assert.AreEqual(1, _hits.Count); }
            else
            {
                AssertHealthy(enemy);
                Assert.AreEqual(0f, impact.Value.x, .01f);
                if (mode == "wall") { Assert.AreEqual(1.8f, impact.Value.z, .02f); }
                else if (mode == "down") { Assert.Less(impact.Value.z, 2f); }
                else { Assert.Greater(impact.Value.z, 6f); }
            }
        }
    }
}
