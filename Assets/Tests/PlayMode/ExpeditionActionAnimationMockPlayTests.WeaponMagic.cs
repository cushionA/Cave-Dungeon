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
        private const int k_LightwaveSword = 4204;

        private const int k_Grimoire = 4205;

        [UnityTest]
        public IEnumerator AuthoredGrip_HoldNorthChangesOnlyWeaponAndEmptySlotDoesNothing()
        {
            int first = _loadout.ActiveWeaponSlot;
            int other = (first + 1) % _loadout.WeaponSlotCount;
            Assert.IsTrue(_loadout.TryAssignWeapon(other, k_Grimoire));
            yield return HoldNorth();
            Assert.AreEqual(k_Grimoire, _loadout.CurrentWeaponId);
            Assert.AreEqual(GripMode.OneHanded, _loadout.CurrentGrip);
            Assert.IsTrue(_loadout.TryClearWeaponSlot(first));
            yield return HoldNorth();
            Assert.AreEqual(k_Grimoire, _loadout.CurrentWeaponId);
            Assert.AreEqual(GripMode.OneHanded, _loadout.CurrentGrip);

            IEnumerator HoldNorth()
            {
                int previous = _loadout.CurrentWeaponId;
                InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.North));
                InputSystem.Update();
                yield return new WaitForSecondsRealtime(.41f);
                Assert.AreEqual(previous, _loadout.CurrentWeaponId);
                Assert.AreEqual(GripMode.OneHanded, _loadout.CurrentGrip);
                InputSystem.QueueStateEvent(_pad, new GamepadState());
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator SwordHeavy_TriggerReleaseBelowThresholdStrikesWithoutWaitingForZero()
        {
            SendPad(new GamepadState { rightTrigger = 1f });
            yield return new WaitForFixedUpdate();
            long id = AnticipatingInstance();
            _execution.Tick(1.2f);
            SendPad(new GamepadState { rightTrigger = .45f });
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution held));
            Assert.AreEqual(AnimationPhase.Charging, held.phase);
            SendPad(new GamepadState { rightTrigger = .30f });
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution swing));
            Assert.AreEqual(AnimationPhase.Active, swing.phase);
            Assert.AreEqual(1f, swing.chargeMultiplier);
            SendPad(default);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(_knight.Actor.Hash, out _));
        }

        [UnityTest]
        public IEnumerator SwordHeavy_TriggerReleaseAndRepressBetweenTicksBuffersSecondSwing()
        {
            yield return SetTrigger(true);
            long first = AnticipatingInstance();
            _execution.Tick(.6f);
            SendPad(new GamepadState { rightTrigger = .30f });
            SendPad(new GamepadState { rightTrigger = 1f });
            SendPad(new GamepadState { rightTrigger = .30f });
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(first, out ActionExecution opener));
            Assert.AreEqual(AnimationPhase.Active, opener.phase);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            long next = AnticipatingInstance();
            Assert.AreNotEqual(first, next);
            _execution.Tick(.31f);
            Assert.IsTrue(_execution.TryGetInstance(next, out ActionExecution follow));
            Assert.AreEqual(AnimationPhase.Active, follow.phase);
            Assert.AreEqual(1f, follow.chargeMultiplier);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator Grimoire_TriggerReleaseBelowThresholdCastsTapOnlyOnce()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_Grimoire));
            int owner = _knight.Actor.Hash;
            float mana = GameManager.Data.GetVitals(owner).currentMp;
            SendPad(new GamepadState { leftTrigger = 1f });
            SendPad(new GamepadState { leftTrigger = .30f });
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.GetPrimary(owner, out _));
            SendPad(default);
            _execution.Tick(2f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(mana - _loadout.ResolveWeaponActions().technique.mpCost,
                GameManager.Data.GetVitals(owner).currentMp);
        }

        [UnityTest]
        public IEnumerator Grimoire_TriggerHeldAboveReleaseThresholdAllowsBranch()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_Grimoire));
            int owner = _knight.Actor.Hash;
            float mana = GameManager.Data.GetVitals(owner).currentMp;
            SendPad(new GamepadState { leftTrigger = 1f });
            SendPad(new GamepadState { leftTrigger = .45f }.WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(mana - _loadout.ResolveWeaponActions().stanceLight.mpCost,
                GameManager.Data.GetVitals(owner).currentMp);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator WeaponMagic_ReleasingJustBeforeFullChargeSpendsNoManaAndFiresNoMagic()
        {
            foreach (int weapon in new[] { k_LightwaveSword, k_Grimoire })
            {
                Assert.IsTrue(_loadout.TryEquipWeapon(weapon));
                float mana = GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp;
                AttackInfo heavy = _loadout.ResolveWeaponActions().heavy;
                yield return SetTrigger(true);
                long id = AnticipatingInstance();
                _execution.Tick(heavy.GetMotion().preMotionDuration + heavy.chargeTimeMax - .01f);
                yield return SetTrigger(false);
                Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution swing));
                Assert.AreEqual(AnimationPhase.Active, swing.phase);
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount, heavy.attackName);
                Assert.AreEqual(mana, GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp);
                Assert.AreEqual(1f, swing.chargeMultiplier);
                _execution.Tick(1f);
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator WeaponMagic_ChargedBladeHitsNearTwiceAndFarOnlyWithTheWave()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_LightwaveSword));
            _knight.transform.rotation = Quaternion.identity;
            int owner = _knight.Actor.Hash;
            CharacterActor3D near = CreateTarget(_knight.transform.position + Vector3.forward * 1.35f, 500);
            CharacterActor3D far = CreateTarget(_knight.transform.position + Vector3.forward * 4f, 500);
            int before = Hp(near), distant = Hp(far);
            float mp = GameManager.Data.GetVitals(owner).currentMp;
            AttackInfo sword = _loadout.ResolveWeaponActions().heavy;
            Assert.AreEqual(AttackShape3D.Melee, sword.attack3D.shape);
            AttackInfo wave = sword.companionProjectile;
            Assert.AreEqual(AttackShape3D.Projectile, wave.attack3D.shape);
            Assert.AreNotEqual(sword.baseDamage.light, wave.baseDamage.light);
            Assert.IsNotNull(sword.effectSoundInfo.attackSound);
            Assert.IsNotNull(sword.effectSoundInfo.chargeCompleteSound);
            Assert.IsNotNull(wave.effectSoundInfo.hitEffect);
            yield return SetTrigger(true);
            _execution.Tick(1.6f);
            yield return SetTrigger(false);
            Assert.AreEqual(mp - sword.projectileExtraMp, GameManager.Data.GetVitals(owner).currentMp);
            int afterBlade = Hp(near);
            Assert.Less(afterBlade, before);
            Assert.AreEqual(distant, Hp(far));
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            for (int i = 0; i < 30; i++) { GameManager.Projectiles3D.SimulationTick(.02f); }
            Assert.Less(Hp(near), afterBlade);
            Assert.Less(Hp(far), distant);
            Assert.AreEqual(afterBlade - Hp(near), distant - Hp(far));
        }

        [UnityTest]
        public IEnumerator WeaponMagic_NoManaKeepsMeleeAndSuppressesWave()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_LightwaveSword));
            _knight.transform.rotation = Quaternion.identity;
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * 1.35f);
            int hp = Hp(target);
            GameManager.Data.GetResources(_knight.Actor.Hash).currentMp = 0;
            yield return SetTrigger(true);
            _execution.Tick(1.6f);
            yield return SetTrigger(false);
            Assert.Less(Hp(target), hp);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator Grimoire_TapRetreatAndBothStanceBranchesSpendManaOnce()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_Grimoire));
            Assert.IsTrue(_rightArm.Find("[PLACEHOLDER] Grimoire").gameObject.activeInHierarchy);
            Assert.IsFalse(_rightArm.Find("Sword").gameObject.activeInHierarchy);
            int owner = _knight.Actor.Hash;
            WeaponActions moves = _loadout.ResolveWeaponActions();
            var stance = new GamepadState { leftTrigger = 1f };
            foreach (AttackInfo selected in new[] { moves.technique, moves.stanceLight, moves.stanceHeavy })
            {
                float mana = GameManager.Data.GetVitals(owner).currentMp;
                SendPad(stance);
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(_execution.GetPrimary(owner, out _));
                Assert.IsTrue(_knight.GetComponent<PlayerCharacterInput3D>().InWeaponStance);
                if (selected == moves.stanceLight) { SendPad(new GamepadState { leftTrigger = 1f }.WithButton(GamepadButton.RightShoulder)); }
                if (selected == moves.stanceHeavy) { SendPad(new GamepadState { leftTrigger = 1f, rightTrigger = 1f }); }
                SendPad(default);
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(_execution.GetPrimary(owner, out ActionExecution art), selected.name);
                Assert.IsFalse(art.holdForCharge);
                Assert.AreEqual(mana - selected.mpCost, GameManager.Data.GetVitals(owner).currentMp);
                if (selected == moves.technique)
                {
                    Assert.IsTrue(GameManager.Actions.TryGetForwardAttackMotion3D(_knight.Actor, .02f, out Vector3 step));
                    Assert.Less(Vector3.Dot(step, _knight.Motor.Facing), 0f);
                }
                _execution.Tick(2f);
                yield return new WaitForFixedUpdate();
            }
            GameManager.Data.GetResources(owner).currentMp = 0f;
            SendPad(stance);
            SendPad(new GamepadState { leftTrigger = 1f }.WithButton(GamepadButton.RightShoulder));
            SendPad(default);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
        }

        [UnityTest]
        public IEnumerator Grimoire_ChargedSweepAddsThreeBurstsButTapIsFree()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_Grimoire));
            int owner = _knight.Actor.Hash;
            float mp = GameManager.Data.GetVitals(owner).currentMp;
            _knight.transform.rotation = Quaternion.identity;
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * 1.6f, 500, armor: 500f);
            yield return SetTrigger(true);
            yield return SetTrigger(false);
            _execution.Tick(.31f);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(mp, GameManager.Data.GetVitals(owner).currentMp);
            yield return SetTrigger(true);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            _execution.Tick(1.6f);
            yield return SetTrigger(false);
            Assert.AreEqual(3, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(mp - 4, GameManager.Data.GetVitals(owner).currentMp);
            int hp = Hp(target);
            Assert.Less(hp, 500);
            for (int shot = 1; shot <= 3; shot++)
            {
                for (int tick = 0; tick < 7; tick++) { GameManager.Projectiles3D.SimulationTick(.02f); }
                Assert.AreEqual(3 - shot, GameManager.Projectiles3D.ActiveCount);
                Assert.Less(Hp(target), hp, $"連鎖爆炎の{shot}発目");
                hp = Hp(target);
            }
            Debug.Log($"連鎖爆炎　近接1回と追加弾3発が命中、残りHP {hp}");
        }

        [UnityTest]
        public IEnumerator Grimoire_MouseModifierChoosesHeavyWithoutGuardOrLight()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_Grimoire));
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                var player = _knight.GetComponent<PlayerInput>();
                player.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftShift));
                InputSystem.Update();
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(_knight.GetComponent<PlayerCharacterInput3D>().InWeaponStance);
                int hash = _knight.Actor.Hash;
                Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);
                float mp = GameManager.Data.GetVitals(hash).currentMp;
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right).WithButton(MouseButton.Left));
                InputSystem.Update();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(mouse, new MouseState());
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(mp - _loadout.ResolveWeaponActions().stanceHeavy.mpCost, GameManager.Data.GetVitals(hash).currentMp);
                Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keyboard);
            }
        }

        [UnityTest]
        public IEnumerator Cooperation_CyclesWhileMovingAndKeepsTheCurrentBeltAndGrip()
        {
            int belt = GameManager.ConsumableBelt.ActiveIndex;
            int weapon = _loadout.CurrentWeaponId;
            GripMode grip = GameManager.Data.GetEquipmentStatus(_knight.Actor.Hash).gripMode;
            var moving = new GamepadState { leftStick = Vector2.up };
            foreach (int expected in new[] { 4242, 4243, 4245, 4241 })
            {
                var pressed = moving;
                SendPad(pressed.WithButton(GamepadButton.DpadLeft));
                SendPad(moving);
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(expected, _loadout.CurrentCooperationId);
            }
            Assert.AreEqual(belt, GameManager.ConsumableBelt.ActiveIndex);
            Assert.AreEqual(weapon, _loadout.CurrentWeaponId);
            Assert.AreEqual(grip, GameManager.Data.GetEquipmentStatus(_knight.Actor.Hash).gripMode);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator LiveExpedition_SprintAttackThenCastWithGrimoire()
        {
            GameManager.Instance.enabled = true;
            var sprint = new GamepadState().WithButton(GamepadButton.South);
            SendPad(sprint);
            yield return new WaitForSecondsRealtime(.32f);
            sprint.leftStick = Vector2.up;
            SendPad(sprint);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Vector3 origin = _knight.transform.position;
            float speed = _knight.Motor.Velocity.magnitude;
            Assert.Greater(speed, _knight.Motor.MoveSpeed);
            SendPad(sprint.WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            SendPad(default);
            yield return new WaitForSeconds(.36f);
            float distance = Vector3.Distance(origin, _knight.transform.position);
            Assert.Greater(distance, 1f);
            yield return new WaitForSeconds(.35f);
            Assert.IsTrue(_loadout.TryEquipWeapon(k_Grimoire));
            var stance = new GamepadState { leftTrigger = 1f };
            SendPad(stance);
            yield return new WaitForSeconds(.32f);
            Assert.IsTrue(_knight.GetComponent<PlayerCharacterInput3D>().InWeaponStance);
            float before = GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp;
            SendPad(new GamepadState { leftTrigger = 1f }.WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            SendPad(default);
            for (int i = 0; i < 50 && GameManager.Projectiles3D.ActiveCount == 0; i++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            float spent = before - GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp;
            Assert.Greater(spent, 0f);
            Debug.Log($"遠征試遊　疾走 {speed:F2} m/s　弱攻撃の移動 {distance:F2} m　火球の消費 {spent:F1} MP");
        }
    }
}
#endif
