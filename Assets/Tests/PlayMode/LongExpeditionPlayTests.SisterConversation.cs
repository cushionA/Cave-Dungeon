#if UNITY_EDITOR
using System.Collections;
using System.Linq;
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
    public sealed partial class LongExpeditionPlayTests
    {
        [UnityTest]
        public IEnumerator SisterConversation_GamepadClosesTheOnlyResponseAndRestoresGameplay()
            => CheckSisterConversation(keyboard: false, unlockEngineers: false);

        [UnityTest]
        public IEnumerator SisterConversation_EnterClosesTheOnlyResponseAndRestoresGameplay()
            => CheckSisterConversation(keyboard: true, unlockEngineers: false);

        [UnityTest]
        public IEnumerator SisterConversation_HeldSubmitDoesNotOpenTheSquadAndDpadSelectsLeave()
            => CheckSisterConversation(keyboard: false, unlockEngineers: true);

        private IEnumerator CheckSisterConversation(bool keyboard, bool unlockEngineers)
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            if (unlockEngineers)
            {
                Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                    new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", "goblin-engineer") }));
            }

            PlayerInput player = _knight.GetComponent<PlayerInput>();
            System.Type dialogue = ExpeditionQuest3DScenePlayTests.FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            Keyboard keys = keyboard ? InputSystem.AddDevice<Keyboard>() : null;
            Mouse mouse = keyboard ? InputSystem.AddDevice<Mouse>() : null;
            Gamepad pad = keyboard ? null : InputSystem.AddDevice<Gamepad>();
            try
            {
                // デバイスのないバッチ環境では、野営地の読込時に InputUser が未作成になる。
                if (!player.user.valid)
                {
                    player.enabled = false;
                    player.enabled = true;
                }
                if (keyboard) { player.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse); }
                else { player.SwitchCurrentControlScheme("Gamepad", pad); }
                _knight.GetComponent<PlayerCharacterInput3D>().enabled = true;
                NpcInteraction3D sister = All<CompanionController3D>(_entrance).Single().GetComponent<NpcInteraction3D>();
                PlaceAt(sister.transform.position.z - 1f, sister.transform.position.x);
                Assert.IsTrue(sister.TryInteract(_knight));
                Assert.IsTrue(ConversationState.IsActive);
                Assert.AreEqual("UI", player.currentActionMap.name);
                Component ui = (Component)dialogue.GetProperty("dialogueUI").GetValue(null);
                VisualElement menu = ui.GetComponentsInChildren<UIDocument>()
                    .Select(document => document.rootVisualElement.Q("ResponseMenuPanel")).Single(panel => panel != null);
                Button first = menu.Q<Button>("ResponseButton0");
                Button leave = unlockEngineers ? menu.Q<Button>("ResponseButton1") : first;

                Press(GamepadButton.South, Key.Enter);
                yield return new WaitUntil(() => first.focusController?.focusedElement == first,
                    System.TimeSpan.FromSeconds(5), () => Assert.Fail("回答表示後に先頭の選択肢へフォーカスが移りません。"));
                yield return null;
                Assert.IsTrue(ConversationState.IsActive);
                Assert.AreEqual("会話を終える", leave.text);
                Assert.IsFalse(All<ExpeditionSquadPanel>(_entrance).Single().isActiveAndEnabled);
                Release();
                yield return null;
                Color highlight = first.resolvedStyle.backgroundColor;
                if (unlockEngineers) { Assert.AreNotEqual(highlight, leave.resolvedStyle.backgroundColor); }

                Press(GamepadButton.DpadDown, Key.DownArrow);
                yield return null;
                Release();
                yield return null;
                Assert.AreSame(leave, menu.focusController.focusedElement);
                Assert.AreEqual(highlight, leave.resolvedStyle.backgroundColor);

                Press(GamepadButton.South, Key.Enter);
                yield return null;
                Release();
                yield return new WaitUntil(() => !ConversationState.IsActive,
                    System.TimeSpan.FromSeconds(5), () => Assert.Fail("決定で会話が終了しません。"));
                Assert.AreEqual("Player", player.currentActionMap.name);
                Assert.IsFalse(GameManager.Actions.IsPrimaryExecuting(_knight.Actor.Hash));

                Vector3 start = _knight.Motor.FeetPosition;
                if (keyboard) { InputSystem.QueueStateEvent(keys, new KeyboardState(Key.S)); }
                else { InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.down }); }
                yield return new WaitUntil(() => (_knight.Motor.FeetPosition - start).sqrMagnitude > .01f,
                    System.TimeSpan.FromSeconds(3), () => Assert.Fail("会話の終了後に移動できません。"));
                Release();
                yield return null;

                ConsumableBeltPanel3D belt = All<ConsumableBeltPanel3D>(_entrance).Single();
                Press(GamepadButton.Start, Key.Escape);
                yield return null;
                Release();
                yield return null;
                Assert.IsTrue(belt.IsPaused, "会話の終了後にポーズ画面を開けません。");
                belt.enabled = false;
            }
            finally
            {
                if (ExpeditionQuest3DScenePlayTests.IsConversationActive(dialogue))
                {
                    dialogue.GetMethod("StopConversation").Invoke(null, null);
                }
                if (pad != null) { InputSystem.RemoveDevice(pad); }
                if (keys != null) { InputSystem.RemoveDevice(keys); }
                if (mouse != null) { InputSystem.RemoveDevice(mouse); }
            }

            void Press(GamepadButton button, Key key)
            {
                if (keyboard) { InputSystem.QueueStateEvent(keys, new KeyboardState(key)); }
                else { InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button)); }
            }

            void Release()
            {
                if (keyboard) { InputSystem.QueueStateEvent(keys, new KeyboardState()); }
                else { InputSystem.QueueStateEvent(pad, new GamepadState()); }
            }
        }
    }
}
#endif
