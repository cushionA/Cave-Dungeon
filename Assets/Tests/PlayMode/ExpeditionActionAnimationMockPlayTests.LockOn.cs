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
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        [UnityTest]
        public IEnumerator KnightWarp_ChargingSwordTurnsToEnemyAndStrikesAtFullCharge()
            => WarpWhileCharging(false);

        [UnityTest]
        public IEnumerator KnightWarp_ChargingSwordTurnsBeforeSameFrameRelease()
            => WarpWhileCharging(true);

        private IEnumerator WarpWhileCharging(bool releaseOnWarp)
        {
            Assert.AreEqual(1, GameManager.Inventory.Add(4244, ItemCategory.CompanionMagic, 1, 1));
            Assert.IsTrue(_loadout.TryEquipCooperation(4244));
            Assert.IsTrue(_loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            _knight.transform.rotation = Quaternion.identity;
            var enemy = CreateTarget(_knight.transform.position + Vector3.forward * 3f, 500, armor: 500f);
            enemy.transform.forward = Vector3.back;
            Physics.SyncTransforms();
            yield return null;
            TapLock();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(enemy.Actor, _knight.GetComponent<PlayerCharacterInput3D>().CameraLockTarget);

            yield return SetTrigger(true);
            long id = AnticipatingInstance();
            _execution.Tick(1.05f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution before));
            Assert.AreEqual(AnimationPhase.Charging, before.phase);
            int hp = Hp(enemy);
            var state = new GamepadState { rightTrigger = releaseOnWarp ? 0f : 1f };
            SendPad(state.WithButton(GamepadButton.DpadRight));
            SendPad(state.WithButton(GamepadButton.DpadRight, false));
            yield return new WaitForFixedUpdate();
            Assert.Greater(_knight.Motor.FeetPosition.z, enemy.Motor.FeetPosition.z);
            Vector3 toward = ToEnemy(enemy);
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, toward), .999f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution after));
            if (!releaseOnWarp)
            {
                Assert.AreEqual(AnimationPhase.Charging, after.phase);
                Assert.AreEqual(before.phaseElapsed, after.phaseElapsed, .001f);
                Assert.AreEqual(hp, Hp(enemy));
                // 転移でリセットされた接地判定も、残りの溜め時間と一緒に進める。
                for (int frame = 0; frame < 12; frame++)
                {
                    _execution.Tick(.02f);
                    GameManager.Actions.Tick();
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsTrue(_knight.Motor.IsGrounded);
                Assert.AreEqual(hp, Hp(enemy));
                _execution.Tick(.01f);
            }
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution strike));
            Assert.AreEqual(AnimationPhase.Active, strike.phase);
            Assert.AreEqual(releaseOnWarp ? 1f : 2.5f, strike.chargeMultiplier, .001f);
            Assert.Greater(Vector2.Dot(strike.direction, new Vector2(toward.x, toward.z)), .999f);
            Assert.Less(Hp(enemy), hp);
            Debug.Log($"転移攻撃　同時解放={releaseOnWarp} 倍率={strike.chargeMultiplier:F2} ダメージ={hp - Hp(enemy)}");
            Vector3 landing = _knight.Motor.FeetPosition;
            yield return new WaitForFixedUpdate();
            Assert.Greater(Vector3.Dot(_knight.Motor.FeetPosition - landing, toward), 0f);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator CombatControls_SkillAloneStartsWeaponArtWithoutGuardOrSpell()
        {
            int owner = _knight.Actor.Hash;
            Assert.IsTrue(_knight.Motor.IsGrounded);
            SendPad(new GamepadState { leftTrigger = 1f });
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
                SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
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

        [UnityTest]
        public IEnumerator SwordSteer_FreeStickTurnsTheStepOnlyUntilActive()
        {
            Camera view = _knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
            Vector3 front = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.up, view);
            Vector3 right = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.right, view);
            _knight.transform.rotation = Quaternion.LookRotation(front);
            CharacterActor3D flank = CreateTarget(_knight.transform.position + front * 1.4f + right * 1.8f);
            SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            long id = AnticipatingInstance();
            Vector3 before = _knight.transform.position;
            Vector2 diagonal = new Vector2(.8f, .6f);
            SendPad(new GamepadState { leftStick = diagonal });
            for (int step = 0; step < 4; step++)
            {
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
                yield return new WaitForFixedUpdate();
            }
            Vector3 facing = _knight.Motor.Facing;
            Assert.Greater(Vector3.Dot(facing, PlayerCharacterInput3D.CameraRelativeDirection(diagonal, view)), .999f);
            Assert.Greater(Vector3.Dot(_knight.transform.position - before, right), .025f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution action));
            Assert.Greater(Vector2.Dot(action.direction, new Vector2(facing.x, facing.z)), .999f);
            _execution.Tick(.04f);
            GameManager.Actions.Tick();
            Assert.IsTrue(_execution.TryGetInstance(id, out action));
            Assert.AreEqual(AnimationPhase.Active, action.phase);
            Assert.Less(Hp(flank), 100, "振り向いた方向の敵に刃が届く");
            SendPad(new GamepadState { leftStick = Vector2.left });
            yield return new WaitForFixedUpdate();
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, facing), .999f);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator SwordSteer_LateReversalHitsBehindAndNeverHitsInFront()
        {
            Camera view = _knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
            Vector3 forward = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.up, view);
            Vector3 start = _knight.transform.position;
            _knight.transform.rotation = Quaternion.LookRotation(-forward);
            CharacterActor3D behind = CreateTarget(start + forward * 1.3f);
            CharacterActor3D ahead = CreateTarget(start - forward * 2f);
            SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            long id = AnticipatingInstance();
            SendPad(default);
            _execution.Tick(.08f);
            GameManager.Actions.Tick();
            Assert.AreEqual(id, AnticipatingInstance());
            Vector3 before = _knight.transform.position;
            SendPad(new GamepadState { leftStick = Vector2.up });
            yield return new WaitForFixedUpdate();
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, forward), .999f);
            Assert.Greater(Vector3.Dot(_knight.transform.position - before, forward), .01f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution turn));
            Assert.Greater(Vector2.Dot(turn.direction, new Vector2(forward.x, forward.z)), .999f);
            _execution.Tick(.03f);
            GameManager.Actions.Tick();
            Assert.Less(Hp(behind), 100);
            Assert.AreEqual(100, Hp(ahead));
            SendPad(new GamepadState { leftStick = Vector2.down });
            yield return new WaitForFixedUpdate();
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, forward), .999f);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator SwordSteer_LockedAttackIgnoresStickEvenIfLockIsReleased()
        {
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * 5f);
            yield return null;
            TapLock();
            yield return new WaitForFixedUpdate();
            PlayerCharacterInput3D adapter = _knight.GetComponent<PlayerCharacterInput3D>();
            Assert.AreEqual(target.Actor, adapter.CameraLockTarget);
            SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            AnticipatingInstance();
            Vector3 facing = _knight.Motor.Facing;
            SendPad(new GamepadState { leftStick = Vector2.right });
            yield return new WaitForFixedUpdate();
            TapLock();
            SendPad(new GamepadState { leftStick = Vector2.left });
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(adapter.CameraLockTarget.IsValid);
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, facing), .999f);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator SwordSteer_HeavyIgnoresDriftCanTurnBehindAndFreezesAtCharge()
        {
            Camera view = _knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
            Vector3 front = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.up, view);
            _knight.transform.rotation = Quaternion.LookRotation(front);
            SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.right * .2f });
            yield return new WaitForFixedUpdate();
            long id = AnticipatingInstance();
            Assert.Greater(Vector3.Dot(front, _knight.Motor.Facing), .999f);
            SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.down });
            for (int tick = 0; tick < 12; tick++)
            {
                _execution.Tick(Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Vector3 committed = _knight.Motor.Facing;
            Assert.Less(Vector3.Dot(front, committed), -.999f);
            SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.left });
            _execution.Tick(Time.fixedDeltaTime);
            yield return new WaitForFixedUpdate();
            committed = _knight.Motor.Facing;
            Assert.Greater(Vector3.Dot(PlayerCharacterInput3D.CameraRelativeDirection(Vector2.left, view), committed), .999f);
            _execution.Tick(.1f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution charging));
            Assert.AreEqual(AnimationPhase.Charging, charging.phase);
            SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.right });
            yield return new WaitForFixedUpdate();
            Assert.Greater(Vector3.Dot(committed, _knight.Motor.Facing), .999f);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator SwordSteer_EachLightComboStageTakesItsOwnStickDirection()
        {
            Camera view = _knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
            _knight.transform.rotation = Quaternion.LookRotation(PlayerCharacterInput3D.CameraRelativeDirection(Vector2.up, view));
            SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            SendPad(default);
            foreach (Vector2 stick in new[] { Vector2.right, Vector2.left })
            {
                Assert.IsTrue(_execution.TryGetInstance(AnticipatingInstance(), out ActionExecution action));
                _execution.Tick(action.definition.anticipationDuration + action.definition.activeDuration + .01f);
                SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
                yield return new WaitForFixedUpdate();
                SendPad(new GamepadState { leftStick = stick });
                _execution.Tick(action.definition.recoveryDuration);
                yield return new WaitForFixedUpdate();
                Assert.AreNotEqual(action.instanceId, AnticipatingInstance());
                Vector3 expected = PlayerCharacterInput3D.CameraRelativeDirection(stick, view);
                Assert.Greater(Vector3.Dot(expected, _knight.Motor.Facing), .999f);
                SendPad(default);
            }
        }

        [UnityTest]
        public IEnumerator SwordSteer_GuardPointWithImmediateArmorKeepsItsFacing()
        {
            GameManager.Inventory.Add(4231, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(4231));
            GamepadState guard = new GamepadState().WithButton(GamepadButton.LeftShoulder);
            SendPad(guard);
            yield return new WaitForFixedUpdate();
            SendPad(guard.WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            AnticipatingInstance();
            Assert.IsTrue(_execution.EvaluateEffects(_knight.Actor.Hash).hasSuperArmor);
            Vector3 facing = _knight.Motor.Facing;
            guard.leftStick = Vector2.right;
            SendPad(guard);
            yield return new WaitForFixedUpdate();
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, facing), .999f);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator SwordSteer_EmberFollowUpCanTurnInItsOwnWindup()
        {
            Assert.IsTrue(_loadout.TryEquipCore(4212));
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            AttackInfo art = _loadout.ResolveTechnique(_knight.Actor);
            Assert.AreEqual("火走り", art.attackName);
            SendPad(new GamepadState { leftTrigger = 1f });
            yield return new WaitForFixedUpdate();
            long first = AnticipatingInstance();
            SendPad(default);
            _execution.Tick(art.GetMotion().preMotionDuration + k_ActiveSampleOffset);
            SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            SendPad(default);
            _execution.Tick(.6f);
            Assert.IsTrue(_execution.HasPendingFrom(first));
            Vector3 start = _knight.Motor.Facing;
            SendPad(new GamepadState { leftStick = Vector2.down });
            yield return new WaitForFixedUpdate();
            Assert.Less(Vector3.Dot(start, _knight.Motor.Facing), -.9f);
            _execution.Tick(Time.fixedDeltaTime);
            long second = AnticipatingInstance();
            Assert.AreNotEqual(first, second);
            SendPad(new GamepadState { leftStick = Vector2.right });
            yield return new WaitForFixedUpdate();
            Camera view = _knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
            Assert.Greater(Vector3.Dot(PlayerCharacterInput3D.CameraRelativeDirection(Vector2.right, view), _knight.Motor.Facing), .999f);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator GuardLight_PadPressTogetherWhileMoving_UsesShieldAttack() => CheckGuardChangeWithAttack(false, true);

        [UnityTest]
        public IEnumerator GuardLight_MousePressTogetherWhileMoving_UsesShieldAttack() => CheckGuardChangeWithAttack(true, true);

        [UnityTest]
        public IEnumerator GuardLight_PartlyReleasedTriggerKeepsShieldAttack()
        {
            GameManager.Inventory.Add(4231, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(4231));
            InputAction guard = _knight.GetComponent<PlayerInput>().actions["Player/Guard"];
            int binding = guard.GetBindingIndex(group: "Gamepad");
            _knight.GetComponent<PlayerInput>().actions["Player/WeaponSkill"].Disable();
            guard.ApplyBindingOverride(binding, "<Gamepad>/leftTrigger");
            try
            {
                SendPad(new GamepadState { leftTrigger = 1f });
                yield return new WaitForFixedUpdate();
                int owner = _knight.Actor.Hash;
                Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
                SendPad(new GamepadState { leftTrigger = .30f });
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(guard.IsPressed());
                Assert.IsFalse(GameManager.Data.GetDefenseState(owner).isGuarding);
                SendPad(new GamepadState { leftTrigger = 1f });
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
                SendPad(new GamepadState { leftTrigger = .45f }.WithButton(GamepadButton.RightShoulder));
                Assert.IsTrue(guard.IsPressed());
                Assert.IsFalse(_pad.leftTrigger.isPressed);
                yield return new WaitForFixedUpdate();
                AnticipatingInstance();
                _execution.Tick(.15f);
                GameManager.Actions.Tick();
                Assert.IsTrue(_execution.EvaluateEffects(owner).hasGuardAttackEffect);
            }
            finally
            {
                SendPad(default);
                guard.RemoveBindingOverride(binding);
            }
        }

        [UnityTest]
        public IEnumerator GuardLight_ReleaseWithAttack_StartsNormalLight() => CheckGuardChangeWithAttack(false, false);

        private IEnumerator CheckGuardChangeWithAttack(bool useMouse, bool guard)
        {
            GameManager.Inventory.Add(4231, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(4231));
            Keyboard keys = null;
            Mouse mouse = null;
            try
            {
                if (useMouse)
                {
                    keys = InputSystem.AddDevice<Keyboard>();
                    mouse = InputSystem.AddDevice<Mouse>();
                    _knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
                    InputSystem.QueueStateEvent(keys, new KeyboardState(Key.W));
                    InputSystem.Update();
                }
                else
                {
                    SendPad(new GamepadState { leftStick = Vector2.up }.WithButton(GamepadButton.LeftShoulder, !guard));
                }
                yield return new WaitForFixedUpdate();
                int owner = _knight.Actor.Hash;
                Assert.AreEqual(!guard, GameManager.Data.GetDefenseState(owner).isGuarding);
                Assert.Greater(_knight.Motor.Velocity.sqrMagnitude, 0f);
                CharacterActor3D target = CreateTarget(_knight.transform.position + _knight.Motor.Facing * 1.7f);
                float stamina = GameManager.Data.GetResources(owner).currentStamina;
                if (useMouse)
                {
                    InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left).WithButton(MouseButton.Right));
                    InputSystem.Update();
                }
                else
                {
                    SendPad(new GamepadState { leftStick = Vector2.up }.WithButton(GamepadButton.RightShoulder)
                        .WithButton(GamepadButton.LeftShoulder, guard));
                }
                yield return new WaitForFixedUpdate();
                AnticipatingInstance();
                _execution.Tick(.15f);
                GameManager.Actions.Tick();
                Assert.AreEqual(guard, _execution.EvaluateEffects(owner).hasGuardAttackEffect);
                Assert.AreEqual(stamina - (guard ? 7f : 5f), GameManager.Data.GetResources(owner).currentStamina);
                Assert.Less(Hp(target), 100);
            }
            finally
            {
                if (keys != null && keys.added) { InputSystem.RemoveDevice(keys); }
                if (mouse != null && mouse.added) { InputSystem.RemoveDevice(mouse); }
            }
        }

        [UnityTest]
        public IEnumerator SwordSteer_KeyboardSideStepWithAttack_HitsOnceInTheInitialDirection()
        {
            Keyboard keys = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                _knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
                Camera view = _knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
                Vector3 right = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.right, view);
                Vector3 start = _knight.transform.position;
                CharacterActor3D target = CreateTarget(start + right * 2.05f);
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.D, Key.Enter));
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
                AnticipatingInstance();
                Assert.Greater(Vector3.Dot(_knight.Motor.Facing, right), .999f);
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.A));
                InputSystem.Update();
                for (int step = 0; step < 12; step++)
                {
                    _execution.Tick(Time.fixedDeltaTime);
                    GameManager.Actions.Tick();
                    yield return new WaitForFixedUpdate();
                }
                Assert.Greater(Vector3.Dot(_knight.Motor.Facing, right), .999f);
                Assert.AreEqual(1f, Vector3.Dot(_knight.transform.position - start, right), .03f);
                Assert.AreEqual(85, Hp(target));
            }
            finally
            {
                if (keys.added) { InputSystem.RemoveDevice(keys); }
                if (mouse.added) { InputSystem.RemoveDevice(mouse); }
            }
        }

        [UnityTest]
        public IEnumerator CameraLock_CloseTargetKeepsViewWhileAltIsHeld()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                PlayerInput input = _knight.GetComponent<PlayerInput>();
                input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * .72f);
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Middle));
                InputSystem.Update();
                InputSystem.QueueStateEvent(mouse, new MouseState());
                InputSystem.Update();
                yield return new WaitForSeconds(.5f);
                PlayerCharacterInput3D adapter = _knight.GetComponent<PlayerCharacterInput3D>();
                Assert.AreEqual(target.Actor, adapter.CameraLockTarget);
                Quaternion locked = input.camera.transform.rotation;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftAlt));
                InputSystem.Update();
                yield return new WaitForSeconds(.2f);
                Assert.AreEqual(target.Actor, adapter.CameraLockTarget);
                Assert.Less(Quaternion.Angle(locked, input.camera.transform.rotation), .1f);
            }
            finally
            {
                if (keyboard.added) { InputSystem.RemoveDevice(keyboard); }
                if (mouse.added) { InputSystem.RemoveDevice(mouse); }
            }
        }

        [UnityTest]
        public IEnumerator CameraLock_CloseTargetFreezesViewInUiAndRestoresItInGameplay()
        {
            PlayerInput input = _knight.GetComponent<PlayerInput>();
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * .72f);
            yield return null;
            TapLock();
            yield return new WaitForSeconds(.5f);
            PlayerCharacterInput3D adapter = _knight.GetComponent<PlayerCharacterInput3D>();
            Assert.AreEqual(target.Actor, adapter.CameraLockTarget);
            Quaternion locked = input.camera.transform.rotation;
            input.SwitchCurrentActionMap("UI");
            yield return new WaitForSeconds(.2f);
            Assert.IsFalse(adapter.CameraLockTarget.IsValid);
            Assert.Less(Quaternion.Angle(locked, input.camera.transform.rotation), .1f);
            input.SwitchCurrentActionMap("Player");
            yield return new WaitForSeconds(.5f);
            Assert.Greater(Quaternion.Angle(locked, input.camera.transform.rotation), 10f);
        }

        [UnityTest]
        public IEnumerator CameraLock_CloseEnemyStaysAboveTheKnightAndUnlockRestoresTheView()
        {
            Camera view = _knight.GetComponent<PlayerInput>().camera;
            Vector3 origin = _knight.transform.position;
            CharacterActor3D enemy = CreateTarget(origin + Vector3.forward * .72f);
            yield return null;
            TapLock();
            yield return new WaitForFixedUpdate();
            yield return new WaitForSeconds(.5f);
            Assert.AreEqual(enemy.Actor, _knight.GetComponent<PlayerCharacterInput3D>().CameraLockTarget);

            // 正面の敵と騎士の頭が重なると、近距離で敵の動作を読めない。
            Vector3 knightTop = view.WorldToViewportPoint(origin + Vector3.up * _knight.Body.height);
            Vector3 enemyTop = view.WorldToViewportPoint(enemy.transform.position + Vector3.up * enemy.Body.height);
            Assert.Greater(enemyTop.y - knightTop.y, .04f);
            Assert.That(view.WorldToViewportPoint(origin).y, Is.InRange(.03f, .45f));
            float raised = view.transform.position.y;

            TapLock();
            yield return new WaitForFixedUpdate();
            yield return new WaitForSeconds(.5f);
            Assert.IsFalse(_knight.GetComponent<PlayerCharacterInput3D>().CameraLockTarget.IsValid);
            Assert.Less(view.transform.position.y, raised - .5f);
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
