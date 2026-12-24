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
        public IEnumerator CombatControls_SkillAloneStartsWeaponArtWithoutGuardOrSpell()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            int owner = _knight.Actor.Hash;
            Assert.IsTrue(_knight.Motor.IsGrounded);
            SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.GetPrimary(owner, out ActionExecution current));
            Assert.AreEqual(12, current.definition.staminaCost);
            Assert.AreEqual(5, current.definition.mpCost);
            Assert.IsFalse(GameManager.Data.GetDefenseState(owner).isGuarding);
            Assert.IsEmpty(_knight.GetComponent<PlayerCharacterInput3D>().MultiLockTargets);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator CombatControls_GuardingDoesNotTurnHeavyIntoAnArt()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            int owner = _knight.Actor.Hash;
            GameManager.Inventory.Add(4231, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(4231));
            GamepadState guard = new GamepadState().WithButton(GamepadButton.LeftShoulder);
            SendPad(guard);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            guard.rightTrigger = 1f;
            SendPad(guard);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.GetPrimary(owner, out ActionExecution current));
            Assert.AreEqual(25, current.definition.staminaCost);
            Assert.IsTrue(current.holdForCharge);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator CameraLock_TapTracksAndStrafesWithoutChangingGripThenUnlocks()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            Vector3 start = _knight.transform.position;
            CharacterActor3D target = CreateTarget(start + new Vector3(1.5f, 0f, 3f));
            yield return null;
            TapLock();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(GripMode.OneHanded, _loadout.CurrentGrip);
            SendPad(new GamepadState { leftStick = Vector2.left });
            for (int i = 0; i < 6; ++i) { yield return new WaitForFixedUpdate(); }
            SendPad(default);
            Vector3 toward = ToEnemy(target);
            Assert.That(Vector3.Dot(_knight.Motor.Facing, toward), Is.GreaterThan(.98f));
            Assert.Greater((start - _knight.transform.position).sqrMagnitude, .001f);
            Assert.AreEqual(target.Actor, _knight.GetComponent<PlayerCharacterInput3D>().CameraLockTarget);
            ExpeditionSavePoint3D.PlaceKnight(target, start + new Vector3(-1.5f, 0f, 3f), Quaternion.identity);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            toward = ToEnemy(target);
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, toward), .98f);
            Camera camera = _knight.GetComponent<PlayerInput>().camera;
            for (float elapsed = 0f; elapsed < .5f; elapsed += Time.deltaTime)
            {
                if (Vector3.Dot(Flat(camera.transform.forward), toward) > .99f) { break; }
                yield return null;
            }
            Assert.Greater(Vector3.Dot(Flat(camera.transform.forward), toward), .99f);
            yield return null;
            VisualElement marker = FindRoot("[PLACEHOLDER] 3D warning HUD").GetComponent<UIDocument>()
                .rootVisualElement.Q("camera-lock");
            Assert.AreEqual(DisplayStyle.Flex, marker.style.display.value);
            TapLock();
            yield return null;
            Assert.AreEqual(DisplayStyle.None, marker.style.display.value);
            SendPad(new GamepadState { leftStick = Vector2.left });
            yield return new WaitForFixedUpdate();
            Assert.Less(Vector3.Dot(_knight.Motor.Facing, ToEnemy(target)), .5f);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator SwordLight_LockedStrafeAndBackstepKeepTheStandingDistance()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * 5f);
            yield return null;
            TapLock();
            yield return new WaitForFixedUpdate();
            foreach (Vector2 stick in new[] { Vector2.left, Vector2.down })
            {
                SendPad(new GamepadState { leftStick = stick });
                for (int i = 0; i < 3; i++) { yield return new WaitForFixedUpdate(); }
                Assert.AreEqual(target.Actor, _knight.GetComponent<PlayerCharacterInput3D>().CameraLockTarget);
                Assert.Less(Vector3.Dot(_knight.Motor.Velocity, _knight.Motor.Facing), 1f);
                Vector3 start = _knight.transform.position;
                SendPad(new GamepadState().WithButton(GamepadButton.West));
                yield return new WaitForFixedUpdate();
                long id = AnticipatingInstance();
                SendPad(default);
                for (int i = 0; i < 12; i++)
                {
                    _execution.Tick(Time.fixedDeltaTime);
                    GameManager.Actions.Tick();
                    yield return new WaitForFixedUpdate();
                }
                Assert.AreEqual(1f, Vector3.ProjectOnPlane(_knight.transform.position - start, Vector3.up).magnitude, 0.03f);
                Assert.IsTrue(_execution.Cancel(id, force: true));
                yield return new WaitForFixedUpdate();
            }
        }

        private void TapLock()
        {
            SendPad(new GamepadState().WithButton(GamepadButton.RightStick));
            SendPad(default);
        }

        private Vector3 ToEnemy(CharacterActor3D target) => Flat(target.transform.position - _knight.transform.position);
        private static Vector3 Flat(Vector3 direction) => Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
    }
}
#endif
