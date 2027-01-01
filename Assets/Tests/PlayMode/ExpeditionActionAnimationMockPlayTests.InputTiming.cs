#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        private static readonly bool[] s_InputOptions = { false, true };
        private static readonly string[] s_HeavyInterruptions = { "Stamina", "Menu", "Load" };
        private static readonly string[] s_GuardReleaseTimings = { "SameUpdate", "SeparateUpdates", "AfterStart" };

        [UnityTest]
        public IEnumerator LightwaveSword_StanceFiresOneWaveForTheSelectedBranch(
            [ValueSource(nameof(s_InputOptions))] bool heavy)
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_LightwaveSword));
            Assert.AreEqual("光波剣", _loadout.FindWeapon(k_LightwaveSword).DisplayName);
            WeaponActions moves = _loadout.ResolveWeaponActions();
            var wave = heavy ? moves.stanceHeavy : moves.stanceLight;
            Assert.AreEqual(heavy ? "満月" : "弧月", wave.attackName);
            Assert.AreEqual(AttackCategory.Magic, wave.category);
            int owner = _knight.Actor.Hash;
            float mana = GameManager.Data.GetVitals(owner).currentMp;
            var stance = new GamepadState { leftTrigger = 1f };
            SendPad(stance);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_knight.GetComponent<PlayerCharacterInput3D>().InWeaponStance);
            if (heavy) { stance.rightTrigger = 1f; }
            else { stance = stance.WithButton(GamepadButton.RightShoulder); }
            SendPad(stance);
            yield return new WaitForFixedUpdate();
            SendPad(default);
            yield return new WaitForFixedUpdate();
            _execution.Tick(1.5f);
            Assert.AreEqual(heavy ? 10f : 5f, mana - GameManager.Data.GetVitals(owner).currentMp);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator CombatInputEdge_StanceAndAttackCastOneSpell(
            [ValueSource(nameof(s_InputOptions))] bool heavy,
            [ValueSource(nameof(s_InputOptions))] bool moving,
            [ValueSource(nameof(s_InputOptions))] bool separateReports)
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_Grimoire));
            WeaponActions moves = _loadout.ResolveWeaponActions();
            int owner = _knight.Actor.Hash;
            float mana = GameManager.Data.GetVitals(owner).currentMp;
            GamepadState state = new GamepadState { leftTrigger = 1f, leftStick = moving ? Vector2.right : Vector2.zero };
            if (separateReports) { SendPad(state); }
            if (heavy) { state.rightTrigger = 1f; }
            else { state = state.WithButton(GamepadButton.RightShoulder); }
            SendPad(state);
            yield return new WaitForFixedUpdate();
            SendPad(default);
            yield return new WaitForFixedUpdate();
            _execution.Tick(1.5f);
            Assert.AreEqual((heavy ? moves.stanceHeavy : moves.stanceLight).mpCost, mana - GameManager.Data.GetVitals(owner).currentMp);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator CombatInputEdge_RejectedSpellDoesNotFallBackToMelee(
            [ValueSource(nameof(s_InputOptions))] bool silence)
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_Grimoire));
            int owner = _knight.Actor.Hash;
            if (silence)
            {
                Assert.IsTrue(GameManager.StatusEffects.Apply(owner,
                    new StatusEffectInfo { effect = StatusEffectId.Silence, duration = 2f }));
            }
            else { GameManager.Data.GetResources(owner).currentMp = 0f; }
            CharacterVitals before = GameManager.Data.GetVitals(owner);
            SendPad(new GamepadState { leftTrigger = 1f }.WithButton(GamepadButton.RightShoulder));
            SendPad(default);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(before.currentMp, GameManager.Data.GetVitals(owner).currentMp);
            Assert.AreEqual(before.currentStamina, GameManager.Data.GetVitals(owner).currentStamina);
        }

        [UnityTest]
        public IEnumerator CombatInputEdge_HeavyDoubleTapBeforeFirstFixedUpdate(
            [ValueSource(nameof(s_InputOptions))] bool partialRelease,
            [ValueSource(nameof(s_InputOptions))] bool chargeSecond)
        {
            int owner = _knight.Actor.Hash;
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            GamepadState press = new GamepadState { rightTrigger = 1f };
            GamepadState release = new GamepadState { rightTrigger = partialRelease ? .3f : 0f };
            SendPad(press);
            SendPad(release);
            SendPad(press);
            if (!chargeSecond) { SendPad(release); }
            yield return new WaitForFixedUpdate();
            long first = AnticipatingInstance();
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            long second = AnticipatingInstance();
            Assert.AreNotEqual(first, second);
            Assert.AreEqual(stamina - 50f, GameManager.Data.GetVitals(owner).currentStamina);
            if (chargeSecond)
            {
                _execution.Tick(1.5f);
                SendPad(release);
                yield return new WaitForFixedUpdate();
            }
            else { _execution.Tick(.31f); }
            Assert.IsTrue(_execution.TryGetInstance(second, out ActionExecution follow));
            Assert.AreEqual(AnimationPhase.Active, follow.phase);
            Assert.AreEqual(chargeSecond ? 2.5f : 1f, follow.chargeMultiplier);
            _execution.Tick(2f);
            SendPad(default);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
        }

        [UnityTest]
        public IEnumerator CombatInputEdge_HeavyDoubleTapClearsRejectedFollowUp(
            [ValueSource(nameof(s_HeavyInterruptions))] string interruption)
        {
            int owner = _knight.Actor.Hash;
            bool firstOnly = interruption == "Stamina";
            GameManager.Data.GetResources(owner).currentStamina = firstOnly ? 25f : 100f;
            if (interruption == "Load") { Assert.IsNotNull(GameManager.Saves.Save(0)); }
            for (int i = 0; i < 2; i++)
            {
                SendPad(new GamepadState { rightTrigger = 1f });
                SendPad(default);
            }
            if (interruption == "Menu")
            {
                using (_knight.GetComponent<PlayerCharacterInput3D>().SuspendGameplayForMenu()) { yield return new WaitForFixedUpdate(); }
            }
            if (interruption == "Load")
            {
                Assert.IsTrue(GameManager.Saves.Load(0));
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            }
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(firstOnly, _execution.GetPrimary(owner, out _));
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(firstOnly ? 0f : 100f, GameManager.Data.GetVitals(owner).currentStamina);
        }

        [UnityTest]
        public IEnumerator CombatInputEdge_ModifierWorksAfterRebindingToKeyboard(
            [ValueSource(nameof(s_InputOptions))] bool guard)
        {
            const string preference = ExpeditionKeyBindings.k_Preference;
            string original = PlayerPrefs.HasKey(preference) ? PlayerPrefs.GetString(preference) : null;
            PlayerInput player = _knight.GetComponent<PlayerInput>();
            PlayerCharacterInput3D controls = _knight.GetComponent<PlayerCharacterInput3D>();
            InputAction action = player.actions[guard ? "Player/Guard" : "Player/Attack"];
            int binding = action.GetBindingIndex(group: "Keyboard&Mouse");
            Keyboard keys = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            using ExpeditionKeyBindings settings = new ExpeditionKeyBindings(player.actions);
            try
            {
                player.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
                using (controls.SuspendGameplayForMenu())
                {
                    Assert.IsTrue(settings.BeginRebind(action.bindings[binding].id, _ => { }));
                    SendKeys(Key.T);
                    SendKeys();
                    Assert.IsFalse(settings.IsListening);
                    StringAssert.AreEqualIgnoringCase("<Keyboard>/t", action.bindings[binding].effectivePath);
                }
                yield return new WaitForFixedUpdate();
                SendKeys(Key.LeftShift);
                SendKeys(Key.LeftShift, Key.T);
                yield return new WaitForFixedUpdate();
                int owner = _knight.Actor.Hash;
                Assert.IsTrue(_execution.GetPrimary(owner, out ActionExecution current));
                Assert.IsFalse(GameManager.Data.GetDefenseState(owner).isGuarding);
                Assert.AreEqual(!guard, current.holdForCharge);
                if (guard) { Assert.AreEqual(_loadout.ResolveTechnique(_knight.Actor).mpCost, current.definition.mpCost); }
                SendKeys();
                using (controls.SuspendGameplayForMenu())
                {
                    settings.ResetToDefaults();
                    Assert.AreEqual(action.bindings[binding].path, action.bindings[binding].effectivePath);
                }
            }
            finally
            {
                settings.ResetToDefaults();
                if (original != null) { PlayerPrefs.SetString(preference, original); }
                else { PlayerPrefs.DeleteKey(preference); }
                PlayerPrefs.Save();
                InputSystem.RemoveDevice(keys);
                InputSystem.RemoveDevice(mouse);
            }

            void SendKeys(params Key[] pressed)
            {
                InputSystem.QueueStateEvent(keys, new KeyboardState(pressed));
                InputSystem.Update();
            }
        }

        [UnityTest]
        public IEnumerator CombatInputEdge_ReleaseGuardAfterLightCostsExactlyOneStrike(
            [ValueSource(nameof(s_GuardReleaseTimings))] string timing)
        {
            bool afterStart = timing == "AfterStart";
            GameManager.Inventory.Add(k_StancePracticeShield, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(k_StancePracticeShield));
            int owner = _knight.Actor.Hash;
            GamepadState guard = new GamepadState().WithButton(GamepadButton.LeftShoulder);
            GamepadState light = new GamepadState().WithButton(GamepadButton.RightShoulder);
            SendPad(guard);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            InputSystem.QueueStateEvent(_pad, guard.WithButton(GamepadButton.RightShoulder));
            if (timing != "SameUpdate") { InputSystem.Update(); }
            if (afterStart) { yield return new WaitForFixedUpdate(); }
            SendPad(light);
            yield return new WaitForFixedUpdate();
            AnticipatingInstance();
            _execution.Tick(.15f);
            GameManager.Actions.Tick();
            Assert.AreEqual(afterStart, _execution.EvaluateEffects(owner).hasGuardAttackEffect);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(stamina - (afterStart ? 7f : 5f), GameManager.Data.GetVitals(owner).currentStamina);
        }
    }
}
#endif
