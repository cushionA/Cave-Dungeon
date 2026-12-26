#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        [UnityTest]
        public IEnumerator ExpeditionLoot_HeavyCrossbow_ScalesWithStrengthGripAndDodgeWeight()
        {
            GameManager.Inventory.Add(4203, ItemCategory.Weapon, 1, 1);
            ActorRef owner = _knight.Actor;
            PlayerProgression3D growth = _knight.GetComponent<PlayerProgression3D>();
            Assert.IsTrue(growth.TryAwardExploration("heavy-crossbow", 1000));
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CrossbowId));
            float lightSpeed = DodgeSpeed();
            Assert.IsTrue(_loadout.TryEquipWeapon(4203));
            Assert.AreEqual(6, GameManager.Data.GetEquipmentStatus(owner.Hash).totalWeight);
            Assert.AreEqual(10, GameManager.Data.GetCombatStats(owner.Hash).attack.pierce);
            Assert.AreEqual(lightSpeed * 0.88f, DodgeSpeed(), 0.001f);
            for (int point = 0; point < 4; point++) { Assert.IsTrue(growth.TryAllocatePoint(StatType.Str)); }
            Assert.AreEqual(14, GameManager.Data.GetCombatStats(owner.Hash).attack.pierce);
            Assert.IsTrue(_loadout.TrySwitchGrip(owner));
            Assert.AreEqual(16, GameManager.Data.GetCombatStats(owner.Hash).attack.pierce);
            StringAssert.Contains("筋力", ExpeditionEquipmentDescription.FromLoadout(_loadout, ItemCategory.Weapon, 4203));
            yield return CheckLootHit(false, new ElementalStatus { pierce = 24 }, 0);
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CrossbowId));
            Assert.AreEqual(12, GameManager.Data.GetCombatStats(owner.Hash).attack.pierce);
            Assert.AreEqual(lightSpeed, DodgeSpeed(), 0.001f);

            float DodgeSpeed()
            {
                Assert.IsTrue(GameManager.Actions.TryPlayerDodge3D(owner, Vector2.up, 0, out long id));
                Assert.IsTrue(GameManager.Actions.TryGetDodge3DMovement(owner, id, out Vector3 velocity));
                _execution.Tick(1f);
                return velocity.magnitude;
            }
        }

        [UnityTest]
        public IEnumerator ExpeditionLoot_CinderAndCloseCircle_TradeRangeAndManaForIntelligenceDamage()
        {
            GameManager.Inventory.Add(4213, ItemCategory.Core, 1, 1);
            GameManager.Inventory.Add(4223, ItemCategory.PlayerMagic, 1, 1);
            ActorRef owner = _knight.Actor;
            Assert.IsTrue(_loadout.TryEquipCore(4213));
            Assert.AreEqual(7, GameManager.Data.GetCombatStats(owner.Hash).attack.fire);
            Assert.AreEqual(50, GameManager.Data.GetVitals(owner.Hash).maxMp);
            Assert.AreEqual("火走り", _loadout.ResolveTechnique(owner).attackName);
            PlayerProgression3D growth = _knight.GetComponent<PlayerProgression3D>();
            Assert.IsTrue(growth.TryAwardExploration("close-flame-circle", 1000));
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Intel));
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Intel));
            Assert.AreEqual(8, GameManager.Data.GetCombatStats(owner.Hash).attack.fire);
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CatalystSword));
            Assert.IsTrue(_loadout.TryAssignSpell(0, 4223));
            Assert.IsTrue(_loadout.TrySelectSpellSlot(0));
            AttackInfo spell = _loadout.ResolveSpellAttack();
            Assert.AreEqual(1.8f, spell.attack3D.radius);
            Assert.AreEqual(0.45f, spell.GetMotion().preMotionDuration);
            Assert.IsNotNull(GameManager.Saves.Save(0));
            yield return CheckLootHit(true, new ElementalStatus { fire = 24 }, 8);
            Assert.IsTrue(_loadout.TryEquipCore(4212));
            Assert.AreEqual(6, GameManager.Data.GetCombatStats(owner.Hash).attack.fire);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(4213, _loadout.CurrentCoreId);
            Assert.AreSame(spell, _loadout.ResolveSpellAttack());
            Assert.AreEqual(8, GameManager.Data.GetCombatStats(_knight.Actor.Hash).attack.fire);
        }

        [UnityTest]
        public IEnumerator ExpeditionVolley_LootPairOnly_PaysOnceAndHitsThreeTimesAtIntervals()
        {
            GameManager.Inventory.Add(4203, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(4213, ItemCategory.Core, 1, 1);
            ActorRef owner = _knight.Actor;
            Assert.IsTrue(_loadout.TryEquipCore(4213));
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CrossbowId));
            Assert.IsNull(_loadout.ResolveTechnique(owner));
            Assert.IsTrue(_loadout.TryEquipWeapon(4203));
            AttackInfo art = _loadout.ResolveTechnique(owner);
            Assert.IsNotNull(art);
            Assert.AreEqual("三連火矢", art.attackName);
            Vector3 start = _knight.transform.position;
            PlayerInput input = _knight.GetComponent<PlayerInput>();
            CharacterActor3D target = PrepareSpellTarget(input, start);
            ExpeditionSavePoint3D.PlaceKnight(_knight, start, Quaternion.LookRotation(Vector3.right));
            yield return new WaitForFixedUpdate();
            CharacterVitals before = GameManager.Data.GetVitals(owner.Hash);
            int hp = Hp(target);
            SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
            Assert.IsTrue(input.actions["Player/WeaponSkill"].IsPressed());
            yield return new WaitForFixedUpdate();
            long id = AnticipatingInstance();
            SendPad(new GamepadState());
            _execution.Tick(art.GetMotion().preMotionDuration + k_ActiveSampleOffset);
            Assert.AreEqual(3, GameManager.Projectiles3D.ActiveCount);
            for (int shot = 1; shot <= 3; shot++)
            {
                for (int frame = 0; frame < 7; frame++) { GameManager.Projectiles3D.SimulationTick(0.02f); }
                Assert.AreEqual(3 - shot, GameManager.Projectiles3D.ActiveCount);
                Assert.AreEqual(9 * shot, hp - Hp(target));
            }
            _execution.Tick(1f);
            Assert.IsFalse(_execution.TryGetInstance(id, out _));
            CharacterVitals after = GameManager.Data.GetVitals(owner.Hash);
            Assert.AreEqual(before.currentMp - 6, after.currentMp);
            Assert.AreEqual(before.currentStamina - 12f, after.currentStamina);
            Assert.IsTrue(_loadout.TryEquipCore(4212));
            Assert.IsNull(_loadout.ResolveTechnique(owner));
        }

        [UnityTest]
        public IEnumerator ExpeditionLoot_StartingCrossbow_DexterityScalesOnlyTheLightWeapon()
        {
            PlayerProgression3D growth = _knight.GetComponent<PlayerProgression3D>();
            Assert.IsTrue(growth.TryAwardExploration("crossbow-dex", 1000));
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CrossbowId));
            int hash = _knight.Actor.Hash;
            Assert.AreEqual(12, GameManager.Data.GetCombatStats(hash).attack.pierce);
            for (int point = 1; point <= 3; point++)
            {
                Assert.IsTrue(growth.TryAllocatePoint(StatType.Dex));
                Assert.AreEqual(12 + point, GameManager.Data.GetCombatStats(hash).attack.pierce);
            }
            StringAssert.Contains("技量", ExpeditionEquipmentDescription.FromLoadout(_loadout, ItemCategory.Weapon, k_CrossbowId));
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            Assert.AreEqual(15, GameManager.Data.GetCombatStats(hash).attack.pierce);
            yield return CheckLootHit(false, new ElementalStatus { pierce = 23 }, 0);
            GameManager.Inventory.Add(4203, ItemCategory.Weapon, 1, 1);
            Assert.IsTrue(_loadout.TryEquipWeapon(4203));
            Assert.AreEqual(10, GameManager.Data.GetCombatStats(hash).attack.pierce);
        }

        private IEnumerator CheckLootHit(bool cast, ElementalStatus expected, int cost)
        {
            Vector3 start = _knight.transform.position;
            CharacterActor3D target = PrepareSpellTarget(_knight.GetComponent<PlayerInput>(), start);
            ExpeditionSavePoint3D.PlaceKnight(_knight, start, Quaternion.LookRotation(Vector3.right));
            yield return new WaitForFixedUpdate();
            float mp = GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp;
            int hp = Hp(target);
            yield return Press(cast ? GamepadButton.RightTrigger : GamepadButton.West);
            long id = AnticipatingInstance();
            _execution.Tick(1f);
            for (int i = 0; i < 40 && GameManager.Projectiles3D.ActiveCount > 0; i++)
            {
                GameManager.Projectiles3D.SimulationTick(Time.fixedDeltaTime);
            }
            Assert.IsFalse(_execution.TryGetInstance(id, out _));
            Assert.AreEqual(DamageCalculator.CalculateTotalDamage(expected, cast ? 1.06f : 1f, s_DrillDefense), hp - Hp(target));
            Assert.AreEqual(mp - cost * (cast ? .976f : 1f), GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp, .0001f);
        }
    }
}
#endif
