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
            _devices = new ProjectWideInputTestFixture();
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

        [TestCase(false)]
        [TestCase(true)]
        public void GamepadRelease_ResetOrRemovalDoesNotCommitSwap(bool remove)
        {
            const string shoulder = "<Gamepad>/rightShoulder", south = "<Gamepad>/buttonSouth";
            InputAction attack = _actions["Player/Attack"], sprint = _actions["Player/Sprint"];
            string result = null;
            Assert.IsTrue(_settings.BeginRebind(Find(attack, shoulder).id, message => result = message));
            _devices.Press(_pad.buttonSouth);
            Assert.IsTrue(_settings.IsListening);
            Assert.IsFalse(PlayerPrefs.HasKey(ExpeditionKeyBindings.k_Preference));
            if (remove) { InputSystem.RemoveDevice(_pad); }
            else { InputSystem.ResetDevice(_pad); }
            InputSystem.Update();
            Assert.IsFalse(_settings.IsListening);
            Assert.AreEqual("入力の変更を取り消しました。", result);
            Assert.AreEqual(shoulder, Find(attack, shoulder).effectivePath);
            Assert.AreEqual(south, Find(sprint, south).effectivePath);
            Assert.IsFalse(PlayerPrefs.HasKey(ExpeditionKeyBindings.k_Preference));
        }

        [Test]
        public void GamepadRelease_ResetOfOtherDeviceStillRequiresReleaseAndSwapsOnlyOnce()
        {
            const string shoulder = "<Gamepad>/rightShoulder", south = "<Gamepad>/buttonSouth";
            InputAction attack = _actions["Player/Attack"], sprint = _actions["Player/Sprint"];
            Gamepad other = InputSystem.AddDevice<Gamepad>();
            int completed = 0;
            Assert.IsTrue(_settings.BeginRebind(Find(attack, shoulder).id, _ => completed++));
            _devices.Press(_pad.buttonSouth);
            InputSystem.ResetDevice(other);
            InputSystem.Update();
            Assert.IsTrue(_settings.IsListening);
            Assert.AreEqual(0, completed);
            _devices.Release(_pad.buttonSouth);
            InputSystem.ResetDevice(_pad);
            InputSystem.Update();
            Assert.AreEqual(1, completed);
            Assert.AreEqual(south, Find(attack, shoulder).effectivePath);
            Assert.AreEqual(shoulder, Find(sprint, south).effectivePath);
            Assert.IsTrue(PlayerPrefs.HasKey(ExpeditionKeyBindings.k_Preference));
        }

        [Test]
        public void GamepadDuplicateSwapsBothActionsAndLeavesMenuSubmitIntact()
        {
            InputAction attack = _actions["Player/Attack"];
            InputAction sprint = _actions["Player/Sprint"];
            InputAction submit = _actions["UI/Submit"];
            int submits = 0;
            int attacks = 0;
            submit.performed += _ => submits++;
            attack.performed += _ => attacks++;
            submit.Enable();
            attack.Enable();
            Assert.IsTrue(_settings.BeginRebind(Find(attack, "<Gamepad>/rightShoulder").id, null));
            _devices.Press(_pad.buttonSouth);
            _devices.Release(_pad.buttonSouth);
            Assert.IsFalse(_settings.IsListening);
            Assert.AreEqual(0, submits);
            Assert.AreEqual(0, attacks);
            Assert.AreEqual("<Gamepad>/rightShoulder", Find(sprint, "<Gamepad>/buttonSouth").effectivePath);
            _devices.Press(_pad.buttonSouth);
            Assert.AreEqual(1, attacks);
            Assert.AreEqual(1, submits);
            Assert.IsTrue(submit.bindings.All(b => b.overridePath == null));
            _settings.ResetToDefaults();
            Assert.AreEqual("<Gamepad>/rightShoulder", Find(attack, "<Gamepad>/rightShoulder").effectivePath);
            Assert.AreEqual("<Gamepad>/buttonSouth", Find(sprint, "<Gamepad>/buttonSouth").effectivePath);
            Assert.IsFalse(PlayerPrefs.HasKey(ExpeditionKeyBindings.k_Preference));
        }

        [Test]
        public void GamepadRebind_KeepsTapAndHoldTogetherInBothDirections()
        {
            const string stick = "<Gamepad>/rightStickPress", south = "<Gamepad>/buttonSouth", view = "<Gamepad>/select";
            Assert.IsTrue(_settings.BeginRebind(Find(_actions["Player/LockOn"], stick).id, null));
            _devices.Press(_pad.buttonSouth);
            _devices.Release(_pad.buttonSouth);
            Assert.AreEqual(south, Find(_actions["Player/LockOn"], stick).effectivePath);
            Assert.AreEqual("<Gamepad>/buttonNorth", Find(_actions["Player/GripSwitch"], "<Gamepad>/buttonNorth").effectivePath);
            Assert.AreEqual(stick, Find(_actions["Player/Sprint"], south).effectivePath);

            Assert.IsTrue(_settings.BeginRebind(Find(_actions["Player/Sprint"], south).id, null));
            _devices.Press(_pad.selectButton);
            _devices.Release(_pad.selectButton);
            Assert.AreEqual(view, Find(_actions["Player/Sprint"], south).effectivePath);
            Assert.AreEqual(stick, Find(_actions["Player/Map"], view).effectivePath);
            Assert.AreEqual(stick, Find(_actions["Player/WeaponSwitch"], view).effectivePath);
        }

        [Test]
        public void OldCustomKeys_PreserveSwapsWithoutFiringTheNewActionsAtTheSameTime()
        {
            const string stick = "<Gamepad>/rightStickPress", south = "<Gamepad>/buttonSouth";
            string Record(string action, string from, string to) =>
                "{\"id\":\"" + Find(_actions["Player/" + action], from).id + "\",\"path\":\"" + to + "\"}";
            string saved = "{\"bindings\":[" + Record("LockOn", stick, south) + ","
                + Record("Sprint", south, stick) + "," + Record("Sprint", "<Keyboard>/space", "<Keyboard>/z") + "]}";
            PlayerPrefs.SetString(ExpeditionKeyBindings.k_Preference, saved);
            ExpeditionKeyBindings.ApplySaved(_actions);
            Assert.AreEqual("<Gamepad>/buttonNorth", Find(_actions["Player/GripSwitch"], "<Gamepad>/buttonNorth").effectivePath);
            Assert.AreEqual(south, Find(_actions["Player/LockOn"], stick).effectivePath);
            Assert.AreEqual(stick, Find(_actions["Player/Sprint"], south).effectivePath);
            Assert.AreEqual("<Keyboard>/z", Find(_actions["Player/Sprint"], "<Keyboard>/space").effectivePath);
            Assert.IsNull(_actions.FindAction("Player/Skill"));
            Assert.AreEqual(saved, PlayerPrefs.GetString(ExpeditionKeyBindings.k_Preference));
        }

        [Test]
        public void OldSharedLockAndGripBinding_OnlyLockKeepsTheCustomButton()
        {
            const string stick = "<Gamepad>/rightStickPress", north = "<Gamepad>/buttonNorth";
            const string south = "<Gamepad>/buttonSouth", left = "<Gamepad>/leftStickPress";
            string Record(string action, string from, string to) =>
                "{\"id\":\"" + Find(_actions["Player/" + action], from).id + "\",\"path\":\"" + to + "\"}";
            // 旧版でロック・持ち方の組とジャンプを交換したセーブ。割当先は同じIDで移行する。
            string saved = "{\"separateWeaponSkill\":true,\"bindings\":[" + Record("GripSwitch", north, south)
                + "," + Record("LockOn", stick, south) + "," + Record("Jump", left, stick) + "]}";
            PlayerPrefs.SetString(ExpeditionKeyBindings.k_Preference, saved);
            ExpeditionKeyBindings.ApplySaved(_actions);
            Assert.AreEqual(south, Find(_actions["Player/LockOn"], stick).effectivePath);
            Assert.AreEqual(north, Find(_actions["Player/GripSwitch"], north).effectivePath);
            Assert.AreEqual(stick, Find(_actions["Player/Jump"], left).effectivePath);
            Assert.AreEqual(left, Find(_actions["Player/Sprint"], south).effectivePath);
            Assert.AreEqual(saved, PlayerPrefs.GetString(ExpeditionKeyBindings.k_Preference));

            Assert.IsTrue(_settings.BeginRebind(Find(_actions["Player/Move"], "<Keyboard>/w").id, null));
            _devices.Press(_keys.tKey);
            _devices.Release(_keys.tKey);
            string rewritten = PlayerPrefs.GetString(ExpeditionKeyBindings.k_Preference);
            Assert.That(rewritten, Does.Not.Contain("separateWeaponSkill"));
            Assert.That(rewritten, Does.Contain("\"runUpControls\":true"));

            var next = InputActionAsset.FromJson(_shipped);
            try
            {
                ExpeditionKeyBindings.ApplySaved(next);
                Assert.AreEqual("<Keyboard>/t", Find(next["Player/Move"], "<Keyboard>/w").effectivePath);
                Assert.AreEqual(south, Find(next["Player/LockOn"], stick).effectivePath);
                Assert.AreEqual(north, Find(next["Player/GripSwitch"], north).effectivePath);
                Assert.AreEqual(stick, Find(next["Player/Jump"], left).effectivePath);
                Assert.AreEqual(left, Find(next["Player/Sprint"], south).effectivePath);
            }
            finally { UnityEngine.Object.DestroyImmediate(next); }
        }

        [Test]
        public void ListeningRejectsReservedInputsAndCancelsWithoutChangingBindings()
        {
            InputAction interact = _actions["Player/Interact"];
            Guid key = Find(interact, "<Keyboard>/e").id;
            Guid pad = Find(interact, "<Gamepad>/buttonEast").id;
            string message = null;
            Assert.IsTrue(_settings.BeginRebind(key, status => message = status));
            _devices.Press(_pad.buttonWest);
            _devices.Set(_mouse.position, new Vector2(20f, 40f));
            _devices.Set(_mouse.delta, new Vector2(3f, 4f));
            _devices.Set(_mouse.scroll, new Vector2(0f, 120f));
            _devices.Set(_mouse.scroll, Vector2.zero);
            _devices.Set(_mouse.clickCount, 2);
            _devices.Set(_mouse.clickCount, 0);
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
            foreach (var button in new[] { _mouse.rightButton, _mouse.middleButton, _mouse.backButton, _mouse.forwardButton })
            {
                Assert.IsTrue(_settings.BeginRebind(key, null));
                _devices.Press(button);
                _devices.Release(button);
                Assert.AreEqual("<Mouse>/" + button.name, Find(interact, "<Keyboard>/e").effectivePath);
            }

            _settings.ResetToDefaults();
            foreach (string path in new[] { "<Mouse>/scroll/up", "<Mouse>/scroll/y", "<Mouse>/press", "<Mouse>/clickCount" })
            {
                PlayerPrefs.SetString(ExpeditionKeyBindings.k_Preference,
                    "{\"bindings\":[{\"id\":\"" + key + "\",\"path\":\"" + path + "\"}]}");
                ExpeditionKeyBindings.ApplySaved(_actions);
                Assert.IsNull(Find(interact, "<Keyboard>/e").overridePath, path);
            }
        }

        [Test]
        public void CorruptSettingsAreBackedUpOnlyWhenAnAcceptedBindingReplacesThem()
        {
            const string backupKey = ExpeditionKeyBindings.k_Preference + ".corrupt";
            string previousBackup = PlayerPrefs.HasKey(backupKey) ? PlayerPrefs.GetString(backupKey) : null;
            const string damaged = "{broken keyboard settings";
            try
            {
                PlayerPrefs.DeleteKey(backupKey);
                PlayerPrefs.SetString(ExpeditionKeyBindings.k_Preference, damaged);
                Guid id = Find(_actions["Player/Interact"], "<Keyboard>/e").id;
                ExpeditionKeyBindings.ApplySaved(_actions);
                Assert.IsTrue(_settings.BeginRebind(id, null));
                _settings.Cancel();
                Assert.AreEqual(damaged, PlayerPrefs.GetString(ExpeditionKeyBindings.k_Preference));
                Assert.IsFalse(PlayerPrefs.HasKey(backupKey));

                Assert.IsTrue(_settings.BeginRebind(id, null));
                _devices.Press(_keys.tKey);
                _devices.Release(_keys.tKey);
                StringAssert.Contains("<Keyboard>/t", PlayerPrefs.GetString(ExpeditionKeyBindings.k_Preference));
                Assert.AreEqual(damaged, PlayerPrefs.GetString(backupKey));

                Assert.IsTrue(_settings.BeginRebind(id, null));
                _devices.Press(_keys.yKey);
                _devices.Release(_keys.yKey);
                Assert.AreEqual(damaged, PlayerPrefs.GetString(backupKey));
            }
            finally
            {
                if (previousBackup == null) { PlayerPrefs.DeleteKey(backupKey); }
                else { PlayerPrefs.SetString(backupKey, previousBackup); }
            }
        }

        [Test]
        public void CombatHints_BothControlSchemes_ExplainSwordCrossbowAndShieldlessGuard()
        {
            foreach (bool gamepad in new[] { false, true })
            {
                var rows = _settings.GetBindings(gamepad);
                string Hint(string action, string keys, string pad) =>
                    rows.Single(row => row.Id == Find(_actions["Player/" + action], gamepad ? pad : keys).id).Description;
                string attack = Hint("Attack", "<Mouse>/leftButton", "<Gamepad>/rightShoulder");
                StringAssert.Contains("弩", attack);
                StringAssert.Contains("三段", attack);
                StringAssert.Contains("盾なし", Hint("Guard", "<Mouse>/rightButton", "<Gamepad>/leftShoulder"));
                StringAssert.Contains("固有技", Hint("WeaponSkill", "<Keyboard>/leftCtrl", "<Gamepad>/leftTrigger"));
                StringAssert.DoesNotContain("固有技", Hint("HeavyAttack", "<Keyboard>/x", "<Gamepad>/rightTrigger"));
                StringAssert.Contains("対象変更", Hint("LockOn", "<Mouse>/middleButton", "<Gamepad>/rightStickPress"));
                StringAssert.DoesNotContain("触媒", Hint("HeavyAttack", "<Keyboard>/x", "<Gamepad>/rightTrigger"));
                string sprint = Hint("Sprint", "<Keyboard>/space", "<Gamepad>/buttonSouth");
                StringAssert.Contains("詠唱", sprint);
                StringAssert.Contains("長押し", sprint);
                StringAssert.Contains("疾走", sprint);
                StringAssert.Contains("助走", Hint("Jump", "<Keyboard>/c", "<Gamepad>/leftStickPress"));
                StringAssert.Contains("落下攻撃", Hint("HeavyAttack", "<Keyboard>/x", "<Gamepad>/rightTrigger"));
            }
        }

        [Test]
        public void GameplayRowsFollowNativeConsumersAndGamepadSticksCanSwap()
        {
            var kb = _settings.GetBindings(false);
            var pad = _settings.GetBindings(true);
            Assert.IsFalse(kb.Any(b => b.Id == Find(_actions["Player/ItemUse"], "<Gamepad>/buttonWest").id));
            Assert.IsFalse(kb.Any(b => b.Id == Find(_actions["Player/Map"], "<Keyboard>/m").id));
            Assert.IsFalse(kb.Any(b => b.Id == Find(_actions["Player/Look"], "<Pointer>/delta").id));
            Assert.AreEqual("アイテム使用", pad.Single(b => b.Id == Find(_actions["Player/ItemUse"], "<Gamepad>/buttonWest").id).Label);
            InputAction move = _actions["Player/Move"];
            InputAction look = _actions["Player/Look"];
            Assert.IsTrue(_settings.BeginRebind(Find(move, "<Gamepad>/leftStick").id, null));
            _devices.Set(_pad.rightStick, Vector2.right);
            Assert.IsTrue(_settings.IsListening);
            _devices.Set(_pad.rightStick, Vector2.zero);
            Assert.AreEqual("<Gamepad>/rightStick", Find(move, "<Gamepad>/leftStick").effectivePath);
            Assert.AreEqual("<Gamepad>/leftStick", Find(look, "<Gamepad>/rightStick").effectivePath);
        }

        [Test]
        public void ResetRestoresEarlierOverridesAndPreservesLaterExternalChanges()
        {
            InputAction jump = _actions["Player/Jump"];
            InputAction interact = _actions["Player/Interact"];
            int index = jump.GetBindingIndex(new InputBinding { path = "<Keyboard>/c" });
            Guid id = jump.bindings[index].id;
            jump.ApplyBindingOverride(index, "<Keyboard>/z");
            interact.ApplyBindingOverride(interact.GetBindingIndex(new InputBinding { path = "<Keyboard>/e" }), "<Keyboard>/b");
            ExpeditionKeyBindings.ApplySaved(_actions);
            Assert.AreEqual("<Keyboard>/z", jump.bindings[index].overridePath);

            Assert.IsTrue(_settings.BeginRebind(id, null));
            _devices.Press(_keys.tKey);
            _devices.Release(_keys.tKey);
            Assert.AreEqual("<Keyboard>/t", jump.bindings[index].overridePath);
            _settings.ResetToDefaults();
            Assert.AreEqual("<Keyboard>/z", jump.bindings[index].overridePath);
            Assert.AreEqual("<Keyboard>/b", Find(interact, "<Keyboard>/e").overridePath);

            Assert.IsTrue(_settings.BeginRebind(id, null));
            _devices.Press(_keys.tKey);
            _devices.Release(_keys.tKey);
            jump.ApplyBindingOverride(index, "<Keyboard>/u");
            ExpeditionKeyBindings.ApplySaved(_actions);
            _settings.ResetToDefaults();
            Assert.AreEqual("<Keyboard>/u", jump.bindings[index].overridePath);
        }

        [Test]
        public void RegeneratedGuidRestoresOnlyTheMatchingCompositePartAndMigratesOnEdit()
        {
            Guid original = Find(_actions["Player/Move"], "<Keyboard>/w").id;
            Assert.IsTrue(_settings.BeginRebind(original, null));
            _devices.Press(_keys.tKey);
            _devices.Release(_keys.tKey);

            Guid updated = Guid.NewGuid();
            var regenerated = InputActionAsset.FromJson(_shipped.Replace(original.ToString(), updated.ToString()));
            try
            {
                InputAction move = regenerated["Player/Move"];
                move.ChangeBindingWithPath("<Keyboard>/downArrow").WithPath("<Keyboard>/w");
                using var options = new ExpeditionKeyBindings(regenerated);
                Assert.AreEqual("<Keyboard>/t", move.bindings.Single(b => b.id == updated).overridePath);
                Assert.IsNull(move.bindings.Single(b => b.name == "down" && b.path == "<Keyboard>/w").overridePath);
                Assert.IsNull(Find(move, "<Keyboard>/upArrow").overridePath);

                Assert.IsTrue(options.BeginRebind(updated, null));
                _devices.Press(_keys.yKey);
                _devices.Release(_keys.yKey);
                string stored = PlayerPrefs.GetString(ExpeditionKeyBindings.k_Preference);
                StringAssert.Contains(updated.ToString(), stored);
                StringAssert.DoesNotContain(original.ToString(), stored);
                ExpeditionKeyBindings.ApplySaved(_actions);
                Assert.AreEqual("<Keyboard>/y", Find(_actions["Player/Move"], "<Keyboard>/w").overridePath);
                options.ResetToDefaults();
                Assert.IsNull(move.bindings.Single(b => b.id == updated).overridePath);
            }
            finally { UnityEngine.Object.DestroyImmediate(regenerated); }
        }

        [Test]
        public void AmbiguousFallbackSkipsBothCandidatesAndLegacyGuidStillRestores()
        {
            Guid original = Find(_actions["Player/Move"], "<Keyboard>/w").id;
            Assert.IsTrue(_settings.BeginRebind(original, null));
            _devices.Press(_keys.tKey);
            _devices.Release(_keys.tKey);
            var ambiguous = InputActionAsset.FromJson(_shipped.Replace(original.ToString(), Guid.NewGuid().ToString()));
            try
            {
                InputAction move = ambiguous["Player/Move"];
                move.ChangeBindingWithPath("<Keyboard>/upArrow").WithPath("<Keyboard>/w");
                ExpeditionKeyBindings.ApplySaved(ambiguous);
                Assert.IsTrue(move.bindings.All(b => b.overridePath == null));
            }
            finally { UnityEngine.Object.DestroyImmediate(ambiguous); }

            _settings.ResetToDefaults();
            PlayerPrefs.SetString(ExpeditionKeyBindings.k_Preference,
                "{\"bindings\":[{\"id\":\"" + original + "\",\"path\":\"<Keyboard>/y\"}]}");
            ExpeditionKeyBindings.ApplySaved(_actions);
            Assert.AreEqual("<Keyboard>/y", Find(_actions["Player/Move"], "<Keyboard>/w").overridePath);
        }

        private static InputBinding Find(InputAction action, string path) => action.bindings.Single(b => b.path == path);
    }
}
