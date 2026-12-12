using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class PlayerGuardInput3DPlayTests
    {
        private readonly InputTestFixture _devices = new ProjectWideInputTestFixture();
        private InputActionAsset _actions;
        private CharacterInfo _info;
        private CharacterInfo _enemyInfo;
        private Scene _scene;
        private Scene _previousScene;
        private PlayerInput _input;
        private PlayerCharacterInput3D _adapter;
        private CharacterActor3D _knight;
        private Gamepad _pad;
        private Keyboard _keyboard;
        private Mouse _mouse;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
#if UNITY_EDITOR
            InputActionAsset source = UnityEditor.AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                "Assets/InputSystem_Actions.inputactions");
#else
            InputActionAsset source = InputSystem.actions;
#endif
            Assert.IsNotNull(source);
            string shippedActions = source.ToJson();
            _devices.Setup();
            _actions = InputActionAsset.FromJson(shippedActions);
            _pad = InputSystem.AddDevice<Gamepad>();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _mouse = InputSystem.AddDevice<Mouse>();

            _previousScene = SceneManager.GetActiveScene();
            _scene = SceneManager.CreateScene("PlayerGuardInput3D", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_scene);
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;

            GameObject actor = new GameObject("Knight");
            actor.SetActive(false);
            _knight = actor.AddComponent<CharacterActor3D>();
            _info = TestSceneHelper.CreateTestCharacterInfo();
            _knight.SetCharacterInfoForTest(_info);
            _input = actor.AddComponent<PlayerInput>();
            _input.actions = _actions;
            _input.defaultActionMap = "Player";
            _adapter = actor.AddComponent<PlayerCharacterInput3D>();
            actor.SetActive(true);
            _input.SwitchCurrentControlScheme("Gamepad", _pad);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_scene.isLoaded)
            {
                SceneManager.SetActiveScene(_previousScene);
                yield return SceneManager.UnloadSceneAsync(_scene);
            }
            TestSceneHelper.Cleanup();
            Object.Destroy(_actions);
            Object.Destroy(_info);
            if (_enemyInfo != null) { Object.Destroy(_enemyInfo); }
            yield return null;
            _devices.TearDown();
        }

        [UnityTest]
        public IEnumerator Guard_UsesShippedBindingsAndReleasesWhenInputIsInterrupted()
        {
            Assert.IsTrue(_knight.IsAlive);
            Assert.IsFalse(IsGuarding());

            SetPadGuard(true);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution firstGuard));
            execution.Tick(0.12f);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution heldGuard));
            Assert.AreEqual(firstGuard.instanceId, heldGuard.instanceId);
            Assert.That(GameManager.Data.GetDefenseState(_knight.Actor.Hash).guardElapsedTime, Is.GreaterThan(0f));

            SetPadGuard(false);
            Assert.IsFalse(IsGuarding());
            Assert.IsFalse(execution.TryGetInstance(firstGuard.instanceId, out _));

            SetPadGuard(true);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            _input.SwitchCurrentActionMap("UI");
            Assert.IsFalse(IsGuarding());
            _input.SwitchCurrentActionMap("Player");
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding());
            SetPadGuard(false);

            SetPadGuard(true);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            _adapter.enabled = false;
            Assert.IsFalse(IsGuarding());
            _adapter.enabled = true;
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding());
            SetPadGuard(false);

            _input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, _mouse);
            SetMouseGuard(true);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            _knight.gameObject.SendMessage("OnApplicationFocus", false);
            Assert.IsFalse(IsGuarding());
            _devices.ScheduleFocusChangedEvent(false);
            InputSystem.Update();
            _devices.ScheduleFocusChangedEvent(true);
            InputSystem.Update();
            SetMouseGuard(false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding());

            SetMouseGuard(true);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            ActorRef prior = _knight.Actor;
            _knight.enabled = false;
            _knight.enabled = true;
            Assert.AreNotEqual(prior, _knight.Actor);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding());
        }

        [UnityTest]
        public IEnumerator GuardWalk_UsesAuthoredSpeedAndKeepsFrontWhileSidesteppingAndBackingAway()
        {
            GameObject floor = new GameObject("Guard walk floor");
            floor.transform.position = Vector3.down * 0.5f;
            floor.AddComponent<BoxCollider>().size = new Vector3(16f, 1f, 16f);
            _knight.Body.center = Vector3.up;
            _knight.transform.position = Vector3.up * 0.04f;
            Physics.SyncTransforms();
            CharacterMotor3D motor = _knight.Motor;
            for (int step = 0; step < 16 && !motor.IsGrounded; step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(motor.IsGrounded);

            GameObject enemyBody = new GameObject("Guard attack source");
            enemyBody.SetActive(false);
            enemyBody.transform.position = Vector3.forward * 3f;
            CharacterActor3D enemy = enemyBody.AddComponent<CharacterActor3D>();
            _enemyInfo = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Enemy, CharacterFeature.Minion);
            enemy.SetCharacterInfoForTest(_enemyInfo);
            enemyBody.SetActive(true);

            SetPadGuard(true, Vector2.right);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            Assert.IsTrue(motor.IsGrounded);
            Assert.AreEqual(_info.walkSpeed, motor.Velocity.x, 0.02f);
            Assert.That(Vector3.Dot(motor.Facing, Vector3.forward), Is.GreaterThan(0.999f));

            SetPadGuard(true, Vector2.down);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(motor.IsGrounded);
            Assert.AreEqual(-_info.walkSpeed, motor.Velocity.z, 0.02f);
            Assert.That(Vector3.Dot(motor.Facing, Vector3.forward), Is.GreaterThan(0.999f));

            ActorRef owner = _knight.Actor;
            Assert.IsTrue(GameManager.StatusEffects.Apply(owner.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Slow, modifier = 0.5f, duration = 2f }));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            Assert.AreEqual(-_info.walkSpeed * 0.5f, motor.Velocity.z, 0.02f);
            Assert.IsTrue(GameManager.StatusEffects.Remove(owner.Hash, StatusEffectId.Slow));
            Assert.IsTrue(GameManager.StatusEffects.Apply(owner.Hash,
                new StatusEffectInfo { effect = StatusEffectId.SpeedUp, modifier = 0.5f, duration = 2f }));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            Assert.AreEqual(-_info.walkSpeed * 1.5f, motor.Velocity.z, 0.02f);
            Assert.That(Vector3.Dot(motor.Facing, Vector3.forward), Is.GreaterThan(0.999f));
            Assert.IsTrue(GameManager.StatusEffects.Remove(owner.Hash, StatusEffectId.SpeedUp));

            AttackMotionData slash = new AttackMotionData { attackElement = Element.Slash, motionValue = 1f };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(enemy.ObjectHash, slash,
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData attack = CombatDataHelper.BuildDamageData(enemy.ObjectHash, _knight.ObjectHash, slash, context.AttackStats);
            context.ApplyTo(ref attack, _knight.Actor);
            attack.feature |= AttackFeature.JustGuardImmune;
            DamageReceiver receiver = _knight.GetComponent<DamageReceiver>();
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(attack, enemy.transform.position).guardResult);

            _info.walkSpeed = 0f;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(IsGuarding());
            Assert.AreEqual(0f, motor.Velocity.z, 0.02f);

            _info.walkSpeed = 3f;
            GameManager.Actions.React(_knight.ObjectHash, HitReaction.Flinch);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding());
            Assert.AreEqual(0f, motor.Velocity.z, 0.02f);
            SetPadGuard(false, Vector2.right);
            GameManager.Actions.Execution.Tick(HitReactionLogic.k_FlinchDuration + Time.fixedDeltaTime);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding());
            Assert.AreEqual(motor.MoveSpeed, motor.Velocity.x, 0.02f);
            Assert.That(Vector3.Dot(motor.Facing, Vector3.right), Is.GreaterThan(0.999f));
        }

        private bool IsGuarding() => GameManager.Data.GetDefenseState(_knight.Actor.Hash).isGuarding;

        private void SetPadGuard(bool pressed, Vector2 move = default)
        {
            GamepadState state = new GamepadState { leftStick = move }.WithButton(GamepadButton.LeftShoulder, pressed);
            InputSystem.QueueStateEvent(_pad, state);
            InputSystem.Update();
        }

        private void SetMouseGuard(bool pressed)
        {
            MouseState state = new MouseState().WithButton(MouseButton.Right, pressed);
            InputSystem.QueueStateEvent(_mouse, state);
            InputSystem.Update();
        }
    }
}
