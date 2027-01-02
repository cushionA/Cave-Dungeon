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
        private const int k_DaggerId = 4206;

        private IEnumerator ReadyDagger()
        {
            Assert.IsTrue(_loadout.TryEquipWeapon(k_DaggerId), "モックの準備で短剣を選択できる");
            Assert.AreEqual("当身", _loadout.ResolveTechnique(_knight.Actor).attackName);
            SendPad(new GamepadState { leftTrigger = 1f });
            yield return new WaitForFixedUpdate();
            SendPad(new GamepadState());
        }

        [UnityTest]
        public IEnumerator Dagger_WhenNoContact_NoAttackOrWarp()
        {
            Vector3 start = _knight.transform.position;
            CharacterActor3D enemy = CreateTarget(start + Vector3.forward);
            yield return ReadyDagger();
            long art = AnticipatingInstance();
            _execution.Tick(1f);
            Assert.IsFalse(_execution.TryGetInstance(art, out _));
            Assert.AreEqual(100, Hp(enemy));
            Assert.Less(Vector3.Distance(_knight.transform.position, start), 0.08f);
            Assert.IsFalse(_execution.HasPendingFrom(art));
            Assert.Greater(HitKnight(enemy).totalDamage, 0);
        }

        [UnityTest]
        public IEnumerator Dagger_BeforeWindow_TakesDamage() => OutsideCounterWindow(false);

        [UnityTest]
        public IEnumerator Dagger_AfterWindow_TakesDamage() => OutsideCounterWindow(true);

        private IEnumerator OutsideCounterWindow(bool late)
        {
            Vector3 start = _knight.transform.position;
            CharacterActor3D enemy = CreateTarget(start + Vector3.forward);
            yield return ReadyDagger();
            Assert.IsTrue(_execution.TryGetInstance(AnticipatingInstance(), out ActionExecution stance));
            _execution.Tick(stance.definition.anticipationDuration + (late ? stance.definition.activeDuration + .001f : -.001f));
            Assert.Greater(HitKnight(enemy).totalDamage, 0);
            Assert.IsFalse(_execution.HasPendingFrom(stance.instanceId));
            Assert.Less(Vector3.Distance(_knight.transform.position, start), .08f);
        }

        private CharacterActor3D DaggerAttacker()
        {
            CharacterActor3D enemy = CreateTarget(_knight.transform.position + Vector3.forward * 1.3f, 1000, default, 500f);
            ExpeditionSavePoint3D.PlaceKnight(enemy, enemy.transform.position, Quaternion.LookRotation(Vector3.back));
            return enemy;
        }

        [UnityTest]
        public IEnumerator Dagger_RealEnemyAttack_CountersDuringDamageNotification()
        {
            CharacterActor3D enemy = DaggerAttacker();
            int hp = Hp(_knight);
            AttackInfo strike = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(
                "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionBridgeMelee3D.asset");
            Assert.IsTrue(GameManager.Actions.Execute3D(enemy, strike, _knight.Actor, out long id));
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution attack));
            _execution.Tick(attack.definition.anticipationDuration - .11f);
            yield return ReadyDagger();
            _execution.Tick(.12f);
            Assert.AreEqual(hp, Hp(_knight));
            Assert.Greater(_knight.transform.position.z, enemy.transform.position.z);
            _execution.Tick(.09f);
            _execution.Tick(.09f);
            Assert.Less(Hp(enemy), 1000);
        }

        [UnityTest]
        public IEnumerator Dagger_MissingAttacker_NeverHitsReplacement()
        {
            CharacterActor3D enemy = DaggerAttacker();
            yield return ReadyDagger();
            _execution.Tick(.10f);
            HitKnight(enemy);
            _execution.Tick(0f);
            Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution slash));
            Assert.AreEqual(enemy.Actor, slash.targetRef);
            enemy.gameObject.SetActive(false);
            Game.Core.CharacterInfo removed = _targetInfo;
            try
            {
                CharacterActor3D other = CreateTarget(_knight.transform.position + Vector3.back);
                _execution.Tick(.1f);
                Assert.AreEqual(100, Hp(other));
                _execution.Tick(1f);
                Assert.IsFalse(_execution.GetPrimary(_knight.Actor.Hash, out _));
                Assert.Greater(HitKnight(other).totalDamage, 0);
            }
            finally { Object.Destroy(removed); }
        }

        [UnityTest]
        public IEnumerator Dagger_NoFollowUpMp_PaysOnlyForStance() => RefuseFollowUp(false);

        [UnityTest]
        public IEnumerator Dagger_ReleasedBeforeFollowUp_NoDashOrExpense() => RefuseFollowUp(true);

        [UnityTest]
        public IEnumerator Dagger_NoLightFollowUpMp_NoFlurryOrExpense() => RefuseFollowUp(false, light: true);

        private IEnumerator RefuseFollowUp(bool released, bool light = false)
        {
            CharacterActor3D enemy = DaggerAttacker();
            yield return ReadyDagger();
            int hash = _knight.Actor.Hash;
            _execution.Tick(.10f);
            Assert.IsTrue(_execution.GetPrimary(hash, out ActionExecution stance));
            int hp = Hp(_knight);
            HitKnight(enemy);
            HitKnight(enemy);
            Assert.AreEqual(hp, Hp(_knight));
            Assert.IsTrue(_execution.HasPendingFrom(stance.instanceId));
            _execution.Tick(0f);
            _execution.Tick(.09f);
            Assert.Less(Hp(enemy), 1000);
            int afterSlash = Hp(enemy);
            if (!released) { GameManager.Data.GetResources(hash).currentMp = 1f; }
            float before = GameManager.Data.GetVitals(hash).currentMp;
            SendPad(light ? new GamepadState().WithButton(GamepadButton.RightShoulder)
                : new GamepadState { rightTrigger = 1f });
            if (released) { SendPad(new GamepadState()); }
            _execution.Tick(1f);
            _execution.Tick(.12f);
            Assert.IsFalse(_execution.GetPrimary(hash, out _));
            Assert.AreEqual(before, GameManager.Data.GetVitals(hash).currentMp);
            Assert.AreEqual(afterSlash, Hp(enemy));
        }

        private IEnumerator SettleAfterCounter()
        {
            // 背後移動でモーターの接地情報がリセットされる。背後斬り中の実際の固定更新を通す。
            for (int i = 0; i < 4; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);
        }

        [UnityTest]
        public IEnumerator Dagger_Sweep_OnlyEnemiesUpToRelease()
        {
            CharacterActor3D enemy = DaggerAttacker();
            yield return ReadyDagger();
            _execution.Tick(.10f);
            HitKnight(enemy);
            _execution.Tick(0f);
            _execution.Tick(.09f);
            yield return SettleAfterCounter();
            SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.right });
            _execution.Tick(1f);
            _execution.Tick(0f);
            _execution.Tick(.045f);
            Vector3 right = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.right, _knight.PlayerControls.GameplayCamera);
            Vector3 across = Vector3.Cross(right, Vector3.up);
            Vector3 start = _knight.transform.position;
            var created = new System.Collections.Generic.List<Game.Core.CharacterInfo>();
            try
            {
                CharacterActor3D Add(float x, float z)
                {
                    created.Add(_targetInfo);
                    return CreateTarget(start + right * x + across * z, 1000, default, 500f);
                }

                CharacterActor3D first = Add(.65f, .80f);
                CharacterActor3D second = Add(1.25f, -.80f);
                CharacterActor3D farther = Add(2.25f, .80f);
                CharacterActor3D outside = Add(.8f, 1.65f);
                for (int i = 0; i < 8; i++)
                {
                    yield return new WaitForFixedUpdate();
                    _execution.Tick(Time.fixedDeltaTime);
                }
                SendPad(new GamepadState { leftStick = Vector2.right });
                Vector3 travel = _knight.transform.position - start;
                Assert.Greater(Vector3.Dot(travel, right), 1.25f, $"travel={travel}, right={right}");
                Assert.Less(Hp(first), 1000, $"travel={travel}, first={first.transform.position - start}");
                Assert.Less(Hp(second), 1000, $"travel={travel}, second={second.transform.position - start}");
                Assert.AreEqual(1000, Hp(farther));
                Assert.AreEqual(1000, Hp(outside));
            }
            finally { foreach (var info in created) { Object.Destroy(info); } }
        }

        [UnityTest]
        public IEnumerator Dagger_ShortPress_StopsInFirstMetre() => CheckSweepRoute(3);

        [UnityTest]
        public IEnumerator Dagger_Held_LimitsRangeWithoutRelease() => CheckSweepRoute(25);

        [UnityTest]
        public IEnumerator Dagger_Ledge_CancelsBeforeUnsupportedStep() => CheckSweepRoute(14, ledge: true);

        [UnityTest]
        public IEnumerator Dagger_NarrowPassage_DoesNotStrikeThroughWall() => CheckSweepRoute(9, wall: true);

        private GameObject DaggerBlock(Vector3 center, Vector3 size, Quaternion rotation)
        {
            var block = new GameObject("Dagger route");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(block, _mock);
            block.transform.SetPositionAndRotation(center, rotation);
            block.AddComponent<BoxCollider>().size = size;
            return block;
        }

        private IEnumerator CheckSweepRoute(int steps, bool ledge = false, bool wall = false)
        {
            Vector3 platform = _knight.transform.position + Vector3.up * 12f;
            GameObject ground = DaggerBlock(platform - Vector3.up * .25f, new Vector3(20, .5f, 20), Quaternion.identity);
            ExpeditionSavePoint3D.PlaceKnight(_knight, platform, Quaternion.identity);
            yield return SettleAfterCounter();
            CharacterActor3D enemy = DaggerAttacker();
            yield return ReadyDagger();
            _execution.Tick(.10f);
            HitKnight(enemy);
            _execution.Tick(0f);
            _execution.Tick(.09f);
            yield return SettleAfterCounter();
            Vector3 from = _knight.transform.position;
            Vector3 direction = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.right, _knight.PlayerControls.GameplayCamera).normalized;
            Quaternion along = Quaternion.LookRotation(direction);
            if (ledge)
            {
                ground.transform.SetPositionAndRotation(from - direction * 8.9f - Vector3.up * .25f, along);
            }
            CharacterActor3D shielded = null;
            Game.Core.CharacterInfo firstInfo = _targetInfo;
            if (wall)
            {
                Vector3 side = along * Vector3.right;
                foreach (float sign in new[] { 1f, -1f })
                {
                    DaggerBlock(from + Vector3.up + direction * 1.4f + sign * side * .62f,
                        new Vector3(.08f, 2f, 3f), along);
                }
                shielded = CreateTarget(from + direction + side * .95f, 1000, default, 500f);
            }
            try
            {
                Physics.SyncTransforms();
                SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.right });
                _execution.Tick(1f);
                _execution.Tick(0f);
                Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution dash));
                _execution.Tick(.045f);
                for (int i = 0; i < steps; ++i)
                {
                    yield return new WaitForFixedUpdate();
                    _execution.Tick(Time.fixedDeltaTime);
                    if (!_execution.TryGetInstance(dash.instanceId, out _)) { break; }
                }
                Vector3 travel = _knight.transform.position - from;
                float distance = Vector3.Dot(travel, direction);
                if (ledge)
                {
                    Assert.That(distance, Is.InRange(.75f, 1.11f));
                    Assert.IsTrue(_knight.Motor.IsGrounded);
                    Assert.IsFalse(_execution.TryGetInstance(dash.instanceId, out _));
                }
                else if (wall)
                {
                    Assert.Greater(distance, 1.4f);
                    Assert.AreEqual(1000, Hp(shielded));
                }
                else if (steps == 3) { Assert.That(distance, Is.InRange(.48f, .71f)); }
                else { Assert.That(distance, Is.InRange(3.85f, 4.21f)); }
                SendPad(new GamepadState());
                _execution.Tick(1f);
                Assert.IsFalse(_execution.TryGetInstance(dash.instanceId, out _));
                Assert.IsFalse(_execution.EvaluateEffects(_knight.Actor.Hash).isInvincible);
            }
            finally { if (wall) { Object.Destroy(firstInfo); } }
        }

        [UnityTest]
        public IEnumerator Dagger_SweepStartup_RemainsVulnerable()
        {
            CharacterActor3D enemy = DaggerAttacker();
            yield return ReadyDagger();
            _execution.Tick(.10f);
            HitKnight(enemy);
            _execution.Tick(0f);
            _execution.Tick(.09f);
            yield return SettleAfterCounter();
            SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.right });
            _execution.Tick(1f);
            _execution.Tick(0f);
            _execution.Tick(.045f);
            Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution dash));
            Assert.AreEqual(AnimationPhase.Active, dash.phase);
            Assert.Greater(HitKnight(enemy).totalDamage, 0);
        }

        [UnityTest]
        public IEnumerator Dagger_KeyboardHeavy_HoldsUntilRelease() => CheckHeavyButton(false);

        [UnityTest]
        public IEnumerator Dagger_ShiftAndMouse_StopsOnMouseRelease() => CheckHeavyButton(true);

        private IEnumerator CheckHeavyButton(bool useMouse)
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                CharacterActor3D enemy = DaggerAttacker();
                _knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                Assert.IsTrue(_loadout.TryEquipWeapon(k_DaggerId));
                void Send(params Key[] keys)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
                    InputSystem.Update();
                }
                Send(Key.LeftCtrl);
                yield return new WaitForFixedUpdate();
                Send();
                _execution.Tick(.10f);
                HitKnight(enemy);
                _execution.Tick(0f);
                _execution.Tick(.09f);
                yield return SettleAfterCounter();
                if (useMouse)
                {
                    Send(Key.LeftShift, Key.D);
                    InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                    InputSystem.Update();
                }
                else { Send(Key.X, Key.D); }
                _execution.Tick(1f);
                _execution.Tick(0f);
                _execution.Tick(.045f);
                Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution dash));
                Vector3 start = _knight.transform.position;
                for (int i = 0; i < 5; i++)
                {
                    yield return new WaitForFixedUpdate();
                    _execution.Tick(Time.fixedDeltaTime);
                }
                Assert.IsTrue(_execution.TryGetInstance(dash.instanceId, out _));
                Assert.Greater(Vector3.Distance(start, _knight.transform.position), .8f);
                if (useMouse)
                {
                    InputSystem.QueueStateEvent(mouse, new MouseState());
                    InputSystem.Update();
                }
                else { Send(Key.D); }
                Assert.IsFalse(_execution.TryGetInstance(dash.instanceId, out _));
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest]
        public IEnumerator Dagger_BlockedBehindAttacker_DoesNotTeleportOrNullify()
        {
            CharacterActor3D enemy = DaggerAttacker();
            Vector3 start = _knight.transform.position;
            var wall = new GameObject("Wall behind enemy");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(wall, _mock);
            wall.transform.position = enemy.Body.bounds.center + Vector3.forward * .85f;
            wall.AddComponent<BoxCollider>().size = new Vector3(3, 3, .4f);
            yield return ReadyDagger();
            _execution.Tick(.1f);
            Assert.Greater(HitKnight(enemy).totalDamage, 0);
            Assert.Less(Vector3.Distance(start, _knight.transform.position), .08f);
            _execution.Tick(1f);
            Assert.AreEqual(1000, Hp(enemy));
        }

        [UnityTest]
        public IEnumerator Dagger_DifferentLock_OnlyStrikesAttacker()
        {
            Vector3 origin = _knight.transform.position;
            CharacterActor3D locked = CreateTarget(origin + Vector3.forward * 3f);
            Game.Core.CharacterInfo lockedInfo = _targetInfo;
            yield return null;
            TapLock();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(locked.Actor, _knight.PlayerControls.CameraLockTarget);
            CharacterActor3D attacker = CreateTarget(origin + Vector3.right * 1.3f, 1000, default, 500f);
            try
            {
                ExpeditionSavePoint3D.PlaceKnight(attacker, attacker.transform.position, Quaternion.LookRotation(Vector3.left));
                yield return ReadyDagger();
                _execution.Tick(.1f);
                HitKnight(attacker);
                HitKnight(locked);
                _execution.Tick(0f);
                Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution slash));
                Assert.AreEqual(attacker.Actor, slash.targetRef);
                Assert.AreEqual(locked.Actor, _knight.PlayerControls.CameraLockTarget);
                yield return new WaitForFixedUpdate();
                Assert.Less(_knight.Motor.Facing.x, -.95f);
                _execution.Tick(.09f);
                Assert.Less(Hp(attacker), 1000);
                Assert.AreEqual(100, Hp(locked));

                yield return SettleAfterCounter();
                Vector3 start = _knight.transform.position;
                Vector3 away = PlayerCharacterInput3D.CameraRelativeDirection(Vector2.down, _knight.PlayerControls.GameplayCamera);
                SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.down });
                _execution.Tick(1f);
                _execution.Tick(0f);
                _execution.Tick(.045f);
                for (int i = 0; i < 4; ++i)
                {
                    yield return new WaitForFixedUpdate();
                    _execution.Tick(Time.fixedDeltaTime);
                }
                Assert.AreEqual(locked.Actor, _knight.PlayerControls.CameraLockTarget);
                Assert.Greater(Vector3.Dot(_knight.transform.position - start, away), .6f);
                SendPad(new GamepadState { leftStick = Vector2.down });
                Assert.IsFalse(_execution.GetPrimary(_knight.Actor.Hash, out _));
            }
            finally { Object.Destroy(lockedInfo); }
        }

        [UnityTest]
        public IEnumerator Dagger_CounterOnly_TurnsBehindAttackerAndEnds() => CheckCounter(0);

        [UnityTest]
        public IEnumerator Dagger_LightFollowUp_HitsRepeatedly() => CheckCounter(1);

        [UnityTest]
        public IEnumerator Dagger_HeavyFollowUp_MovesWithStickAndStopsOnRelease() => CheckCounter(2);

        private IEnumerator CheckCounter(int followUp)
        {
            CharacterActor3D enemy = DaggerAttacker();
            float before = GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp;
            int hp = Hp(_knight);
            yield return ReadyDagger();
            long art = AnticipatingInstance();
            AttackInfo stance = _loadout.ResolveTechnique(_knight.Actor);
            _execution.Tick(stance.GetMotion().preMotionDuration + 0.01f);
            Assert.AreEqual(1000, Hp(enemy));
            HitKnight(enemy);
            Assert.AreEqual(hp, Hp(_knight));
            Assert.Greater(_knight.transform.position.z, enemy.transform.position.z);
            Assert.Less(_knight.Motor.Facing.z, -0.95f);
            Assert.IsFalse(_execution.TryGetInstance(art, out _));
            _execution.Tick(0f);
            Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution slash));
            _execution.Tick(slash.definition.anticipationDuration + 0.01f);
            int afterSlash = Hp(enemy);
            Assert.Less(afterSlash, 1000);
            yield return SettleAfterCounter();
            float remaining = before - stance.mpCost;
            Assert.AreEqual(remaining, GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp);
            if (followUp == 1) { SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder)); }
            if (followUp == 2) { SendPad(new GamepadState { rightTrigger = 1f, leftStick = Vector2.right }); }
            _execution.Tick(1f);
            _execution.Tick(0.02f);
            if (followUp == 0)
            {
                Assert.IsFalse(_execution.GetPrimary(_knight.Actor.Hash, out _));
                Assert.AreEqual(remaining, GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp);
                yield break;
            }
            Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution attack));
            Assert.Greater(attack.definition.mpCost, 0);
            Assert.AreEqual(remaining - attack.definition.mpCost, GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp);
            _execution.Tick(attack.definition.anticipationDuration + 0.005f);
            Vector3 from = _knight.transform.position;
            int first = Hp(enemy);
            for (int frame = 0; frame < (followUp == 1 ? 12 : 8); frame++)
            {
                yield return new WaitForFixedUpdate();
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
            }
            if (followUp == 1)
            {
                Assert.Less(first, afterSlash);
                Assert.Less(Hp(enemy), first);
                Assert.Less(Vector3.Distance(_knight.transform.position, from), 0.12f);
                Assert.Greater(HitKnight(enemy).totalDamage, 0);
            }
            else
            {
                Vector3 stop = _knight.transform.position;
                Assert.IsTrue(_execution.TryGetInstance(attack.instanceId, out _));
                Assert.Greater(Mathf.Abs(stop.x - from.x), 1.25f);
                SendPad(new GamepadState { leftStick = Vector2.right });
                Assert.IsFalse(_execution.TryGetInstance(attack.instanceId, out _));
                yield return new WaitForFixedUpdate();
                Assert.Less(Vector3.Distance(stop, _knight.transform.position), 0.15f);
            }
        }
    }
}
#endif
