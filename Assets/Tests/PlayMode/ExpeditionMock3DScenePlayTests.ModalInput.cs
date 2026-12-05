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
        private sealed class ModalTestInput : IDisposable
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
            var mouse = InputSystem.AddDevice<Mouse>();
            var keys = InputSystem.AddDevice<Keyboard>();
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
        public IEnumerator AuthoredTacticsPost_ConsumesSaveCancelAndEditingClicksThenReturnsGameplay()
        {
            using var routing = new ModalTestInput();
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var post = Find<NpcInteraction3D>("Tactics post");
            var editor = Find<CompanionAISettingsController>("Expedition companion AI settings");
            AddressableInitializer templates = GameManager.LevelStreaming.GetComponent<AddressableInitializer>();
            Assert.IsTrue(templates.TryGetStartupAsset(ExpeditionDocumentTemplates3D.CompanionSettingsAddress, out VisualTreeAsset template));
            Assert.AreSame(template, editor.GetComponent<UIDocument>().visualTreeAsset);
            PlaceKnight(knight, post.transform.position + new Vector3(0f, .05f, -1.2f));
            var input = knight.GetComponent<PlayerInput>();
            var pad = InputSystem.AddDevice<Gamepad>();
            var keys = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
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
