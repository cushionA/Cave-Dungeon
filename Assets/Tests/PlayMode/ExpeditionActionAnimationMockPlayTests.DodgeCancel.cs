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

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        [UnityTest]
        public IEnumerator DodgeCancel_WhileCharging_StopsTheStrikeAndDiscardedReleaseCannotRestartIt()
        {
            int owner = _knight.Actor.Hash;
            yield return SetTrigger(true);
            long charge = AnticipatingInstance();
            _execution.Tick(1.2f);
            Assert.IsTrue(_execution.TryGetInstance(charge, out ActionExecution held));
            Assert.AreEqual(AnimationPhase.Charging, held.phase);
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;

            yield return TapDodge(true);
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.IsFalse(_execution.TryGetInstance(charge, out _));
            Assert.AreEqual(stamina - GameManager.Data.GetMoveParams(owner).dodgeStaminaCost,
                GameManager.Data.GetVitals(owner).currentStamina);
            _execution.Tick(1f);
            yield return SetTrigger(false);
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
        }

        [UnityTest]
        public IEnumerator DodgeCancel_ReversedNearFullChargeDodgesInTheNewDirectionAndNeverSwings()
        {
            Camera view = _knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
            Vector3 front = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.up, view);
            Vector3 right = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.right, view);
            _knight.transform.rotation = Quaternion.LookRotation(-front);
            int owner = _knight.Actor.Hash;
            CharacterActor3D target = CreateTarget(_knight.transform.position + front * 1.6f);
            SendPad(new GamepadState { rightTrigger = 1f });
            yield return new WaitForFixedUpdate();
            long id = AnticipatingInstance();
            SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.up });
            yield return new WaitForFixedUpdate();
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, front), .999f);
            _execution.Tick(1.28f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution held));
            Assert.AreEqual(AnimationPhase.Charging, held.phase);
            Assert.Less(held.phaseElapsed, held.definition.chargeTimeMax);
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            Vector3 before = _knight.transform.position;
            GamepadState dodge = new GamepadState { rightTrigger = 1f, leftStick = Vector2.right };
            SendPad(dodge.WithButton(GamepadButton.South));
            SendPad(dodge.WithButton(GamepadButton.South, false));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.IsFalse(_execution.TryGetInstance(id, out _));
            Assert.Greater(Vector3.Dot(_knight.transform.position - before, right), .01f);
            Assert.AreEqual(stamina - GameManager.Data.GetMoveParams(owner).dodgeStaminaCost,
                GameManager.Data.GetVitals(owner).currentStamina);
            SendPad(default);
            yield return new WaitForFixedUpdate();
            _execution.Tick(1f);
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(100, Hp(target));
        }

        [UnityTest]
        public IEnumerator DodgeCancel_KeyboardTapAsSoonAsChargingInterruptsHeldHeavy()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                _knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                yield return null;
                SendKeys(Key.X);
                yield return new WaitForFixedUpdate();
                long id = AnticipatingInstance();
                Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution pending));
                _execution.Tick(pending.definition.anticipationDuration + .001f);
                Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution held));
                Assert.AreEqual(AnimationPhase.Charging, held.phase);
                SendKeys(Key.X, Key.Space);
                SendKeys(Key.X);
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(GameManager.Actions.IsDodging(_knight.Actor.Hash));
                Assert.IsFalse(_execution.TryGetInstance(id, out _));
                _execution.Tick(1f);
                SendKeys();
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(_execution.GetPrimary(_knight.Actor.Hash, out _));
            }
            finally
            {
                if (keyboard.added) { InputSystem.RemoveDevice(keyboard); }
                if (mouse.added) { InputSystem.RemoveDevice(mouse); }
            }

            void SendKeys(params Key[] keys)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
                InputSystem.Update();
            }
        }

        [UnityTest]
        public IEnumerator DodgeCancel_BeforeFlameCircleActivates_PreventsTheHit()
        {
            EquipTestHeavy(k_FlameCircleId);
            CharacterActor3D target = CreateTarget(_knight.Motor.Ground.Point + Vector3.right * 1.3f + Vector3.up * 0.04f);
            for (int i = 0; i < 12; i++) { target.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
            int hp = Hp(target);
            yield return Press(GamepadButton.RightTrigger);
            long cast = AnticipatingInstance();
            yield return TapDodge(false);
            Assert.IsTrue(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            Assert.IsFalse(_execution.TryGetInstance(cast, out _));
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(hp, Hp(target));
        }

        [UnityTest]
        public IEnumerator DodgeCancel_AfterMenuResume_PreservesCastingButRequiresAFreshTap()
        {
            EquipTestHeavy(k_FlameCircleId);
            yield return Press(GamepadButton.RightTrigger);
            long cast = AnticipatingInstance();
            var input = _knight.GetComponent<PlayerInput>();
            InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.South));
            yield return null;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_pad.buttonSouth.isPressed);
            input.SwitchCurrentActionMap("UI");
            InputSystem.QueueStateEvent(_pad, new GamepadState());
            yield return null;
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_pad.buttonSouth.isPressed);
            Assert.AreEqual("UI", input.currentActionMap.name);
            input.SwitchCurrentActionMap("Player");
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(cast, out _));
            Assert.IsFalse(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            yield return TapDodge(false);
            Assert.IsTrue(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            Assert.IsFalse(_execution.TryGetInstance(cast, out _));
        }

        [UnityTest]
        public IEnumerator DodgeCancel_KeyboardAfterLockRelease_StopsTheBoltBeforeItFires()
        {
            var player = _knight.GetComponent<PlayerInput>();
            var target = PrepareSpellTarget(player, _knight.transform.position);
            int hp = Hp(target);
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                player.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                yield return null;
                EquipTestHeavy(4221);
                _knight.transform.rotation = Quaternion.LookRotation(Vector3.right);
                yield return new WaitForFixedUpdate();
                Tap(Key.X, true);
                yield return new WaitForSeconds(.55f);
                CollectionAssert.AreEqual(new[] { target.Actor }, _knight.GetComponent<PlayerCharacterInput3D>().MultiLockTargets);
                Tap(Key.X, false);
                yield return new WaitForFixedUpdate();
                long cast = AnticipatingInstance();
                Tap(Key.Space, true);
                Tap(Key.Space, false);
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(GameManager.Actions.IsDodging(_knight.Actor.Hash));
                Assert.IsFalse(_execution.TryGetInstance(cast, out _));
                _execution.Tick(1f);
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                Assert.AreEqual(hp, Hp(target));
            }
            finally
            {
                if (keyboard.added) { InputSystem.RemoveDevice(keyboard); }
                if (mouse.added) { InputSystem.RemoveDevice(mouse); }
            }

            void Tap(Key key, bool pressed)
            {
                InputSystem.QueueStateEvent(keyboard, pressed ? new KeyboardState(key) : new KeyboardState());
                InputSystem.Update();
            }
        }

        [UnityTest]
        public IEnumerator DodgeCancel_WhenExhausted_PreservesChargeAndCannotInterruptAfterRelease()
        {
            int owner = _knight.Actor.Hash;
            yield return SetTrigger(true);
            long charge = AnticipatingInstance();
            _execution.Tick(1.2f);
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            GameManager.Data.GetResources(owner).currentStamina = 0f;
            yield return TapDodge(true);
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            Assert.IsTrue(_execution.TryGetInstance(charge, out ActionExecution held));
            Assert.AreEqual(AnimationPhase.Charging, held.phase);

            GameManager.Data.GetResources(owner).currentStamina = stamina;
            SendPad(new GamepadState());
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(charge, out ActionExecution released));
            Assert.AreEqual(AnimationPhase.Active, released.phase);
            yield return TapDodge(false);
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            Assert.IsTrue(_execution.TryGetInstance(charge, out ActionExecution strike));
            Assert.AreEqual(AnimationPhase.Active, strike.phase);
            Assert.AreEqual(stamina, GameManager.Data.GetVitals(owner).currentStamina);
        }

        private static readonly int[] s_LightCores = { 4211, 4212, 4213 };

        [UnityTest]
        public IEnumerator LightDodge_SelectedSwordAndGripUseSameBufferAndRecoveryCancel(
            [ValueSource(nameof(s_LightCores))] int core)
        {
            ActorRef owner = _knight.Actor;
            if (core == 4213) { GameManager.Inventory.Add(core, ItemCategory.Core, 1, 1); }
            if (_loadout.CurrentCoreId != core) { Assert.IsTrue(_loadout.TryEquipCore(core)); }
            foreach (int weapon in new[] { k_SwordId, k_LightwaveSword })
            {
                if (_loadout.CurrentWeaponId != weapon) { Assert.IsTrue(_loadout.TryEquipWeapon(weapon)); }
                foreach (GripMode grip in new[] { GripMode.OneHanded, GripMode.TwoHanded })
                {
                    if (_loadout.CurrentGrip != grip) { Assert.IsTrue(_loadout.TrySwitchGrip(owner)); }
                    AttackInfo[] chain = _loadout.ResolveWeaponActions().lightCombo;
                    Assert.AreSame(chain[0], _loadout.ResolveWeaponAttack());
                    if (chain[2].attackName == "火断ち") { Assert.AreEqual(0f, chain[2].dodgeBufferBeforeRecovery); }
                    GameManager.Data.GetResources(owner.Hash).currentStamina = GameManager.Data.GetVitals(owner.Hash).maxStamina;
                    yield return Press(GamepadButton.RightShoulder);
                    long id = AnticipatingInstance();
                    Assert.IsTrue(GameManager.Actions.TryGetAttackSettings(id, out AttackExecutionSettings settings));
                    Assert.AreEqual(0.12f, settings.DodgeBufferBeforeRecovery);
                    float stamina = GameManager.Data.GetVitals(owner.Hash).currentStamina;
                    if (grip == GripMode.OneHanded)
                    {
                        _execution.Tick(0.24f);
                        yield return Press(GamepadButton.RightShoulder);
                        yield return TapDodge(false);
                        Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution current));
                        Assert.AreEqual(AnimationPhase.Active, current.phase);
                        _execution.Tick(0.07f);
                        yield return new WaitForFixedUpdate();
                    }
                    else
                    {
                        _execution.Tick(0.31f);
                        yield return TapDodge(false);
                    }
                    Assert.IsTrue(GameManager.Actions.IsDodging(owner.Hash));
                    _execution.Tick(1f);
                    yield return new WaitForFixedUpdate();
                    Assert.IsFalse(_execution.GetPrimary(owner.Hash, out _));
                    Assert.AreEqual(stamina - GameManager.Data.GetMoveParams(owner.Hash).dodgeStaminaCost,
                        GameManager.Data.GetVitals(owner.Hash).currentStamina);
                }
            }
        }

        [UnityTest]
        public IEnumerator LightDodge_LateTapWaitsForRecoveryAndTakesPriorityOverQueuedFollowup()
        {
            int owner = _knight.Actor.Hash;
            yield return Press(GamepadButton.RightShoulder);
            long attack = AnticipatingInstance();
            _execution.Tick(0.24f);
            yield return Press(GamepadButton.RightShoulder);
            yield return TapDodge(false);
            Assert.IsTrue(_execution.TryGetInstance(attack, out ActionExecution strike));
            Assert.AreEqual(AnimationPhase.Active, strike.phase);
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            float before = GameManager.Data.GetVitals(owner).currentStamina;
            _execution.Tick(0.07f);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.IsFalse(_execution.TryGetInstance(attack, out _));
            float paid = GameManager.Data.GetVitals(owner).currentStamina;
            Assert.Less(paid, before);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(paid, GameManager.Data.GetVitals(owner).currentStamina);
        }

        [UnityTest]
        public IEnumerator LightDodge_EarlyTapDoesNotTriggerInRecovery()
        {
            int owner = _knight.Actor.Hash;
            yield return Press(GamepadButton.RightShoulder);
            long attack = AnticipatingInstance();
            _execution.Tick(0.11f);
            yield return TapDodge(false);
            _execution.Tick(0.21f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            Assert.IsTrue(_execution.TryGetInstance(attack, out ActionExecution swing));
            Assert.AreEqual(AnimationPhase.Recovery, swing.phase);
        }

        [UnityTest]
        public IEnumerator LightDodge_InterruptedAttackCannotTriggerLater()
        {
            int owner = _knight.Actor.Hash;
            yield return Press(GamepadButton.RightShoulder);
            long attack = AnticipatingInstance();
            _execution.Tick(0.25f);
            yield return TapDodge(false);
            Assert.IsTrue(_execution.Cancel(attack, force: true));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
        }

        private static void SaveTraceIfRequested(string scenario, string recording)
        {
            string directory = System.Environment.GetEnvironmentVariable("CAVE_COMBAT_TRACE_DIR");
            if (string.IsNullOrEmpty(directory)) { return; }
            System.IO.Directory.CreateDirectory(directory);
            string file = System.IO.Path.Combine(directory, $"{scenario}-{System.Guid.NewGuid():N}.json");
            System.IO.File.WriteAllText(file, recording);
        }

        [UnityTest]
        public IEnumerator InputTrace_BufferFollowsOneDodgeAndRecordsInterruption()
        {
            var input = _knight.GetComponent<PlayerCharacterInput3D>();
            var trace = input.BeginInputTrace("late-dodge");
            yield return Press(GamepadButton.RightShoulder);
            long attack = AnticipatingInstance();
            _execution.Tick(.24f);
            yield return TapDodge(false);
            var buffered = trace.Rows.Single(r => r.kind == "Buffered" && r.reason == "Recovery");
            Assert.Greater(buffered.deadline, buffered.simulationTime);
            _execution.Tick(.07f);
            yield return new WaitForFixedUpdate();
            var accepted = trace.Rows.Single(r => r.request == buffered.request && r.kind == "Started");
            Assert.AreNotEqual(attack, accepted.instance);
            Assert.IsTrue(trace.Rows.Any(r => r.kind == "Interrupted" && r.instance == attack
                && r.request != buffered.request && r.generation == _knight.Actor.Generation));
            string marker = trace.Mark("cancel");
            StringAssert.Contains("cancel", marker);
            SaveTraceIfRequested("late-dodge", marker);
            Assert.AreEqual(2, trace.Rows.Count(r => r.kind == "Input"));
        }

        [UnityTest]
        public IEnumerator InputTrace_ChangingSlotStopsBeforeAnotherFixedTick()
        {
            PlayerCharacterInput3D input = _knight.GetComponent<PlayerCharacterInput3D>();
            CombatInputTrace3D trace = input.BeginInputTrace("switch-slot");
            yield return Press(GamepadButton.RightShoulder);
            long attack = AnticipatingInstance();
            int count = trace.Rows.Count();
            GameManager.Saves.SetActiveSlot(GameManager.Saves.ActiveSlotIndex == 0 ? 1 : 0);
            GameManager.Events.FireDamageDealt(new DamageResult
            {
                actionInstanceId = attack, hpLost = 1, attackerRef = _knight.Actor, defenderRef = _knight.Actor,
            }, _knight.Actor.Hash, _knight.Actor.Hash);
            Assert.AreEqual(count, trace.Rows.Count(), "切替直後の命中を前スロットの入力に結び付けない");
            yield return Press(GamepadButton.RightShoulder);
            Assert.AreEqual(count, trace.Rows.Count());
        }

        [UnityTest]
        public IEnumerator InputTrace_ReloadingSameSlotEndsSessionEvenWithSameActor()
        {
            PlayerCharacterInput3D input = _knight.GetComponent<PlayerCharacterInput3D>();
            Assert.IsNotNull(GameManager.Saves.Save(0));
            GameManager.Saves.SetActiveSlot(0);
            CombatInputTrace3D trace = input.BeginInputTrace("reload");
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return Press(GamepadButton.RightShoulder);
            Assert.IsEmpty(trace.Rows);
            CombatInputTrace3D restarted = input.BeginInputTrace("new-session");
            yield return Press(GamepadButton.RightShoulder);
            Assert.AreEqual(1, restarted.Rows.Single(r => r.kind == "Input").request);
        }

        [UnityTest]
        public IEnumerator InputTrace_DistinguishesResourceRejectionAndBoundedHistory()
        {
            var input = _knight.GetComponent<PlayerCharacterInput3D>();
            var trace = input.BeginInputTrace("empty", 8);
            GameManager.Data.GetResources(_knight.Actor.Hash).currentStamina = 0f;
            yield return TapDodge(false);
            Assert.IsTrue(trace.Rows.Any(r => r.kind == "Rejected" && r.reason == "Stamina"));
            for (int i = 0; i < 10; i++) trace.Mark("test");
            Assert.AreEqual(8, trace.Rows.Count());
            Assert.Greater(trace.Dropped, 0);
            input.StopInputTrace();
            yield return TapDodge(false);
            Assert.AreEqual("Marker", trace.Rows.Last().kind);
        }

        [UnityTest]
        public IEnumerator InputTrace_AttackWindowAndEquipmentAndHitReactionHaveDistinctReasons()
        {
            var input = _knight.GetComponent<PlayerCharacterInput3D>();
            var trace = input.BeginInputTrace("queued-strike");
            yield return Press(GamepadButton.RightShoulder);
            long attack = AnticipatingInstance();
            yield return Press(GamepadButton.RightShoulder);
            Assert.IsTrue(trace.Rows.Any(r => r.reason == "OutsideWindow"));
            _execution.Tick(.24f);
            yield return Press(GamepadButton.RightShoulder);
            input.ClearPendingWeaponInput();
            Assert.IsTrue(trace.Rows.Any(r => r.reason == "EquipmentChanged"));
            GameManager.Actions.React(_knight.Actor.Hash, HitReaction.Flinch);
            Assert.IsTrue(trace.Rows.Any(r => r.instance == attack && r.kind == "Interrupted" && r.reason == "Flinch"));
        }

        [UnityTest]
        public IEnumerator InputTrace_DodgeDeadlineExpiresWhenActionClockStops()
        {
            var trace = _knight.GetComponent<PlayerCharacterInput3D>().BeginInputTrace("expired");
            yield return Press(GamepadButton.RightShoulder);
            _execution.Tick(.24f);
            yield return TapDodge(false);
            var buffered = trace.Rows.Single(r => r.reason == "Recovery");
            for (int i = 0; i < 12; i++) yield return new WaitForFixedUpdate();
            Assert.IsTrue(trace.Rows.Any(r => r.request == buffered.request && r.reason == "Expired"));
            Assert.IsFalse(trace.Rows.Any(r => r.request == buffered.request && r.kind == "Started"));
            SaveTraceIfRequested("expired", trace.Mark("end"));
        }

        [UnityTest]
        public IEnumerator InputTrace_GuardedHitLinksActualLossToOnePressAndIgnoresOldGeneration()
        {
            var target = CreateTarget(_knight.transform.position + Vector3.forward * 2.7f, 2000, s_DrillDefense, 500f);
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            Physics.SyncTransforms();
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(target.Actor.Hash, true, out _));
            _execution.Tick(.3f);
            GameManager.Actions.Tick();
            var trace = _knight.GetComponent<PlayerCharacterInput3D>().BeginInputTrace("guard");
            int before = Hp(target);
            yield return Press(GamepadButton.RightShoulder);
            long id = AnticipatingInstance();
            for (int i = 0; i < 35 && Hp(target) == before; i++)
            {
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
                yield return new WaitForFixedUpdate();
            }
            Assert.Less(Hp(target), before);
            var owner = _knight.Actor;
            GameManager.Events.FireDamageDealt(new DamageResult
            {
                actionInstanceId = id, hpLost = 999, defenderRef = target.Actor,
                attackerRef = new ActorRef(owner.Hash, owner.Generation + 1)
            }, owner.Hash, target.Actor.Hash);
            var hit = trace.Rows.Single(r => r.kind == "Damage");
            Assert.AreEqual(trace.Rows.Single(r => r.kind == "Input").request, hit.request);
            Assert.AreEqual(target.Actor.Generation, hit.targetGeneration);
            Assert.AreEqual(target.Actor.Hash, hit.target);
            Assert.AreEqual(id, hit.instance);
            Assert.AreEqual(before - Hp(target), hit.hpLost);
            Assert.AreEqual(nameof(GuardResult.Guarded), hit.guard);
        }

        [UnityTest]
        public IEnumerator InputTrace_WeakAttackBurst_AccountsForEveryInputOnce() => WeakBurst(true);

        [UnityTest]
        public IEnumerator InputTrace_WeakAttackBurst_AlsoRunsWithRecordingDisabled() => WeakBurst(false);

        private IEnumerator WeakBurst(bool record)
        {
            PlayerCharacterInput3D input = _knight.GetComponent<PlayerCharacterInput3D>();
            CombatInputTrace3D trace = record ? input.BeginInputTrace("weak-burst", 4096, "scripted") : null;
            int starts = 0;
            void OnAction(ActionExecutionEvent change)
            {
                if (change.kind == ActionSignalKind.Started && change.execution.ownerRef == _knight.Actor
                    && !change.execution.definition.motionOnly && !change.execution.forced) starts++;
            }

            // 入力の送信と手動の行動更新だけを計時する。フレーム待ちや保存は含めない。
            System.Diagnostics.Stopwatch work = new();
            _execution.Changed += OnAction;
            try
            {
                for (int i = 0; i < 120; i++)
                {
                    GameManager.Data.GetResources(_knight.Actor.Hash).currentStamina = 100f;
                    work.Start();
                    SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
                    SendPad(default);
                    work.Stop();
                    yield return new WaitForFixedUpdate();
                    work.Start();
                    _execution.Tick(.1f);
                    work.Stop();
                }
                for (int i = 0; i < 3; i++)
                {
                    _execution.Tick(1f);
                    yield return new WaitForFixedUpdate();
                }
            }
            finally { _execution.Changed -= OnAction; }
            Debug.Log($"InputTrace burst record={record} starts={starts} workMs={work.Elapsed.TotalMilliseconds:F3}");
            Assert.Greater(starts, 0);
            if (!record) yield break;
            Assert.AreEqual(starts, trace.Rows.Count(r => r.kind == "Started"));
            var inputs = trace.Rows.Where(r => r.kind == "Input").Select(r => r.request).ToArray();
            var outcomes = trace.Rows.Where(r => r.kind == "Started" || r.kind == "Rejected" || r.kind == "Discarded").ToArray();
            SaveTraceIfRequested("weak-burst", trace.Mark("end"));
            Assert.AreEqual(120, inputs.Length);
            Assert.AreEqual(0, trace.Dropped);
            CollectionAssert.AreEquivalent(inputs, outcomes.Select(r => r.request));
            Assert.IsTrue(outcomes.Any(r => r.kind == "Started"));
            Assert.IsTrue(outcomes.Any(r => r.kind == "Rejected"));
            Assert.IsFalse(outcomes.Any(r => r.reason == "NoExecution"));
            Debug.Log("InputTrace weak-burst " + string.Join(", ", outcomes.GroupBy(r => r.reason ?? r.kind)
                .Select(g => g.Key + "=" + g.Count())));
        }

        private IEnumerator TapDodge(bool holdTrigger)
        {
            var state = new GamepadState { rightTrigger = holdTrigger ? 1f : 0f };
            SendPad(state.WithButton(GamepadButton.South));
            Assert.IsTrue(_pad.buttonSouth.isPressed);
            SendPad(state.WithButton(GamepadButton.South, false));
            Assert.IsFalse(_pad.buttonSouth.isPressed);
            yield return new WaitForFixedUpdate();
        }
    }
}
#endif
