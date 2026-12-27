#if UNITY_EDITOR
using System;
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        internal sealed class ModalTestInput : IDisposable
        {
            private readonly InputSettings _settings = InputSystem.settings;
            private readonly InputSettings.BackgroundBehavior _background;
            private readonly InputSettings.EditorInputBehaviorInPlayMode _routing;
            private readonly bool _runInBackground;

            internal ModalTestInput()
            {
                _background = _settings.backgroundBehavior;
                _routing = _settings.editorInputBehaviorInPlayMode;
                _runInBackground = Application.runInBackground;
                _settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                Application.runInBackground = true;
            }

            public void Dispose()
            {
                _settings.backgroundBehavior = _background;
                _settings.editorInputBehaviorInPlayMode = _routing;
                Application.runInBackground = _runInBackground;
            }
        }

        [UnityTest]
        public IEnumerator AuthoredSquadButtons_ChangeTheDraftWithoutAttackingAndKeepFieldClicks()
        {
            using var routing = new ModalTestInput();
            var mouse = AddDeviceBeforeLoad<Mouse>();
            var keys = AddDeviceBeforeLoad<Keyboard>();
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var post = Find<NpcInteraction3D>("Drill muster post");
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", "goblin-engineer") }));
            Assert.IsTrue(GameManager.GetSubManager<ExpeditionSquadManager>().Squad.TryConfirm(
                new[] { new ExpeditionSquad.Selection("goblin-engineer", 2) }));
            PlaceKnight(knight, post.transform.position + new Vector3(0f, .05f, -.65f));
            Assert.IsTrue(post.TryInteract(knight));
            UIDocument document = Find<ExpeditionSquadPanel>("Expedition squad panel").GetComponent<UIDocument>();
            AddressableInitializer templates = GameManager.LevelStreaming.GetComponent<AddressableInitializer>();
            Assert.IsTrue(templates.TryGetStartupAsset(ExpeditionDocumentTemplates3D.SquadAddress, out VisualTreeAsset template));
            Assert.AreSame(template, document.visualTreeAsset);
            VisualElement root = document.rootVisualElement;
            Submit(root, "expedition-reinforcements");
            yield return null;
            yield return null;
            int attacks = 0;
            using IDisposable listener = GameManager.Events.OnActionExecution.Subscribe(signal =>
            {
                if (signal.kind == ActionSignalKind.Started && signal.execution.ownerRef == knight.Actor) { attacks++; }
            });
            try
            {
                knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
                Button add = root.Q<Button>("expedition-increase");
                yield return ExpeditionEvent3DScenePlayTests.ClickMouse(mouse, ExpeditionEvent3DScenePlayTests.ButtonPosition(add));
                Assert.That(root.Q<Label>("expedition-count").text, Is.EqualTo("体数 1 / 1"));
                Assert.That(attacks, Is.Zero);
                yield return ExpeditionEvent3DScenePlayTests.ClickMouse(mouse, new Vector2(Screen.width * .85f, Screen.height * .5f));
                Assert.That(attacks, Is.EqualTo(1));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keys);
            }
        }

        [UnityTest]
        public IEnumerator AuthoredTactics_GuardAndDpadChangeTheSisterPresetAndHudWithoutMovingTheBelt()
        {
            using ModalTestInput routing = new ModalTestInput();
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Gamepad", pad);
            CompanionController3D sister = Find<CompanionController3D>("[PLACEHOLDER] Expedition sister");
            TacticalPresetRegistry presets = GameManager.CompanionAISettings.Tactics;
            string first = presets.Save("護衛", sister.GetAIConfig());
            string second = presets.Save("探索", sister.GetAIConfig());
            string third = presets.Save("援護", sister.GetAIConfig());
            sister.ConfirmAIConfig(presets.GetById(first).Value);
            Label notice = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement.Q<Label>("hud-tactic");
            int beltSlot = GameManager.ConsumableBelt.ActiveIndex;
            GamepadState guard = new GamepadState().WithButton(GamepadButton.LeftShoulder);
            InputSystem.QueueStateEvent(pad, guard);
            InputSystem.Update();
            yield return new WaitForFixedUpdate();

            yield return Step(GamepadButton.DpadDown, second, "探索");
            yield return Step(GamepadButton.DpadDown, third, "援護");
            yield return Step(GamepadButton.DpadDown, first, "護衛");

            // 移動中にガードと同時押しで戦術を変え、ガードの解放と同時押しでベルトを動かす。
            InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.up });
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            guard.leftStick = Vector2.up;
            yield return Step(GamepadButton.DpadDown, second, "探索");
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadDown));
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(second, sister.GetAIConfig().configId);
            Assert.AreNotEqual(beltSlot, GameManager.ConsumableBelt.ActiveIndex);

            // トリガーを少し緩めても、解放閾値を超えている間は戦術操作を続ける。
            InputAction guardAction = knight.GetComponent<PlayerInput>().actions["Player/Guard"];
            int binding = guardAction.GetBindingIndex(group: "Gamepad");
            knight.GetComponent<PlayerInput>().actions["Player/WeaponSkill"].Disable();
            guardAction.ApplyBindingOverride(binding, "<Gamepad>/leftTrigger");
            try
            {
                beltSlot = GameManager.ConsumableBelt.ActiveIndex;
                InputSystem.QueueStateEvent(pad, new GamepadState { leftTrigger = 1f });
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
                guard = new GamepadState { leftTrigger = .45f };
                yield return Step(GamepadButton.DpadDown, third, "援護");
                yield return Step(GamepadButton.DpadDown, first, "護衛");
                Assert.IsTrue(guardAction.IsPressed());
                // 物理更新を挟まずに解放して浅く押し直しても、再押下まではベルトを操作する。
                InputSystem.QueueStateEvent(pad, new GamepadState { leftTrigger = .30f });
                InputSystem.Update();
                Assert.IsFalse(guardAction.IsPressed());
                InputSystem.QueueStateEvent(pad, new GamepadState { leftTrigger = .45f }.WithButton(GamepadButton.DpadDown));
                InputSystem.Update();
                Assert.IsFalse(guardAction.IsPressed());
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(first, sister.GetAIConfig().configId);
                Assert.AreNotEqual(beltSlot, GameManager.ConsumableBelt.ActiveIndex);
                Assert.IsFalse(GameManager.Data.GetDefenseState(knight.Actor.Hash).isGuarding);
            }
            finally { guardAction.RemoveBindingOverride(binding); }

            IEnumerator Step(GamepadButton button, string expectedId, string name)
            {
                GamepadState pressed = guard;
                InputSystem.QueueStateEvent(pad, pressed.WithButton(button));
                InputSystem.Update();
                InputSystem.QueueStateEvent(pad, guard);
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
                for (int frame = 0; frame < 5 && notice.text != "戦術　" + name; frame++) { yield return null; }
                Assert.AreEqual(expectedId, sister.GetAIConfig().configId);
                Assert.AreEqual(beltSlot, GameManager.ConsumableBelt.ActiveIndex);
                Assert.AreEqual("戦術　" + name, notice.text);
                Assert.AreNotEqual(DisplayStyle.None, notice.style.display.value);
            }
        }

        [UnityTest]
        public IEnumerator AuthoredTacticsPost_ConsumesSaveCancelAndEditingClicksThenReturnsGameplay()
        {
            using var routing = new ModalTestInput();
            var pad = AddDeviceBeforeLoad<Gamepad>();
            var keys = AddDeviceBeforeLoad<Keyboard>();
            var mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var post = Find<NpcInteraction3D>("Tactics post");
            var editor = Find<CompanionAISettingsController>("Expedition companion AI settings");
            AddressableInitializer templates = GameManager.LevelStreaming.GetComponent<AddressableInitializer>();
            Assert.IsTrue(templates.TryGetStartupAsset(ExpeditionDocumentTemplates3D.CompanionSettingsAddress, out VisualTreeAsset template));
            Assert.AreSame(template, editor.GetComponent<UIDocument>().visualTreeAsset);
            PlaceKnight(knight, post.transform.position + new Vector3(0f, .05f, -1.2f));
            var input = knight.GetComponent<PlayerInput>();
            int attacks = 0;
            using IDisposable listener = GameManager.Events.OnActionExecution.Subscribe(signal =>
            {
                if (signal.kind == ActionSignalKind.Started && signal.execution.ownerRef == knight.Actor) { attacks++; }
            });
            try
            {
                input.neverAutoSwitchControlSchemes = true;
                input.SwitchCurrentControlScheme("Gamepad", pad);
                Assert.IsTrue(post.TryInteract(knight));
                Assert.AreEqual("UI", input.currentActionMap.name);
                yield return null;
                editor.Logic.SetShortcutBinding(0, editor.Logic.EditingBuffer.shortcutModeBindings[0] == 0 ? -1 : 0);
                Assert.IsTrue(editor.Logic.IsDirty);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.West));
                InputSystem.Update();
                Assert.IsFalse(editor.Logic.IsDirty, $"gamepad={pad.buttonWest.isPressed}, scheme={input.currentControlScheme}, " +
                    $"save={input.actions.FindAction("UI/MenuSave").WasPerformedThisFrame()}, " +
                    $"dialogs={editor.GetComponent<UIDocument>().rootVisualElement.Q("dialog-layer").childCount}");
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
                Assert.That(attacks, Is.Zero);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.East));
                InputSystem.Update();
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.Update();
                Assert.IsFalse(editor.gameObject.activeSelf);
                Assert.AreEqual("Player", input.currentActionMap.name);
                input.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
                Assert.IsTrue(post.TryInteract(knight));
                yield return null;
                var root = editor.GetComponent<UIDocument>().rootVisualElement;
                Button mode = root.Q<Button>("mode-edit-0");
                yield return ExpeditionEvent3DScenePlayTests.ClickMouse(mouse, ExpeditionEvent3DScenePlayTests.ButtonPosition(mode));
                VisualElement detail = root.Q(className: "mode-detail-dialog");
                Assert.IsNotNull(detail);
                Assert.AreSame(detail.Q(className: "unified-action-list").parent, detail.Q<ScrollView>().contentContainer[0]);
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Escape));
                InputSystem.Update();
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                InputSystem.Update();
                yield return null;
                yield return ExpeditionEvent3DScenePlayTests.ClickMouse(mouse,
                    ExpeditionEvent3DScenePlayTests.ButtonPosition(root.Q<Button>("shortcut-tab-button")));
                Assert.AreEqual(DisplayStyle.Flex, root.Q("shortcut-tab").resolvedStyle.display);
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Escape));
                InputSystem.Update();
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                InputSystem.Update();
                yield return null;
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(editor.gameObject.activeSelf);
                Assert.AreEqual("Player", input.currentActionMap.name);
                Assert.That(attacks, Is.Zero);
                yield return ExpeditionEvent3DScenePlayTests.ClickMouse(mouse, new Vector2(Screen.width * .5f, Screen.height * .5f));
                Assert.That(attacks, Is.EqualTo(1));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keys);
                InputSystem.RemoveDevice(pad);
            }
        }
    }
}
#endif
