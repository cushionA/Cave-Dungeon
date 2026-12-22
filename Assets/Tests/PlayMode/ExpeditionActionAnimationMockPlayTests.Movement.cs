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
        public IEnumerator Sprint_GamepadHoldInExpeditionSpendsStaminaAndReleasesWithoutDodging()
        {
            int owner = _knight.Actor.Hash;
            MoveParams movement = GameManager.Data.GetMoveParams(owner);
            float before = GameManager.Data.GetResources(owner).currentStamina;
            GamepadState hold = new GamepadState().WithButton(GamepadButton.LeftStick);
            InputSystem.QueueStateEvent(_pad, hold);
            yield return null;
            yield return new WaitForSecondsRealtime(0.3f);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(before, GameManager.Data.GetResources(owner).currentStamina);
            hold.leftStick = Vector2.up;
            InputSystem.QueueStateEvent(_pad, hold);
            for (int tick = 0; tick < 30 && _pad.leftStick.ReadValue().y < 0.9f; tick++) { yield return new WaitForFixedUpdate(); }
            InputActionMap map = _knight.GetComponent<PlayerInput>().currentActionMap;
            Assert.AreEqual("Player", map.name);
            Assert.IsTrue(map["Sprint"].IsPressed());
            Assert.That(map["Move"].ReadValue<Vector2>().y, Is.GreaterThan(0.9f));
            Assert.That(Vector3.ProjectOnPlane(_knight.Motor.Velocity, Vector3.up).magnitude,
                Is.EqualTo(_knight.Motor.MoveSpeed * movement.sprintSpeedMultiplier).Within(0.04f));
            Assert.That(GameManager.Data.GetResources(owner).currentStamina,
                Is.EqualTo(before - movement.sprintStaminaPerSecond * Time.fixedDeltaTime).Within(0.001f));
            InputSystem.QueueStateEvent(_pad, new GamepadState());
            yield return null;
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_pad.leftStickButton.isPressed);
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
        }

        [UnityTest]
        public IEnumerator AerialSword_HeavyHitsOnceAtLandingThenRecoversWithoutChargingOrGroundStep()
        {
            int owner = _knight.Actor.Hash;
            AttackInfo heavy = _loadout.ResolveWeaponActions().heavy;
            Vector3 start = _knight.transform.position;
            _knight.transform.rotation = Quaternion.identity;
            CharacterActor3D target = CreateTarget(start + Vector3.forward * 1.6f);
            int hp = Hp(target);
            yield return JumpFromPad();
            float before = GameManager.Data.GetResources(owner).currentStamina;
            yield return BeginDiveFromPad();
            Assert.IsTrue(_execution.TryGetMovementAction(owner, true, out ActionExecution dive));
            Assert.IsFalse(dive.holdForCharge);
            Assert.AreEqual(ActionEndMode.Manual, dive.definition.endMode);
            Assert.IsTrue(GameManager.Actions.TryGetAttackSettings(heavy, ActionVariant.Diving, out _));
            GameManager.Actions.Present();
            Assert.IsTrue(_presentation.HasMotion(dive.instanceId));
            Assert.That(_knight.Motor.Velocity.z, Is.EqualTo(heavy.divingForwardSpeed).Within(0.03f));
            for (int i = 0; i < 90 && _execution.TryGetInstance(dive.instanceId, out _); i++)
            {
                if (!_knight.Motor.IsGrounded) { Assert.AreEqual(hp, Hp(target)); }
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.Less(Hp(target), hp);
            int afterImpact = Hp(target);
            Assert.AreEqual(before - heavy.staminaCost, GameManager.Data.GetResources(owner).currentStamina);
            Assert.IsTrue(_execution.GetGroupPrimary(dive.groupId, out ActionExecution landing));
            Assert.AreNotEqual(dive.instanceId, landing.instanceId);
            Assert.IsFalse(_presentation.HasMotion(dive.instanceId));
            Assert.AreEqual(heavy.divingLandingRecoveryDuration, landing.definition.recoveryDuration);
            Assert.IsTrue(GameManager.Actions.IsMovementBlocked(owner));
            _execution.Tick(heavy.divingLandingRecoveryDuration + Time.fixedDeltaTime);
            Assert.IsFalse(GameManager.Actions.IsMovementBlocked(owner));
            Assert.AreEqual(afterImpact, Hp(target));
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator AerialSword_InterruptBeforeLandingDropsTheHitAndMovementLock()
        {
            int owner = _knight.Actor.Hash;
            _knight.transform.rotation = Quaternion.identity;
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * 1.6f);
            int hp = Hp(target);
            yield return JumpFromPad();
            yield return BeginDiveFromPad();
            Assert.IsTrue(_execution.TryGetMovementAction(owner, true, out ActionExecution dive));
            Assert.IsTrue(_execution.IsResourceOccupied(owner, ActionResources.VerticalMovement));
            _execution.Tick(0.4f);
            Assert.AreEqual(hp, Hp(target));
            Assert.IsTrue(_execution.Cancel(dive.instanceId, force: true));
            SendPad(default);
            for (int i = 0; i < 100 && !_knight.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.IsFalse(GameManager.Actions.IsMovementBlocked(owner));
            Assert.IsFalse(GameManager.Actions.IsGroupActive(dive.groupId));
            Assert.AreEqual(hp, Hp(target));
        }

        private IEnumerator JumpFromPad()
        {
            yield return new WaitForFixedUpdate();
            InputActionMap map = _knight.GetComponent<PlayerInput>().currentActionMap;
            Assert.AreEqual("Player", map.name);
            Assert.IsFalse(GameManager.Actions.IsMovementBlocked(_knight.Actor.Hash));
            InputAction jump = map["Jump"];
            Assert.IsTrue(jump.enabled);
            Assert.That(jump.controls, Does.Contain(_pad.buttonSouth));
            InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.South));
            for (int tick = 0; tick < 30 && _knight.Motor.IsGrounded; tick++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_pad.buttonSouth.isPressed);
            Assert.IsTrue(jump.IsPressed());
            Assert.IsFalse(_knight.Motor.IsGrounded);
            Assert.IsTrue(_knight.Motor.HasPendingPlayerJump);
        }

        private IEnumerator BeginDiveFromPad()
        {
            InputSystem.QueueStateEvent(_pad, new GamepadState { rightTrigger = 1f });
            for (int tick = 0; tick < 30 && !_pad.rightTrigger.isPressed; tick++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_pad.rightTrigger.isPressed);
            Assert.IsFalse(_knight.Motor.IsGrounded);
        }
    }
}
#endif
