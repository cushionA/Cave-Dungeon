#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        [UnityTest]
        public IEnumerator ExpeditionEmber_MatchingSwordOnly_ChangesSwingAndRestoresSavedEquipmentAndStats()
        {
            ActorRef owner = _knight.Actor;
            WeaponActions ordinary = _loadout.ResolveWeaponActions();
            int count = GameManager.Inventory.GetCount(k_SwordId, ItemCategory.Weapon);
            VisualElement panel = OpenPreparation();
            Choose(panel, "loadout-tab-cores");
            Choose(panel, "loadout-core-4212");
            string detail = panel.Q<Label>("loadout-active-technique").text;
            StringAssert.Contains("火走り", detail);
            StringAssert.Contains("消費MP 5", detail);
            StringAssert.Contains("消費スタミナ 10", detail);
            StringAssert.Contains("弱派生 返し斬り", detail);
            StringAssert.Contains("強派生 火断ち", detail);
            Choose(panel, "loadout-close");

            WeaponActions paired = _loadout.ResolveWeaponActions();
            AttackInfo swing = paired.lightCombo[0];
            Assert.IsNotNull(swing.GetMotion().activeClip);
            Assert.AreNotSame(ordinary.lightCombo[0].GetMotion().activeClip, swing.GetMotion().activeClip);
            Assert.AreEqual(ordinary.lightCombo[0].damageMultiplier, swing.damageMultiplier);
            Assert.AreEqual(ordinary.lightCombo[0].staminaCost, swing.staminaCost);
            Assert.AreSame(ordinary.lightCombo[1], paired.lightCombo[1]);
            Assert.AreSame(ordinary.lightCombo[2], paired.lightCombo[2]);
            Assert.AreSame(ordinary.heavy, paired.heavy);
            Assert.AreSame(ordinary.guardAttack, paired.guardAttack);
            Assert.AreNotSame(ordinary.technique, paired.technique);
            Assert.IsNotNull(paired.technique.GetMotion().activeClip);
            Assert.AreNotSame(ordinary.technique.GetMotion().activeClip, paired.technique.GetMotion().activeClip);
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CrossbowId));
            AttackInfo shot = _loadout.ResolveWeaponAttack();
            Assert.IsNull(_loadout.ResolveTechnique(owner));
            Assert.IsTrue(_loadout.TryEquipCore(4211));
            Assert.AreSame(shot, _loadout.ResolveWeaponAttack());
            Assert.IsTrue(_loadout.TryEquipWeapon(k_SwordId));
            Assert.AreSame(ordinary.lightCombo[0], _loadout.ResolveWeaponAttack());
            Assert.AreSame(ordinary.technique, _loadout.ResolveTechnique(owner));
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(4212, _loadout.CurrentCoreId);
            Assert.AreEqual(k_SwordId, _loadout.CurrentWeaponId);
            Assert.AreSame(swing, _loadout.ResolveWeaponAttack());
            Assert.AreSame(paired.technique, _loadout.ResolveTechnique(_knight.Actor));
            Assert.AreEqual(count, GameManager.Inventory.GetCount(k_SwordId, ItemCategory.Weapon));
            Assert.AreEqual(6, GameManager.Data.GetCombatStats(_knight.Actor.Hash).attack.fire);
            Assert.AreEqual(55, GameManager.Data.GetVitals(_knight.Actor.Hash).maxMp);
            Assert.That(ExpeditionEquipmentDescription.FromLoadout(_loadout, ItemCategory.Core, 4212),
                Does.Contain("騎士の剣").And.Contain("火走り"));
        }

        [UnityTest]
        public IEnumerator ExpeditionEmber_ShieldStowed_HitsAndPaysForTheSelectedFollowUp()
            => CheckEmberFollowUps(k_SwordId);

        [UnityTest]
        public IEnumerator Catalyst_StowingShieldRestoresCoreArtAndItsHeavyFollowUpBeforeMagic()
            => CheckEmberFollowUps(k_CatalystSword);

        private IEnumerator CheckEmberFollowUps(int weapon)
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(weapon));
            Assert.IsTrue(_loadout.TryAssignSpell(0, k_FlameCircleId));
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            PlayerInput player = _knight.GetComponent<PlayerInput>();
            InputAction light = player.actions["Player/Attack"];
            InputAction heavy = player.actions["Player/HeavyAttack"];
            GameManager.Inventory.Add(4231, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(4231));
            Assert.IsTrue(_loadout.TryEquipCore(4212));
            ActorRef owner = _knight.Actor;
            Assert.AreEqual(AttackEquipmentSource.Shield, _loadout.ResolveTechnique(owner).equipmentSource);
            Assert.IsTrue(_loadout.TrySwitchGrip(owner));
            AttackInfo art = _loadout.ResolveTechnique(owner);
            Assert.AreEqual("火走り", art.attackName);
            Assert.AreEqual(0.9f, art.movement.speed * art.movement.duration, 0.001f);
            Transform focus = _leftArm.Find("Magic focus");
            Assert.IsNotNull(focus);
            Vector3 start = _knight.transform.position;
            CharacterActor3D target = CreateTarget(start + Vector3.forward * 1.6f, 1000, s_DrillDefense, 500f);
            ElementalStatus attack = GameManager.Data.GetCombatStats(owner.Hash).attack;
            foreach (bool strong in new[] { false, true })
            {
                ExpeditionSavePoint3D.PlaceKnight(_knight, start, Quaternion.identity);
                ExpeditionSavePoint3D.PlaceKnight(target, start + Vector3.forward * 1.6f, Quaternion.LookRotation(Vector3.back));
                yield return new WaitForFixedUpdate();
                CharacterVitals before = GameManager.Data.GetVitals(owner.Hash);
                int hp = Hp(target);
                SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
                yield return new WaitForFixedUpdate();
                long action = AnticipatingInstance();
                SendPad(new GamepadState());
                yield return PresentAt(action, art.GetMotion().preMotionDuration - k_ActiveSampleOffset, AnimationPhase.Anticipation);
                Assert.Greater(focus.localScale.x, 0.2f, "火走りの左手にだけ発動の光が出る");
                yield return PresentAt(action, art.GetMotion().preMotionDuration + k_ActiveSampleOffset, AnimationPhase.Active);
                int first = DamageCalculator.CalculateTotalDamage(attack, 1.15f, s_DrillDefense);
                Assert.AreEqual(first, hp - Hp(target));
                Assert.AreEqual(before.currentStamina - 10f, GameManager.Data.GetVitals(owner.Hash).currentStamina);
                string branch = strong ? "強派生" : "弱派生";
                InputAction input = strong ? heavy : light;
                Assert.IsFalse(heavy.IsPressed(), $"{branch}の前に固有技のトリガーを離す");
                Assert.AreSame(player.currentActionMap, input.actionMap, branch);
                Assert.IsTrue(input.enabled, branch);
                Assert.IsTrue(_execution.TryGetInstance(action, out ActionExecution accepting), branch);
                Assert.AreEqual(AnimationPhase.Active, accepting.phase, branch);
                int presses = 0;
                InputAction received = null;
                InputControl control = null;
                void RecordPress(InputAction.CallbackContext context)
                {
                    presses++;
                    received = context.action;
                    control = context.control;
                }
                light.performed += RecordPress;
                heavy.performed += RecordPress;
                try
                {
                    SendPad(strong ? new GamepadState { rightTrigger = 1f } : new GamepadState().WithButton(GamepadButton.West));
                    Assert.AreEqual(1, presses, $"{branch}の押下を一度だけ受理");
                    Assert.AreSame(input, received, branch);
                    Assert.AreSame(strong ? _pad.rightTrigger : _pad.buttonWest, control, branch);
                    yield return new WaitForFixedUpdate();
                    SendPad(new GamepadState());
                    Assert.AreEqual(1, presses, $"{branch}の解放で再入力しない");
                    Assert.IsFalse(input.IsPressed(), branch);
                }
                finally
                {
                    light.performed -= RecordPress;
                    heavy.performed -= RecordPress;
                }
                _execution.Tick(0.6f);
                Assert.IsFalse(_execution.TryGetInstance(action, out _), branch);
                Assert.IsTrue(_execution.HasPendingFrom(action), $"火走りの終了で{branch}を予約");
                _execution.Tick(Time.fixedDeltaTime);
                Assert.IsTrue(_execution.GetPrimary(owner.Hash, out ActionExecution follow), $"予約した{branch}を次の固定更新で開始");
                Assert.AreEqual(strong ? 20f : 7f, follow.definition.staminaCost, branch);
                yield return PresentAt(follow.instanceId, follow.definition.anticipationDuration + k_ActiveSampleOffset, AnimationPhase.Active);
                int second = DamageCalculator.CalculateTotalDamage(attack, strong ? 2f : 1.2f, s_DrillDefense);
                Assert.AreEqual(first + second, hp - Hp(target));
                CharacterVitals after = GameManager.Data.GetVitals(owner.Hash);
                Assert.AreEqual(before.currentStamina - (strong ? 30f : 17f), after.currentStamina);
                Assert.AreEqual(before.currentMp - 5, after.currentMp);
                _execution.Tick(1f);
                Assert.IsFalse(_execution.GetPrimary(owner.Hash, out _));
            }
        }
    }
}
#endif
