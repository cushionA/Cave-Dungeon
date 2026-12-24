#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        [UnityTest]
        public IEnumerator GripMoves_SwordAndCinder_ChangeOnlyWhileTwoHandedAndResetOnLoad()
        {
            ActorRef owner = _knight.Actor;
            GameManager.Inventory.Add(4213, ItemCategory.Core, 1, 1);
            GameManager.Inventory.Add(4231, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipCore(4213));
            Assert.IsTrue(_loadout.TryEquipShield(4231));
            WeaponActions single = _loadout.ResolveWeaponActions();
            Assert.AreEqual("強攻撃", single.heavy.attackName);
            Assert.AreEqual(12f, single.lightCombo[2].staminaCost);
            Assert.AreEqual(AttackEquipmentSource.Shield, _loadout.ResolveTechnique(owner).equipmentSource);
            string clue = ExpeditionEquipmentDescription.FromLoadout(_loadout, ItemCategory.Core, 4213);
            StringAssert.Contains("両手", clue);
            StringAssert.Contains("熾火の崩し", clue);

            Assert.IsTrue(_loadout.TrySwitchGrip(owner));
            WeaponActions both = _loadout.ResolveWeaponActions();
            Assert.AreEqual("熾火の崩し", both.heavy.attackName);
            Assert.AreEqual("火断ち", both.lightCombo[2].attackName);
            Assert.AreSame(single.lightCombo[0], _loadout.ResolveWeaponAttack());
            Assert.AreEqual("火走り", _loadout.ResolveTechnique(owner).attackName);
            Assert.IsNull(_loadout.ResolveGuardAttack());
            string detail = ExpeditionEquipmentDescription.FromLoadout(_loadout, ItemCategory.Weapon, 4201);
            StringAssert.Contains("火断ち", detail);
            StringAssert.Contains("熾火の崩し", detail);
            StringAssert.Contains("溜め可", detail);
            StringAssert.Contains($"踏み込み {0.6f:0.##} m", detail);
            StringAssert.Contains("ガード削り 36／アーマー削り 36", detail);
            Assert.IsNotNull(GameManager.Saves.Save(0));

            Assert.IsTrue(_loadout.TryEquipCore(4212));
            StringAssert.DoesNotContain("熾火の崩し", ExpeditionEquipmentDescription.FromLoadout(_loadout, ItemCategory.Weapon, 4201));
            Assert.AreSame(single.heavy, _loadout.ResolveWeaponActions().heavy);
            Assert.AreSame(single.lightCombo[2], _loadout.ResolveWeaponActions().lightCombo[2]);
            Assert.IsTrue(_loadout.TryEquipCore(4213));
            Assert.AreSame(both.heavy, _loadout.ResolveWeaponActions().heavy);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.AreEqual(4213, _loadout.CurrentCoreId);
            Assert.AreSame(single.heavy, _loadout.ResolveWeaponActions().heavy);
            Assert.AreEqual(AttackEquipmentSource.Shield, _loadout.ResolveTechnique(_knight.Actor).equipmentSource);
        }

        [UnityTest]
        public IEnumerator GripMoves_CinderChain_QueuesTheCleaveThenRestartsAtTheFirstSwing()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            ActorRef owner = _knight.Actor;
            GameManager.Inventory.Add(4213, ItemCategory.Core, 1, 1);
            Assert.IsTrue(_loadout.TryEquipCore(4213));
            Assert.IsTrue(_loadout.TrySwitchGrip(owner));
            float stamina = GameManager.Data.GetVitals(owner.Hash).currentStamina;
            yield return Press(GamepadButton.West);
            foreach (float cost in new[] { 5f, 7f, 20f })
            {
                Assert.IsTrue(_execution.GetPrimary(owner.Hash, out ActionExecution swing));
                Assert.AreEqual(cost, swing.definition.staminaCost);
                Assert.IsFalse(_loadout.TrySwitchGrip(owner));
                _execution.Tick(swing.definition.anticipationDuration + swing.definition.activeDuration + 0.01f);
                if (cost < 20f) { yield return Press(GamepadButton.West); }
                _execution.Tick(swing.definition.recoveryDuration);
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(stamina - 32f, GameManager.Data.GetVitals(owner.Hash).currentStamina);
            Assert.IsFalse(_execution.GetPrimary(owner.Hash, out _));
            yield return Press(GamepadButton.West);
            Assert.IsTrue(_execution.GetPrimary(owner.Hash, out ActionExecution restart));
            Assert.AreEqual(5f, restart.definition.staminaCost);
        }

        [UnityTest]
        public IEnumerator GripMoves_CinderHeavy_ChargesInPlaceAndDrainsTheGuardOnce()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            ActorRef owner = _knight.Actor;
            GameManager.Inventory.Add(4213, ItemCategory.Core, 1, 1);
            Assert.IsTrue(_loadout.TryEquipCore(4213));
            Assert.IsTrue(_loadout.TrySwitchGrip(owner));
            _knight.transform.rotation = Quaternion.identity;
            Vector3 start = _knight.transform.position;
            CharacterActor3D target = CreateTarget(start + Vector3.forward * 2.4f, 2000, s_DrillDefense, 500f);
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            Physics.SyncTransforms();
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(target.Actor.Hash, true, out _));
            _execution.Tick(0.3f);
            GameManager.Actions.Tick();
            GameManager.Data.GetResources(target.Actor.Hash).currentStamina = 100f;
            CharacterVitals before = GameManager.Data.GetVitals(target.Actor.Hash);
            float stamina = GameManager.Data.GetVitals(owner.Hash).currentStamina;
            yield return SetTrigger(true);
            long id = AnticipatingInstance();
            _execution.Tick(1.85f);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution hold));
            Assert.AreEqual(AnimationPhase.Charging, hold.phase);
            Assert.AreEqual(start.z, _knight.transform.position.z, 0.01f);
            Assert.AreEqual(before.currentHp, Hp(target));
            Assert.IsFalse(_loadout.TrySwitchGrip(owner));
            // 行動時計は手動。解放から次の Tick までに移動だけが複数回走らないようにする。
            SendPad(default);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution released));
            Assert.AreEqual(2.5f, released.chargeMultiplier);
            Assert.AreEqual(4f * Time.fixedDeltaTime, _knight.transform.position.z - start.z, 0.01f);
            int hits = 0;
            for (int frame = 0; frame < 14; frame++)
            {
                int hp = Hp(target);
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
                if (Hp(target) < hp) { hits++; }
                yield return new WaitForFixedUpdate();
            }
            CharacterVitals after = GameManager.Data.GetVitals(target.Actor.Hash);
            Assert.AreEqual(1, hits);
            Assert.AreEqual(stamina - 30f, GameManager.Data.GetVitals(owner.Hash).currentStamina);
            Assert.AreEqual(36f, before.currentStamina - after.currentStamina);
            Assert.AreEqual(36f, before.currentArmor - after.currentArmor);
            Assert.AreEqual(0.6f, _knight.transform.position.z - start.z, 0.03f);
        }

        [UnityTest]
        public IEnumerator GripMoves_CinderHeavy_LiveSimulationKeepsTheAuthoredStep()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            GameManager.Inventory.Add(4213, ItemCategory.Core, 1, 1);
            Assert.IsTrue(_loadout.TryEquipCore(4213));
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            _knight.transform.rotation = Quaternion.identity;
            Vector3 start = _knight.transform.position;
            GameManager.Instance.enabled = true;
            yield return SetTrigger(true);
            long id = AnticipatingInstance();
            yield return new WaitForSeconds(1.9f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution hold));
            Assert.AreEqual(AnimationPhase.Charging, hold.phase);
            Assert.AreEqual(start.z, _knight.transform.position.z, 0.01f);
            yield return SetTrigger(false);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution released));
            Assert.AreEqual(2.5f, released.chargeMultiplier);
            yield return new WaitForSeconds(0.4f);
            Assert.AreEqual(0.6f, _knight.transform.position.z - start.z, 0.03f);
        }
    }
}
#endif
