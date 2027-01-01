#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        private static readonly ElementalStatus s_DrillDefense = new() { slash = 5, strike = 2, pierce = 4, fire = 3 };

        private static readonly int[] s_RecoveryShields = { k_StancePracticeShield, k_StanceIronShield };

        [UnityTest]
        public IEnumerator ShieldGuardRecovery_HeldShieldSlowsOnlyNaturalRecoveryUntilRelease(
            [ValueSource(nameof(s_RecoveryShields))] int shieldId)
        {
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(shieldId));
            int owner = _knight.Actor.Hash;
            SendPad(new GamepadState().WithButton(GamepadButton.LeftShoulder));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);

            GameManager.Data.GetResources(owner).currentStamina = 50f;
            GameManager.Instance.SimulationTick(0.02f, 0.02f);
            GameManager.Instance.SimulationTick(0.5f, 0.52f);
            Assert.AreEqual(50f, GameManager.Data.GetVitals(owner).currentStamina);
            GameManager.Instance.SimulationTick(0.25f, 0.77f);
            Assert.AreEqual(54f, GameManager.Data.GetVitals(owner).currentStamina, 0.001f);

            SendPad(default);
            Assert.IsFalse(GameManager.Data.GetDefenseState(owner).isGuarding);
            GameManager.Instance.SimulationTick(0.25f, 1.02f);
            Assert.AreEqual(59f, GameManager.Data.GetVitals(owner).currentStamina, 0.001f);
        }

        [UnityTest]
        public IEnumerator ShieldGuardRecovery_TwoHandedGuardWithStoredShieldKeepsFullRate()
        {
            GameManager.Inventory.Add(k_StanceIronShield, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(k_StanceIronShield));
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            int owner = _knight.Actor.Hash;
            Assert.IsFalse(GameManager.Equipment.GetHolder(owner).HasShield);
            SendPad(new GamepadState().WithButton(GamepadButton.LeftShoulder));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            GameManager.Data.GetResources(owner).currentStamina = 50f;
            GameManager.Instance.SimulationTick(0.02f, 0.02f);
            GameManager.Instance.SimulationTick(0.75f, 0.77f);
            Assert.AreEqual(55f, GameManager.Data.GetVitals(owner).currentStamina, 0.001f);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator ExpeditionDamage_SameGuardedTarget_MeasuresSwordStagesChargeAndTechniques()
        {
            // 固定更新が続く間も仮想パッドのイベントをゲーム側で受け取る。
            PlayerInput input = _knight.GetComponent<PlayerInput>();
            int owner = _knight.Actor.Hash;
            Vector3 start = _knight.transform.position;
            var target = CreateTarget(start + Vector3.forward * 2.7f, 2000, s_DrillDefense, 500f);
            int defender = target.Actor.Hash;
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            Physics.SyncTransforms();
            GameManager.Inventory.Add(4231, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(4231));
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(defender, true, out _));
            _execution.Tick(0.3f);
            GameManager.Actions.Tick();

            foreach (GripMode grip in new[] { GripMode.OneHanded, GripMode.TwoHanded })
            {
                if (grip == GripMode.TwoHanded) { Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor)); }
                Assert.AreEqual(grip, GameManager.Data.GetEquipmentStatus(owner).gripMode);
                WeaponActions moves = _loadout.ResolveWeaponActions();
                Assert.AreEqual(3, moves.lightCombo.Length);
                yield return Measure(moves.lightCombo[0], 1f, 5, 10, 1f, 0.15f);
                yield return Measure(moves.lightCombo[1], 1.2f, 7, 12, 1.2f, 0.15f);
                yield return Measure(moves.lightCombo[2], 1.8f, 12, 20, 1.8f, 0.2f);
                yield return Measure(moves.heavy, 1.5f, 25, 20, 0.9f, 0.3f);
                yield return Measure(moves.heavyFollowUp, 1.65f, 25, 20, 0.9f, 0.3f, hold: 0.99f);
                yield return Measure(moves.heavy, 1.5f, 25, 20, 0.9f, 0.3f, hold: 1f, charge: 2.5f);
                AttackInfo technique = _loadout.ResolveTechnique(_knight.Actor);
                if (grip == GripMode.OneHanded)
                {
                    Assert.AreEqual(AttackEquipmentSource.Shield, technique.equipmentSource);
                    yield return Measure(technique, 0.75f, 5, 0, 0f, 0.15f, guard: true);
                }
                else
                {
                    Assert.AreSame(moves.technique, technique);
                    yield return Measure(technique, 1.8f, 12, 20, 2.4f, 0.2f, guard: true, mana: 5);
                }
            }

            IEnumerator Measure(AttackInfo move, float motion, int stamina, int drain, float step, float recovery,
                float hold = 0f, float charge = 1f, bool guard = false, int mana = 0)
            {
                // 毎回同じ床から踏み込み、盾打撃だけは移動しないため最初から届く距離に置く。
                ExpeditionSavePoint3D.PlaceKnight(_knight, start, Quaternion.identity);
                ExpeditionSavePoint3D.PlaceKnight(target, start + Vector3.forward * (step == 0f ? 1.6f : Mathf.Max(2.7f, step + 1f)),
                    Quaternion.LookRotation(Vector3.back));
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(_knight.Motor.IsGrounded);
                GameManager.Data.GetResources(owner).currentStamina = 100f;
                GameManager.Data.GetResources(defender).currentStamina = 100f;
                CharacterVitals before = GameManager.Data.GetVitals(defender);
                float mp = GameManager.Data.GetVitals(owner).currentMp;
                Assert.AreEqual(motion, move.damageMultiplier);
                WeaponActions current = _loadout.ResolveWeaponActions();
                bool heavy = move == current.heavy || move == current.heavyFollowUp;
                GamepadState state = new GamepadState().WithButton(GamepadButton.LeftShoulder, guard);
                if (guard)
                {
                    SendPad(state);
                    yield return new WaitForFixedUpdate();
                    Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
                }
                state.rightTrigger = heavy ? 1f : 0f;
                state.leftTrigger = guard ? 1f : 0f;
                InputAction attack = input.actions[guard ? "Player/WeaponSkill" : heavy ? "Player/HeavyAttack" : "Player/Attack"];
                int presses = 0;
                InputControl source = null;
                void Observe(InputAction.CallbackContext context)
                {
                    presses++;
                    source = context.control;
                }
                attack.performed += Observe;
                try { SendPad(state.WithButton(GamepadButton.RightShoulder, !heavy && !guard)); }
                finally { attack.performed -= Observe; }
                Assert.AreEqual(1, presses, move.attackName);
                Assert.AreSame(guard ? _pad.leftTrigger : heavy ? _pad.rightTrigger : _pad.rightShoulder, source, move.attackName);
                yield return new WaitForFixedUpdate();
                long id = AnticipatingInstance();
                if (hold > 0f)
                {
                    _execution.Tick(0.3f + hold);
                    Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution held));
                    Assert.AreEqual(hold >= move.chargeTimeMax ? AnimationPhase.Active : AnimationPhase.Charging, held.phase);
                    Assert.AreEqual(before.currentHp, Hp(target));
                }
                SendPad(default);
                if (hold > 0f) { yield return new WaitForFixedUpdate(); }
                Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution action));
                Assert.AreEqual(charge, action.chargeMultiplier, 0.001f);
                for (int i = 0; i < 60 && action.phase != AnimationPhase.Recovery; i++)
                {
                    _execution.Tick(Time.fixedDeltaTime);
                    GameManager.Actions.Tick();
                    Assert.IsTrue(_execution.TryGetInstance(id, out action));
                    if (action.phase != AnimationPhase.Recovery) { yield return new WaitForFixedUpdate(); }
                }

                Assert.AreEqual(AnimationPhase.Recovery, action.phase);
                float advance = _knight.transform.position.z - start.z;
                CharacterVitals after = GameManager.Data.GetVitals(defender);
                CharacterVitals player = GameManager.Data.GetVitals(owner);
                int damage = before.currentHp - after.currentHp;
                float spent = 100f - player.currentStamina;
                float armorLoss = before.currentArmor - after.currentArmor;
                float staminaLoss = before.currentStamina - after.currentStamina;
                Debug.Log($"[ExpeditionDamage] {GameManager.Data.GetEquipmentStatus(owner).gripMode} {move.attackName} " +
                    $"motion={motion} charge={action.chargeMultiplier} hp={damage} stamina={spent} mp={mp-player.currentMp} " +
                    $"step={advance:F3} recovery={action.definition.recoveryDuration} guard={staminaLoss} armor={armorLoss}");
                int expected = step == 0f ? DamageCalculator.CalculateBaseDamage(5, motion, s_DrillDefense.strike)
                    : DamageCalculator.CalculateBaseDamage(15, motion * charge, s_DrillDefense.slash);
                Assert.AreEqual(expected, damage, move.attackName);
                Assert.AreEqual(stamina, spent);
                Assert.AreEqual(mana, mp - player.currentMp);
                Assert.AreEqual(drain, staminaLoss);
                Assert.AreEqual(drain, armorLoss);
                Assert.AreEqual(step, advance, 0.03f);
                Assert.AreEqual(recovery, action.definition.recoveryDuration, 0.001f);
                _execution.Tick(recovery - action.phaseElapsed - 0.001f);
                Assert.IsTrue(_execution.TryGetInstance(id, out _));
                _execution.Tick(0.002f);
                Assert.IsFalse(_execution.TryGetInstance(id, out _));
            }
        }

        private CharacterActor3D PrepareSpellTarget(PlayerInput input, Vector3 start)
        {
            var target = CreateTarget(start + Vector3.right * 1.6f, 2000, s_DrillDefense, 500f);
            target.transform.rotation = Quaternion.LookRotation(Vector3.left);
            for (int i = 0; i < 12; i++) { target.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
            GameManager.SampleCharacterSpatial(target);
            Assert.IsTrue(target.Motor.IsGrounded);
            var view = new GameObject("Drill camera").AddComponent<Camera>();
            SceneManager.MoveGameObjectToScene(view.gameObject, _mock);
            view.enabled = false;
            view.pixelRect = new Rect(0, 0, 640, 480);
            view.transform.SetPositionAndRotation(start + Vector3.up - Vector3.right * 5f, Quaternion.LookRotation(Vector3.right));
            input.camera = view;
            return target;
        }

        [UnityTest]
        public IEnumerator ExpeditionDamage_WeaponAndCoreSwaps_CompareSwordAndCrossbowOnBothDevices()
        {
            var input = _knight.GetComponent<PlayerInput>();
            var start = _knight.transform.position;
            var target = PrepareSpellTarget(input, start);
            Keyboard keyboard = null;
            Mouse mouse = null;
            int hash = _knight.Actor.Hash;
            Assert.AreEqual(s_DrillDefense, GameManager.Data.GetCombatStats(target.Actor.Hash).defense);
            try
            {
                foreach (bool useKeyboard in new[] { false, true })
                {
                    if (useKeyboard)
                    {
                        keyboard = InputSystem.AddDevice<Keyboard>();
                        mouse = InputSystem.AddDevice<Mouse>();
                        input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                        yield return null;
                    }
                    foreach (var (weapon, core) in new[] { (4201, 4211), (4202, 4211), (4202, 4212), (4201, 4212), (4201, 4211) })
                    {
                        VisualElement panel = OpenPreparation();
                        Choose(panel, "loadout-tab-weapons");
                        Choose(panel, $"loadout-weapon-{weapon}");
                        Choose(panel, "loadout-tab-cores");
                        Choose(panel, $"loadout-core-{core}");
                        Choose(panel, "loadout-close");
                        Assert.AreEqual(weapon, _loadout.CurrentWeaponId);
                        Assert.AreEqual(core, _loadout.CurrentCoreId);
                        int fire = core == 4212 ? 6 : 0;
                        var shared = new ElementalStatus { slash = 15, pierce = weapon == k_CrossbowId ? 12 : 0, fire = fire };
                        Assert.AreEqual(shared, GameManager.Data.GetCombatStats(hash).attack);
                        yield return Strike(weapon, weapon == k_CrossbowId ? new ElementalStatus { pierce = 20 } : shared);
                        Assert.IsNull(_loadout.ResolveSpellAttack());
                    }
                }
            }
            finally
            {
                if (keyboard != null && keyboard.added) { InputSystem.RemoveDevice(keyboard); }
                if (mouse != null && mouse.added) { InputSystem.RemoveDevice(mouse); }
            }

            IEnumerator Strike(int item, ElementalStatus expectedAttack)
            {
                bool projectile = item == k_CrossbowId;
                ExpeditionSavePoint3D.PlaceKnight(_knight, start, Quaternion.LookRotation(Vector3.right));
                yield return new WaitForFixedUpdate();
                Assert.AreSame(target.Motor.Ground.Surface, _knight.Motor.Ground.Surface);
                AttackInfo move = _loadout.ResolveWeaponAttack();
                Assert.AreEqual(1f, move.damageMultiplier);
                int hp = Hp(target);
                CharacterVitals before = GameManager.Data.GetVitals(hash);
                Push(true);
                Push(false);
                yield return new WaitForFixedUpdate();
                long id = AnticipatingInstance();
                _execution.Tick(move.GetMotion().preMotionDuration + 0.003f);
                Assert.AreEqual(projectile ? 1 : 0, GameManager.Projectiles3D.ActiveCount, move.name);
                for (int i = 0; i < 40 && GameManager.Projectiles3D.ActiveCount > 0; i++)
                {
                    GameManager.Projectiles3D.SimulationTick(Time.fixedDeltaTime);
                }
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                _execution.Tick(1f);
                Assert.IsFalse(_execution.TryGetInstance(id, out _));
                CharacterVitals after = GameManager.Data.GetVitals(hash);
                int damage = hp - Hp(target);
                float mana = before.currentMp - after.currentMp;
                float stamina = before.currentStamina - after.currentStamina;
                Debug.Log($"[ExpeditionDamage] {input.currentControlScheme} weapon={_loadout.CurrentWeaponId} " +
                    $"core={_loadout.CurrentCoreId} move={item} hp={damage} mp={mana} stamina={stamina}");
                Assert.AreEqual(DamageCalculator.CalculateTotalDamage(expectedAttack, 1f, s_DrillDefense), damage, move.name);
                Assert.AreEqual(0f, mana, .0001f);
                Assert.AreEqual(item == k_SwordId ? 5 : 0, stamina);

                void Push(bool pressed)
                {
                    if (keyboard == null)
                    {
                        SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder, pressed));
                        return;
                    }
                    InputSystem.QueueStateEvent(keyboard, pressed ? new KeyboardState(Key.Enter) : new KeyboardState());
                    InputSystem.Update();
                }
            }
        }

        [UnityTest]
        public IEnumerator ExpeditionDamage_GrowthPanel_OnePointAtATimeMatchesVitalsAndSwordHits()
        {
            var growth = _knight.GetComponent<PlayerProgression3D>();
            var hud = FindRoot("[PLACEHOLDER] 3D warning HUD").GetComponent<UIDocument>().rootVisualElement;
            Assert.IsTrue(growth.TryAwardExploration("combat-drill", 1000));
            Assert.GreaterOrEqual(growth.AvailablePoints, 6);
            int hash = _knight.Actor.Hash;
            _knight.transform.rotation = Quaternion.identity;
            var target = CreateTarget(_knight.transform.position + Vector3.forward * 1.6f, 1000, s_DrillDefense, 500f);
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            Physics.SyncTransforms();
            foreach (StatType stat in System.Enum.GetValues(typeof(StatType)))
            {
                var panel = OpenPreparation();
                Choose(panel, "loadout-tab-growth");
                string key = $"loadout-stat-{stat}";
                StringAssert.Contains("　0　", panel.Q<Button>(key).text);
                int points = growth.AvailablePoints;
                Choose(panel, key);
                Assert.AreEqual(points - 1, growth.AvailablePoints);
                Assert.AreEqual($"残り {points - 1} pt", panel.Q<Label>("loadout-points").text);
                StringAssert.Contains("　1　", panel.Q<Button>(key).text);
                Assert.IsNull(panel.Q<Label>("loadout-equipment-weight"));
                float maxStamina = 100f + 5f * growth.AllocatedStats.end;
                StringAssert.Contains($"最大ST {maxStamina}", panel.Q<Label>("loadout-growth-limits")?.text);
                Choose(panel, "loadout-close");
                StatModifier attributes = GameManager.Data.GetAttributes(hash);
                Assert.AreEqual(growth.AllocatedStats, attributes);
                CharacterVitals vitals = GameManager.Data.GetVitals(hash);
                Assert.AreEqual(100 + 10 * attributes.vit, vitals.maxHp);
                Assert.AreEqual(50 + 5 * attributes.mnd, vitals.maxMp);
                Assert.AreEqual(maxStamina, vitals.maxStamina);
                Assert.AreEqual(20f, vitals.staminaRecoveryRate);
                Assert.AreEqual(0.5f, vitals.staminaRecoveryDelay);
                CombatStats combat = GameManager.Data.GetCombatStats(hash);
                Assert.AreEqual(new ElementalStatus { slash = 5 }, combat.defense);
                Assert.AreEqual(100f, combat.statusDefense.Resolve(StatusEffectId.Poison).threshold);
                foreach (GripMode grip in new[] { GripMode.OneHanded, GripMode.TwoHanded })
                {
                    EquipmentStatus equipment = GameManager.Data.GetEquipmentStatus(hash);
                    Assert.AreEqual(grip, equipment.gripMode);
                    Assert.AreEqual(0f, equipment.totalWeight);
                    Assert.IsFalse(equipment.usesDerivedWeightCapacity);
                    Assert.AreEqual(new ElementalStatus { slash = 15 }, GameManager.Data.GetCombatStats(hash).attack);
                    int hp = Hp(target);
                    float stamina = GameManager.Data.GetVitals(hash).currentStamina;
                    Assert.IsTrue(GameManager.Actions.Execute3D(_knight, _loadout.ResolveWeaponAttack(), out long id));
                    _execution.Tick(1f);
                    Assert.IsFalse(_execution.TryGetInstance(id, out _));
                    Assert.AreEqual(11, hp - Hp(target));
                    _knight.RecoverStamina(0.02f, false);
                    _knight.RecoverStamina(0.5f, false);
                    Assert.AreEqual(stamina - 5f, GameManager.Data.GetVitals(hash).currentStamina);
                    yield return null;
                    Assert.AreEqual($"HP {vitals.currentHp}/{vitals.maxHp}", hud.Q<Label>("hud-knight-hp-value").text);
                    Assert.AreEqual($"　MP {Mathf.CeilToInt(vitals.currentMp)}/{vitals.maxMp}", hud.Q<Label>("hud-knight-mp-value").text);
                    Assert.AreEqual($"　ST {stamina - 5f}/{maxStamina}", hud.Q<Label>("hud-knight-stamina-value").text);
                    _knight.RecoverStamina(0.25f, false);
                    Assert.AreEqual(stamina, GameManager.Data.GetVitals(hash).currentStamina);
                    _knight.RecoverStamina(0.25f, false);
                    Assert.AreEqual(maxStamina, GameManager.Data.GetVitals(hash).currentStamina);
                    yield return null;
                    Assert.AreEqual($"　ST {maxStamina}/{maxStamina}", hud.Q<Label>("hud-knight-stamina-value").text);
                    Debug.Log($"[ExpeditionDamage] stat={stat} grip={grip} hp={vitals.maxHp} mp={vitals.maxMp} " +
                        $"stamina={vitals.maxStamina} recovery={vitals.staminaRecoveryRate} weight={equipment.totalWeight} " +
                        $"defense={combat.defense.slash} poison={combat.statusDefense.Resolve(StatusEffectId.Poison).threshold} " +
                        $"damage={hp-Hp(target)}");
                    Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
                }
                yield return new WaitForFixedUpdate();
            }
        }

        private VisualElement OpenPreparation()
        {
            var panel = FindRoot("Expedition loadout and growth").GetComponent<ExpeditionLoadoutPanel3D>();
            panel.Open();
            return panel.GetComponent<UIDocument>().rootVisualElement;
        }

        private static void Choose(VisualElement root, string name)
        {
            var button = root.Q<Button>(name);
            Assert.IsNotNull(button, name);
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        [UnityTest]
        public IEnumerator Catalyst_FallenMarkIsReleasedBeforeFiringWithoutSeekingAnotherEnemy()
        {
            Vector3 start = _knight.transform.position;
            CharacterActor3D target = PrepareSpellTarget(_knight.GetComponent<PlayerInput>(), start);
            AttackInfo bolt = EquipTestHeavy(4221);
            SendPad(new GamepadState { rightTrigger = 1f });
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _knight.GetComponent<PlayerCharacterInput3D>().MultiLockTargets);
            SendPad(default);
            yield return new WaitForFixedUpdate();
            AnticipatingInstance();
            float windup = bolt.GetMotion().preMotionDuration;
            _execution.Tick(windup - .01f);
            Vector3 fallen = start + new Vector3(3.5f, 0f, 2.5f);
            ExpeditionSavePoint3D.PlaceKnight(target, fallen, Quaternion.identity);
            GameManager.Data.GetResources(target.Actor.Hash).currentHp = 1;
            AttackMotionData motion = new AttackMotionData { motionValue = 10f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(_knight.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData damage = CombatDataHelper.BuildDamageData(_knight.ObjectHash, target.ObjectHash, motion, context.AttackStats);
            context.ApplyTo(ref damage, target.Actor);
            target.GetComponent<DamageReceiver>().ReceiveDamage3D(damage, start);
            Assert.IsFalse(target.IsAlive);
            target.transform.position = start + Vector3.right * 5f;
            CharacterActor3D other = CreateTarget(start + Vector3.right * 2f);
            _execution.Tick(.02f);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount, "発射前に死亡した印は無効");
            for (int tick = 0; tick < 7; tick++) { GameManager.Projectiles3D.SimulationTick(.02f); }
            CharacterActor3D crossing = CreateTarget(fallen);
            for (int tick = 0; tick < 45 && GameManager.Projectiles3D.ActiveCount > 0; tick++)
            {
                GameManager.Projectiles3D.SimulationTick(.02f);
            }
            Assert.AreEqual(100, Hp(other));
            Assert.AreEqual(100, Hp(crossing));
        }

        // 旧魔法の追尾弾などの単体検証用。専用の編成を作り、製品の武器アセットには書き込まない。
        private EquipmentDefinition _testGear;

        private AttackInfo EquipTestHeavy(int id)
        {
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            PlayerCombatLoadout3D.WeaponOption weapon = _loadout.FindWeapon(k_CatalystSword);
            _testGear = Object.Instantiate(weapon.Equipment);
            WeaponActions moves = _testGear.ResolveWeaponActions(null);
            moves.heavy = _loadout.FindSpell(id).Attack;
            typeof(EquipmentDefinition).GetField("_weaponActions", fields).SetValue(_testGear, moves);
            typeof(PlayerCombatLoadout3D.WeaponOption).GetField("equipment", fields).SetValue(weapon, _testGear);
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CatalystSword));
            return moves.heavy;
        }

        private void SendPad(GamepadState state)
        {
            InputSystem.QueueStateEvent(_pad, state);
            InputSystem.Update();
        }
    }
}
#endif
