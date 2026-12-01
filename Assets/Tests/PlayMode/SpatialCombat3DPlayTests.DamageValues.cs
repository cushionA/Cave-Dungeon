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
        private static readonly (float multiplier, int expectedDamage)[] AuthoredDamageValues =
        {
            (1.5f, 18),
            (2f, 25),
        };

        [UnityTest]
        public IEnumerator NativeAttacks_UseAuthoredDamageMultiplier(
            [ValueSource(nameof(AuthoredDamageValues))] (float multiplier, int expectedDamage) authored)
        {
            CharacterActor3D attacker = CreateActor(_room, "Attacker", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D meleeTarget = CreateActor(_room, "Melee target", new Vector3(0f, 0.1f, 1.8f));
            CharacterActor3D projectileTarget = CreateActor(_room, "Projectile target", new Vector3(0f, 0.1f, 6f));
            meleeTarget.transform.rotation = Quaternion.LookRotation(Vector3.back);
            projectileTarget.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return null;
            SynchronizeWorld(_room);

            GameManager.Data.GetCombatStats(attacker.Actor.Hash).attack = new ElementalStatus { slash = 20 };
            GameManager.Data.GetCombatStats(meleeTarget.Actor.Hash).defense = new ElementalStatus { slash = 12 };
            GameManager.Data.GetCombatStats(projectileTarget.Actor.Hash).defense = new ElementalStatus { slash = 12 };

            AttackInfo melee = CreateAttack(AttackShape3D.Melee);
            melee.damageMultiplier = authored.multiplier;
            Assert.That(GameManager.Actions.Execute3D(attacker, melee, out long strike), Is.True);
            Step(0.25f);
            AssertSingleHit(attacker, meleeTarget, strike);
            Assert.That(_hits[0].result.totalDamage, Is.EqualTo(authored.expectedDamage), "Melee");

            Step(0.4f);
            meleeTarget.gameObject.SetActive(false);
            SynchronizeWorld(_room);
            _hits.Clear();

            AttackInfo projectile = CreateProjectile(BulletMoveType.Straight);
            projectile.damageMultiplier = authored.multiplier;
            Assert.That(GameManager.Actions.Execute3D(attacker, projectile, out long shot), Is.True);
            Step(0.22f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            Assert.That(_hits, Is.Empty);
            AdvanceProjectileFlight(40);
            AssertSingleHit(attacker, projectileTarget, shot);
            Assert.That(_hits[0].result.totalDamage, Is.EqualTo(authored.expectedDamage), "Projectile");
        }
    }
}
