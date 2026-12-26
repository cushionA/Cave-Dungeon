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
        public IEnumerator DodgeCancel_WhileCharging_StopsTheStrikeAndDiscardedReleaseCannotRestartIt()
        {
            int owner = _knight.Actor.Hash;
            yield return SetTrigger(true);
            long charge = AnticipatingInstance();
            _execution.Tick(1.5f);
            Assert.IsTrue(_execution.TryGetInstance(charge, out ActionExecution held));
            Assert.AreEqual(AnimationPhase.Charging, held.phase);
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;

            yield return TapDodge(true);
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.IsFalse(_execution.TryGetInstance(charge, out _));
            Assert.AreEqual(stamina - GameManager.Data.GetMoveParams(owner).dodgeStaminaCost,
                GameManager.Data.GetVitals(owner).currentStamina);
            _execution.Tick(1f);
            yield return SetTrigger(false);
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
        }

        [UnityTest]
        public IEnumerator DodgeCancel_ReversedFullChargeDodgesInTheNewDirectionAndNeverSwings()
        {
            Camera view = _knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
            Vector3 front = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.up, view);
            Vector3 right = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.right, view);
            _knight.transform.rotation = Quaternion.LookRotation(-front);
            int owner = _knight.Actor.Hash;
            CharacterActor3D target = CreateTarget(_knight.transform.position + front * 1.6f);
            SendPad(new GamepadState { rightTrigger = 1f });
            yield return new WaitForFixedUpdate();
            long id = AnticipatingInstance();
            SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.up });
            yield return new WaitForFixedUpdate();
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, front), .999f);
            _execution.Tick(2f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution held));
            Assert.AreEqual(AnimationPhase.Charging, held.phase);
            Assert.GreaterOrEqual(held.phaseElapsed, held.definition.chargeTimeMax);
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            Vector3 before = _knight.transform.position;
            GamepadState dodge = new GamepadState { rightTrigger = 1f, leftStick = Vector2.right };
            SendPad(dodge.WithButton(GamepadButton.LeftStick));
            SendPad(dodge.WithButton(GamepadButton.LeftStick, false));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.IsFalse(_execution.TryGetInstance(id, out _));
            Assert.Greater(Vector3.Dot(_knight.transform.position - before, right), .01f);
            Assert.AreEqual(stamina - GameManager.Data.GetMoveParams(owner).dodgeStaminaCost,
                GameManager.Data.GetVitals(owner).currentStamina);
            SendPad(default);
            yield return new WaitForFixedUpdate();
            _execution.Tick(1f);
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(100, Hp(target));
        }

        [UnityTest]
        public IEnumerator DodgeCancel_KeyboardTapAsSoonAsChargingInterruptsHeldHeavy()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                _knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                yield return null;
                SendKeys(Key.X);
                yield return new WaitForFixedUpdate();
                long id = AnticipatingInstance();
                Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution pending));
                _execution.Tick(pending.definition.anticipationDuration + .001f);
                Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution held));
                Assert.AreEqual(AnimationPhase.Charging, held.phase);
                SendKeys(Key.X, Key.LeftShift);
                SendKeys(Key.X);
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(GameManager.Actions.IsDodging(_knight.Actor.Hash));
                Assert.IsFalse(_execution.TryGetInstance(id, out _));
                _execution.Tick(1f);
                SendKeys();
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(_execution.GetPrimary(_knight.Actor.Hash, out _));
            }
            finally
            {
                if (keyboard.added) { InputSystem.RemoveDevice(keyboard); }
                if (mouse.added) { InputSystem.RemoveDevice(mouse); }
            }

            void SendKeys(params Key[] keys)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
                InputSystem.Update();
            }
        }

        [UnityTest]
        public IEnumerator DodgeCancel_BeforeFlameCircleActivates_PreventsTheHit()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CatalystSword));
            Assert.IsTrue(_loadout.TryAssignSpell(1, k_FlameCircleId));
            Assert.IsTrue(_loadout.TrySelectSpellSlot(1));
            CharacterActor3D target = CreateTarget(_knight.Motor.Ground.Point + Vector3.right * 1.3f + Vector3.up * 0.04f);
            for (int i = 0; i < 12; i++) { target.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
            int hp = Hp(target);
            yield return Press(GamepadButton.RightTrigger);
            long cast = AnticipatingInstance();
            yield return TapDodge(false);
            Assert.IsTrue(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            Assert.IsFalse(_execution.TryGetInstance(cast, out _));
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(hp, Hp(target));
        }

        [UnityTest]
        public IEnumerator DodgeCancel_AfterMenuResume_PreservesCastingButRequiresAFreshTap()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CatalystSword));
            Assert.IsTrue(_loadout.TryAssignSpell(1, k_FlameCircleId));
            Assert.IsTrue(_loadout.TrySelectSpellSlot(1));
            yield return Press(GamepadButton.RightTrigger);
            long cast = AnticipatingInstance();
            var input = _knight.GetComponent<PlayerInput>();
            InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.LeftStick));
            yield return null;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_pad.leftStickButton.isPressed);
            input.SwitchCurrentActionMap("UI");
            InputSystem.QueueStateEvent(_pad, new GamepadState());
            yield return null;
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_pad.leftStickButton.isPressed);
            Assert.AreEqual("UI", input.currentActionMap.name);
            input.SwitchCurrentActionMap("Player");
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(cast, out _));
            Assert.IsFalse(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            yield return TapDodge(false);
            Assert.IsTrue(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            Assert.IsFalse(_execution.TryGetInstance(cast, out _));
        }

        [UnityTest]
        public IEnumerator DodgeCancel_KeyboardAfterLockRelease_StopsTheBoltBeforeItFires()
        {
            var player = _knight.GetComponent<PlayerInput>();
            var target = PrepareSpellTarget(player, _knight.transform.position);
            int hp = Hp(target);
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                player.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                yield return null;
                Assert.IsTrue(_loadout.TryEquipWeapon(k_CatalystSword));
                Assert.IsTrue(_loadout.TrySelectSpellSlot(0));
                _knight.transform.rotation = Quaternion.LookRotation(Vector3.right);
                yield return new WaitForFixedUpdate();
                Tap(Key.X, true);
                CollectionAssert.AreEqual(new[] { target.Actor }, _knight.GetComponent<PlayerCharacterInput3D>().MultiLockTargets);
                Tap(Key.X, false);
                yield return new WaitForFixedUpdate();
                long cast = AnticipatingInstance();
                Tap(Key.LeftShift, true);
                Tap(Key.LeftShift, false);
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(GameManager.Actions.IsDodging(_knight.Actor.Hash));
                Assert.IsFalse(_execution.TryGetInstance(cast, out _));
                _execution.Tick(1f);
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                Assert.AreEqual(hp, Hp(target));
            }
            finally
            {
                if (keyboard.added) { InputSystem.RemoveDevice(keyboard); }
                if (mouse.added) { InputSystem.RemoveDevice(mouse); }
            }

            void Tap(Key key, bool pressed)
            {
                InputSystem.QueueStateEvent(keyboard, pressed ? new KeyboardState(key) : new KeyboardState());
                InputSystem.Update();
            }
        }

        [UnityTest]
        public IEnumerator DodgeCancel_WhenExhausted_PreservesChargeAndCannotInterruptAfterRelease()
        {
            int owner = _knight.Actor.Hash;
            yield return SetTrigger(true);
            long charge = AnticipatingInstance();
            _execution.Tick(1.5f);
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            GameManager.Data.GetResources(owner).currentStamina = 0f;
            yield return TapDodge(true);
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            Assert.IsTrue(_execution.TryGetInstance(charge, out ActionExecution held));
            Assert.AreEqual(AnimationPhase.Charging, held.phase);

            GameManager.Data.GetResources(owner).currentStamina = stamina;
            SendPad(new GamepadState());
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(charge, out ActionExecution released));
            Assert.AreEqual(AnimationPhase.Active, released.phase);
            yield return TapDodge(false);
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            Assert.IsTrue(_execution.TryGetInstance(charge, out ActionExecution strike));
            Assert.AreEqual(AnimationPhase.Active, strike.phase);
            Assert.AreEqual(stamina, GameManager.Data.GetVitals(owner).currentStamina);
        }

        private static readonly int[] s_LightCores = { 4211, 4212, 4213 };

        [UnityTest]
        public IEnumerator LightDodge_SelectedSwordAndGripUseSameBufferAndRecoveryCancel(
            [ValueSource(nameof(s_LightCores))] int core)
        {
            ActorRef owner = _knight.Actor;
            if (core == 4213) { GameManager.Inventory.Add(core, ItemCategory.Core, 1, 1); }
            if (_loadout.CurrentCoreId != core) { Assert.IsTrue(_loadout.TryEquipCore(core)); }
            foreach (int weapon in new[] { k_SwordId, k_CatalystSword })
            {
                if (_loadout.CurrentWeaponId != weapon) { Assert.IsTrue(_loadout.TryEquipWeapon(weapon)); }
                foreach (GripMode grip in new[] { GripMode.OneHanded, GripMode.TwoHanded })
                {
                    if (_loadout.CurrentGrip != grip) { Assert.IsTrue(_loadout.TrySwitchGrip(owner)); }
                    AttackInfo[] chain = _loadout.ResolveWeaponActions().lightCombo;
                    Assert.AreSame(chain[0], _loadout.ResolveWeaponAttack());
                    if (chain[2].attackName == "火断ち") { Assert.AreEqual(0f, chain[2].dodgeBufferBeforeRecovery); }
                    GameManager.Data.GetResources(owner.Hash).currentStamina = GameManager.Data.GetVitals(owner.Hash).maxStamina;
                    yield return Press(GamepadButton.West);
                    long id = AnticipatingInstance();
                    Assert.IsTrue(GameManager.Actions.TryGetAttackSettings(id, out AttackExecutionSettings settings));
                    Assert.AreEqual(0.12f, settings.DodgeBufferBeforeRecovery);
                    float stamina = GameManager.Data.GetVitals(owner.Hash).currentStamina;
                    if (grip == GripMode.OneHanded)
                    {
                        _execution.Tick(0.24f);
                        yield return Press(GamepadButton.West);
                        yield return TapDodge(false);
                        Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution current));
                        Assert.AreEqual(AnimationPhase.Active, current.phase);
                        _execution.Tick(0.07f);
                        yield return new WaitForFixedUpdate();
                    }
                    else
                    {
                        _execution.Tick(0.31f);
                        yield return TapDodge(false);
                    }
                    Assert.IsTrue(GameManager.Actions.IsDodging(owner.Hash));
                    _execution.Tick(1f);
                    yield return new WaitForFixedUpdate();
                    Assert.IsFalse(_execution.GetPrimary(owner.Hash, out _));
                    Assert.AreEqual(stamina - GameManager.Data.GetMoveParams(owner.Hash).dodgeStaminaCost,
                        GameManager.Data.GetVitals(owner.Hash).currentStamina);
                }
            }
        }

        [UnityTest]
        public IEnumerator LightDodge_LateTapWaitsForRecoveryAndTakesPriorityOverQueuedFollowup()
        {
            int owner = _knight.Actor.Hash;
            yield return Press(GamepadButton.West);
            long attack = AnticipatingInstance();
            _execution.Tick(0.24f);
            yield return Press(GamepadButton.West);
            yield return TapDodge(false);
            Assert.IsTrue(_execution.TryGetInstance(attack, out ActionExecution strike));
            Assert.AreEqual(AnimationPhase.Active, strike.phase);
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            float before = GameManager.Data.GetVitals(owner).currentStamina;
            _execution.Tick(0.07f);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.IsFalse(_execution.TryGetInstance(attack, out _));
            float paid = GameManager.Data.GetVitals(owner).currentStamina;
            Assert.Less(paid, before);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(paid, GameManager.Data.GetVitals(owner).currentStamina);
        }

        [UnityTest]
        public IEnumerator LightDodge_EarlyTapDoesNotTriggerInRecovery()
        {
            int owner = _knight.Actor.Hash;
            yield return Press(GamepadButton.West);
            long attack = AnticipatingInstance();
            _execution.Tick(0.11f);
            yield return TapDodge(false);
            _execution.Tick(0.21f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            Assert.IsTrue(_execution.TryGetInstance(attack, out ActionExecution swing));
            Assert.AreEqual(AnimationPhase.Recovery, swing.phase);
        }

        [UnityTest]
        public IEnumerator LightDodge_InterruptedAttackCannotTriggerLater()
        {
            int owner = _knight.Actor.Hash;
            yield return Press(GamepadButton.West);
            long attack = AnticipatingInstance();
            _execution.Tick(0.25f);
            yield return TapDodge(false);
            Assert.IsTrue(_execution.Cancel(attack, force: true));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
        }

        private IEnumerator TapDodge(bool holdTrigger)
        {
            var state = new GamepadState { rightTrigger = holdTrigger ? 1f : 0f };
            SendPad(state.WithButton(GamepadButton.LeftStick));
            Assert.IsTrue(_pad.leftStickButton.isPressed);
            SendPad(state.WithButton(GamepadButton.LeftStick, false));
            Assert.IsFalse(_pad.leftStickButton.isPressed);
            yield return new WaitForFixedUpdate();
        }
    }
}
#endif
