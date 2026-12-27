using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class PlayerCombatLoadout3DPlayTests
    {
        [UnityTest]
        public IEnumerator Catalyst_RecoveryUsesPowerWithoutMutatingSharedSpell()
        {
            const int weaponId = 1856, spellId = 1857;
            EquipmentDefinition sword = CreateCatalyst();
            SetField(sword, "_catalystScaling", new[]
            {
                new CatalystScaling
                {
                    power = AnimationCurve.Linear(0f, 1.5f, 1f, 1.5f),
                    castTime = AnimationCurve.Linear(0f, 2f, 1f, 2f),
                },
            });
            AttackInfo spell = CreateProjectile("Restoration", AttackCategory.Magic, 4, k_CastWindup);
            spell.durationMode = ActionDurationMode.Fixed;
            spell.duration = .35f;
            spell.magicType = MagicType.Recover;
            spell.healAmount = 24;
            SetField(sword, "_weaponActions", new WeaponActions { heavy = spell });
            PlayerCombatLoadout3D loadout = CreateKnight(
                weapons: new[] { Weapon(weaponId, sword, CreateProjectile("Light", AttackCategory.Ranged)) },
                spells: new[] { Spell(spellId, spell) });
            GameManager.Inventory.Add(weaponId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(spellId, ItemCategory.PlayerMagic, 1, 1);
            CharacterActor3D ally = CreateActor("Ally", Vector3.forward * 5f, CharacterBelong.Ally, CharacterFeature.Minion);
            ally.gameObject.SetActive(true);
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.IsTrue(loadout.TryEquipWeapon(weaponId));
            Assert.IsTrue(loadout.TryAssignSpell(0, spellId));
            StringAssert.Contains("HP 36", ExpeditionEquipmentDescription.FromLoadout(loadout, ItemCategory.PlayerMagic, spellId));
            GameManager.Data.GetResources(ally.Actor.Hash).currentHp = 40;
            SetMp(8f);
            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution cast));
            Assert.AreEqual(.55f, cast.definition.duration, .0001f);
            execution.Tick(.35f);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            execution.Tick(.06f);
            Fly();
            Assert.AreEqual(76, Hp(ally));
            Assert.AreEqual(24, spell.healAmount);
        }

        [UnityTest]
        public IEnumerator Catalyst_SameSpellUsesOnlyTheCurrentWeaponForCostWindupHitAndDuration()
        {
            const int enhanced = 1850, neutral = 1851, spellId = 1852;
            AttackInfo light = CreateProjectile("Sword", AttackCategory.Ranged);
            AttackInfo spell = CreateProjectile("Chill", AttackCategory.Magic, 9, k_CastWindup);
            spell.statusEffects = new[] { Effect(StatusEffectId.Slow) };
            EquipmentDefinition sword = CreateCatalyst(spell);
            SetField(sword, "_catalystScaling", new[]
            {
                new CatalystScaling
                {
                    power = Constant(1.5f), castTime = Constant(.5f),
                    effectDuration = Constant(2f), manaCost = Constant(.75f),
                },
            });
            SetField(sword, "_onHitStatusEffects", new[] { Effect(StatusEffectId.Silence) });
            PlayerCombatLoadout3D loadout = CreateKnight(
                weapons: new[] { Weapon(enhanced, sword, light), Weapon(neutral, CreateCatalyst(spell), light) },
                spells: new[] { Spell(spellId, spell) });
            GameManager.Inventory.Add(enhanced, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(neutral, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(spellId, ItemCategory.PlayerMagic, 1, 1);
            CharacterActor3D first = CreateTarget("Enhanced", Vector3.forward * 5f);
            CharacterActor3D second = CreateTarget("Neutral", new Vector3(4f, 0f, 5f));
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.IsTrue(loadout.TryEquipWeapon(enhanced));
            Assert.IsTrue(loadout.TryAssignSpell(0, spellId));
            StringAssert.Contains("消費MP 6.75", ExpeditionEquipmentDescription.FromLoadout(loadout, ItemCategory.PlayerMagic, spellId));
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            SetMp(6.5f);
            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            AssertNoCast(execution, 6.5f);
            SetMp(6.75f);
            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0f, Mp());
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            execution.Tick(k_CastWindup * .5f);
            Fly();
            Assert.AreEqual(85, Hp(first));
            Assert.AreEqual(10f, GameManager.StatusEffects.Store.GetRemainingTime(first.Actor.Hash, StatusEffectId.Slow));
            Assert.AreEqual(5f, GameManager.StatusEffects.Store.GetRemainingTime(first.Actor.Hash, StatusEffectId.Silence));
            execution.Tick(.5f);

            Assert.IsTrue(loadout.TryEquipWeapon(neutral));
            first.transform.position += Vector3.left * 4f;
            second.transform.position = Vector3.forward * 5f;
            SetMp(20f);
            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(11f, Mp());
            execution.Tick(k_CastWindup * .5f);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            execution.Tick(k_CastWindup * .5f);
            Fly();
            Assert.AreEqual(90, Hp(second));
            Assert.AreEqual(5f, GameManager.StatusEffects.Store.GetRemainingTime(second.Actor.Hash, StatusEffectId.Slow));
            Assert.AreEqual(0f, GameManager.StatusEffects.Store.GetRemainingTime(second.Actor.Hash, StatusEffectId.Silence));

            static AnimationCurve Constant(float value) => AnimationCurve.Linear(0f, value, 1f, value);
            StatusEffectApplication Effect(StatusEffectId id)
            {
                StatusEffectDefinition status = ScriptableObject.CreateInstance<StatusEffectDefinition>();
                _assets.Add(status);
                status.effect = id;
                status.modifier = .5f;
                status.duration = 5f;
                return new StatusEffectApplication { definition = status, mode = StatusEffectApplicationMode.Immediate };
            }
        }

        [UnityTest]
        public IEnumerator Catalyst_ChangingSpellOrWeaponCancelsQueuedCastEvenIfChangedBack()
        {
            const int first = 1853, second = 1854, spellId = 1855;
            AttackInfo light = CreateProjectile("Sword", AttackCategory.Ranged);
            AttackInfo spell = CreateProjectile("Spark", AttackCategory.Magic, 3, k_CastWindup);
            PlayerCombatLoadout3D loadout = CreateKnight(
                weapons: new[] { Weapon(first, CreateCatalyst(spell), light), Weapon(second, CreateCatalyst(spell), light) },
                spells: new[] { Spell(spellId, spell) });
            GameManager.Inventory.Add(first, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(second, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(spellId, ItemCategory.PlayerMagic, 1, 1);
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.IsTrue(loadout.TryEquipWeapon(first));
            Assert.IsTrue(loadout.TryAssignSpell(0, spellId));
            SetMp(15f);
            Tap(GamepadButton.RightTrigger);
            Assert.IsTrue(loadout.TryClearSpell(0));
            Assert.IsTrue(loadout.TryAssignSpell(0, spellId));
            yield return new WaitForFixedUpdate();
            AssertNoCast(GameManager.Actions.Execution, 15f);
            Tap(GamepadButton.RightTrigger);
            Assert.IsTrue(loadout.TryEquipWeapon(second));
            Assert.IsTrue(loadout.TryEquipWeapon(first));
            yield return new WaitForFixedUpdate();
            AssertNoCast(GameManager.Actions.Execution, 15f);
        }
    }
}
