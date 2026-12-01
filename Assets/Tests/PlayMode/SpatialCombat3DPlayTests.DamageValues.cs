using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
#if UNITY_EDITOR
using UnityEditor;
#endif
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

#if UNITY_EDITOR
        private static readonly (string attack, string weapon, int expectedDamage)[] AuthoredBaseDamageCases =
        {
            ("MineCrossbow3D", "ExpeditionBowEquipment", 16),
            ("MineFlameCircle3D", "ExpeditionBowEquipment", 9),
            ("KnightSword3D", "ExpeditionSwordEquipment", 23),
        };

        [UnityTest]
        public IEnumerator NativeAttacks_UseOnlyAuthoredBaseChannelsAndKeepMatchingEquipmentModifiers(
            [ValueSource(nameof(AuthoredBaseDamageCases))] (string attack, string weapon, int expectedDamage) authored)
        {
            AttackInfo attack = AssetDatabase.LoadAssetAtPath<AttackInfo>(
                $"Assets/MyAsset/Data/PLACEHOLDER_{authored.attack}.asset");
            EquipmentDefinition weapon = AssetDatabase.LoadAssetAtPath<EquipmentDefinition>(
                $"Assets/MyAsset/Data/PLACEHOLDER_{authored.weapon}.asset");
            EquipmentDefinition core = AssetDatabase.LoadAssetAtPath<EquipmentDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionEmberCore.asset");
            Assert.That(attack, Is.Not.Null);
            Assert.That(weapon, Is.Not.Null);
            Assert.That(core, Is.Not.Null);

            bool isProjectile = attack.attack3D.shape == AttackShape3D.Projectile;
            CreateAttackFloor("Shared attack floor", 0f);
            CharacterActor3D attacker = CreateActor(_room, "Attacker", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Target", new Vector3(0f, 0.1f, isProjectile ? 6f : 1.5f));
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return null;
            Settle(attacker, target);

            int owner = attacker.Actor.Hash;
            GameManager.Data.GetBaseStats(owner).combat.attack = new ElementalStatus { slash = 20, pierce = 4, fire = 3 };
            GameManager.Equipment.Equip(owner, weapon);
            GameManager.Equipment.Equip(owner, core);
            ElementalStatus derived = GameManager.Data.GetCombatStats(owner).attack;
            Assert.That(derived.slash, Is.EqualTo(20));
            Assert.That(derived.pierce, Is.EqualTo(authored.weapon == "ExpeditionBowEquipment" ? 16 : 4));
            Assert.That(derived.fire, Is.EqualTo(9));
            GameManager.Data.GetCombatStats(target.Actor.Hash).defense = new ElementalStatus { slash = 12, pierce = 4, fire = 6 };

            Assert.That(GameManager.Actions.Execute3D(attacker, attack, out long instanceId), Is.True);
            if (isProjectile)
            {
                for (int step = 0; step < 70 && GameManager.Projectiles3D.ActiveCount == 0; step++)
                {
                    Step(k_PhysicsStep);
                }
                Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
                Assert.That(_hits, Is.Empty);
                GameManager.Equipment.Unequip(owner, EquipSlot.Weapon);
                Assert.That(GameManager.Data.GetCombatStats(owner).attack.pierce, Is.EqualTo(4));
                AdvanceProjectileFlight(40);
            }
            else
            {
                for (int step = 0; step < 70 && _hits.Count == 0; step++) { Step(k_PhysicsStep); }
            }

            AssertSingleHit(attacker, target, instanceId);
            Assert.That(_hits[0].result.totalDamage, Is.EqualTo(authored.expectedDamage), authored.attack);
        }
#endif
    }
}
