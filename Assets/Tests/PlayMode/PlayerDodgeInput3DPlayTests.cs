using System.Collections;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class PlayerDodgeInput3DPlayTests
    {
        private const float k_DodgeCost = 16f;
        private const float k_DodgeSpeed = 9f;
        private const float k_DodgeDuration = 0.26f;

        private readonly InputTestFixture _devices = new ProjectWideInputTestFixture();
        private Scene _room;
        private Scene _previousScene;
        private InputActionAsset _actions;
        private Keyboard _keyboard;
        private Gamepad _gamepad;
        private PlayerInput _input;
        private CharacterActor3D _knight;
        private Game.Core.CharacterInfo _character;
        private AttackInfo _motionAttack;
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
            _gamepad = InputSystem.AddDevice<Gamepad>();

            _previousScene = SceneManager.GetActiveScene();
            _room = SceneManager.CreateScene(nameof(PlayerDodgeInput3DPlayTests), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_room);
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            Box("Floor", Vector3.down * 0.5f, new Vector3(20f, 1f, 20f));
            Camera camera = new GameObject("Player camera").AddComponent<Camera>();
            camera.transform.rotation = Quaternion.Euler(35f, 90f, 0f);

            GameObject body = new GameObject("Knight");
            body.SetActive(false);
            body.transform.position = Vector3.up * 0.05f;
            CharacterController controller = body.AddComponent<CharacterController>();
            controller.center = Vector3.up * 0.8f;
            controller.height = 1.6f;
            controller.radius = 0.3f;
            controller.stepOffset = 0.18f;
            controller.skinWidth = 0.03f;
            _knight = body.AddComponent<CharacterActor3D>();
            _character = TestSceneHelper.CreateTestCharacterInfo();
            _character.dodgeStaminaCost = k_DodgeCost;
            _character.dodgeDuration = k_DodgeDuration;
            _character.dashSpeed = k_DodgeSpeed;
            _character.staminaRecoveryRate = 16f;
            _character.staminaRecoveryDelay = 0.125f;
            _character.staminaExhaustionPenalty = 0.75f;
            _knight.SetCharacterInfoForTest(_character);
            _input = body.AddComponent<PlayerInput>();
            _input.actions = _actions;
            _input.defaultActionMap = "Player";
            _input.neverAutoSwitchControlSchemes = true;
            _input.camera = camera;
            body.AddComponent<PlayerCharacterInput3D>();
            body.SetActive(true);
            _input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, mouse);
            Physics.SyncTransforms();
            for (int i = 0; i < 20 && !_knight.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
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
            if (_motionAttack != null)
            {
                Object.Destroy(_motionAttack.motion);
                Object.Destroy(_motionAttack);
            }
            yield return null;
            if (_inputSetup) { _devices.TearDown(); _inputSetup = false; }
        }

        [UnityTest]
        public IEnumerator KeyboardTap_GroundDodgeUsesCameraDirectionAndOneSharedCharge()
        {
            int owner = _knight.Actor.Hash;
            GameActionRuntime actions = GameManager.Actions;
            Vector3 start = _knight.transform.position;
            SetKeyboard(Key.W, Key.Space);
            Assert.IsFalse(actions.IsDodging(owner));
            SetKeyboard(Key.W);
            SetKeyboard();

            yield return new WaitForFixedUpdate();
            Assert.IsTrue(actions.IsDodging(owner));
            Assert.IsTrue(actions.Execution.EvaluateEffects(owner).isInvincible);
            Assert.AreEqual(100f - k_DodgeCost, Stamina());
            Assert.That(_knight.Motor.Velocity.x, Is.EqualTo(k_DodgeSpeed).Within(0.025f));
            Assert.That(_knight.transform.position.z, Is.EqualTo(start.z).Within(0.001f));
            Assert.That(Vector3.Dot(_knight.transform.forward, Vector3.right), Is.GreaterThan(0.999f));

            actions.Execution.Tick(k_DodgeDuration + Time.fixedDeltaTime);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(actions.IsDodging(owner));
            Assert.IsFalse(actions.Execution.EvaluateEffects(owner).isInvincible);
            Assert.That(_knight.Motor.Velocity.x, Is.Zero.Within(0.001f));
            Assert.AreEqual(100f - k_DodgeCost, Stamina());
        }

        [UnityTest]
        public IEnumerator GamepadTriggerTap_DodgesOnceAtPartialReleaseBeforeReturningToZero()
        {
            InputAction sprint = BindSprintToRightTrigger();
            yield return new WaitForFixedUpdate();

            int owner = _knight.Actor.Hash;
            double pressTime = _devices.currentTime;
            SetTrigger(1f, pressTime);
            SetTrigger(0.45f, pressTime + 0.01d);
            Assert.IsTrue(sprint.IsPressed());
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));

            SetTrigger(0.3f, pressTime + 0.04d);
            Assert.IsTrue(sprint.WasReleasedThisFrame());
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.AreEqual(100f - k_DodgeCost, Stamina());

            GameManager.Actions.Execution.Tick(k_DodgeDuration + Time.fixedDeltaTime);
            SetTrigger(0f, pressTime + 0.10d);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            Assert.AreEqual(100f - k_DodgeCost, Stamina());

            void SetTrigger(float depth, double time)
            {
                _devices.currentTime = time;
                InputSystem.QueueStateEvent(_gamepad, new GamepadState { leftStick = Vector2.up, rightTrigger = depth });
                InputSystem.Update();
            }
        }

        [UnityTest]
        public IEnumerator Sprint_GamepadTriggerKeepsSpeedAndCostUntilReleased()
        {
            InputAction sprint = BindSprintToRightTrigger();
            yield return new WaitForFixedUpdate();

            int owner = _knight.Actor.Hash;
            GameManager.Data.GetMoveParams(owner).sprintSpeedMultiplier = 1.75f;
            GameManager.Data.GetMoveParams(owner).sprintStaminaPerSecond = 14f;
            float speed = _knight.Motor.MoveSpeed;
            float cost = 14f * Time.fixedDeltaTime;
            SetTrigger(1f);
            _devices.currentTime += 0.3d;
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed * 1.75f).Within(0.025f));

            float before = Stamina();
            SetTrigger(0.45f);
            Assert.IsTrue(sprint.IsPressed());
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed * 1.75f).Within(0.025f));
            Assert.That(Stamina(), Is.EqualTo(before - cost).Within(0.001f));

            float after = Stamina();
            SetTrigger(0.3f);
            Assert.IsFalse(sprint.IsPressed());
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed).Within(0.025f));
            AssertNoDodge(after);
            SetTrigger(0.45f);
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed).Within(0.025f));
            AssertNoDodge(after);

            void SetTrigger(float depth)
            {
                InputSystem.QueueStateEvent(_gamepad, new GamepadState { leftStick = Vector2.up, rightTrigger = depth });
                InputSystem.Update();
            }
        }

        private InputAction BindSprintToRightTrigger()
        {
            // 描画更新ごとに進む模擬時計で、物理更新待ちの短押しが長押しに化けるのを防ぐ。
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            _input.SwitchCurrentControlScheme("Gamepad", _gamepad);
            InputAction sprint = _input.actions["Player/Sprint"];
            InputAction heavy = _input.actions["Player/HeavyAttack"];
            int sprintIndex = sprint.GetBindingIndex(group: "Gamepad");
            int heavyIndex = heavy.GetBindingIndex(group: "Gamepad");
            string original = sprint.bindings[sprintIndex].effectivePath;
            sprint.ApplyBindingOverride(sprintIndex, heavy.bindings[heavyIndex].effectivePath);
            heavy.ApplyBindingOverride(heavyIndex, original);
            return sprint;
        }

        [UnityTest]
        public IEnumerator GamepadTap_WhenWallStopsDodgeAndMapChanges_CancelsTheSharedAction()
        {
            _input.SwitchCurrentControlScheme("Gamepad", _gamepad);
            Box("Blocking wall", new Vector3(0f, 1f, -1.1f), new Vector3(5f, 2f, 0.2f));
            Physics.SyncTransforms();
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.South));
            InputSystem.Update();
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            InputSystem.Update();

            int owner = _knight.Actor.Hash;
            GameActionRuntime actions = GameManager.Actions;
            for (int i = 0; i < 10; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(actions.IsDodging(owner));
            Assert.That(_knight.transform.position.z, Is.InRange(-0.85f, -0.55f));
            Assert.That(_knight.Motor.Collisions & CollisionFlags.Sides, Is.EqualTo(CollisionFlags.Sides));
            Assert.AreEqual(100f - k_DodgeCost, Stamina());

            _input.SwitchCurrentActionMap("UI");
            Assert.IsFalse(actions.IsDodging(owner));
            Assert.IsFalse(actions.Execution.EvaluateEffects(owner).isInvincible);
            _input.SwitchCurrentActionMap("Player");
            Vector3 stop = _knight.transform.position;
            yield return new WaitForFixedUpdate();
            Assert.That(_knight.transform.position.z, Is.EqualTo(stop.z).Within(0.001f));
            Assert.AreEqual(100f - k_DodgeCost, Stamina());
        }

        [UnityTest]
        public IEnumerator Keyboard_LongHoldStaleTapAndAirTap_DoNotStartAGroundDodge()
        {
            SetKeyboard(Key.Space);
            _devices.currentTime += 0.35d;
            SetKeyboard();
            yield return new WaitForFixedUpdate();
            AssertNoDodge(100f);

            TapSpace();
            _input.SwitchCurrentActionMap("UI");
            _input.SwitchCurrentActionMap("Player");
            yield return new WaitForFixedUpdate();
            AssertNoDodge(100f);

            TapSpace();
            ActorRef previous = _knight.Actor;
            _knight.enabled = false;
            _knight.enabled = true;
            Assert.AreNotEqual(previous, _knight.Actor);
            yield return new WaitForFixedUpdate();
            AssertNoDodge(100f);

            GameManager.Data.GetResources(_knight.Actor.Hash).currentStamina = k_DodgeCost - 1f;
            TapSpace();
            yield return new WaitForFixedUpdate();
            AssertNoDodge(k_DodgeCost - 1f);
            GameManager.Data.GetResources(_knight.Actor.Hash).currentStamina = 100f;

            StartFall();
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_knight.Motor.IsGrounded);
            TapSpace();
            yield return new WaitForFixedUpdate();
            AssertNoDodge(100f);
        }

        [UnityTest]
        public IEnumerator Sprint_HeldSpaceUsesAuthoredSpeedAndCostOnlyOnMovingUnguardedGroundSteps()
        {
            int owner = _knight.Actor.Hash;
            GameManager.Data.GetMoveParams(owner).sprintSpeedMultiplier = 1.75f;
            GameManager.Data.GetMoveParams(owner).sprintStaminaPerSecond = 14f;
            float speed = _knight.Motor.MoveSpeed;
            float cost = 14f * Time.fixedDeltaTime;
            SetKeyboard(Key.W, Key.Space);
            _devices.currentTime += 0.2d;
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed).Within(0.025f));
            AssertNoDodge(100f);

            _devices.currentTime += 0.1d;
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed * 1.75f).Within(0.025f));
            Assert.That(Stamina(), Is.EqualTo(100f - cost).Within(0.001f));
            GameManager.Instance.SimulationTick(Time.fixedDeltaTime, Time.fixedDeltaTime);
            yield return new WaitForFixedUpdate();
            Assert.That(Stamina(), Is.EqualTo(100f - 2f * cost).Within(0.001f));
            float afterRun = Stamina();
            SetKeyboard(Key.Space);
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.Zero.Within(0.025f));
            AssertNoDodge(afterRun);

            _devices.Press(Mouse.current.rightButton);
            SetKeyboard(Key.W, Key.Space);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_knight.Motor.IsGuarding);
            Assert.That(PlanarSpeed(), Is.EqualTo(_character.walkSpeed).Within(0.025f));
            AssertNoDodge(afterRun);
            _devices.Release(Mouse.current.rightButton);
            SetKeyboard(Key.W);
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed).Within(0.025f));
            AssertNoDodge(afterRun);
        }

        [UnityTest]
        public IEnumerator Sprint_ReboundActionHonoursSlowAndFreezeWithoutSpendingWhileImmobilised()
        {
            int owner = _knight.Actor.Hash;
            float speed = _knight.Motor.MoveSpeed;
            _input.actions["Player/Sprint"].ApplyBindingOverride("<Keyboard>/t", path: "<Keyboard>/space");
            SetKeyboard(Key.W, Key.Space);
            _devices.currentTime += 0.3d;
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed).Within(0.025f));
            AssertNoDodge(100f);

            Assert.IsTrue(GameManager.StatusEffects.Apply(owner,
                new StatusEffectInfo { effect = StatusEffectId.Slow, modifier = 0.5f, duration = 2f }));
            SetKeyboard(Key.W, Key.T);
            _devices.currentTime += 0.3d;
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed * 0.5f * _character.sprintSpeedMultiplier).Within(0.025f));
            float spent = Stamina();
            Assert.Less(spent, 100f);
            Assert.IsTrue(GameManager.StatusEffects.Apply(owner,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 2f }));
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.Zero.Within(0.025f));
            AssertNoDodge(spent);
        }

        [UnityTest]
        public IEnumerator Sprint_ExhaustionAndMapChangeRequireAnotherPress()
        {
            int owner = _knight.Actor.Hash;
            GameManager.Data.GetMoveParams(owner).sprintStaminaPerSecond = 10f;
            GameManager.Data.GetResources(owner).currentStamina = 5f * Time.fixedDeltaTime;
            SetKeyboard(Key.W, Key.Space);
            _devices.currentTime += 0.3d;
            yield return new WaitForFixedUpdate();
            AssertNoDodge(0f);
            GameManager.Data.GetResources(owner).currentStamina = 100f;
            yield return new WaitForFixedUpdate();
            AssertNoDodge(100f);
            Assert.That(PlanarSpeed(), Is.EqualTo(_knight.Motor.MoveSpeed).Within(0.025f));

            SetKeyboard();
            SetKeyboard(Key.W, Key.Space);
            _devices.currentTime += 0.3d;
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.GreaterThan(_knight.Motor.MoveSpeed));
            float spent = Stamina();
            _input.SwitchCurrentActionMap("UI");
            _input.SwitchCurrentActionMap("Player");
            yield return new WaitForFixedUpdate();
            AssertNoDodge(spent);
            SetKeyboard();
            yield return new WaitForFixedUpdate();
            AssertNoDodge(spent);
        }

        [UnityTest]
        public IEnumerator SprintJump_RequiresARunningStepAndPreservesForwardSpeedWithoutAirDrain()
        {
            int owner = _knight.Actor.Hash;
            GameManager.Data.GetMoveParams(owner).sprintSpeedMultiplier = 1.5f;
            GameManager.Data.GetMoveParams(owner).jumpStaminaCost = 7f;
            float speed = _knight.Motor.MoveSpeed;
            SetKeyboard(Key.W, Key.Space);
            _devices.currentTime += 0.3d;
            yield return new WaitForFixedUpdate();
            GameManager.Data.GetResources(owner).currentStamina = 7f;
            SetKeyboard(Key.W, Key.Space, Key.C);
            yield return new WaitForFixedUpdate();
            Assert.That(_knight.Motor.Velocity.y, Is.GreaterThan(1f));
            Assert.That(PlanarSpeed(), Is.EqualTo(speed * 1.5f).Within(0.025f));
            AssertNoDodge(0f);
            GameManager.Data.GetResources(owner).currentStamina = 7f;
            SetKeyboard(Key.W);
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed * 1.5f).Within(0.025f));
            AssertNoDodge(7f);
            SetKeyboard(Key.S);
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.EqualTo(speed).Within(0.025f));
            SetKeyboard();
            for (int i = 0; i < 80 && !_knight.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);
            SetKeyboard(Key.Space);
            _devices.currentTime += 0.3d;
            SetKeyboard(Key.W, Key.Space, Key.C);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.That(PlanarSpeed(), Is.GreaterThan(speed));
            Assert.Greater(Stamina(), 0f);
        }

        [UnityTest]
        public IEnumerator GroundAttack_UsesTheAuthoredForwardMotionWindowAndExactDistance()
        {
            ConfigureMotionAttack(6f, 0.051f, 0.113f);
            _knight.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            Physics.SyncTransforms();
            Vector3 start = _knight.transform.position;
            GameManager.Instance.enabled = true;
            TapAttack();

            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(_knight.transform.position.x, Is.EqualTo(start.x).Within(0.001f));
            _knight.transform.rotation = Quaternion.identity;
            Physics.SyncTransforms();
            for (int i = 0; i < 12; i++) { yield return new WaitForFixedUpdate(); }
            // 攻撃が受理された後に姿勢を変えても、開始時の向きで移動する。
            Assert.That(_knight.transform.position.x - start.x, Is.EqualTo(6f * 0.113f).Within(0.006f));
            Assert.That(_knight.transform.position.z, Is.EqualTo(start.z).Within(0.001f));
            Assert.IsTrue(_knight.Motor.IsGrounded);
        }

        [UnityTest]
        public IEnumerator GroundAttack_UsesPhysicalWallsAndDoesNotResumeAfterInterruption()
        {
            ConfigureMotionAttack(8f, 0f, 0.4f);
            BoxCollider wall = Box("Attack wall", new Vector3(0f, 1f, 0.65f), new Vector3(4f, 2f, 0.2f));
            Physics.SyncTransforms();
            GameManager.Instance.enabled = true;
            TapAttack();
            for (int i = 0; i < 6; i++) { yield return new WaitForFixedUpdate(); }

            float stopped = _knight.transform.position.z;
            Assert.That(stopped, Is.InRange(0.19f, 0.35f));
            Assert.That(_knight.Motor.Collisions & CollisionFlags.Sides, Is.EqualTo(CollisionFlags.Sides));
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution attack));
            Assert.IsTrue(execution.Cancel(attack.instanceId, force: true));
            wall.enabled = false;
            Physics.SyncTransforms();

            for (int i = 0; i < 4; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(_knight.transform.position.z, Is.EqualTo(stopped).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator GroundAttack_WhileHoldingHorizontalMovement_DropsJumpWithoutRunUp()
        {
            ConfigureMotionAttack(6f, 0f, 0f);
            GameManager.Instance.enabled = true;
            TapAttack();
            yield return new WaitForFixedUpdate();

            ActionExecutionSystem execution = GameManager.Actions.Execution;
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution attack));
            float beforeJump = _knight.transform.position.z;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.LeftStick));
            InputSystem.Update();
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            InputSystem.Update();
            yield return new WaitForFixedUpdate();

            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.That(_knight.transform.position.z - beforeJump, Is.EqualTo(6f * Time.fixedDeltaTime).Within(0.006f));
            Assert.IsTrue(execution.Cancel(attack.instanceId, force: true));
            yield return new WaitForFixedUpdate();

            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.That(_knight.Motor.Velocity.y, Is.LessThan(.01f));
        }

        [UnityTest]
        public IEnumerator AuthoredCharge_KeepsTheForwardMotionWindowUntilRelease()
        {
            ConfigureMotionAttack(6f, 0.2f, 0.12f);
            _motionAttack.chargeTimeMin = 0.1f;
            _motionAttack.chargeTimeMax = 0.3f;
            _motionAttack.chargeDamageMultiplier = 2f;
            GameManager.Instance.enabled = true;
            _input.SwitchCurrentControlScheme("Gamepad", _gamepad);
            float start = _knight.transform.position.z;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.RightShoulder));
            InputSystem.Update();
            for (int i = 0; i < 18; i++) { yield return new WaitForFixedUpdate(); }

            ActionExecutionSystem execution = GameManager.Actions.Execution;
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution holding));
            Assert.AreEqual(AnimationPhase.Charging, holding.phase);
            Assert.That(_knight.transform.position.z, Is.EqualTo(start).Within(0.001f));

            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            InputSystem.Update();
            for (int i = 0; i < 12; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(_knight.transform.position.z - start, Is.EqualTo(6f * 0.12f).Within(0.006f));
        }

        [UnityTest]
        public IEnumerator AirborneAttack_DoesNotApplyTheGroundedForwardMotionWindow()
        {
            ConfigureMotionAttack(6f, 0f, 0.12f);
            GameManager.Instance.enabled = true;
            _input.SwitchCurrentControlScheme("Gamepad", _gamepad);
            StartFall();
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_knight.Motor.IsGrounded);

            float start = _knight.transform.position.z;
            TapAttack();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.Execution.GetPrimary(_knight.Actor.Hash, out _));
            for (int i = 0; i < 8; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(_knight.Motor.IsGrounded);
            Assert.That(_knight.transform.position.z, Is.EqualTo(start).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator AerialSword_LightUsesAuthoredHangDirectionAndRestoresGravityOnInterruption()
        {
            ConfigureMotionAttack(0f, 0f, 0f);
            _motionAttack.aerialMoveDirection = Vector2.right;
            _motionAttack.aerialMoveSpeedDefault = 2.5f;
            _motionAttack.airHangDuration = 0.2f;
            _motionAttack.airHangGravityScale = 0.1f;
            StartFall();
            yield return new WaitForFixedUpdate();
            for (int i = 0; i < 5; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(_knight.Motor.IsGrounded);
            TapAttack();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.TryGetAttackSettings(_motionAttack, ActionVariant.Aerial, out _));
            Assert.IsTrue(GameManager.Actions.Execution.TryGetMovementAction(_knight.Actor.Hash, true, out ActionExecution aerial));
            Assert.That(_knight.Motor.Velocity.z, Is.EqualTo(2.5f).Within(0.025f));
            Assert.That(_knight.Motor.Velocity.y, Is.Zero.Within(0.1f));
            Assert.IsTrue(GameManager.Actions.Execution.Cancel(aerial.instanceId, force: true));
            yield return new WaitForFixedUpdate();
            Assert.That(PlanarSpeed(), Is.Zero.Within(0.025f));
            Assert.That(_knight.Motor.Velocity.y, Is.LessThan(-0.1f));
            TapAttack();
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Actions.Execution.TryGetMovementAction(_knight.Actor.Hash, true, out _),
                "Repeated attacks cannot start a fresh hover until the next jump.");
            for (int i = 0; i < 80 && !_knight.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);
            TapAttack();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.Execution.TryGetMovementAction(_knight.Actor.Hash, true, out _));
        }

        private void ConfigureMotionAttack(float speed, float start, float duration)
        {
            _motionAttack = ScriptableObject.CreateInstance<AttackInfo>();
            _motionAttack.motion = ScriptableObject.CreateInstance<MotionDefinition>();
            _motionAttack.motion.info = new MotionInfo
            {
                preMotionDuration = 0.2f,
                activeMotionDuration = 0.2f,
                recoveryDuration = 0.2f,
            };
            _motionAttack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee,
                localCenter = new Vector3(0f, 0.8f, 0.7f),
                halfExtents = new Vector3(0.5f, 0.5f, 0.5f),
            };
            _motionAttack.movement = new ActionMovementProfile { speed = speed, startTime = start, duration = duration };
            typeof(PlayerCharacterInput3D).GetField("attack3D", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_knight.GetComponent<PlayerCharacterInput3D>(), _motionAttack);
        }

        private void TapAttack()
        {
            _input.SwitchCurrentControlScheme("Gamepad", _gamepad);
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.RightShoulder));
            InputSystem.Update();
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            InputSystem.Update();
        }

        [UnityTest]
        public IEnumerator StaminaRecovery_WhenDodgeEnds_ResumesAtTheConfiguredRateAndClamps()
        {
            typeof(Game.Core.CharacterInfo).GetField("staminaRecoveryByWeightRatio")?.SetValue(_character,
                AnimationCurve.Linear(0f, 1f, 2f, 0.5f));
            GameManager.Data.GetEquipmentStatus(_knight.Actor.Hash).weightRatio = 2f;
            TapSpace();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            Assert.AreEqual(100f - k_DodgeCost, Stamina());

            GameManager world = GameManager.Instance;
            world.SimulationTick(0.0625f, 0.0625f);
            world.SimulationTick(0.125f, 0.1875f);
            world.SimulationTick(0.03125f, 0.21875f);
            Assert.AreEqual(100f - k_DodgeCost, Stamina(), "Recovery must stay paused through the dodge.");

            world.SimulationTick(0.0625f, 0.28125f);
            Assert.IsFalse(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            Assert.AreEqual(101f - k_DodgeCost, Stamina());
            world.SimulationTick(1f, 1.28125f);
            Assert.AreEqual(100f, Stamina());
        }

        [UnityTest]
        public IEnumerator StaminaRecovery_AuthoredWeightCurveReadsTheCurrentCapacityAfterSlotRestore()
        {
            _knight.gameObject.SetActive(false);
            _character.baseEquipmentWeightCapacity = 10f;
            _character.equipmentWeightCapacityPerStr = 10f;
            var curveField = typeof(Game.Core.CharacterInfo).GetField("staminaRecoveryByWeightRatio");
            curveField?.SetValue(_character, AnimationCurve.Linear(0f, 1f, 2f, 0.5f));
            PlayerProgression3D growth = _knight.gameObject.AddComponent<PlayerProgression3D>();
            _knight.gameObject.SetActive(true);
            _input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, Mouse.current);
            Physics.SyncTransforms();
            for (int i = 0; i < 20 && !_knight.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);

            int owner = _knight.Actor.Hash;
            EquipmentDefinition heavy = CreateWeightedCore(20);
            try
            {
                GameManager.Equipment.Equip(owner, heavy);
                Assert.AreEqual(2f, GameManager.Data.GetEquipmentStatus(owner).weightRatio);
                TapSpace();
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(GameManager.Actions.IsDodging(owner));

                float time = 0f;
                Tick(0.0625f);
                Tick(0.125f);
                Tick(0.03125f);
                Assert.AreEqual(84f, Stamina(), "Recovery remains paused during the dodge.");
                Tick(0.0625f);
                Assert.IsFalse(GameManager.Actions.IsDodging(owner));
                Assert.AreEqual(84.5f, Stamina(), "Weight ratio 2 uses its real curve value after the dodge.");

                Assert.IsTrue(growth.TryAwardExploration("weight-recovery-test", 100));
                SaveManager saves = GameManager.Saves;
                Assert.IsNotNull(saves.Save(0));
                Assert.IsTrue(growth.TryAllocatePoint(StatType.Str));
                Assert.AreEqual(1f, GameManager.Data.GetEquipmentStatus(owner).weightRatio);
                Assert.IsNotNull(saves.Save(1));
                Tick(0.25f);
                Assert.AreEqual(87.5f, Stamina());

                Assert.IsTrue(saves.Load(0));
                Tick(0.25f);
                Assert.AreEqual(89.5f, Stamina());
                Assert.IsTrue(saves.Load(1));
                Tick(0.25f);
                Assert.AreEqual(92.5f, Stamina());

                curveField?.SetValue(_character, AnimationCurve.Constant(0f, 2f, 0f));
                Tick(0.25f);
                Assert.AreEqual(96.5f, Stamina(), "A nonpositive multiplier uses the normal recovery rate.");
                GameManager.Equipment.Unequip(owner, EquipSlot.Core);
                Tick(0.25f);
                Assert.AreEqual(100f, Stamina(), "The recovery gain still clamps to the current maximum.");

                void Tick(float delta)
                {
                    time += delta;
                    GameManager.Instance.SimulationTick(delta, time);
                }
            }
            finally
            {
                GameManager.Equipment.Unequip(owner, EquipSlot.Core);
                Object.Destroy(heavy);
            }
        }

        [UnityTest]
        public IEnumerator StaminaRecovery_WhenExhaustedOrReRegistered_UsesTheCurrentGenerationAndDelay()
        {
            GameManager world = GameManager.Instance;
            ActorRef first = _knight.Actor;
            GameManager.Data.GetResources(first.Hash).currentStamina = 0f;
            world.SimulationTick(0.0625f, 0.0625f);
            world.SimulationTick(0.625f, 0.6875f);
            Assert.AreEqual(0f, Stamina());
            world.SimulationTick(0.25f, 0.9375f);
            Assert.AreEqual(2f, Stamina());

            _knight.enabled = false;
            _knight.enabled = true;
            Assert.AreNotEqual(first, _knight.Actor);
            GameManager.Data.GetResources(_knight.Actor.Hash).currentStamina = 90f;
            world.SimulationTick(0.0625f, 1f);
            world.SimulationTick(0.125f, 1.125f);
            Assert.AreEqual(90f, Stamina());
            world.SimulationTick(0.0625f, 1.1875f);
            Assert.AreEqual(91f, Stamina());
            yield return null;
        }

        [UnityTest]
        public IEnumerator KeyboardDodge_OverweightEquipmentCannotWrapToLightestSpeed()
        {
            _character.dodgeWeightCapacity = 10f;
            _character.dodgeSpeedByWeightRatio = AnimationCurve.Linear(0f, 1f, 1f, 0.5f);
            int owner = _knight.Actor.Hash;
            EquipmentDefinition core = CreateWeightedCore(int.MaxValue);
            EquipmentDefinition weapon = CreateWeightedCore(1);
            typeof(EquipmentDefinition).GetField("_slot", System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic).SetValue(weapon, EquipSlot.Weapon);
            try
            {
                GameManager.Equipment.Equip(owner, core);
                GameManager.Equipment.Equip(owner, weapon);
                TapSpace();
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(GameManager.Actions.IsDodging(owner));
                Assert.That(PlanarSpeed(), Is.EqualTo(k_DodgeSpeed * 0.5f).Within(0.025f));
            }
            finally
            {
                GameManager.Equipment.Unequip(owner, EquipSlot.Weapon);
                GameManager.Equipment.Unequip(owner, EquipSlot.Core);
                Object.Destroy(weapon);
                Object.Destroy(core);
            }
        }

        [UnityTest]
        public IEnumerator KeyboardDodge_UsesTheAuthoredWeightCurveAtStartAndKeepsItsCostAndTiming()
        {
            _character.dodgeWeightCapacity = 10f;
            _character.dodgeSpeedByWeightRatio = AnimationCurve.Linear(0f, 1f, 1f, 0.5f);
            int owner = _knight.Actor.Hash;
            GameManager.Data.GetEquipmentStatus(owner).maxWeightCapacity = 77f;
            GameManager.Data.GetEquipmentStatus(owner).weightRatio = 0.9f;
            GameActionRuntime actions = GameManager.Actions;
            EquipmentDefinition light = CreateWeightedCore(2);
            EquipmentDefinition heavy = CreateWeightedCore(8);
            try
            {
                GameManager.Equipment.Equip(owner, light);
                Assert.AreEqual(77f, GameManager.Data.GetEquipmentStatus(owner).maxWeightCapacity);
                Assert.AreEqual(0.9f, GameManager.Data.GetEquipmentStatus(owner).weightRatio);
                TapSpace();
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(actions.IsDodging(owner));
                Assert.IsTrue(actions.Execution.EvaluateEffects(owner).isInvincible);
                Assert.AreEqual(100f - k_DodgeCost, Stamina());
                Assert.That(PlanarSpeed(), Is.EqualTo(8.1f).Within(0.025f));

                GameManager.Equipment.Equip(owner, heavy);
                yield return new WaitForFixedUpdate();
                Assert.That(PlanarSpeed(), Is.EqualTo(8.1f).Within(0.025f));
                actions.Execution.Tick(k_DodgeDuration - 0.01f);
                Assert.IsTrue(actions.IsDodging(owner));
                Assert.IsTrue(actions.Execution.EvaluateEffects(owner).isInvincible);
                actions.Execution.Tick(0.02f);
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(actions.IsDodging(owner));
                Assert.IsFalse(actions.Execution.EvaluateEffects(owner).isInvincible);

                TapSpace();
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(actions.IsDodging(owner));
                Assert.That(PlanarSpeed(), Is.EqualTo(5.4f).Within(0.025f));
                Assert.AreEqual(100f - 2f * k_DodgeCost, Stamina());
                _input.SwitchCurrentActionMap("UI");
                Assert.IsFalse(actions.IsDodging(owner));
                Assert.IsFalse(actions.Execution.EvaluateEffects(owner).isInvincible);
                yield return new WaitForFixedUpdate();
                Assert.That(PlanarSpeed(), Is.Zero.Within(0.025f));
                Assert.AreEqual(100f - 2f * k_DodgeCost, Stamina());

                GameManager.Equipment.Unequip(owner, EquipSlot.Core);
                _input.SwitchCurrentActionMap("Player");
                TapSpace();
                yield return new WaitForFixedUpdate();
                Assert.That(PlanarSpeed(), Is.EqualTo(k_DodgeSpeed).Within(0.025f));
            }
            finally
            {
                GameManager.Equipment.Unequip(owner, EquipSlot.Core);
                Object.Destroy(light);
                Object.Destroy(heavy);
            }
        }

        [UnityTest]
        public IEnumerator KeyboardDodge_UsesDerivedWeightCapacityAcrossEquipsAndSavedAllocations()
        {
            _knight.gameObject.SetActive(false);
            _character.baseAttributes = new StatModifier { str = 4, end = 6 };
            _character.dodgeWeightCapacity = 60f;
            _character.dodgeSpeedByWeightRatio = AnimationCurve.Linear(0f, 1f, 2f, 0.5f);
            typeof(Game.Core.CharacterInfo).GetField("baseEquipmentWeightCapacity")?.SetValue(_character, 10f);
            typeof(Game.Core.CharacterInfo).GetField("equipmentWeightCapacityPerStr")?.SetValue(_character, 2f);
            typeof(Game.Core.CharacterInfo).GetField("equipmentWeightCapacityPerEnd")?.SetValue(_character, 3f);
            PlayerProgression3D growth = _knight.gameObject.AddComponent<PlayerProgression3D>();
            _knight.gameObject.SetActive(true);
            _input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, Mouse.current);
            Physics.SyncTransforms();
            for (int i = 0; i < 20 && !_knight.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);

            int owner = _knight.Actor.Hash;
            EquipmentDefinition light = CreateWeightedCore(6);
            EquipmentDefinition heavy = CreateWeightedCore(24, new StatModifier { str = 1, end = 1 });
            try
            {
                AssertWeight(0f, 10f, 0f);
                GameManager.Equipment.Equip(owner, heavy);
                AssertWeight(24f, 15f, 1.6f);
                GameManager.Equipment.Equip(owner, light);
                AssertWeight(6f, 10f, 0.6f);
                GameManager.Equipment.Equip(owner, heavy);
                AssertWeight(24f, 15f, 1.6f);
                yield return AssertDodgeSpeed(5.4f);

                Assert.IsTrue(growth.TryAwardExploration("weight-capacity-test", 100));
                SaveManager saves = GameManager.Saves;
                Assert.IsNotNull(saves.Save(0));
                Assert.IsTrue(growth.TryAllocatePoint(StatType.Str));
                AssertWeight(24f, 17f, 24f / 17f);
                Assert.IsTrue(growth.TryAllocatePoint(StatType.End));
                AssertWeight(24f, 20f, 1.2f);
                Assert.IsNotNull(saves.Save(1));
                yield return AssertDodgeSpeed(6.3f);

                Assert.IsTrue(saves.Load(0));
                AssertWeight(24f, 15f, 1.6f);
                Assert.IsTrue(growth.TryAllocatePoint(StatType.End));
                AssertWeight(24f, 18f, 24f / 18f);
                Assert.IsTrue(saves.Load(1));
                AssertWeight(24f, 20f, 1.2f);
                GameManager.Equipment.Unequip(owner, EquipSlot.Core);
                AssertWeight(0f, 15f, 0f);
            }
            finally
            {
                GameManager.Equipment.Unequip(owner, EquipSlot.Core);
                Object.Destroy(light);
                Object.Destroy(heavy);
            }

            void AssertWeight(float weight, float capacity, float ratio)
            {
                EquipmentStatus equipment = GameManager.Data.GetEquipmentStatus(owner);
                Assert.That(equipment.totalWeight, Is.EqualTo(weight));
                Assert.That(equipment.maxWeightCapacity, Is.EqualTo(capacity));
                Assert.That(equipment.weightRatio, Is.EqualTo(ratio).Within(0.0001f));
            }

            IEnumerator AssertDodgeSpeed(float speed)
            {
                TapSpace();
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(GameManager.Actions.IsDodging(owner));
                Assert.That(PlanarSpeed(), Is.EqualTo(speed).Within(0.025f));
                _input.SwitchCurrentActionMap("UI");
                yield return new WaitForFixedUpdate();
                _input.SwitchCurrentActionMap("Player");
                yield return new WaitForFixedUpdate();
            }
        }

        private float PlanarSpeed()
        {
            Vector3 velocity = _knight.Motor.Velocity;
            return new Vector2(velocity.x, velocity.z).magnitude;
        }

        private static EquipmentDefinition CreateWeightedCore(int weight, StatModifier attributes = default)
        {
            EquipmentDefinition core = ScriptableObject.CreateInstance<EquipmentDefinition>();
            var fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(EquipmentDefinition).GetField("_slot", fields).SetValue(core, EquipSlot.Core);
            typeof(EquipmentDefinition).GetField("_weight", fields).SetValue(core, weight);
            typeof(EquipmentDefinition).GetField("_statModifiers", fields).SetValue(core,
                new EquipmentStatModifiers { attributes = attributes });
            return core;
        }

        private void AssertNoDodge(float stamina)
        {
            Assert.IsFalse(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            Assert.AreEqual(stamina, Stamina());
        }

        private float Stamina() => GameManager.Data.GetVitals(_knight.Actor.Hash).currentStamina;

        private void StartFall()
        {
            CharacterController body = _knight.GetComponent<CharacterController>();
            body.enabled = false;
            _knight.transform.position += Vector3.up * 1.8f;
            body.enabled = true;
            Physics.SyncTransforms();
        }

        private void TapSpace()
        {
            SetKeyboard(Key.Space);
            SetKeyboard();
        }

        private void SetKeyboard(params Key[] keys)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }

        private static BoxCollider Box(string name, Vector3 center, Vector3 size)
        {
            GameObject box = new GameObject(name);
            box.transform.position = center;
            BoxCollider collider = box.AddComponent<BoxCollider>();
            collider.size = size;
            return collider;
        }
    }
}
