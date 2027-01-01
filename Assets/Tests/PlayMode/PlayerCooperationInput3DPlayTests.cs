using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
    public sealed partial class PlayerCooperationInput3DPlayTests
    {
        private readonly InputTestFixture _devices = new ProjectWideInputTestFixture();
        private readonly List<CharacterInfo> _actorSettings = new List<CharacterInfo>();
        private readonly List<ScriptableObject> _combatSettings = new List<ScriptableObject>();
        private Scene _scene;
        private Scene _previousScene;
        private InputActionAsset _actions;
        private CharacterActor3D _knight;
        private PlayerCombatLoadout3D _loadout;
        private CompanionController3D _companion;
        private PlayerInput _input;
        private PlayerCharacterInput3D _adapter;
        private Keyboard _keyboard;
        private Mouse _mouse;
        private Gamepad _pad;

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
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _mouse = InputSystem.AddDevice<Mouse>();
            _pad = InputSystem.AddDevice<Gamepad>();

            _previousScene = SceneManager.GetActiveScene();
            _scene = SceneManager.CreateScene("PlayerCooperationInput3D", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_scene);
            GameObject manager = new GameObject("Cooperation game manager");
            manager.SetActive(false);
            GameObject projectiles = new GameObject("3D projectiles");
            projectiles.transform.SetParent(manager.transform, false);
            projectiles.AddComponent<ProjectileManager3D>();
            manager.AddComponent<GameManager>();
            manager.SetActive(true);
            GameObject floor = new GameObject("Floor");
            floor.transform.position = Vector3.down * 0.5f;
            floor.AddComponent<BoxCollider>().size = new Vector3(25f, 1f, 25f);

            _knight = CreateActor("Knight", Vector3.zero, CharacterFeature.Player);
            CharacterActor3D sister = CreateActor("Sister", Vector3.right * 1.5f, CharacterFeature.Companion);
            _companion = sister.gameObject.AddComponent<CompanionController3D>();
            _companion.ConfigureForTest(_knight);

            _input = _knight.gameObject.AddComponent<PlayerInput>();
            _input.actions = _actions;
            _input.defaultActionMap = "Player";
            _input.neverAutoSwitchControlSchemes = true;
            _adapter = _knight.gameObject.AddComponent<PlayerCharacterInput3D>();
            _loadout = _knight.gameObject.AddComponent<PlayerCombatLoadout3D>();
            typeof(PlayerCharacterInput3D).GetField("companion", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_adapter, _companion);
            _knight.gameObject.SetActive(true);
            sister.gameObject.SetActive(true);
            _input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, _mouse);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            SceneManager.SetActiveScene(_previousScene);
            if (_scene.isLoaded) { yield return SceneManager.UnloadSceneAsync(_scene); }
            TestSceneHelper.Cleanup();
            Object.Destroy(_actions);
            foreach (CharacterInfo info in _actorSettings) { Object.Destroy(info); }
            _actorSettings.Clear();
            foreach (ScriptableObject asset in _combatSettings) { Object.Destroy(asset); }
            _combatSettings.Clear();
            yield return null;
            _devices.TearDown();
        }

        [UnityTest]
        public IEnumerator FireCooperation_OnlyReleaseStartsTheCastAndMapChangeCancelsAim()
        {
            var fire = CreateSupport(4245, StatusEffectId.AttackUp, true);
            SetField(fire, "effectKind", PlayerCombatLoadout3D.CooperationEffectKind.Fireball);
            SetField(_loadout, "cooperationOptions", new[] { fire });
            SetField(_loadout, "startingCooperationId", 4245);
            yield return null;
            Assert.AreEqual(4245, _loadout.CurrentCooperationId);
            _input.camera = new GameObject("Aim").AddComponent<Camera>();
            _input.camera.transform.position = new Vector3(0, 1, -3);
            PressKeyboard(true);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_companion.IsCooperating);
            _input.SwitchCurrentActionMap("UI");
            PressKeyboard(false);
            _input.SwitchCurrentActionMap("Player");
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_companion.IsCooperating);
            Assert.AreEqual(0f, _companion.CooperationCooldownRemaining);
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_companion.IsCooperating);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            _input.camera.transform.rotation = Quaternion.Euler(0, 90, 0);
            _knight.transform.position += Vector3.left;
            GameManager.Actions.Execution.Tick(.4f);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            GameManager.Projectiles3D.SimulationTick(.2f);
            var shot = _scene.GetRootGameObjects().Single(g => g.activeSelf && g.name == "[Projectile 3D]");
            Assert.Greater(shot.transform.position.z, 2f);
            Assert.Less(shot.transform.position.x, 1.5f);
        }

        [UnityTest]
        public IEnumerator GamepadCooperation_DpadRightStartsSupportOnTheKnight()
        {
            _input.SwitchCurrentControlScheme("Gamepad", _pad);
            Assert.IsFalse(_companion.IsCooperating);
            InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.DpadRight));
            InputSystem.Update();
            Assert.IsFalse(_companion.IsCooperating);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_companion.IsCooperating);

            InputSystem.QueueStateEvent(_pad, new GamepadState());
            InputSystem.Update();
            for (int i = 0; i < 30 && DefenseMultiplier() <= 1f; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(DefenseMultiplier(), Is.GreaterThan(1f));
        }

        [UnityTest]
        public IEnumerator MovementAndFieldOrders_SelectOnlyAssignedTacticModesDuringGameplay()
        {
            var config = new CompanionAIConfig
            {
                modes = new[] { new AIMode(), new AIMode(), new AIMode(), new AIMode() },
                shortcutModeBindings = new[] { 2, 0, 3, 1 },
                modeTransitionRules = new[] { new ModeTransitionRule { sourceModeIndex = -1, targetModeIndex = 0 } }
            };
            _companion.SetAIConfig(config);
            _input.SwitchCurrentControlScheme("Gamepad", _pad);
            Vector2[] directions = { Vector2.up, Vector2.right, Vector2.down, Vector2.left };
            void Pad(Vector2 direction, bool pressed)
            {
                var state = new GamepadState { leftStick = direction };
                InputSystem.QueueStateEvent(_pad, pressed ? state.WithButton(GamepadButton.DpadUp) : state);
                InputSystem.Update();
            }
            foreach (bool simultaneous in new[] { false, true })
            {
                foreach (Vector2 direction in directions)
                {
                    if (!simultaneous) { Pad(direction, false); }
                    Pad(direction, true);
                    _devices.currentTime += .42d;
                    Pad(direction, false);
                    Pad(Vector2.zero, false);
                    yield return new WaitForFixedUpdate();
                    yield return new WaitForFixedUpdate();
                    int slot = System.Array.IndexOf(directions, direction);
                    Assert.AreEqual(config.shortcutModeBindings[slot], _companion.ActiveModeIndex,
                        $"direction={direction}, simultaneous={simultaneous}");
                    Assert.IsFalse(_companion.IsCooperating);
                }
            }

            _input.SwitchCurrentActionMap("UI");
            Pad(Vector2.down, true);
            _devices.currentTime += .42d;
            Pad(Vector2.down, false);
            Pad(Vector2.zero, false);
            _input.SwitchCurrentActionMap("Player");
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, _companion.ActiveModeIndex);

            _input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, _mouse);
            IEnumerator HoldForwardAndReleaseOrder()
            {
                InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.W, Key.F));
                InputSystem.Update();
                _devices.currentTime += .42d;
                InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.W));
                InputSystem.Update();
                InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(_companion.IsCooperating);
            }

            yield return HoldForwardAndReleaseOrder();
            Assert.AreEqual(2, _companion.ActiveModeIndex);
            config.shortcutModeBindings[0] = -1;
            _companion.SetAIConfig(config);
            yield return HoldForwardAndReleaseOrder();
            Assert.AreEqual(0, _companion.ActiveModeIndex);
        }

        [UnityTest]
        public IEnumerator KeyboardCooperation_MapFocusDisableAndOwnerReplacementCancelThePendingPress()
        {
            PressKeyboard(true);
            _input.SwitchCurrentActionMap("UI");
            _input.SwitchCurrentActionMap("Player");
            PressKeyboard(false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_companion.IsCooperating);

            PressKeyboard(true);
            _knight.gameObject.SendMessage("OnApplicationFocus", false);
            PressKeyboard(false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_companion.IsCooperating);

            PressKeyboard(true);
            _adapter.enabled = false;
            _adapter.enabled = true;
            PressKeyboard(false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_companion.IsCooperating);

            PressKeyboard(true);
            ActorRef previous = _knight.Actor;
            _knight.enabled = false;
            _knight.enabled = true;
            Assert.AreNotEqual(previous, _knight.Actor);
            PressKeyboard(false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_companion.IsCooperating);

            PressKeyboard(true);
            PressKeyboard(false);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_companion.IsCooperating);
        }

        [UnityTest]
        public IEnumerator KeyboardCooperation_CancelledDuringStartedKeepsActorsButSkipsEffectAndCooldown()
        {
            ActorRef caster = _companion.GetComponent<CharacterActor3D>().Actor;
            ActorRef knight = _knight.Actor;
            int starts = 0;
            using var cancel = GameManager.Events.OnActionExecution.Subscribe(notification =>
            {
                var execution = notification.execution;
                if (notification.kind != ActionSignalKind.Started || execution.ownerRef != caster || execution.targetRef != knight) { return; }
                if (++starts == 1) { GameManager.Actions.Execution.Cancel(execution.instanceId, force: true); }
            });
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, starts);
            Assert.IsFalse(_companion.IsCooperating);
            Assert.AreEqual(0f, _companion.CooperationCooldownRemaining);
            Assert.AreEqual(1f, DefenseMultiplier());
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(2, starts);
            Assert.IsTrue(_companion.IsCooperating);
            Assert.That(DefenseMultiplier(), Is.GreaterThan(1f));
        }

        [UnityTest]
        public IEnumerator CooperationSteps_RequesterMovesOutOfRangeDuringStarted_CancelsBeforeApplyingSupport()
        {
            const int ward = 7301;
            SetField(_loadout, "cooperationOptions", new[] { CreateSupport(ward, StatusEffectId.DefenseUp, startingOwned: true) });
            SetField(_loadout, "startingCooperationId", ward);
            yield return null;
            Assert.IsTrue(GameManager.CombatLoadout.TrySetCooperationStep(0,
                new CooperationTargetStep { primary = CooperationTarget.Sister, backup = CooperationTarget.Knight }));
            CharacterActor3D sister = _companion.GetComponent<CharacterActor3D>();
            ActorRef caster = sister.Actor;
            Vector3 origin = _knight.transform.position;
            long displacedCast = 0;
            int interruptions = 0;
            using var listener = GameManager.Events.OnActionExecution.Subscribe(notification =>
            {
                ActionExecution execution = notification.execution;
                if (execution.ownerRef != caster || execution.targetRef != caster) { return; }
                if (notification.kind == ActionSignalKind.Started && displacedCast == 0)
                {
                    displacedCast = execution.instanceId;
                    ExpeditionSavePoint3D.PlaceKnight(_knight, origin + Vector3.right * 40f, Quaternion.identity);
                }
                else if (execution.instanceId == displacedCast && notification.kind == ActionSignalKind.Interrupted)
                {
                    interruptions++;
                }
            });

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(displacedCast, Is.Positive);
            Assert.That(interruptions, Is.EqualTo(1));
            Assert.IsFalse(_companion.IsCooperating);
            Assert.That(_companion.CooperationCooldownRemaining, Is.Zero);
            Assert.That(GameManager.Data.GetStatusEffects(caster.Hash).DefenseMultiplier, Is.EqualTo(1f));
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));

            ExpeditionSavePoint3D.PlaceKnight(_knight, origin, Quaternion.identity);
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_companion.IsCooperating);
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
            Assert.That(GameManager.Data.GetStatusEffects(caster.Hash).DefenseMultiplier, Is.GreaterThan(1f));
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));
        }

        [UnityTest]
        public IEnumerator KeyboardCooperation_RetiredRecipientDuringStartCancelsTheAcceptedCast()
        {
            ActorRef retiringKnight = _knight.Actor;
            ActorRef sister = _companion.GetComponent<CharacterActor3D>().Actor;
            long retiredCast = 0;
            int interruptions = 0;
            using var listener = GameManager.Events.OnActionExecution.Subscribe(notification =>
            {
                ActionExecution execution = notification.execution;
                if (execution.ownerRef != sister || execution.targetRef != retiringKnight) { return; }
                if (notification.kind == ActionSignalKind.Started)
                {
                    retiredCast = execution.instanceId;
                    _knight.enabled = false;
                    _knight.enabled = true;
                }
                else if (notification.kind == ActionSignalKind.Interrupted && execution.instanceId == retiredCast)
                {
                    interruptions++;
                }
            });

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(retiredCast, Is.Positive);
            Assert.That(_knight.Actor, Is.Not.EqualTo(retiringKnight));
            Assert.That(GameManager.Actions.Execution.TryGetInstance(retiredCast, out _), Is.False);
            Assert.That(interruptions, Is.EqualTo(1));
            Assert.That(_companion.IsCooperating, Is.False);
            Assert.That(_companion.CooperationCooldownRemaining, Is.Zero);
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.True);
            Assert.That(DefenseMultiplier(), Is.GreaterThan(1f));
            Assert.That(interruptions, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator KeyboardCooperation_RejectsImmunityWithoutLeavingACastOrStartingCooldown()
        {
            ActorRef recipient = _knight.Actor;
            ActorRef sister = _companion.GetComponent<CharacterActor3D>().Actor;
            bool gainImmunityDuringStart = true;
            long rejectedCast = 0;
            int starts = 0;
            int interruptions = 0;
            using var listener = GameManager.Events.OnActionExecution.Subscribe(notification =>
            {
                ActionExecution execution = notification.execution;
                if (execution.ownerRef != sister || execution.targetRef != recipient) { return; }
                if (notification.kind == ActionSignalKind.Started)
                {
                    starts++;
                    if (gainImmunityDuringStart)
                    {
                        rejectedCast = execution.instanceId;
                        gainImmunityDuringStart = false;
                        SetWardImmunity(true);
                    }
                }
                else if (notification.kind == ActionSignalKind.Interrupted && execution.instanceId == rejectedCast)
                {
                    interruptions++;
                }
            });

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(rejectedCast, Is.Positive);
            Assert.That(GameManager.Actions.Execution.TryGetInstance(rejectedCast, out _), Is.False);
            Assert.That(interruptions, Is.EqualTo(1));
            Assert.That(_companion.IsCooperating, Is.False);
            Assert.That(_companion.CooperationCooldownRemaining, Is.Zero);
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));

            SetWardImmunity(false);
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(starts, Is.EqualTo(2));
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
            Assert.That(DefenseMultiplier(), Is.GreaterThan(1f));
            yield return WaitForSupportToFinish();
            Assert.That(GameManager.StatusEffects.Remove(recipient.Hash, StatusEffectId.DefenseUp), Is.True);

            SetWardImmunity(true);
            GameManager.Data.GetResources(sister.Hash).currentMp = 25f;
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(starts, Is.EqualTo(2), "Known immunity must reject a paid cast before admission.");
            Assert.That(GameManager.Data.GetVitals(sister.Hash).currentMp, Is.GreaterThanOrEqualTo(25f));
            Assert.That(_companion.IsCooperating, Is.False);
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));

            void SetWardImmunity(bool immune)
            {
                CombatStats combat = GameManager.Data.GetCombatStats(recipient.Hash);
                combat.statusDefense.defenseUp.immune = immune;
                GameManager.Data.SetCombatStats(recipient.Hash, combat);
            }
        }

        [UnityTest]
        public IEnumerator Cooperation_LoadPreflightFailureKeepsPendingInput()
            => CheckInputAcrossLoad(preflightFailure: true, writeFailure: false);

        [UnityTest]
        public IEnumerator Cooperation_NextCycleWriteFailureRestoresRevisionAndKeepsPendingInput()
            => CheckInputAcrossLoad(preflightFailure: false, writeFailure: true);

        [UnityTest]
        public IEnumerator Cooperation_ConfirmedLoadCancelsPendingInput()
            => CheckInputAcrossLoad(preflightFailure: false, writeFailure: false);

        private IEnumerator CheckInputAcrossLoad(bool preflightFailure, bool writeFailure)
        {
            const int ward = 7301;
            SetField(_loadout, "cooperationOptions", new[] { CreateSupport(ward, StatusEffectId.DefenseUp, startingOwned: true) });
            SetField(_loadout, "startingCooperationId", ward);
            yield return null;
            Assert.AreEqual(ward, _loadout.CurrentCooperationId);
            SaveManager saves = GameManager.Saves;
            SaveSlotData candidate = saves.Save(0);
            if (preflightFailure) { candidate.entries["LevelUpLogic"] = "invalid"; }
            PlayerCombatLoadoutSelection selection = GameManager.CombatLoadout;
            ulong revision = selection.CooperationSettingsRevision;
            ulong load = saves.LoadRevision;
            int notifications = 0;
            int starts = 0;
            saves.Loaded += _ => notifications++;
            ActorRef sister = _companion.GetComponent<CharacterActor3D>().Actor;
            using System.IDisposable listener = GameManager.Events.OnActionExecution.Subscribe(notification =>
            {
                if (notification.kind == ActionSignalKind.Started && notification.execution.ownerRef == sister
                    && notification.execution.targetRef == _knight.Actor) { starts++; }
            });

            TapKeyboard();
            if (writeFailure)
            {
                string directory = Path.Combine(Path.GetTempPath(), "NextCycle-" + System.Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.Combine(directory, "saves", "slot_0.json.tmp"));
                try
                {
                    GameManager.NextPlaythrough.MarkCleared();
                    LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[SaveDataStore\] 一時ファイル書き込みに失敗しました"));
                    Assert.IsFalse(GameManager.NextPlaythrough.TryBeginNextPlaythrough(0, load, 1,
                        "Assets/Scenes/ExpeditionMock3DScene.unity", new SaveDataStore(directory)));
                }
                finally { Directory.Delete(directory, true); }
            }
            else
            {
                if (preflightFailure)
                {
                    LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[SaveManager\].*スロットの事前検証に失敗しました"));
                }
                Assert.AreEqual(!preflightFailure, saves.Load(0));
            }
            bool confirmed = !preflightFailure && !writeFailure;
            Assert.AreEqual(confirmed ? 1 : 0, notifications);
            Assert.AreEqual(confirmed ? load + 1 : load, saves.LoadRevision);
            Assert.AreEqual(confirmed ? revision + 1 : revision, selection.CooperationSettingsRevision);
            Assert.AreEqual(ward, _loadout.CurrentCooperationId);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(confirmed ? 0 : 1, starts);
        }

        [UnityTest]
        public IEnumerator CooperationSteps_SupportsTheChosenAllyAndRestartsAtStepOneAfterTheWindow()
        {
            const int ward = 7301;
            SetField(_loadout, "cooperationOptions", new[] { CreateSupport(ward, StatusEffectId.DefenseUp, startingOwned: true) });
            SetField(_loadout, "startingCooperationId", ward);
            SetField(_companion, "cooperationComboInputWindow", 0.06f);
            yield return null;
            Assert.That(_loadout.CurrentCooperationId, Is.EqualTo(ward));
            var selection = GameManager.CombatLoadout;
            selection.TrySetCooperationStep(0, new CooperationTargetStep { primary = CooperationTarget.Sister, backup = CooperationTarget.Knight });
            selection.TrySetCooperationStep(1, new CooperationTargetStep { primary = CooperationTarget.Knight, backup = CooperationTarget.Sister });
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            var caster = _companion.GetComponent<CharacterActor3D>().Actor;
            Assert.IsTrue(GameManager.StatusEffects.Remove(caster.Hash, StatusEffectId.DefenseUp));
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));
            yield return WaitForSupportToFinish();
            for (int i = 0; i < 8; i++) { yield return new WaitForFixedUpdate(); }
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.StatusEffects.Remove(caster.Hash, StatusEffectId.DefenseUp));
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));
        }

        [UnityTest]
        public IEnumerator Cooperation_ReplacingLoadoutAfterPress_RequiresANewPressForTheNewSupport()
        {
            const int support = 7302;
            SetField(_loadout, "cooperationOptions", new[] { CreateSupport(support, StatusEffectId.DefenseUp, true) });
            SetField(_loadout, "startingCooperationId", support);
            yield return null;
            Assert.AreEqual(support, _loadout.CurrentCooperationId);

            TapKeyboard();
            Object.DestroyImmediate(_loadout);
            _loadout = _knight.gameObject.AddComponent<PlayerCombatLoadout3D>();
            SetField(_loadout, "cooperationOptions", new[] { CreateSupport(support, StatusEffectId.AttackUp, true) });
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_companion.IsCooperating);
            Assert.AreEqual(1f, AttackMultiplier());
            Assert.AreEqual(1f, DefenseMultiplier());

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.Greater(AttackMultiplier(), 1f);
            Assert.AreEqual(1f, DefenseMultiplier());
            Assert.Greater(_companion.CooperationCooldownRemaining, 0f);
        }

        [UnityTest]
        public IEnumerator Cooperation_SwitchingToAKnightWithoutLoadout_DoesNotReusePreviousEquipment()
        {
            const int support = 7302;
            SetField(_loadout, "cooperationOptions", new[] { CreateSupport(support, StatusEffectId.AttackUp, true) });
            SetField(_loadout, "startingCooperationId", support);
            yield return null;
            Assert.AreEqual(support, _loadout.CurrentCooperationId);
            CharacterActor3D replacement = CreateActor("Replacement", Vector3.forward, CharacterFeature.Player);
            replacement.gameObject.SetActive(true);
            _companion.ConfigureForTest(replacement);
            yield return null;
            Assert.IsFalse(_companion.TryCooperate(_knight));
            Assert.IsTrue(_companion.TryCooperate(replacement));
            Assert.AreEqual(1f, GameManager.Data.GetStatusEffects(replacement.Actor.Hash).AttackMultiplier);
            Assert.Greater(GameManager.Data.GetStatusEffects(replacement.Actor.Hash).DefenseMultiplier, 1f);
            Assert.AreEqual(1f, DefenseMultiplier());
        }

        [UnityTest]
        public IEnumerator KeyboardCooperation_UsesEquippedOwnedSupportAndKeepsEachCooldown()
        {
            const int ward = 7301;
            const int attack = 7302;
            const int unowned = 7303;
            const int unsupported = 7304;
            SetField(_loadout, "cooperationOptions", new[]
            {
                CreateSupport(ward, StatusEffectId.DefenseUp, startingOwned: true),
                CreateSupport(attack, StatusEffectId.AttackUp, startingOwned: true),
                CreateSupport(unowned, StatusEffectId.AttackUp, startingOwned: false),
                CreateSupport(unsupported, StatusEffectId.SpeedUp, startingOwned: true),
            });
            SetField(_loadout, "startingCooperationId", ward);
            yield return null;
            Assert.That(_loadout.CurrentCooperationId, Is.EqualTo(ward));
            Assert.That(_loadout.TryEquipCooperation(unowned), Is.False);
            Assert.That(GameManager.Inventory.GetCount(unsupported, ItemCategory.CompanionMagic), Is.Zero);
            GameManager.Inventory.Add(unsupported, ItemCategory.CompanionMagic, 1, 1);
            Assert.That(_loadout.TryEquipCooperation(unsupported), Is.False);
            Assert.That(_loadout.CurrentCooperationId, Is.EqualTo(ward));
            CharacterActor3D sister = _companion.GetComponent<CharacterActor3D>();
            GameManager.Data.GetResources(sister.Actor.Hash).currentMp = 25f;

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.True);
            Assert.That(DefenseMultiplier(), Is.GreaterThan(1f));
            Assert.That(AttackMultiplier(), Is.EqualTo(1f));
            Assert.That(CooperationMp(), Is.GreaterThanOrEqualTo(25f));
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
            yield return WaitForSupportToFinish();
            Assert.That(GameManager.StatusEffects.Remove(_knight.Actor.Hash, StatusEffectId.DefenseUp), Is.True);

            PressKeyboard(true);
            Assert.That(_loadout.TryEquipCooperation(attack), Is.True);
            PressKeyboard(false);
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.False, "Changing equipment discards the press queued for the old choice.");
            Assert.That(AttackMultiplier(), Is.EqualTo(1f));
            Assert.That(_companion.CooperationCooldownRemaining, Is.Zero);

            float beforeFirstAttack = CooperationMp();
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.True);
            Assert.That(AttackMultiplier(), Is.GreaterThan(1f));
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));
            Assert.That(CooperationMp(), Is.GreaterThanOrEqualTo(beforeFirstAttack));
            yield return WaitForSupportToFinish();

            Assert.That(_loadout.TryEquipCooperation(ward), Is.True);
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive, "Re-equipping the ward retains its previous cooldown.");
            float beforeRepeatWard = CooperationMp();
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.True);
            Assert.That(DefenseMultiplier(), Is.GreaterThan(1f));
            Assert.That(beforeRepeatWard - CooperationMp(), Is.EqualTo(12f).Within(0.15f));
            yield return WaitForSupportToFinish();

            Assert.That(GameManager.Inventory.Remove(ward, 1), Is.EqualTo(1));
            Assert.That(GameManager.StatusEffects.Remove(_knight.Actor.Hash, StatusEffectId.DefenseUp), Is.True);
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.False);
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f), "An unowned configured choice cannot cast the legacy ward.");

            float CooperationMp() => GameManager.Data.GetVitals(sister.Actor.Hash).currentMp;
        }

        [UnityTest]
        public IEnumerator KeyboardCooperation_EquipsReflectionShieldAndRejectsInvalidPaidMetadata()
        {
            const int ward = 7321;
            const int reflection = 7322;
            PlayerCombatLoadout3D.CooperationOption shield = CreateSupport(reflection, StatusEffectId.None, startingOwned: true);
            SetField(shield, "effectKind", PlayerCombatLoadout3D.CooperationEffectKind.ReflectionShield);
            SetField(shield, "shieldDuration", 5f);
            SetField(shield, "shieldRadius", 1.2f);
            SetField(_loadout, "cooperationOptions", new[]
            {
                CreateSupport(ward, StatusEffectId.DefenseUp, startingOwned: true),
                shield,
            });
            SetField(_loadout, "startingCooperationId", ward);
            CharacterActor3D shooter = CreateActor("Enemy shooter", Vector3.forward * 5f, CharacterFeature.Minion,
                CharacterBelong.Enemy);
            shooter.transform.rotation = Quaternion.LookRotation(Vector3.back);
            shooter.gameObject.SetActive(true);
            yield return null;
            Assert.That(_loadout.CurrentCooperationId, Is.EqualTo(ward));
            Assert.That(_loadout.TryEquipCooperation(reflection), Is.True);
            CombatStats knightCombat = GameManager.Data.GetCombatStats(_knight.Actor.Hash);
            knightCombat.statusDefense.defenseUp.immune = true;
            GameManager.Data.SetCombatStats(_knight.Actor.Hash, knightCombat);
            Physics.SyncTransforms();

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.True);
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));
            Assert.That(AttackMultiplier(), Is.EqualTo(1f));

            int knightHp = GameManager.Data.GetVitals(_knight.Actor.Hash).currentHp;
            int enemyHp = GameManager.Data.GetVitals(shooter.Actor.Hash).currentHp;
            ActorRef shieldCaster = _companion.GetComponent<CharacterActor3D>().Actor;
            ActorRef hitSource = default;
            using var listener = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                if (change.result.defenderRef == shooter.Actor) { hitSource = change.result.attackerRef; }
            });
            Assert.That(GameManager.Actions.Execute3D(shooter, CreateShieldTestProjectile(), _knight.Actor, out _), Is.True);
            for (int i = 0; i < 95 && GameManager.Data.GetVitals(shooter.Actor.Hash).currentHp == enemyHp; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(GameManager.Data.GetVitals(_knight.Actor.Hash).currentHp, Is.EqualTo(knightHp));
            Assert.That(GameManager.Data.GetVitals(shooter.Actor.Hash).currentHp, Is.LessThan(enemyHp));
            Assert.That(hitSource, Is.EqualTo(shieldCaster));
            yield return WaitForSupportToFinish();

            SetField(shield, "shieldRadius", float.NaN);
            Assert.That(_loadout.OwnsCooperation(reflection), Is.False);
            Assert.That(_loadout.CurrentCooperationId, Is.EqualTo(reflection));
            GameManager.Data.GetResources(shieldCaster.Hash).currentMp = 25f;
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.False);
            Assert.That(GameManager.Data.GetVitals(shieldCaster.Hash).currentMp, Is.GreaterThanOrEqualTo(25f));
        }

        private AttackInfo CreateShieldTestProjectile()
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            _combatSettings.Add(motion);
            motion.info = new MotionInfo { activeMotionDuration = 0.15f, recoveryDuration = 0.15f };
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            _combatSettings.Add(attack);
            attack.motion = motion;
            attack.damageMultiplier = 1f;
            attack.attackElement = Element.Slash;
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile, localCenter = new Vector3(0f, 0.8f, 0.45f),
                projectileRadius = 0.08f, targetLayers = LayerMask.GetMask("Default"),
            };
            attack.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true, trajectory = BulletMoveType.Straight, speed = 15f, lifetime = 2f,
            };
            return attack;
        }

        private IEnumerator WaitForSupportToFinish()
        {
            for (int i = 0; i < 45 && _companion.IsCooperating; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(_companion.IsCooperating, Is.False);
        }

        [UnityTest]
        public IEnumerator Cooperation_WhenControllerIsDestroyedDuringStart_CancelsTheAcceptedCast()
        {
            ActorRef source = _companion.GetComponent<CharacterActor3D>().Actor;
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            long started = 0;
            void RetireController(ActionExecutionEvent change)
            {
                if (change.kind != ActionSignalKind.Started || change.execution.ownerRef != source) { return; }
                started = change.execution.instanceId;
                Object.DestroyImmediate(_companion);
            }

            execution.Changed += RetireController;
            try { Assert.That(_companion.TryCooperate(_knight), Is.False); }
            finally { execution.Changed -= RetireController; }
            Assert.That(started, Is.Positive);
            Assert.That(GameManager.Actors.IsCurrent(source), Is.True);
            Assert.That(execution.TryGetInstance(started, out _), Is.False);
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));
            yield return null;
        }

        [UnityTest]
        public IEnumerator KeyboardCooperation_FullLegacyInventoryKeepsWardUntilAllStartersFit()
        {
            const int ward = 7311;
            const int attack = 7312;
            const int firstFiller = 10_000;
            InventoryManager inventory = GameManager.Inventory;
            for (int i = 0; i < InventoryManager.k_MaxSlotCount; i++)
            {
                Assert.That(inventory.Add(firstFiller + i, ItemCategory.Material, 1, 1), Is.EqualTo(1));
            }
            const int keyId = 20_000;
            Assert.That(inventory.Add(keyId, ItemCategory.KeyItem, 1, 1), Is.EqualTo(1));
            PlayerCombatLoadoutSelection selection = GameManager.CombatLoadout;
            SaveSlotData legacy = GameManager.Saves.Save(0);
            Assert.That(legacy.entries.Remove(selection.SaveId), Is.True);
            SetField(_loadout, "cooperationOptions", new[]
            {
                CreateSupport(ward, StatusEffectId.DefenseUp, startingOwned: true),
                CreateSupport(attack, StatusEffectId.AttackUp, startingOwned: true),
            });
            SetField(_loadout, "startingCooperationId", attack);
            Assert.That(GameManager.Saves.Load(0), Is.True);
            Assert.That(selection.IsCooperationInitialized, Is.False);
            Assert.That(_loadout.CurrentCooperationId, Is.EqualTo(PlayerCombatLoadoutSelection.k_EmptyItem));

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.True);
            Assert.That(DefenseMultiplier(), Is.GreaterThan(1f));
            Assert.That(AttackMultiplier(), Is.EqualTo(1f));
            yield return WaitForSupportToFinish();
            Assert.That(GameManager.StatusEffects.Remove(_knight.Actor.Hash, StatusEffectId.DefenseUp), Is.True);

            Assert.That(inventory.Remove(firstFiller, 1), Is.EqualTo(1));
            yield return null;
            Assert.That(selection.IsCooperationInitialized, Is.False);
            Assert.That(_loadout.OwnsCooperation(ward), Is.False);
            Assert.That(_loadout.OwnsCooperation(attack), Is.False);

            Assert.That(inventory.Remove(firstFiller + 1, 1), Is.EqualTo(1));
            yield return null;
            Assert.That(selection.IsCooperationInitialized, Is.True);
            Assert.That(_loadout.OwnsCooperation(ward), Is.True);
            Assert.That(_loadout.OwnsCooperation(attack), Is.True);
            Assert.That(_loadout.CurrentCooperationId, Is.EqualTo(attack));
            Assert.That(inventory.ItemCount, Is.EqualTo(InventoryManager.k_MaxSlotCount + 1));
            Assert.That(inventory.GetCount(keyId, ItemCategory.KeyItem), Is.EqualTo(1));

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.True);
            Assert.That(AttackMultiplier(), Is.GreaterThan(1f));
            Assert.That(DefenseMultiplier(), Is.EqualTo(1f));
        }

        private float DefenseMultiplier() => GameManager.Data.GetStatusEffects(_knight.Actor.Hash).DefenseMultiplier;
        private float AttackMultiplier() => GameManager.Data.GetStatusEffects(_knight.Actor.Hash).AttackMultiplier;

        private static PlayerCombatLoadout3D.CooperationOption CreateSupport(int id, StatusEffectId effect, bool startingOwned)
        {
            var option = new PlayerCombatLoadout3D.CooperationOption();
            SetField(option, "itemId", id);
            SetField(option, "displayName", effect.ToString());
            SetField(option, "effect", new StatusEffectInfo { effect = effect, duration = 3f, modifier = 0.4f, maxStack = 1 });
            SetField(option, "startingOwned", startingOwned);
            return option;
        }

        private static void SetField(object target, string name, object value)
        {
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        }

        private void TapKeyboard()
        {
            PressKeyboard(true);
            PressKeyboard(false);
        }

        private CharacterActor3D CreateActor(string name, Vector3 position, CharacterFeature feature,
            CharacterBelong side = CharacterBelong.Ally)
        {
            GameObject body = new GameObject(name);
            body.SetActive(false);
            body.transform.position = position;
            CharacterController controller = body.AddComponent<CharacterController>();
            controller.center = Vector3.up * 0.8f;
            controller.height = 1.6f;
            controller.radius = 0.3f;
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(side, feature);
            _actorSettings.Add(info);
            actor.SetCharacterInfoForTest(info);
            return actor;
        }

        private void PressKeyboard(bool pressed)
        {
            InputSystem.QueueStateEvent(_keyboard, pressed ? new KeyboardState(Key.V) : new KeyboardState());
            InputSystem.Update();
        }
    }
}
