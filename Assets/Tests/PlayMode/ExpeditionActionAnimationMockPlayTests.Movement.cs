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
            GamepadState hold = new GamepadState().WithButton(GamepadButton.South);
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
            Assert.IsFalse(_pad.buttonSouth.isPressed);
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

        [UnityTest]
        public IEnumerator SprintJump_L3RequiresRunUpAndOnlyClearsASmallGap()
        {
            SendPad(new GamepadState().WithButton(GamepadButton.LeftStick));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_knight.Motor.IsGrounded);
            SendPad(default);
            Vector3 start = _knight.transform.position;
            yield return JumpFromPad();
            float apex = _knight.transform.position.y;
            for (int i = 0; i < 50 && !_knight.Motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
                apex = Mathf.Max(apex, _knight.transform.position.y);
            }
            SendPad(default);
            float distance = Vector3.ProjectOnPlane(_knight.transform.position - start, Vector3.up).magnitude;
            Debug.Log($"助走ジャンプ　高さ {apex - start.y:F2} m　助走1歩込みの距離 {distance:F2} m");
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.That(apex - start.y, Is.InRange(.28f, .53f));
            Assert.That(distance, Is.InRange(1.5f, 3.5f));
        }

        [UnityTest]
        public IEnumerator SprintJump_CannotCrossTheLockedVaultDoor()
        {
            Transform entrance = FindRoot("Entrance vault").transform;
            var door = entrance.Find("Brass vault door").GetComponent<NpcInteraction3D>();
            var cache = entrance.Find("Vault cache").GetComponent<NpcInteraction3D>();
            Vector3 stop = door.transform.position + Vector3.forward * 1.65f + Vector3.up * .05f;
            ExpeditionSavePoint3D.PlaceKnight(_knight, stop, Quaternion.LookRotation(Vector3.back));
            for (int i = 0; i < 12; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Camera camera = _knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
            Vector3 right = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.right, camera);
            Vector3 forward = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.up, camera);
            yield return JumpFromPad(new Vector2(-right.z, -forward.z));
            float nearest = float.MaxValue;
            for (int i = 0; i < 32; i++)
            {
                yield return new WaitForFixedUpdate();
                nearest = Mathf.Min(nearest, _knight.transform.position.z - door.transform.position.z);
            }
            SendPad(default);
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.Greater(nearest, 0f);
            Assert.Less(nearest, 1f);
            Assert.IsFalse(cache.TryInteract(_knight));
            Debug.Log($"宝物庫　施錠中の扉へのジャンプで最接近 {nearest:F2} m、箱は取得不可");
        }

        private IEnumerator JumpFromPad(Vector2? direction = null)
        {
            yield return new WaitForFixedUpdate();
            InputActionMap map = _knight.GetComponent<PlayerInput>().currentActionMap;
            Assert.AreEqual("Player", map.name);
            Assert.IsFalse(GameManager.Actions.IsMovementBlocked(_knight.Actor.Hash));
            InputAction jump = map["Jump"];
            Assert.IsTrue(jump.enabled);
            Assert.That(jump.controls, Does.Contain(_pad.leftStickButton));
            var sprint = new GamepadState().WithButton(GamepadButton.South);
            SendPad(sprint);
            yield return new WaitForSecondsRealtime(.3f);
            sprint.leftStick = direction ?? Vector2.up;
            SendPad(sprint);
            yield return new WaitForFixedUpdate();
            SendPad(sprint.WithButton(GamepadButton.LeftStick));
            for (int tick = 0; tick < 30 && _knight.Motor.IsGrounded; tick++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_pad.leftStickButton.isPressed);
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
