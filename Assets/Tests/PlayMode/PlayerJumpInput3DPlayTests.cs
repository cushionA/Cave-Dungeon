using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class PlayerJumpInput3DPlayTests
    {
        private const float k_JumpHeight = .45f;
        private const float k_JumpCost = 7f;

        private readonly InputTestFixture _devices = new ProjectWideInputTestFixture();
        private Scene _room;
        private Scene _previousScene;
        private InputActionAsset _actions;
        private Keyboard _keyboard;
        private CharacterActor3D _knight;
        private CharacterInfo _character;
        private BoxCollider _floor;
        private bool _inputSetup;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
#if UNITY_EDITOR
            InputActionAsset source = UnityEditor.AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions");
#else
            InputActionAsset source = InputSystem.actions;
#endif
            Assert.IsNotNull(source);
            string shipped = source.ToJson();
            _devices.Setup();
            _inputSetup = true;
            _actions = InputActionAsset.FromJson(shipped);
            _keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();

            _previousScene = SceneManager.GetActiveScene();
            _room = SceneManager.CreateScene(nameof(PlayerJumpInput3DPlayTests), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_room);
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            GameObject floor = new GameObject("Floor");
            floor.transform.position = Vector3.down * 0.5f;
            _floor = floor.AddComponent<BoxCollider>();
            _floor.size = new Vector3(20f, 1f, 20f);

            _character = TestSceneHelper.CreateTestCharacterInfo();
            _character.sprintStaminaPerSecond = 10f;
            _character.sprintSpeedMultiplier = 1.5f;
            _character.jumpHeight = k_JumpHeight;
            _character.jumpStaminaCost = k_JumpCost;
            _character.jumpBufferTime = 0.4f;
            _character.coyoteTime = 0.08f;

            GameObject body = new GameObject("Knight");
            body.SetActive(false);
            body.transform.position = Vector3.up * 0.05f;
            CharacterController controller = body.AddComponent<CharacterController>();
            controller.center = Vector3.up * 0.8f;
            controller.height = 1.6f;
            controller.radius = 0.3f;
            controller.skinWidth = 0.03f;
            _knight = body.AddComponent<CharacterActor3D>();
            _knight.SetCharacterInfoForTest(_character);
            PlayerInput input = body.AddComponent<PlayerInput>();
            input.actions = _actions;
            input.defaultActionMap = "Player";
            input.neverAutoSwitchControlSchemes = true;
            body.AddComponent<PlayerCharacterInput3D>();
            body.SetActive(true);
            input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, mouse);
            Physics.SyncTransforms();
            for (int i = 0; i < 15 && !_knight.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_room.isLoaded)
            {
                SceneManager.SetActiveScene(_previousScene);
                yield return SceneManager.UnloadSceneAsync(_room);
            }
            TestSceneHelper.Cleanup();
            if (_character != null) { Object.Destroy(_character); }
            if (_actions != null) { Object.Destroy(_actions); }
            yield return null;
            if (_inputSetup) { _devices.TearDown(); _inputSetup = false; }
        }

        [UnityTest]
        public IEnumerator GroundJump_WithReplenishedExactCostUsesAuthoredHeightAndSpendsOnce()
        {
            CharacterMotor3D motor = _knight.Motor;
            int owner = _knight.Actor.Hash;
            yield return RunUp();
            float ground = motor.FeetPosition.y;
            GameManager.Data.GetResources(owner).currentStamina = k_JumpCost - 1f;
            TapJump();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(motor.IsGrounded, "Stamina below the authored cost must reject takeoff.");
            Assert.That(Stamina(), Is.EqualTo(k_JumpCost - 1f - 10f * Time.fixedDeltaTime).Within(.001f));

            GameManager.Data.GetResources(owner).currentStamina = k_JumpCost;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(motor.IsGrounded, "A rejected press must not replay.");
            GameManager.Data.GetResources(owner).currentStamina = k_JumpCost;
            TapJump();
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(motor.IsGrounded);
            Assert.That(Stamina(), Is.Zero);
            Assert.That(GameManager.Data.GetFlags(owner).ActState, Is.EqualTo(ActState.Jumping));

            GameManager.Data.GetResources(owner).currentStamina = k_JumpCost;
            TapJump();
            float apex = motor.FeetPosition.y;
            for (int i = 0; i < 120 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
                apex = Mathf.Max(apex, motor.FeetPosition.y);
                Assert.That(Stamina(), Is.EqualTo(k_JumpCost), "An early airborne press must not spend or jump again.");
            }
            Assert.IsTrue(motor.IsGrounded);
            Assert.That(apex - ground, Is.EqualTo(k_JumpHeight).Within(0.13f));
            Assert.That(GameManager.Data.GetFlags(owner).ActState, Is.Not.EqualTo(ActState.Jumping));
        }

        [UnityTest]
        public IEnumerator Jump_InterruptedDuringAcceptance_ConsumesTheBufferedPressOnce()
        {
            ActorRef owner = _knight.Actor;
            int accepted = 0;
            using System.IDisposable subscription = GameManager.Events.OnActionExecution.Subscribe(change =>
            {
                if (change.kind != ActionSignalKind.Started || change.execution.ownerRef != owner
                    || change.execution.definition.actState != ActState.Jumping) { return; }

                accepted++;
                if (accepted == 1) { GameManager.Actions.Execution.Cancel(change.execution.instanceId, force: true); }
            });

            yield return RunUp();
            float stamina = Stamina();
            TapJump();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, accepted);
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.AreEqual(stamina - k_JumpCost, Stamina());

            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, accepted, "The interrupted action already accepted this press.");
            Assert.IsTrue(_knight.Motor.IsGrounded);
            stamina -= 10f * Time.fixedDeltaTime;
            Assert.That(Stamina(), Is.EqualTo(stamina - k_JumpCost).Within(.001f));

            TapJump();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(2, accepted);
            Assert.IsFalse(_knight.Motor.IsGrounded);
            Assert.That(Stamina(), Is.EqualTo(stamina - 2f * k_JumpCost).Within(.001f));
        }

        [UnityTest]
        public IEnumerator Jump_WhenInputDriverIsDisabledDuringAcceptance_LeavesNoAirborneAction()
        {
            ActorRef owner = _knight.Actor;
            PlayerCharacterInput3D input = _knight.GetComponent<PlayerCharacterInput3D>();
            bool interrupted = false;
            using System.IDisposable subscription = GameManager.Events.OnActionExecution.Subscribe(change =>
            {
                if (interrupted || change.kind != ActionSignalKind.Started || change.execution.ownerRef != owner
                    || change.execution.definition.actState != ActState.Jumping) { return; }

                interrupted = true;
                input.enabled = false;
            });

            yield return RunUp();
            float stamina = Stamina();
            TapJump();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(interrupted);
            Assert.IsFalse(input.isActiveAndEnabled);
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.AreEqual(ActState.Neutral, GameManager.Data.GetFlags(owner.Hash).ActState);
            Assert.AreEqual(stamina - k_JumpCost, Stamina());
            Assert.IsFalse(GameManager.Actions.Execution.GetPrimary(owner.Hash, out _));

            input.enabled = true;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_knight.Motor.IsGrounded, "Enabling the input driver must not replay the earlier press.");
            Assert.AreEqual(stamina - k_JumpCost, Stamina());
        }

        [UnityTest]
        public IEnumerator Jump_AfterWalkingOffLedgeCannotTakeOff()
        {
            CharacterMotor3D motor = _knight.Motor;
            _floor.size = new Vector3(20f, 1f, 2f);
            Physics.SyncTransforms();
            float stamina = Stamina();
            SetKeyboard(Key.W);
            for (int i = 0; i < 50 && motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(motor.IsGrounded, "The knight must actually leave the floor before pressing Jump.");
            TapJump();
            for (int i = 0; i < 3 && motor.Velocity.y < 2f; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(motor.Velocity.y, Is.LessThan(.001f));
            Assert.That(Stamina(), Is.EqualTo(stamina));
        }

        [UnityTest]
        public IEnumerator Jump_PressedWhileFallingDoesNotReplayAtLanding()
        {
            CharacterMotor3D motor = _knight.Motor;
            _knight.gameObject.SetActive(false);
            _knight.transform.position = Vector3.up * 0.52f;
            _knight.gameObject.SetActive(true);
            Physics.SyncTransforms();
            Assert.IsFalse(motor.IsGrounded);
            float stamina = Stamina();
            TapJump();
            SetKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(Stamina(), Is.EqualTo(stamina), "A newly registered actor has no previous support for a coyote jump.");
            for (int i = 0; i < 22 && motor.Velocity.y < 2f; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(motor.Velocity.y, Is.LessThan(.001f));
            Assert.That(Stamina(), Is.EqualTo(stamina));
        }

        private float Stamina() => GameManager.Data.GetVitals(_knight.Actor.Hash).currentStamina;

        private IEnumerator RunUp()
        {
            SetKeyboard(Key.W, Key.Space);
            _devices.currentTime += .3;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_knight.Motor.HasRunUp(_knight.Actor));
        }

        private void TapJump()
        {
            SetKeyboard(Key.W, Key.Space, Key.C);
            SetKeyboard(Key.W, Key.Space);
        }

        private void SetKeyboard(params Key[] keys)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }
    }
}
