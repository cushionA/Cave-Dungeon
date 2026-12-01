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
        [UnityTest]
        public IEnumerator Melee3D_AllocatedStrengthAndSlotRestore_ApplyTheAuthoredWeaponScaling()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            var growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            CharacterActor3D target = CreateActor(_room, "Target", new Vector3(0f, 0.1f, 1.8f));
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            var weapon = CreateEquipment(EquipSlot.Weapon, new EquipmentStatModifiers
            {
                attackBonus = new ElementalStatus { slash = 10 },
                strengthScaling = 100f,
            });
            yield return null;
            GameManager.Equipment.Equip(knight.Actor.Hash, weapon);
            Assert.That(GameManager.Equipment.GetHolder(knight.Actor.Hash).Weapon, Is.SameAs(weapon));
            AttackInfo melee = CreateAttack(AttackShape3D.Melee);

            SaveManager saves = GameManager.Saves;
            Assert.That(saves.Save(0), Is.Not.Null);
            AssertGrowthMeleeDamage(knight, target, melee, 16);

            Assert.That(growth.TryAwardExploration("test-native-strength-scaling", 100), Is.True);
            Assert.That(growth.TryAllocatePoint(StatType.Str), Is.True);
            Assert.That(growth.AllocatedStats.str, Is.EqualTo(1));
            Assert.That(saves.Save(1), Is.Not.Null);
            AssertGrowthMeleeDamage(knight, target, melee, 25);

            Assert.That(saves.Load(0), Is.True);
            Assert.That(growth.AllocatedStats.str, Is.Zero);
            AssertGrowthMeleeDamage(knight, target, melee, 16);

            Assert.That(saves.Load(1), Is.True);
            Assert.That(growth.AllocatedStats.str, Is.EqualTo(1));
            Assert.That(GameManager.Equipment.GetHolder(knight.Actor.Hash).Weapon, Is.SameAs(weapon));
            AssertGrowthMeleeDamage(knight, target, melee, 25);
        }

        private void AssertGrowthMeleeDamage(CharacterActor3D knight, CharacterActor3D target, AttackInfo melee, int damage)
        {
            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            SynchronizeWorld(_room);
            Assert.That(StrikeWithStatus(knight, target, melee), Is.EqualTo(damage));
            Assert.That(Hp(target), Is.EqualTo(k_InitialHp - damage));
        }
    }
}
