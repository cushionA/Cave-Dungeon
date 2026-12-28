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
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private static readonly bool[] s_BeltCloseByEscape = { false, true };
        private static readonly string[] s_BeltResumeInputs = { "Attack", "Dodge", "Sprint" };

        [UnityTest]
        public IEnumerator CombatInputEdge_BeltCloseReturnsToGameplay(
            [ValueSource(nameof(s_BeltCloseByEscape))] bool escape,
            [ValueSource(nameof(s_BeltResumeInputs))] string action)
        {
            using ModalTestInput routing = new ModalTestInput();
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            Keyboard keys = AddDeviceBeforeLoad<Keyboard>();
            Mouse mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerInput player = knight.GetComponent<PlayerInput>();
            player.neverAutoSwitchControlSchemes = true;
            player.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
            VisualElement root = Find<UIDocument>("Expedition consumable belt").rootVisualElement;
            yield return Click("consumable-belt-open");
            Assert.AreEqual("UI", player.currentActionMap.name);
            if (escape)
            {
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Escape));
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(keys, new KeyboardState());
            }
            else { yield return Click("consumable-belt-close"); }
            yield return null;
            yield return null;
            Assert.AreEqual("Player", player.currentActionMap.name);
            Assert.AreEqual(DisplayStyle.None, root.Q("consumable-belt-editor").resolvedStyle.display);

            bool usePad = action != "Attack";
            if (usePad) { player.SwitchCurrentControlScheme("Gamepad", pad); }
            yield return new WaitForFixedUpdate();
            float stamina = GameManager.Data.GetVitals(knight.Actor.Hash).currentStamina;
            if (usePad)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.up }.WithButton(GamepadButton.South));
                if (action == "Sprint") { yield return new WaitForSecondsRealtime(.34f); }
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }
            else
            {
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Enter));
                InputSystem.QueueStateEvent(keys, new KeyboardState());
            }
            yield return null;
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.AreEqual("Player", player.currentActionMap.name);
            Assert.AreEqual(DisplayStyle.None, root.Q("consumable-belt-editor").resolvedStyle.display);
            Assert.Less(GameManager.Data.GetVitals(knight.Actor.Hash).currentStamina, stamina, action);
            if (usePad) { player.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse); }
            yield return Click("consumable-belt-open");
            Assert.AreEqual("UI", player.currentActionMap.name);

            IEnumerator Click(string name)
            {
                Button button = root.Q<Button>(name);
                yield return ExpeditionEvent3DScenePlayTests.ClickMouse(mouse, ExpeditionEvent3DScenePlayTests.ButtonPosition(button));
                yield return null;
            }
        }
    }
}
#endif
