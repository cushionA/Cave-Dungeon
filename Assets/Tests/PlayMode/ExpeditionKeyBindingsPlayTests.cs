using System;
using System.Linq;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionKeyBindingsPlayTests
    {
        private InputTestFixture _devices;
        private InputActionAsset _actions;
        private string _shipped;
        private string _previousPreference;
        private ExpeditionKeyBindings _settings;
        private Keyboard _keys;
        private Mouse _mouse;
        private Gamepad _pad;

        [SetUp]
        public void SetUp()
        {
#if UNITY_EDITOR
            _shipped = UnityEditor.AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions").ToJson();
#else
            _shipped = InputSystem.actions.ToJson();
#endif
            _previousPreference = PlayerPrefs.HasKey(ExpeditionKeyBindings.k_Preference)
                ? PlayerPrefs.GetString(ExpeditionKeyBindings.k_Preference) : null;
            PlayerPrefs.DeleteKey(ExpeditionKeyBindings.k_Preference);
            _devices = new InputTestFixture();
            _devices.Setup();
            _keys = InputSystem.AddDevice<Keyboard>();
            _mouse = InputSystem.AddDevice<Mouse>();
            _pad = InputSystem.AddDevice<Gamepad>();
            _actions = InputActionAsset.FromJson(_shipped);
            _settings = new ExpeditionKeyBindings(_actions);
        }

        [TearDown]
        public void TearDown()
        {
            _settings.ResetToDefaults();
            _settings.Dispose();
            UnityEngine.Object.DestroyImmediate(_actions);
            _devices.TearDown();
            if (_previousPreference != null) { PlayerPrefs.SetString(ExpeditionKeyBindings.k_Preference, _previousPreference); }
            PlayerPrefs.Save();
        }

        [Test]
        public void CompositeMoveChangesOneDirectionAndRestoresOnNewPlayerAsset()
        {
            InputAction move = _actions["Player/Move"];
            move.Enable();
            Assert.IsTrue(_settings.GetBindings(false).Any(x => x.Id == Find(move, "<Keyboard>/w").id));
            Guid up = Find(move, "<Keyboard>/w").id;
            Assert.IsTrue(_settings.BeginRebind(up, null));
            _devices.Press(_keys.tKey);
            Assert.IsTrue(_settings.IsListening);
            Assert.AreEqual(Vector2.zero, move.ReadValue<Vector2>(), "変更するための押下では動かない");
            _devices.Release(_keys.tKey);
            Assert.IsFalse(_settings.IsListening);
            move.Disable();
            move.Enable();
            InputSystem.Update();
            Assert.AreEqual(Vector2.zero, move.ReadValue<Vector2>(), "UIから戻っても保持入力を再生しない");
            _devices.Press(_keys.tKey);
            Assert.AreEqual(Vector2.up, move.ReadValue<Vector2>());
            _devices.Release(_keys.tKey);
            _devices.Press(_keys.wKey);
            Assert.AreEqual(Vector2.zero, move.ReadValue<Vector2>());
            _devices.Release(_keys.wKey);
            _devices.Press(_keys.upArrowKey);
            Assert.AreEqual(Vector2.up, move.ReadValue<Vector2>());

            var next = InputActionAsset.FromJson(_shipped);
            var knight = new GameObject("Configured knight");
            knight.SetActive(false);
            try
            {
                PlayerInput player = knight.AddComponent<PlayerInput>();
                player.actions = next;
                player.defaultActionMap = "Player";
                player.defaultControlScheme = "Keyboard&Mouse";
                knight.AddComponent<PlayerCharacterInput3D>();
                knight.SetActive(true);
                Assert.AreEqual("<Keyboard>/t", Find(player.actions["Player/Move"], "<Keyboard>/w").effectivePath);
                _settings.ResetToDefaults();
                Assert.AreEqual("<Keyboard>/w", Find(player.actions["Player/Move"], "<Keyboard>/w").effectivePath);

                Assert.IsTrue(_settings.BeginRebind(up, null));
                _devices.Press(_keys.yKey);
                _devices.Release(_keys.yKey);
                Assert.AreEqual("<Keyboard>/y", Find(player.actions["Player/Move"], "<Keyboard>/w").effectivePath);
                knight.SetActive(false);
                _settings.ResetToDefaults();
                knight.SetActive(true);
                Assert.AreEqual("<Keyboard>/w", Find(player.actions["Player/Move"], "<Keyboard>/w").effectivePath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(knight);
                UnityEngine.Object.DestroyImmediate(next);
            }
        }

        [Test]
        public void GamepadDuplicateSwapsBothActionsAndLeavesMenuSubmitIntact()
        {
            InputAction attack = _actions["Player/Attack"];
            InputAction jump = _actions["Player/Jump"];
            InputAction submit = _actions["UI/Submit"];
            int submits = 0;
            int attacks = 0;
            submit.performed += _ => submits++;
            attack.performed += _ => attacks++;
            submit.Enable();
            attack.Enable();
            Assert.IsTrue(_settings.BeginRebind(Find(attack, "<Gamepad>/buttonWest").id, null));
            _devices.Press(_pad.buttonSouth);
            _devices.Release(_pad.buttonSouth);
            Assert.IsFalse(_settings.IsListening);
            Assert.AreEqual(0, submits);
            Assert.AreEqual(0, attacks);
            Assert.AreEqual("<Gamepad>/buttonWest", Find(jump, "<Gamepad>/buttonSouth").effectivePath);
            _devices.Press(_pad.buttonSouth);
            Assert.AreEqual(1, attacks);
            Assert.AreEqual(1, submits);
            Assert.IsTrue(submit.bindings.All(b => b.overridePath == null));
            _settings.ResetToDefaults();
            Assert.AreEqual("<Gamepad>/buttonWest", Find(attack, "<Gamepad>/buttonWest").effectivePath);
            Assert.AreEqual("<Gamepad>/buttonSouth", Find(jump, "<Gamepad>/buttonSouth").effectivePath);
            Assert.IsFalse(PlayerPrefs.HasKey(ExpeditionKeyBindings.k_Preference));
        }

        [Test]
        public void ListeningRejectsReservedInputsAndCancelsWithoutChangingBindings()
        {
            InputAction interact = _actions["Player/Interact"];
            Guid key = Find(interact, "<Keyboard>/e").id;
            Guid pad = Find(interact, "<Gamepad>/buttonNorth").id;
            string message = null;
            Assert.IsTrue(_settings.BeginRebind(key, status => message = status));
            _devices.Press(_pad.buttonWest);
            _devices.Set(_mouse.position, new Vector2(20f, 40f));
            _devices.Set(_mouse.delta, new Vector2(3f, 4f));
            Assert.IsTrue(_settings.IsListening);
            _devices.Press(_keys.mKey);
            _devices.Release(_keys.mKey);
            Assert.IsFalse(_settings.IsListening);
            StringAssert.Contains("使用中", message);
            Assert.IsTrue(_settings.BeginRebind(pad, null));
            _devices.Press(_pad.buttonEast);
            Assert.IsFalse(_settings.IsListening);
            Assert.IsTrue(_settings.BeginRebind(key, null));
            _devices.Press(_keys.escapeKey);
            Assert.IsFalse(_settings.IsListening);
            Assert.IsTrue(_settings.BeginRebind(key, null, () => true));
            _devices.Press(_mouse.leftButton);
            Assert.IsFalse(_settings.IsListening);
            Assert.IsFalse(PlayerPrefs.HasKey(ExpeditionKeyBindings.k_Preference));
            _devices.Release(_mouse.leftButton);
            Assert.IsTrue(_settings.BeginRebind(key, null, () => false));
            _devices.Press(_mouse.leftButton);
            _devices.Release(_mouse.leftButton);
            Assert.AreEqual("<Mouse>/leftButton", Find(interact, "<Keyboard>/e").effectivePath);
            Assert.AreEqual("<Keyboard>/e", Find(_actions["Player/Attack"], "<Mouse>/leftButton").effectivePath);
        }

        [Test]
        public void GameplayRowsFollowNativeConsumersAndGamepadSticksCanSwap()
        {
            var kb = _settings.GetBindings(false);
            var pad = _settings.GetBindings(true);
            Assert.IsFalse(kb.Any(b => b.Id == Find(_actions["Player/Crouch"], "<Keyboard>/c").id));
            Assert.IsFalse(kb.Any(b => b.Id == Find(_actions["Player/Map"], "<Keyboard>/m").id));
            Assert.IsFalse(kb.Any(b => b.Id == Find(_actions["Player/Look"], "<Pointer>/delta").id));
            Assert.AreEqual("アイテム使用", pad.Single(b => b.Id == Find(_actions["Player/Crouch"], "<Gamepad>/buttonEast").id).Label);
            InputAction move = _actions["Player/Move"];
            InputAction look = _actions["Player/Look"];
            Assert.IsTrue(_settings.BeginRebind(Find(move, "<Gamepad>/leftStick").id, null));
            _devices.Set(_pad.rightStick, Vector2.right);
            Assert.IsTrue(_settings.IsListening);
            _devices.Set(_pad.rightStick, Vector2.zero);
            Assert.AreEqual("<Gamepad>/rightStick", Find(move, "<Gamepad>/leftStick").effectivePath);
            Assert.AreEqual("<Gamepad>/leftStick", Find(look, "<Gamepad>/rightStick").effectivePath);
        }

        private static InputBinding Find(InputAction action, string path) => action.bindings.Single(b => b.path == path);
    }
}
