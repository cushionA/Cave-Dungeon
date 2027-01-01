using System.Collections;
using System.Collections.Generic;
using System.IO;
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
    public sealed partial class PlayerCombatLoadout3DPlayTests
    {
        private const int k_ActorLayer = 8;
        private const int k_MagicCost = 12;
        private const float k_CastWindup = 0.2f;
        private readonly List<ScriptableObject> _assets = new List<ScriptableObject>();
        private Scene _previousScene;
        private Scene _room;
        private InputActionAsset _actions;
        private Gamepad _pad;
        private PlayerInput _playerInput;
        private CharacterActor3D _knight;
        private InputSettings.EditorInputBehaviorInPlayMode _previousEditorInputBehavior;
        private InputSettings.BackgroundBehavior _previousBackgroundBehavior;
        private bool _previousRunInBackground;
        private bool _restoreInputSettings;
        private string _savePath;

        [UnitySetUp]
        public IEnumerator CreateRoom()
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
            InputSettings settings = InputSystem.settings;
            _previousEditorInputBehavior = settings.editorInputBehaviorInPlayMode;
            _previousBackgroundBehavior = settings.backgroundBehavior;
            _previousRunInBackground = Application.runInBackground;
            _restoreInputSettings = true;
            Application.runInBackground = true;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            _actions = InputActionAsset.FromJson(shippedActions);
            _pad = InputSystem.AddDevice<Gamepad>();

            _previousScene = SceneManager.GetActiveScene();
            _room = SceneManager.CreateScene(nameof(PlayerCombatLoadout3DPlayTests),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_room);
            CreateWorld();

            GameObject floor = new GameObject("Floor");
            floor.transform.position = Vector3.down * 0.5f;
            floor.AddComponent<BoxCollider>().size = new Vector3(20f, 1f, 20f);

            CreateKnight();
            yield return new WaitForFixedUpdate();
            yield return null;
        }

        private static void CreateWorld()
        {
            GameObject world = new GameObject("Loadout test world");
            world.SetActive(false);
            world.AddComponent<ProjectileManager3D>();
            world.AddComponent<GameManager>();
            world.SetActive(true);
            GameManager.Instance.enabled = false;
        }

        private PlayerCombatLoadout3D CreateKnight(PlayerCombatLoadout3D.WeaponOption[] weapons = null,
            PlayerCombatLoadout3D.CoreOption[] cores = null, PlayerCombatLoadout3D.SpellOption[] spells = null,
            PlayerCombatLoadout3D.ShieldOption[] shields = null)
        {
            if (_knight != null)
            {
                _knight.gameObject.SetActive(false);
                Object.Destroy(_knight.gameObject);
            }
            _knight = CreateActor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            PlayerCombatLoadout3D loadout = null;
            if (weapons != null || cores != null || spells != null || shields != null)
            {
                loadout = _knight.gameObject.AddComponent<PlayerCombatLoadout3D>();
                if (weapons != null) { SetField(loadout, "weapons", weapons); }
                if (cores != null) { SetField(loadout, "cores", cores); }
                if (spells != null) { SetField(loadout, "spells", spells); }
                if (shields != null) { SetField(loadout, "shields", shields); }
            }
            _playerInput = _knight.gameObject.AddComponent<PlayerInput>();
            _playerInput.actions = _actions;
            _playerInput.defaultActionMap = "Player";
            _playerInput.neverAutoSwitchControlSchemes = true;
            PlayerCharacterInput3D adapter = _knight.gameObject.AddComponent<PlayerCharacterInput3D>();
            SetField(adapter, "attack3D", CreateProjectile("Ranged weapon", AttackCategory.Ranged));
            SetField(adapter, "fixedWeapon3D", CreateCatalyst());
            SetField(adapter, "skill3D", CreateProjectile("Magic skill", AttackCategory.Magic, k_MagicCost, k_CastWindup));
            _knight.gameObject.SetActive(true);
            _playerInput.SwitchCurrentControlScheme("Gamepad", _pad);
            return loadout;
        }

        [UnityTearDown]
        public IEnumerator UnloadRoom()
        {
            if (_room.isLoaded)
            {
                SceneManager.SetActiveScene(_previousScene);
                yield return SceneManager.UnloadSceneAsync(_room);
            }
            TestSceneHelper.Cleanup();
            if (_actions != null) { Object.Destroy(_actions); }
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            if (_savePath != null && Directory.Exists(_savePath)) { Directory.Delete(_savePath, true); }
            _savePath = null;
            yield return null;
            if (_pad?.added == true) { InputSystem.RemoveDevice(_pad); }
            if (_restoreInputSettings)
            {
                InputSettings settings = InputSystem.settings;
                settings.editorInputBehaviorInPlayMode = _previousEditorInputBehavior;
                settings.backgroundBehavior = _previousBackgroundBehavior;
                Application.runInBackground = _previousRunInBackground;
                _restoreInputSettings = false;
            }
            _pad = null;
        }

        [UnityTest]
        public IEnumerator RangedAttack_WhenWeaponAndCoreAreReplaced_UsesNewStatsOnlyForTheNextShot()
        {
            CharacterActor3D first = CreateTarget("First target", Vector3.forward * 5f);
            CharacterActor3D second = CreateTarget("Second target", new Vector3(4f, 0f, 5f));
            yield return null;
            int owner = _knight.Actor.Hash;
            EquipmentStore equipment = GameManager.Equipment;
            EquipmentDefinition firstWeapon = CreateGear(EquipSlot.Weapon, 6);
            EquipmentDefinition firstCore = CreateGear(EquipSlot.Core, 4, AbilityFlag.DoubleJump);
            EquipmentDefinition nextWeapon = CreateGear(EquipSlot.Weapon, 20);
            EquipmentDefinition nextCore = CreateGear(EquipSlot.Core, 10, AbilityFlag.AirDash);
            Assert.IsNull(equipment.Equip(owner, firstWeapon));
            Assert.IsNull(equipment.Equip(owner, firstCore));
            Assert.AreEqual(20, GameManager.Data.GetCombatStats(owner).attack.slash);
            Assert.AreEqual(AbilityFlag.DoubleJump, GameManager.Data.GetFlags(owner).AbilityFlags);

            Tap(GamepadButton.RightShoulder);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(100, Hp(first));

            Assert.AreSame(firstWeapon, equipment.Equip(owner, nextWeapon));
            Assert.AreSame(firstCore, equipment.Equip(owner, nextCore));
            Assert.AreSame(nextWeapon, equipment.GetHolder(owner).Weapon);
            Assert.AreSame(nextCore, equipment.GetHolder(owner).Core);
            Assert.AreEqual(40, GameManager.Data.GetCombatStats(owner).attack.slash);
            Assert.AreEqual(AbilityFlag.AirDash, GameManager.Data.GetFlags(owner).AbilityFlags);

            Fly();
            Assert.AreEqual(80, Hp(first));
            Assert.AreEqual(100, Hp(second));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            GameManager.Actions.Execution.Tick(0.5f);

            first.transform.position += Vector3.left * 4f;
            second.transform.position = Vector3.forward * 5f;
            Tap(GamepadButton.RightShoulder);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Fly();
            Assert.AreEqual(60, Hp(second));
            Assert.AreEqual(80, Hp(first));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator MagicSkill_WhenInputAndManaRemainValid_CastsOnceAndDoesNotCrossActorGenerations()
        {
            CharacterActor3D target = CreateTarget("Magic target", Vector3.forward * 5f);
            yield return null;
            ActionExecutionSystem execution = GameManager.Actions.Execution;

            SetMp(k_MagicCost);
            SetButton(GamepadButton.RightTrigger, true);
            _playerInput.SwitchCurrentActionMap("UI");
            SetButton(GamepadButton.RightTrigger, false);
            _playerInput.SwitchCurrentActionMap("Player");
            yield return new WaitForFixedUpdate();
            AssertNoCast(execution, k_MagicCost);

            ActorRef oldOwner = _knight.Actor;
            Tap(GamepadButton.RightTrigger);
            _knight.enabled = false;
            _knight.enabled = true;
            Assert.AreNotEqual(oldOwner, _knight.Actor);
            SetMp(k_MagicCost);
            yield return new WaitForFixedUpdate();
            AssertNoCast(execution, k_MagicCost);

            SetMp(k_MagicCost - 1);
            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            AssertNoCast(execution, k_MagicCost - 1);

            SetMp(k_MagicCost);
            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0f, Mp());
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution accepted));
            Assert.AreEqual(_knight.Actor, accepted.ownerRef);
            Assert.AreEqual(AnimationPhase.Anticipation, accepted.phase);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(100, Hp(target));

            execution.Tick(k_CastWindup);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Fly();
            Assert.AreEqual(90, Hp(target));
            Assert.AreEqual(0f, Mp());
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            AssertNoCast(execution, 0);
        }

        [UnityTest]
        public IEnumerator LoadoutAttack_AfterEquippingOwnedWeaponAndCore_UsesTheSelectedAttackAndStats()
        {
            const int swordId = 1801, bowId = 1802, firstCoreId = 1803, nextCoreId = 1804;
            AttackInfo sword = CreateAttack("Sword", AttackCategory.Melee);
            sword.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee, localCenter = new Vector3(0f, 0.8f, 1.2f),
                halfExtents = new Vector3(1f, 0.8f, 1f), targetLayers = 1 << k_ActorLayer,
            };
            AttackInfo bow = CreateProjectile("Bow", AttackCategory.Ranged);
            EquipmentDefinition swordGear = CreateGear(EquipSlot.Weapon, 6);
            EquipmentDefinition bowGear = CreateGear(EquipSlot.Weapon, 20);
            EquipmentDefinition firstCore = CreateGear(EquipSlot.Core, 4, AbilityFlag.DoubleJump);
            EquipmentDefinition nextCore = CreateGear(EquipSlot.Core, 10, AbilityFlag.AirDash);
            PlayerCombatLoadout3D loadout = CreateKnight(
                weapons: new[] { Weapon(swordId, swordGear, sword), Weapon(bowId, bowGear, bow) },
                cores: new[] { Core(firstCoreId, firstCore), Core(nextCoreId, nextCore) });
            CharacterActor3D near = CreateTarget("Sword target", Vector3.forward * 1.7f);
            CharacterActor3D far = CreateTarget("Bow target", Vector3.forward * 5f);
            yield return new WaitForFixedUpdate();
            yield return null;

            Assert.IsFalse(loadout.TryEquipWeapon(bowId));
            Assert.IsFalse(loadout.TryEquipCore(nextCoreId));
            Assert.AreEqual(1, GameManager.Inventory.Add(swordId, ItemCategory.Weapon, 1, 1));
            Assert.AreEqual(1, GameManager.Inventory.Add(firstCoreId, ItemCategory.Core, 1, 1));
            Assert.IsTrue(loadout.TryEquipWeapon(swordId));
            Assert.IsTrue(loadout.TryEquipCore(firstCoreId));
            Assert.AreEqual(AbilityFlag.DoubleJump, GameManager.Data.GetFlags(_knight.Actor.Hash).AbilityFlags);
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);

            Tap(GamepadButton.RightShoulder);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(80, Hp(near));
            Assert.AreEqual(100, Hp(far));
            GameManager.Actions.Execution.Tick(0.5f);

            near.transform.position += Vector3.left * 4f;
            Assert.AreEqual(1, GameManager.Inventory.Add(bowId, ItemCategory.Weapon, 1, 1));
            Assert.AreEqual(1, GameManager.Inventory.Add(nextCoreId, ItemCategory.Core, 1, 1));
            Assert.IsTrue(loadout.TryEquipWeapon(bowId));
            Assert.IsTrue(loadout.TryEquipCore(nextCoreId));
            Assert.AreEqual(bowId, loadout.CurrentWeaponId);
            Assert.AreEqual(nextCoreId, loadout.CurrentCoreId);
            Assert.AreEqual(AbilityFlag.AirDash, GameManager.Data.GetFlags(_knight.Actor.Hash).AbilityFlags);
            Assert.AreSame(bowGear, GameManager.Equipment.GetHolder(_knight.Actor.Hash).Weapon);
            Assert.AreSame(nextCore, GameManager.Equipment.GetHolder(_knight.Actor.Hash).Core);

            Tap(GamepadButton.RightShoulder);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Fly();
            Assert.AreEqual(60, Hp(far));
            Assert.AreEqual(80, Hp(near));
        }

        [UnityTest]
        public IEnumerator WeaponSlot_DuringAcceptedWindup_LeavesTheCurrentWeaponUntilTheActionEnds()
        {
            const int firstId = 1811, secondId = 1812;
            AttackInfo first = CreateProjectile("First weapon", AttackCategory.Ranged, windup: 0.2f);
            first.movement = new ActionMovementProfile { speed = 1f, duration = 0.2f };
            AttackInfo second = CreateProjectile("Second weapon", AttackCategory.Ranged);
            PlayerCombatLoadout3D loadout = CreateKnight(weapons: new[]
            {
                Weapon(firstId, CreateGear(EquipSlot.Weapon, 1), first),
                Weapon(secondId, CreateGear(EquipSlot.Weapon, 2), second),
            });
            GameManager.Inventory.Add(firstId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(secondId, ItemCategory.Weapon, 1, 1);
            Assert.IsTrue(loadout.TryAssignWeapon(0, firstId));
            Assert.IsTrue(loadout.TryAssignWeapon(1, secondId));
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, first, out long attack));
            Assert.IsTrue(GameManager.Actions.TryBeginJump3D(_knight.Actor, out long jump));
            Assert.IsTrue(GameManager.Actions.Execution.GetPrimary(_knight.Actor.Hash, out ActionExecution primary));
            Assert.AreEqual(ActState.Jumping, primary.definition.actState);
            Assert.IsFalse(loadout.TrySelectWeaponSlot(1));
            Assert.IsFalse(loadout.TryAssignWeapon(1, firstId));
            Assert.IsFalse(loadout.TryClearWeaponSlot(0));
            Assert.AreEqual(firstId, loadout.CurrentWeaponId);
            Assert.AreEqual(secondId, loadout.GetWeaponId(1));
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(attack, out _));

            GameManager.Actions.Execution.Tick(1f);
            Assert.IsTrue(loadout.TrySelectWeaponSlot(1));
            Assert.AreSame(second, loadout.ResolveWeaponAttack());
            GameManager.Actions.EndJump3D(_knight.Actor, jump);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Shield_WithNoRegisteredOwnerOnFirstUpdate_HidesTheAuthoredVisual()
        {
            var shield = new PlayerCombatLoadout3D.ShieldOption();
            SetField(shield, "itemId", 1841);
            SetField(shield, "equipment", CreateGear(EquipSlot.Shield, 0));
            CreateKnight(shields: new[] { shield });
            _knight.enabled = false;
            Assert.IsFalse(_knight.Actor.IsValid);

            GameObject visual = new GameObject("Initially visible shield");
            visual.transform.SetParent(_knight.transform, false);
            SetField(shield, "visual", visual);
            Assert.IsTrue(visual.activeSelf);
            yield return null;

            Assert.IsFalse(visual.activeSelf);
        }

        [UnityTest]
        public IEnumerator Shield_WhenGuardingAFrontMeleeHit_ReducesHealthAndStaminaLoss()
        {
            const int shieldId = 1841;
            EquipmentDefinition shield = CreateGear(EquipSlot.Shield, 0);
            SetField(shield, "_statModifiers", new EquipmentStatModifiers
            {
                overridesGuard = true,
                guardStats = new GuardStats { guardDirection = GuardDirection.Front, slashCut = 0.5f, guardStrength = 15f },
            });
            PlayerCombatLoadout3D.ShieldOption option = new();
            SetField(option, "itemId", shieldId);
            SetField(option, "equipment", shield);
            PlayerCombatLoadout3D loadout = CreateKnight(shields: new[] { option });
            Assert.AreEqual(1, GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1));
            CharacterActor3D attacker = CreateTarget("Front attacker", Vector3.forward * 1.2f);
            AttackInfo slash = CreateAttack("Guarded slash", AttackCategory.Melee);
            slash.feature = AttackFeature.JustGuardImmune;
            slash.guardDamage = 20f;
            slash.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee, localCenter = new Vector3(0f, 0.8f, 1.2f),
                halfExtents = new Vector3(0.5f, 0.8f, 0.5f), targetLayers = 1 << k_ActorLayer,
            };
            yield return new WaitForFixedUpdate();
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);

            int owner = _knight.Actor.Hash;
            GameActionRuntime actions = GameManager.Actions;
            (int hp, float stamina) unshielded = GuardAndMeasure();
            Assert.That(unshielded.hp, Is.Positive);
            Assert.That(unshielded.stamina, Is.EqualTo(20f));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            (int hp, float stamina) shielded = GuardAndMeasure();
            Assert.That(shielded.hp, Is.EqualTo(unshielded.hp / 2));
            Assert.That(shielded.stamina, Is.EqualTo(5f));

            (int hp, float stamina) GuardAndMeasure()
            {
                int hp = Hp(_knight);
                float stamina = GameManager.Data.GetVitals(owner).currentStamina;
                Assert.IsTrue(actions.TrySetGuarding(owner, true, out _));
                Assert.IsTrue(actions.Execute3D(attacker, slash, _knight.Actor, out _));
                actions.Execution.Tick(0.5f);
                Assert.IsTrue(actions.TrySetGuarding(owner, false, out _));
                return (hp - Hp(_knight), stamina - GameManager.Data.GetVitals(owner).currentStamina);
            }
        }

        [UnityTest]
        public IEnumerator CoreMatch_OverridesOnlySelectedMovesAndShieldMayPassThroughWeaponTechnique()
        {
            const int weaponId = 1860, otherId = 1861, coreId = 1862, plainId = 1863, shieldId = 1864;
            AttackInfo normal = CreateProjectile("Normal", AttackCategory.Ranged);
            AttackInfo alt = CreateProjectile("Alternate motion", AttackCategory.Ranged);
            alt.staminaCost = 13f;
            AttackInfo special = CreateProjectile("Core technique", AttackCategory.Ranged);
            AttackInfo heavy = CreateProjectile("Heavy", AttackCategory.Ranged);
            EquipmentDefinition gear = CreateGear(EquipSlot.Weapon, 2);
            EquipmentDefinition core = CreateGear(EquipSlot.Core, 3);
            EquipmentDefinition shield = CreateGear(EquipSlot.Shield, 1);
            SetField(gear, "_weaponActions", new WeaponActions { heavy = heavy });
            SetField(gear, "_coreActions", new[] { new CoreWeaponActions { core = core,
                actions = new WeaponActions { lightCombo = new[] { alt }, technique = special } } });
            SetField(shield, "_preferWeaponTechnique", true);
            var option = new PlayerCombatLoadout3D.ShieldOption();
            AttackInfo unused = CreateProjectile("Unused shield art", AttackCategory.Ranged);
            unused.equipmentSource = AttackEquipmentSource.Shield;
            SetField(option, "technique", unused);
            SetField(option, "itemId", shieldId);
            SetField(option, "equipment", shield);
            PlayerCombatLoadout3D loadout = CreateKnight(
                weapons: new[] { Weapon(weaponId, gear, normal), Weapon(otherId, CreateGear(EquipSlot.Weapon, 2), normal) },
                cores: new[] { Core(coreId, core), Core(plainId, CreateGear(EquipSlot.Core, 2)) },
                shields: new[] { option });
            yield return new WaitForFixedUpdate();
            GameManager.Inventory.Add(weaponId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(otherId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(coreId, ItemCategory.Core, 1, 1);
            GameManager.Inventory.Add(plainId, ItemCategory.Core, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryEquipWeapon(weaponId));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            Assert.IsTrue(loadout.TryEquipCore(plainId));
            Assert.AreSame(normal, loadout.ResolveWeaponAttack());
            Assert.IsNull(loadout.ResolveTechnique(_knight.Actor));
            Assert.IsTrue(loadout.TryEquipCore(coreId));
            Assert.AreSame(alt, loadout.ResolveWeaponAttack());
            Assert.AreSame(heavy, loadout.ResolveWeaponActions().heavy);
            Assert.AreSame(special, loadout.ResolveTechnique(_knight.Actor));
            StringAssert.Contains("消費スタミナ 13", ExpeditionEquipmentDescription.FromLoadout(loadout, ItemCategory.Weapon, weaponId));
            string detail = ExpeditionEquipmentDescription.FromLoadout(loadout, ItemCategory.Shield, shieldId);
            StringAssert.Contains("武器技を優先", detail);
            StringAssert.DoesNotContain("盾技", detail);
            Assert.IsTrue(loadout.TryEquipWeapon(otherId));
            Assert.AreSame(normal, loadout.ResolveWeaponAttack());
            Assert.IsNull(loadout.ResolveTechnique(_knight.Actor));
            Assert.IsTrue(loadout.TryEquipWeapon(weaponId));
            Assert.IsTrue(loadout.TryEquipCore(plainId));
            Assert.AreSame(normal, loadout.ResolveWeaponAttack());
            Assert.IsNull(loadout.ResolveTechnique(_knight.Actor));
        }

        [UnityTest]
        public IEnumerator CoreMatch_BeforeFixedUpdate_DiscardsOldMotionAndRestoresSavedPair()
        {
            const int weapon = 1891, other = 1892, plain = 1893, paired = 1894;
            var sword = CreateGear(EquipSlot.Weapon, 2);
            var matched = CreateGear(EquipSlot.Core, 3);
            AttackInfo normal = CreateProjectile("通常", AttackCategory.Ranged, windup: 0.1f);
            AttackInfo changed = CreateProjectile("コア専用動作", AttackCategory.Ranged, windup: 0.3f);
            SetField(sword, "_coreActions", new[] { new CoreWeaponActions { core = matched,
                actions = new WeaponActions { lightCombo = new[] { changed } } } });
            var loadout = CreateKnight(
                weapons: new[] { Weapon(weapon, sword, normal), Weapon(other, CreateGear(EquipSlot.Weapon, 2), normal) },
                cores: new[] { Core(plain, CreateGear(EquipSlot.Core, 3)), Core(paired, matched) });
            foreach (int id in new[] { weapon, other }) { GameManager.Inventory.Add(id, ItemCategory.Weapon, 1, 1); }
            foreach (int id in new[] { plain, paired }) { GameManager.Inventory.Add(id, ItemCategory.Core, 1, 1); }
            Assert.IsTrue(loadout.TryEquipWeapon(weapon));
            Assert.IsTrue(loadout.TryEquipCore(plain));
            var target = CreateTarget("Target", Vector3.forward * 5f);
            yield return new WaitForFixedUpdate();
            var execution = GameManager.Actions.Execution;
            int owner = _knight.Actor.Hash;
            Tap(GamepadButton.RightShoulder);
            Assert.IsTrue(loadout.TryEquipCore(paired));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(execution.GetPrimary(owner, out _), "差し替え前の入力に新しい装備を混ぜない");

            Assert.IsNotNull(GameManager.Saves.Save(0));
            yield return CheckAttack(0.3f);
            Assert.IsTrue(loadout.TryEquipWeapon(other));
            yield return CheckAttack(0.1f);
            Assert.IsTrue(loadout.TryEquipWeapon(weapon));
            Assert.IsTrue(loadout.TryEquipCore(plain));
            yield return CheckAttack(0.1f);
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.AreEqual(paired, loadout.CurrentCoreId);
            Assert.AreEqual(weapon, loadout.CurrentWeaponId);
            Assert.IsTrue(loadout.OwnsWeapon(other));
            yield return CheckAttack(0.3f);

            IEnumerator CheckAttack(float windup)
            {
                int before = Hp(target);
                Tap(GamepadButton.RightShoulder);
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(execution.GetPrimary(owner, out ActionExecution current));
                Assert.AreEqual(windup, current.definition.anticipationDuration, 0.001f);
                execution.Tick(windup - 0.01f);
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                execution.Tick(0.02f);
                Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
                Fly();
                Assert.AreEqual(15, before - Hp(target));
                execution.Tick(0.5f);
            }
        }

        [UnityTest]
        public IEnumerator CoreTechnique_AddedByCore_ChoosesLightOrHeavyAfterTheTechnique()
        {
            const int weapon = 1895, coreId = 1896, shieldId = 1897;
            var gear = CreateGear(EquipSlot.Weapon, 0);
            var core = CreateGear(EquipSlot.Core, 0);
            EquipmentDefinition shield = CreateGear(EquipSlot.Shield, 35); // 剣技と弱・強の両派生から除外する。
            SetField(shield, "_preferWeaponTechnique", true);
            var option = new PlayerCombatLoadout3D.ShieldOption();
            SetField(option, "itemId", shieldId);
            SetField(option, "equipment", shield);
            var first = CreateProjectile("固有技", AttackCategory.Ranged, 2, 0.05f);
            var light = CreateProjectile("追撃", AttackCategory.Ranged, 3);
            var heavy = CreateAttack("強襲", AttackCategory.Melee);
            heavy.mpCost = 4;
            heavy.movement = new ActionMovementProfile { speed = 2f, duration = 0.15f };
            heavy.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee, localCenter = new Vector3(0f, 0.8f, 1.2f),
                halfExtents = new Vector3(1f, 0.8f, 1f), targetLayers = 1 << k_ActorLayer,
            };
            heavy.damageMultiplier = 2f;
            first.transitions = new[]
            {
                new ActionTransitionDefinition { trigger = ActionSignalKind.LightAttackInput, next = light, onCompletion = true },
                new ActionTransitionDefinition { trigger = ActionSignalKind.HeavyAttackInput, next = heavy, onCompletion = true },
            };
            SetField(gear, "_coreActions", new[] { new CoreWeaponActions { core = core,
                actions = new WeaponActions { technique = first } } });
            var loadout = CreateKnight(weapons: new[] { Weapon(weapon, gear, light) },
                cores: new[] { Core(coreId, core) }, shields: new[] { option });
            GameManager.Inventory.Add(weapon, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(coreId, ItemCategory.Core, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryEquipWeapon(weapon));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            Assert.IsNull(loadout.ResolveTechnique(_knight.Actor));
            Assert.IsTrue(loadout.TryEquipCore(coreId));
            string detail = ExpeditionEquipmentDescription.DescribeTechnique(loadout.ResolveTechnique(_knight.Actor));
            StringAssert.Contains("弱派生 追撃", detail);
            StringAssert.Contains("強派生 強襲", detail);
            var target = CreateTarget("Target", Vector3.forward * 1.7f);
            yield return new WaitForFixedUpdate();
            var execution = GameManager.Actions.Execution;
            foreach (bool strong in new[] { false, true })
            {
                float mana = Mp();
                int hp = Hp(target);
                yield return BeginTechnique();
                execution.Tick(0.1f);
                Fly();
                Assert.AreEqual(hp - 10, Hp(target));
                Assert.AreEqual(mana - 2, Mp());
                if (strong)
                {
                    InputSystem.QueueStateEvent(_pad, new GamepadState { rightTrigger = 1f });
                    InputSystem.Update();
                    SetButton(GamepadButton.RightShoulder, false);
                    Tap(GamepadButton.RightShoulder); // 後から先頭の弱派生を選んでも、確定した強派生を奪わない。
                }
                else { Tap(GamepadButton.RightShoulder); }
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(mana - 2, Mp());
                execution.Tick(0.25f);
                Assert.AreEqual(ActState.Flinch, GameManager.Data.GetFlags(target.Actor.Hash).ActState);
                if (strong)
                {
                    Tap(GamepadButton.RightShoulder);
                    yield return new WaitForFixedUpdate();
                    Assert.AreEqual(mana - 2, Mp(), "完了した固有技の派生待ちに通常攻撃を割り込ませない");
                }
                execution.Tick(Time.fixedDeltaTime);
                Assert.AreEqual(mana - (strong ? 6 : 5), Mp());
                Assert.AreEqual(strong ? 0 : 1, GameManager.Projectiles3D.ActiveCount);
                Assert.AreEqual(strong, GameManager.Actions.TryGetForwardAttackMotion3D(_knight.Actor, 0.02f, out Vector3 velocity));
                if (strong) { Assert.AreEqual(2f, velocity.z, 0.001f); }
                int followUpDamage = Mathf.FloorToInt((strong ? 20 : 10) * SituationalBonusConfig.Default.staggerHitMultiplier);
                Fly();
                Assert.AreEqual(hp - 10 - followUpDamage, Hp(target));
                if (strong)
                {
                    float origin = _knight.transform.position.z;
                    int steps = Mathf.CeilToInt(heavy.movement.duration / Time.fixedDeltaTime);
                    for (int i = 0; i < steps; i++)
                    {
                        yield return new WaitForFixedUpdate();
                        if (i == 0) { Assert.AreEqual(2f * Time.fixedDeltaTime, _knight.transform.position.z - origin, 0.001f); }
                        execution.Tick(Time.fixedDeltaTime);
                    }
                    Assert.AreEqual(0.3f, _knight.transform.position.z - origin, 0.001f);
                }
                execution.Tick(0.5f);
            }
        }

        [UnityTest]
        public IEnumerator CoreTechnique_SwitchingShieldWithSharedStats_DropsPreviousShieldFollowUp()
        {
            const int first = 1921, blank = 1922;
            var shared = CreateGear(EquipSlot.Shield, 0);
            var art = CreateProjectile("盾技", AttackCategory.Ranged, 3);
            var follow = CreateProjectile("盾追撃", AttackCategory.Ranged, 4);
            art.equipmentSource = follow.equipmentSource = AttackEquipmentSource.Shield;
            art.transitions = new[] { new ActionTransitionDefinition
                { trigger = ActionSignalKind.LightAttackInput, next = follow, onCompletion = true } };
            var loadout = CreateKnight(shields: new[] { Shield(first, art), Shield(blank, null) });
            GameManager.Inventory.Add(first, ItemCategory.Shield, 1, 1);
            GameManager.Inventory.Add(blank, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryEquipShield(first));
            var execution = GameManager.Actions.Execution;
            float mp = Mp();
            yield return BeginTechnique();
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution started));
            Assert.AreEqual(mp - 3, Mp());
            Tap(GamepadButton.RightShoulder);
            execution.Tick(0.3f);
            Assert.IsTrue(execution.HasPendingFrom(started.instanceId));
            Assert.IsTrue(loadout.TryEquipShield(blank));
            StringAssert.Contains("なし", ExpeditionEquipmentDescription.DescribeTechnique(loadout.ResolveTechnique(_knight.Actor)));
            execution.Tick(0.01f);
            Assert.AreEqual(mp - 3, Mp());
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);

            PlayerCombatLoadout3D.ShieldOption Shield(int id, AttackInfo technique)
            {
                var option = new PlayerCombatLoadout3D.ShieldOption();
                SetField(option, "itemId", id);
                SetField(option, "equipment", shared);
                SetField(option, "technique", technique);
                return option;
            }
        }

        [UnityTest]
        public IEnumerator CoreTechnique_ReplacementAndPriority_KeepActiveArtButDropStaleFollowUp()
        {
            const int swordId = 1901, otherId = 1902, plainId = 1903, pairId = 1904, passId = 1905, blankId = 1906;
            var sword = CreateGear(EquipSlot.Weapon, 0);
            var pair = CreateGear(EquipSlot.Core, 0);
            var normal = CreateProjectile("剣技", AttackCategory.Ranged, 3);
            var special = CreateProjectile("専用技", AttackCategory.Ranged, 4, 0.1f);
            special.damageMultiplier = 2f;
            special.transitions = new[] { new ActionTransitionDefinition
                { trigger = ActionSignalKind.LightAttackInput, next = normal, onCompletion = true, detached = true } };
            SetField(sword, "_weaponActions", new WeaponActions { technique = normal });
            SetField(sword, "_coreActions", new[] { new CoreWeaponActions { core = pair,
                actions = new WeaponActions { technique = special } } });
            var loadout = CreateKnight(
                weapons: new[] { Weapon(swordId, sword, normal), Weapon(otherId, CreateGear(EquipSlot.Weapon, 0), normal) },
                cores: new[] { Core(plainId, CreateGear(EquipSlot.Core, 0)), Core(pairId, pair) },
                shields: new[] { Shield(passId, true), Shield(blankId, false) });
            foreach (int id in new[] { swordId, otherId }) { GameManager.Inventory.Add(id, ItemCategory.Weapon, 1, 1); }
            foreach (int id in new[] { plainId, pairId }) { GameManager.Inventory.Add(id, ItemCategory.Core, 1, 1); }
            foreach (int id in new[] { passId, blankId }) { GameManager.Inventory.Add(id, ItemCategory.Shield, 1, 1); }
            Assert.IsTrue(loadout.TryAssignWeapon(0, swordId));
            Assert.IsTrue(loadout.TryAssignWeapon(1, otherId));
            Assert.IsTrue(loadout.TryEquipShield(passId));
            var target = CreateTarget("Target", Vector3.forward * 5f);
            var execution = GameManager.Actions.Execution;
            yield return new WaitForFixedUpdate();
            foreach (bool afterCompletion in new[] { false, true })
            {
                Assert.IsTrue(loadout.TryEquipCore(pairId));
                float before = Mp();
                int hp = Hp(target);
                yield return BeginTechnique();
                Assert.AreEqual(before - 4, Mp());
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                Assert.IsFalse(loadout.TrySelectWeaponSlot(1));
                Assert.IsFalse(loadout.TrySwitchGrip(_knight.Actor));
                Assert.IsFalse(loadout.TryEquipShield(blankId));
                Assert.AreSame(special, loadout.ResolveTechnique(_knight.Actor));
                execution.Tick(0.12f);
                Tap(GamepadButton.RightShoulder);
                if (afterCompletion) { execution.Tick(0.3f); }
                Assert.IsTrue(loadout.TryEquipCore(plainId));
                Assert.AreSame(normal, loadout.ResolveTechnique(_knight.Actor));
                execution.Tick(0.3f);
                execution.Tick(0.01f);
                Fly();
                Assert.AreEqual(hp - 20, Hp(target));
                Assert.AreEqual(before - 4, Mp());
                execution.Tick(0.5f);
            }
            float mana = Mp();
            yield return BeginTechnique();
            Assert.AreEqual(mana - 3, Mp());
            Fly();
            Assert.AreEqual(50, Hp(target));
            execution.Tick(0.5f);
            Assert.IsTrue(loadout.TryEquipShield(blankId));
            Assert.IsNull(loadout.ResolveTechnique(_knight.Actor));
            yield return BeginTechnique();
            Assert.IsTrue(loadout.TryEquipShield(passId));
            Assert.IsTrue(loadout.TrySelectWeaponSlot(1));
            Assert.IsNull(loadout.ResolveTechnique(_knight.Actor));
            yield return BeginTechnique();
            Assert.AreEqual(mana - 3, Mp());
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);

            PlayerCombatLoadout3D.ShieldOption Shield(int id, bool preferWeapon)
            {
                var gear = CreateGear(EquipSlot.Shield, 0);
                SetField(gear, "_preferWeaponTechnique", preferWeapon);
                var option = new PlayerCombatLoadout3D.ShieldOption();
                SetField(option, "itemId", id);
                SetField(option, "equipment", gear);
                return option;
            }
        }

        [UnityTest]
        public IEnumerator WeaponSkillInput_ExchangingWeaponsAndShields_UsesOnlyTheDisplayedArt()
        {
            const int sword = 1911, axe = 1912, small = 1913, large = 1914;
            var quick = CreateProjectile("剣技", AttackCategory.Ranged, 2);
            var charged = CreateProjectile("斧技", AttackCategory.Ranged, 4, 0.1f);
            var bash = CreateProjectile("小盾技", AttackCategory.Ranged, 3);
            var slam = CreateProjectile("大盾技", AttackCategory.Ranged, 5, 0.2f);
            foreach (AttackInfo art in new[] { charged, slam })
            {
                art.chargeTimeMin = 0.2f;
                art.chargeTimeMax = 0.5f;
                art.chargeDamageMultiplier = 2f;
            }
            var loadout = CreateKnight(weapons: new[] { Armed(sword, quick), Armed(axe, charged) },
                shields: new[] { Shield(small, bash), Shield(large, slam) });
            foreach (int id in new[] { sword, axe }) { GameManager.Inventory.Add(id, ItemCategory.Weapon, 1, 1); }
            foreach (int id in new[] { small, large }) { GameManager.Inventory.Add(id, ItemCategory.Shield, 1, 1); }
            Assert.IsTrue(loadout.TryAssignWeapon(0, sword));
            Assert.IsTrue(loadout.TryAssignWeapon(1, axe));
            var target = CreateTarget("Target", Vector3.forward * 5f);
            yield return new WaitForFixedUpdate();
            yield return Verify(quick, 10);
            Assert.IsTrue(loadout.TrySelectWeaponSlot(1));
            yield return Verify(charged, 20);
            Assert.IsTrue(loadout.TryEquipShield(small));
            yield return Verify(bash, 10);
            Assert.IsTrue(loadout.TryEquipShield(large));
            yield return Verify(slam, 20);

            IEnumerator Verify(AttackInfo expected, int damage)
            {
                bool charge = expected.chargeTimeMin > 0f;
                string detail = ExpeditionEquipmentDescription.DescribeTechnique(loadout.ResolveTechnique(_knight.Actor));
                StringAssert.Contains(expected.attackName, detail);
                StringAssert.Contains($"消費MP {expected.mpCost}", detail);
                Assert.AreEqual(charge, detail.Contains("溜め可"));
                float mana = Mp();
                int hp = Hp(target);
                var execution = GameManager.Actions.Execution;
                yield return BeginTechnique(keepHeld: true);
                Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution started));
                Assert.AreEqual(expected.motion.info.preMotionDuration, started.definition.anticipationDuration);
                Assert.AreEqual(charge, started.holdForCharge);
                if (charge)
                {
                    execution.Tick(started.definition.anticipationDuration + expected.chargeTimeMax - 0.01f);
                    Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                    execution.Tick(0.01f);
                    Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
                }
                SetButton(GamepadButton.LeftTrigger, false);
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(mana - expected.mpCost, Mp());
                Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
                Fly();
                Assert.AreEqual(hp - damage, Hp(target));
                execution.Tick(0.5f);
            }

            PlayerCombatLoadout3D.WeaponOption Armed(int id, AttackInfo art)
            {
                var gear = CreateGear(EquipSlot.Weapon, 0);
                SetField(gear, "_weaponActions", new WeaponActions { technique = art });
                return Weapon(id, gear, quick);
            }

            PlayerCombatLoadout3D.ShieldOption Shield(int id, AttackInfo art)
            {
                art.equipmentSource = AttackEquipmentSource.Shield;
                var option = new PlayerCombatLoadout3D.ShieldOption();
                SetField(option, "itemId", id);
                SetField(option, "equipment", CreateGear(EquipSlot.Shield, 0));
                SetField(option, "technique", art);
                return option;
            }
        }

        private IEnumerator BeginTechnique(bool keepHeld = false)
        {
            yield return new WaitForFixedUpdate();
            SetButton(GamepadButton.LeftTrigger, true);
            yield return new WaitForFixedUpdate();
            if (!keepHeld) { SetButton(GamepadButton.LeftTrigger, false); }
        }

        private static readonly bool[] s_ReleaseGuardWithTrigger = { false, true };

        [UnityTest]
        public IEnumerator GuardLight_MultiLockCancelsWhenGuardIsReleasedBeforeAttack(
            [ValueSource(nameof(s_ReleaseGuardWithTrigger))] bool trigger)
        {
            const int weaponId = 1882, shieldId = 1883;
            var gear = CreateGear(EquipSlot.Weapon, 2);
            AttackInfo attack = CreateProjectile("Guarded shot", AttackCategory.Ranged);
            attack.multiLockRange = 9f;
            SetField(gear, "_weaponActions", new WeaponActions { guardAttack = attack });
            var shield = new PlayerCombatLoadout3D.ShieldOption();
            SetField(shield, "itemId", shieldId);
            SetField(shield, "equipment", CreateGear(EquipSlot.Shield, 1));
            var loadout = CreateKnight(weapons: new[] { Weapon(weaponId, gear, attack) }, shields: new[] { shield });
            GameManager.Inventory.Add(weaponId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryEquipWeapon(weaponId));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            Camera camera = new GameObject("Target camera").AddComponent<Camera>();
            camera.transform.position = new Vector3(0f, 0.8f, -10f);
            camera.pixelRect = new Rect(0f, 0f, 640f, 480f);
            _playerInput.camera = camera;
            var adapter = _knight.GetComponent<PlayerCharacterInput3D>();
            var target = CreateTarget("Lock target", Vector3.forward * 4f);
            GameManager.SampleCharacterSpatial();
            if (trigger)
            {
                InputAction guard = _playerInput.actions["Player/Guard"];
                _playerInput.actions["Player/WeaponSkill"].Disable();
                guard.ApplyBindingOverride(guard.GetBindingIndex(group: "Gamepad"), "<Gamepad>/leftTrigger");
            }
            SetButton(trigger ? GamepadButton.LeftTrigger : GamepadButton.LeftShoulder, true);
            yield return new WaitForFixedUpdate();
            GamepadState aiming = new GamepadState().WithButton(GamepadButton.RightShoulder);
            if (trigger) { aiming.leftTrigger = 1f; }
            else { aiming = aiming.WithButton(GamepadButton.LeftShoulder); }
            InputSystem.QueueStateEvent(_pad, aiming);
            InputSystem.Update();
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, adapter.MultiLockTargets);
            if (trigger)
            {
                aiming.leftTrigger = .3f;
                InputSystem.QueueStateEvent(_pad, aiming);
                InputSystem.Update();
                aiming.leftTrigger = 1f;
                InputSystem.QueueStateEvent(_pad, aiming);
                InputSystem.Update();
            }
            else { SetButton(GamepadButton.RightShoulder, true); }
            Assert.That(adapter.MultiLockTargets, Is.Empty);
            SetButton(GamepadButton.RightShoulder, false);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator WeaponSkillInput_ChargesOnlyWhenTheSelectedTechniqueSupportsIt()
        {
            const int weaponId = 1880, shieldId = 1881;
            var weapon = CreateGear(EquipSlot.Weapon, 8);
            var shield = CreateGear(EquipSlot.Shield, 4);
            AttackInfo plain = CreateProjectile("Weapon", AttackCategory.Ranged);
            AttackInfo art = CreateProjectile("Chargeable weapon art", AttackCategory.Ranged, 4, 0.1f);
            art.chargeTimeMin = 0.2f;
            art.chargeTimeMax = 0.5f;
            art.chargeDamageMultiplier = 2f;
            SetField(weapon, "_weaponActions", new WeaponActions { technique = art });
            AttackInfo bash = CreateProjectile("Quick shield art", AttackCategory.Ranged, 2);
            bash.equipmentSource = AttackEquipmentSource.Shield;
            var option = new PlayerCombatLoadout3D.ShieldOption();
            SetField(option, "itemId", shieldId);
            SetField(option, "equipment", shield);
            SetField(option, "technique", bash);
            var loadout = CreateKnight(weapons: new[] { Weapon(weaponId, weapon, plain) }, shields: new[] { option });
            GameManager.Inventory.Add(weaponId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryEquipWeapon(weaponId));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            Assert.IsTrue(loadout.TrySwitchGrip(_knight.Actor));
            int owner = _knight.Actor.Hash;
            float mana = Mp();
            var execution = GameManager.Actions.Execution;
            SetButton(GamepadButton.LeftShoulder, true);
            yield return new WaitForFixedUpdate();
            GuardAndSkill();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(execution.GetPrimary(owner, out ActionExecution started));
            Assert.IsTrue(started.holdForCharge);
            execution.Tick(0.59f);
            Assert.IsTrue(execution.TryGetInstance(started.instanceId, out ActionExecution charging));
            Assert.AreEqual(AnimationPhase.Charging, charging.phase);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(mana - 4, Mp());

            execution.Tick(0.01f);
            Assert.IsTrue(execution.TryGetInstance(started.instanceId, out ActionExecution released));
            Assert.AreEqual(2f, released.chargeMultiplier);
            SetButton(GamepadButton.LeftShoulder, true);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(mana - 4, Mp());
            SetButton(GamepadButton.LeftShoulder, false);
            execution.Tick(0.5f);
            Assert.IsTrue(loadout.TrySwitchGrip(_knight.Actor));
            SetButton(GamepadButton.LeftShoulder, true);
            yield return new WaitForFixedUpdate();
            GuardAndSkill();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(2, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(mana - 6, Mp());

            void GuardAndSkill()
            {
                var state = new GamepadState().WithButton(GamepadButton.LeftShoulder);
                state.leftTrigger = 1f;
                InputSystem.QueueStateEvent(_pad, state);
                InputSystem.Update();
            }
        }

        [UnityTest]
        public IEnumerator WeaponSkillInput_UsesSelectedShieldTechniqueAndKeepsRejectedGuard()
        {
            const int weaponId = 1850, shieldId = 1851, weakId = 1852, spellId = 1853;
            AttackInfo weapon = CreateProjectile("Weapon", AttackCategory.Ranged);
            AttackInfo spell = CreateProjectile("Spell", AttackCategory.Magic, 7);
            AttackInfo technique = CreateProjectile("Shield technique", AttackCategory.Ranged, 3);
            technique.equipmentSource = AttackEquipmentSource.Shield;
            technique.useEquipmentDamageSource = true;
            technique.baseDamage = new ElementalStatus { slash = 8 };
            technique.priority = 10;
            AttackInfo blocked = CreateProjectile("Lower-priority technique", AttackCategory.Ranged, 3);
            blocked.equipmentSource = AttackEquipmentSource.Shield;
            blocked.priority = 1;
            EquipmentDefinition shield = CreateGear(EquipSlot.Shield, 4);
            StatusEffectDefinition slow = ScriptableObject.CreateInstance<StatusEffectDefinition>();
            _assets.Add(slow);
            slow.effect = StatusEffectId.Slow;
            slow.modifier = 0.5f;
            SetField(shield, "_onHitStatusEffects", new[]
            {
                new StatusEffectApplication { definition = slow, mode = StatusEffectApplicationMode.Immediate },
            });
            PlayerCombatLoadout3D.ShieldOption option = Shield(shieldId, shield, technique);
            PlayerCombatLoadout3D.ShieldOption weak = Shield(weakId, CreateGear(EquipSlot.Shield, 0), blocked);
            const int catalystId = 1854;
            PlayerCombatLoadout3D loadout = CreateKnight(
                weapons: new[]
                {
                    Weapon(weaponId, CreateGear(EquipSlot.Weapon, 20), weapon),
                    Weapon(catalystId, CreateCatalyst(spell), weapon),
                },
                spells: new[] { Spell(spellId, spell) }, shields: new[] { option, weak });
            GameObject visual = new GameObject("Shield presentation");
            visual.transform.SetParent(_knight.transform, false);
            SetField(option, "visual", visual);
            GameManager.Inventory.Add(weaponId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            GameManager.Inventory.Add(weakId, ItemCategory.Shield, 1, 1);
            GameManager.Inventory.Add(spellId, ItemCategory.PlayerMagic, 1, 1);
            Assert.IsTrue(loadout.TryAssignWeapon(0, weaponId));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            Assert.IsTrue(loadout.TryAssignSpell(0, spellId));
            CharacterActor3D target = CreateTarget("Shield technique target", Vector3.forward * 5f);
            int owner = _knight.Actor.Hash;
            yield return new WaitForFixedUpdate();
            float mana = Mp();

            InputSystem.QueueStateEvent(_pad, new GamepadState { rightTrigger = 1f });
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            SendGuardAndSkill(guard: true, trigger: false);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            SendGuardAndSkill(guard: true, trigger: true);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(mana - 3, Mp());
            SendGuardAndSkill(guard: false, trigger: false);
            Fly();
            Assert.AreEqual(88, Hp(target), "Shield technique uses its authored 8 plus shield 4.");
            Assert.AreEqual(0.5f, GameManager.Data.GetStatusEffects(target.Actor.Hash).MoveSpeedMultiplier);
            GameManager.Actions.Execution.Tick(0.5f);

            Assert.IsTrue(loadout.TryEquipShield(weakId));
            SendGuardAndSkill(guard: true, trigger: false);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.Execution.GetPrimary(owner, out ActionExecution guard));
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            SendGuardAndSkill(guard: true, trigger: true);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(guard.instanceId, out _));
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            Assert.AreEqual(mana - 3, Mp());
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);

            SendGuardAndSkill(guard: false, trigger: false);
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            Tap(GamepadButton.North);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(visual.activeSelf);
            SendGuardAndSkill(guard: true, trigger: true);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            SendGuardAndSkill(guard: false, trigger: false);

            GameManager.Inventory.Add(catalystId, ItemCategory.Weapon, 1, 1);
            Assert.IsTrue(loadout.TryEquipWeapon(catalystId));
            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(mana - 10, Mp());
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);

            static PlayerCombatLoadout3D.ShieldOption Shield(int id, EquipmentDefinition gear, AttackInfo attack)
            {
                var item = new PlayerCombatLoadout3D.ShieldOption();
                SetField(item, "itemId", id);
                SetField(item, "equipment", gear);
                // 修正前でも実入力の結果を比較できるようにする。
                typeof(PlayerCombatLoadout3D.ShieldOption).GetField("technique", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.SetValue(item, attack);
                return item;
            }

            void SendGuardAndSkill(bool guard, bool trigger)
            {
                GamepadState state = new GamepadState().WithButton(GamepadButton.LeftShoulder, guard);
                state.leftTrigger = trigger ? 1f : 0f;
                InputSystem.QueueStateEvent(_pad, state);
                InputSystem.Update();
            }
        }

        [UnityTest]
        public IEnumerator TechniqueHand_PreferenceAloneSwitchesDamageButNotGuardAndEmptyLeftUsesBasis()
        {
            const int weaponId = 1907, shieldId = 1908, coreId = 1909;
            EquipmentDefinition sword = CreateGear(EquipSlot.Weapon, 20);
            EquipmentDefinition shield = CreateGear(EquipSlot.Shield, 4);
            AttackInfo slash = CreateProjectile("剣技", AttackCategory.Ranged);
            slash.equipmentSource = AttackEquipmentSource.None;
            AttackInfo bash = CreateProjectile("盾技", AttackCategory.Ranged);
            bash.equipmentSource = AttackEquipmentSource.Shield;
            bash.baseDamage = new ElementalStatus { slash = 8 };
            SetField(sword, "_weaponActions", new WeaponActions { technique = slash, guardAttack = slash });
            SetField(sword, "_statModifiers", new EquipmentStatModifiers
            {
                attackBonus = new ElementalStatus { slash = 20 }, overridesGuard = true,
                guardStats = new GuardStats { guardStrength = 3, slashCut = 0.25f },
            });
            SetField(shield, "_statModifiers", new EquipmentStatModifiers
            {
                attackBonus = new ElementalStatus { slash = 4 }, overridesGuard = true,
                guardStats = new GuardStats { guardStrength = 9, slashCut = 0.75f },
            });
            PlayerCombatLoadout3D.ShieldOption left = new();
            SetField(left, "itemId", shieldId);
            SetField(left, "equipment", shield);
            SetField(left, "technique", bash);
            PlayerCombatLoadout3D loadout = CreateKnight(new[] { Weapon(weaponId, sword, slash) },
                new[] { Core(coreId, CreateGear(EquipSlot.Core, 2)) }, shields: new[] { left });
            CharacterActor3D target = CreateTarget("Technique target", Vector3.forward * 5f);
            GameManager.Inventory.Add(weaponId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            GameManager.Inventory.Add(coreId, ItemCategory.Core, 1, 1);
            ActorRef owner = _knight.Actor;
            GuardStats basis = GameManager.Data.GetBaseStats(owner.Hash).combat.guardStats;
            Assert.IsTrue(loadout.TryEquipWeapon(weaponId));
            Assert.IsTrue(loadout.TryEquipCore(coreId));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            foreach (bool prefer in new[] { false, true })
            {
                SetField(shield, "_preferWeaponTechnique", prefer);
                Assert.AreSame(prefer ? slash : bash, loadout.ResolveTechnique(owner));
                Assert.AreSame(slash, loadout.ResolveGuardAttack());
                Assert.AreEqual(shield.StatModifiers.guardStats, Guard());
                int before = Hp(target);
                yield return BeginTechnique();
                Fly();
                Assert.AreEqual(prefer ? 10 + 20 + 2 : 8 + 4 + 2, before - Hp(target));
                GameManager.Actions.Execution.Tick(0.5f);
            }
            Assert.IsTrue(loadout.TryEquipShield(PlayerCombatLoadoutSelection.k_EmptyItem));
            Assert.AreEqual(basis, Guard());
            Assert.AreSame(slash, loadout.ResolveTechnique(owner));
            Assert.IsNull(loadout.ResolveGuardAttack());
            Assert.IsTrue(loadout.TrySwitchGrip(owner));
            Assert.AreEqual(sword.StatModifiers.guardStats, Guard());
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            Assert.AreEqual(sword.StatModifiers.guardStats, Guard());
            Assert.IsTrue(loadout.TryEquipShield(PlayerCombatLoadoutSelection.k_EmptyItem));
            Assert.IsTrue(loadout.TrySwitchGrip(owner));
            Assert.AreEqual(basis, Guard());
            Assert.IsTrue(loadout.TryClearWeaponSlot(0));
            Assert.AreEqual(basis, Guard());
            Assert.IsNull(loadout.ResolveTechnique(owner));
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(owner.Hash, true, out _));

            GuardStats Guard() => GameManager.Data.GetCombatValues(owner.Hash).guardStats;
        }

        [UnityTest]
        public IEnumerator GuardHand_DisabledShieldBlocksGuardAndGuardAttackOnlyWhileActive()
        {
            const int weaponId = 1910, shieldId = 1911;
            EquipmentDefinition sword = CreateGear(EquipSlot.Weapon, 0);
            EquipmentDefinition shield = CreateGear(EquipSlot.Shield, 0);
            AttackInfo thrust = CreateProjectile("突き", AttackCategory.Ranged);
            SetField(sword, "_weaponActions", new WeaponActions { guardAttack = thrust });
            SetField(shield, "_statModifiers", new EquipmentStatModifiers
            {
                overridesGuard = true, guardStats = new GuardStats { guardDirection = GuardDirection.None },
            });
            PlayerCombatLoadout3D.ShieldOption left = new();
            SetField(left, "itemId", shieldId);
            SetField(left, "equipment", shield);
            PlayerCombatLoadout3D loadout = CreateKnight(new[] { Weapon(weaponId, sword, thrust) }, shields: new[] { left });
            GameManager.Inventory.Add(weaponId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryEquipWeapon(weaponId));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            yield return new WaitForFixedUpdate();
            ActorRef owner = _knight.Actor;
            Assert.IsNull(loadout.ResolveGuardAttack());
            Assert.IsFalse(GameManager.Actions.TrySetGuarding(owner.Hash, true, out _));
            Assert.IsFalse(GameManager.Data.GetDefenseState(owner.Hash).isGuarding);
            Assert.IsTrue(loadout.TrySwitchGrip(owner));
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(owner.Hash, true, out _));
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner.Hash).isGuarding);
        }

        [UnityTest]
        public IEnumerator WeaponChange_RejectedDefinition_KeepsPreviousEquipmentOwnedUntilDisable()
        {
            const int firstId = 1917, nextId = 1918;
            EquipmentDefinition first = CreateGear(EquipSlot.Weapon, 0);
            EquipmentDefinition invalid = CreateGear(EquipSlot.Weapon, 0);
            SetField(invalid, "_statModifiers", new EquipmentStatModifiers
                { statusDefense = new StatusEffectDefenseProfile { commonReduction = float.NaN } });
            AttackInfo attack = CreateProjectile("Sword", AttackCategory.Ranged);
            PlayerCombatLoadout3D loadout = CreateKnight(new[] { Weapon(firstId, first, attack), Weapon(nextId, invalid, attack) });
            GameManager.Inventory.Add(firstId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(nextId, ItemCategory.Weapon, 1, 1);
            Assert.IsTrue(loadout.TryAssignWeapon(0, firstId));
            Assert.IsTrue(loadout.TryAssignWeapon(1, nextId));
            yield return new WaitForFixedUpdate();
            IReadOnlyEquipmentHolder holder = GameManager.Equipment.GetHolder(_knight.Actor.Hash);
            Assert.Throws<System.ArgumentException>(() => loadout.TrySelectWeaponSlot(1));
            Assert.AreSame(first, holder.Weapon);
            loadout.enabled = false;
            Assert.IsNull(holder.Weapon);
        }

        [UnityTest]
        public IEnumerator WeaponChange_FromTwoHanded_ClampsOnceAndPublishesFinalShieldAndVitals()
        {
            const int firstId = 1914, secondId = 1915, shieldId = 1916;
            EquipmentDefinition first = CreateGear(EquipSlot.Weapon, 0);
            EquipmentDefinition second = CreateGear(EquipSlot.Weapon, 0, weight: 8);
            SetField(second, "_statModifiers", new EquipmentStatModifiers
                { bonusHp = -30, bonusMp = -20, bonusStamina = -30f });
            EquipmentDefinition shield = CreateGear(EquipSlot.Shield, 0, AbilityFlag.GlideFloat, weight: 3);
            SetField(shield, "_statModifiers", new EquipmentStatModifiers
            {
                bonusHp = 30, bonusMp = 20, bonusStamina = 30f, overridesGuard = true,
                guardStats = new GuardStats { guardStrength = 42f },
            });
            PlayerCombatLoadout3D.ShieldOption left = new();
            SetField(left, "itemId", shieldId);
            SetField(left, "equipment", shield);
            AttackInfo attack = CreateProjectile("Sword", AttackCategory.Ranged);
            PlayerCombatLoadout3D loadout = CreateKnight(new[] { Weapon(firstId, first, attack), Weapon(secondId, second, attack) },
                shields: new[] { left });
            GameManager.Inventory.Add(firstId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(secondId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryAssignWeapon(0, firstId));
            Assert.IsTrue(loadout.TryAssignWeapon(1, secondId));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            yield return new WaitForFixedUpdate();
            ActorRef owner = _knight.Actor;
            Assert.IsTrue(loadout.TrySwitchGrip(owner));
            Assert.AreEqual(100, Hp(_knight));
            List<string> observed = new List<string>();
            bool isConsistent = true;
            using System.IDisposable slots = GameManager.Events.OnEquipmentChanged.Subscribe(change => Observe(change.slot.ToString()));
            using System.IDisposable flags = GameManager.Events.OnAbilityFlagsChanged.Subscribe(_ => Observe("flags"));
            using System.IDisposable stats = GameManager.Events.OnCharacterStatsChanged.Subscribe(_ => Observe("stats"));

            Assert.IsTrue(loadout.TrySelectWeaponSlot(1));
            Assert.AreEqual(100, Hp(_knight));
            Assert.IsTrue(isConsistent);
            CollectionAssert.AreEqual(new[] { "Weapon", "flags", "stats" }, observed);

            void Observe(string change)
            {
                observed.Add(change);
                CharacterVitals vitals = GameManager.Data.GetVitals(owner.Hash);
                EquipmentStatus equipment = GameManager.Data.GetEquipmentStatus(owner.Hash);
                isConsistent &= equipment.gripMode == GripMode.OneHanded && equipment.totalWeight == 11f
                    && equipment.activeFlags == AbilityFlag.GlideFloat
                    && GameManager.Data.GetCombatStats(owner.Hash).guardStats.guardStrength == 42f
                    && ReferenceEquals(GameManager.Equipment.GetHolder(owner.Hash).Shield, shield)
                    && vitals.maxHp == 100 && vitals.currentHp == 100 && vitals.currentMp == 50f && vitals.currentStamina == 100f;
            }
        }

        [UnityTest]
        public IEnumerator GuardHand_StowedShieldDoesNotReduceHpOnLoad() => VerifyStowedShieldReset(isLoad: true);

        [UnityTest]
        public IEnumerator GuardHand_StowedShieldDoesNotReduceHpOnDisable() => VerifyStowedShieldReset(isLoad: false);

        private IEnumerator VerifyStowedShieldReset(bool isLoad)
        {
            const int weaponId = 1912, shieldId = 1913;
            EquipmentDefinition sword = CreateGear(EquipSlot.Weapon, 0);
            EquipmentDefinition shield = CreateGear(EquipSlot.Shield, 0);
            SetField(shield, "_statModifiers", new EquipmentStatModifiers { bonusHp = -20 });
            PlayerCombatLoadout3D.ShieldOption left = new();
            SetField(left, "itemId", shieldId);
            SetField(left, "equipment", shield);
            AttackInfo attack = CreateProjectile("Sword", AttackCategory.Ranged);
            PlayerCombatLoadout3D loadout = CreateKnight(new[] { Weapon(weaponId, sword, attack) }, shields: new[] { left });
            GameManager.Inventory.Add(weaponId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryEquipWeapon(weaponId));
            yield return new WaitForFixedUpdate();
            ActorRef owner = _knight.Actor;
            if (isLoad) { Assert.IsNotNull(GameManager.Saves.Save(0)); }
            int hp = Hp(_knight);
            Assert.IsTrue(loadout.TrySwitchGrip(owner));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            Assert.AreSame(shield, GameManager.Equipment.GetHolder(owner.Hash).SelectedShield);
            Assert.IsNull(GameManager.Equipment.GetHolder(owner.Hash).Shield);
            Assert.AreEqual(hp, Hp(_knight));

            if (isLoad) { Assert.IsTrue(GameManager.Saves.Load(0)); }
            else { loadout.enabled = false; }

            Assert.AreEqual(GripMode.OneHanded, GameManager.Data.GetEquipmentStatus(owner.Hash).gripMode);
            Assert.IsNull(GameManager.Equipment.GetHolder(owner.Hash).SelectedShield);
            Assert.AreEqual(hp, Hp(_knight));
        }

        [UnityTest]
        public IEnumerator GripSwitch_WithAnOwnedWeapon_SuspendsTheSelectedShieldAndResetsAtLoadoutBoundaries()
        {
            const int firstId = 1841, nextId = 1842, shieldId = 1843;
            EquipmentDefinition shield = CreateGear(EquipSlot.Shield, 0);
            SetField(shield, "_statModifiers", new EquipmentStatModifiers
            {
                overridesGuard = true,
                guardStats = new GuardStats { slashCut = 0.5f },
            });
            PlayerCombatLoadout3D.ShieldOption shieldOption = new();
            SetField(shieldOption, "itemId", shieldId);
            SetField(shieldOption, "equipment", shield);
            AttackInfo first = CreateProjectile("First", AttackCategory.Ranged);
            AttackInfo next = CreateProjectile("Next", AttackCategory.Ranged);
            EquipmentDefinition guardedSword = CreateGear(EquipSlot.Weapon, 0);
            SetField(guardedSword, "_statModifiers", new EquipmentStatModifiers
            {
                overridesGuard = true, guardStats = new GuardStats { slashCut = 0.25f },
            });
            PlayerCombatLoadout3D loadout = CreateKnight(
                weapons: new[] { Weapon(firstId, guardedSword, first), Weapon(nextId, CreateGear(EquipSlot.Weapon, 0), next) },
                shields: new[] { shieldOption });
            GameObject visual = new GameObject("Shield presentation");
            visual.transform.SetParent(_knight.transform, false);
            SetField(shieldOption, "visual", visual);
            int owner = _knight.Actor.Hash;
            float baseCut = GameManager.Data.GetCombatStats(owner).guardStats.slashCut;
            GameManager.Inventory.Add(firstId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(nextId, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);

            Tap(GamepadButton.North);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(GripMode.OneHanded, GameManager.Data.GetEquipmentStatus(owner).gripMode);
            Assert.IsTrue(loadout.TryAssignWeapon(0, firstId));
            Assert.IsTrue(loadout.TryAssignWeapon(1, nextId));
            Assert.IsTrue(loadout.TryEquipShield(shieldId));
            AssertGrip(GripMode.OneHanded);

            Tap(GamepadButton.North);
            yield return new WaitForFixedUpdate();
            AssertGrip(GripMode.TwoHanded);
            Assert.AreSame(first, loadout.ResolveWeaponAttack());

            Assert.IsTrue(GameManager.Actions.TrySetGuarding(owner, true, out long guard));
            Tap(GamepadButton.North);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(guard, out _));
            AssertGrip(GripMode.TwoHanded);
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(owner, false, out _));

            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            _playerInput.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.G));
            InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            AssertGrip(GripMode.OneHanded);

            _playerInput.SwitchCurrentControlScheme("Gamepad", _pad);
            Tap(GamepadButton.North);
            yield return new WaitForFixedUpdate();
            AssertGrip(GripMode.TwoHanded);
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(GameManager.Saves.Load(0));
            AssertGrip(GripMode.OneHanded);

            Tap(GamepadButton.North);
            yield return new WaitForFixedUpdate();
            AssertGrip(GripMode.TwoHanded);
            Assert.IsTrue(loadout.TrySelectWeaponSlot(1));
            AssertGrip(GripMode.OneHanded);

            Tap(GamepadButton.North);
            yield return new WaitForFixedUpdate();
            AssertGrip(GripMode.TwoHanded);
            ActorRef original = _knight.Actor;
            _knight.enabled = false;
            _knight.enabled = true;
            yield return null;
            Assert.AreNotEqual(original, _knight.Actor);
            AssertGrip(GripMode.OneHanded);

            void AssertGrip(GripMode expected)
            {
                bool shieldInUse = expected == GripMode.OneHanded;
                Assert.AreEqual(expected, GameManager.Data.GetEquipmentStatus(owner).gripMode);
                Assert.AreEqual(shieldId, loadout.CurrentShieldId);
                Assert.AreSame(shield, GameManager.Equipment.GetHolder(owner).SelectedShield);
                Assert.AreSame(shieldInUse ? shield : null, GameManager.Equipment.GetHolder(owner).Shield);
                Assert.AreEqual(shieldInUse, visual.activeSelf);
                float twoHandCut = loadout.CurrentWeaponId == firstId ? 0.25f : baseCut;
                Assert.AreEqual(shieldInUse ? 0.5f : twoHandCut, GameManager.Data.GetCombatStats(owner).guardStats.slashCut);
            }
        }

        [UnityTest]
        public IEnumerator Shield_WhenGuardingAndThenReregistered_KeepsTheActionAndRefreshesTheDisplay()
        {
            const int firstId = 1841, secondId = 1842;
            EquipmentDefinition first = CreateGear(EquipSlot.Shield, 0);
            EquipmentDefinition second = CreateGear(EquipSlot.Shield, 0);
            var firstShield = new PlayerCombatLoadout3D.ShieldOption();
            var secondShield = new PlayerCombatLoadout3D.ShieldOption();
            SetField(firstShield, "itemId", firstId);
            SetField(firstShield, "equipment", first);
            SetField(secondShield, "itemId", secondId);
            SetField(secondShield, "equipment", second);
            PlayerCombatLoadout3D loadout = CreateKnight(shields: new[] { firstShield, secondShield });
            GameObject firstVisual = new GameObject("First shield");
            GameObject secondVisual = new GameObject("Second shield");
            firstVisual.transform.SetParent(_knight.transform, false);
            secondVisual.transform.SetParent(_knight.transform, false);
            SetField(firstShield, "visual", firstVisual);
            SetField(secondShield, "visual", secondVisual);
            Assert.AreEqual(1, GameManager.Inventory.Add(firstId, ItemCategory.Shield, 1, 1));
            Assert.AreEqual(1, GameManager.Inventory.Add(secondId, ItemCategory.Shield, 1, 1));

            ActorRef original = _knight.Actor;
            Assert.IsTrue(loadout.TryEquipShield(firstId));
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(original.Hash, true, out long guard));
            Assert.IsFalse(loadout.TryEquipShield(secondId));
            Assert.IsFalse(loadout.TryEquipShield(PlayerCombatLoadoutSelection.k_EmptyItem));
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(guard, out _));
            Assert.AreEqual(firstId, loadout.CurrentShieldId);
            Assert.AreSame(first, GameManager.Equipment.GetHolder(original.Hash).Shield);
            Assert.IsTrue(firstVisual.activeSelf);
            Assert.IsFalse(secondVisual.activeSelf);

            _knight.enabled = false;
            Assert.IsFalse(GameManager.Actors.IsCurrent(original));
            yield return null;
            Assert.IsFalse(firstVisual.activeSelf);
            Assert.IsFalse(secondVisual.activeSelf);

            Assert.IsTrue(GameManager.CombatLoadout.TryEquipShield(secondId));
            _knight.enabled = true;
            ActorRef current = _knight.Actor;
            Assert.AreEqual(original.Hash, current.Hash);
            Assert.AreNotEqual(original, current);
            yield return null;
            Assert.AreSame(second, GameManager.Equipment.GetHolder(current.Hash).Shield);
            Assert.IsFalse(firstVisual.activeSelf);
            Assert.IsTrue(secondVisual.activeSelf);
        }

        [UnityTest]
        public IEnumerator LoadoutMigration_FullLegacyInventoryAndRestart_GrantsEachStarterOnce()
        {
            const int starterWeapon = 1811, ownedWeapon = 1812, starterCore = starterWeapon, starterSpell = 1814;
            const int firstMaterial = 10_000;
            const int empty = PlayerCombatLoadoutSelection.k_EmptyItem;
            EquipmentDefinition starterWeaponGear = CreateGear(EquipSlot.Weapon, 6);
            EquipmentDefinition ownedWeaponGear = CreateGear(EquipSlot.Weapon, 10);
            EquipmentDefinition coreGear = CreateGear(EquipSlot.Core, 4, AbilityFlag.DoubleJump);
            var weapons = new[]
            {
                Weapon(starterWeapon, starterWeaponGear, CreateProjectile("Starter shot", AttackCategory.Ranged)),
                Weapon(ownedWeapon, ownedWeaponGear, CreateProjectile("Owned shot", AttackCategory.Ranged)),
            };
            var cores = new[] { Core(starterCore, coreGear) };
            var spells = new[] { Spell(starterSpell, CreateProjectile("Starter spell", AttackCategory.Magic)) };
            foreach (var weapon in weapons) { SetField(weapon, "startingOwned", true); }
            SetField(cores[0], "startingOwned", true);
            SetField(spells[0], "startingOwned", true);

            PlayerCombatLoadout3D CreateStarterLoadout()
            {
                PlayerCombatLoadout3D component = CreateKnight(weapons, cores, spells);
                SetField(component, "startingWeaponId", starterWeapon);
                SetField(component, "startingCoreId", starterCore);
                SetField(component, "startingSpellId", starterSpell);
                return component;
            }

            InventoryManager inventory = GameManager.Inventory;
            Assert.AreEqual(1, inventory.Add(ownedWeapon, ItemCategory.Weapon, 1, 1));
            for (int i = 0; i < InventoryManager.k_MaxSlotCount - 1; i++)
            {
                Assert.AreEqual(1, inventory.Add(firstMaterial + i, ItemCategory.Material, 1, 1));
            }
            SaveSlotData legacy = GameManager.Saves.Save(0);
            Assert.IsTrue(legacy.entries.Remove(GameManager.CombatLoadout.SaveId));
            PlayerCombatLoadout3D loadout = CreateStarterLoadout();

            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.IsFalse(GameManager.CombatLoadout.IsInitialized);
            Assert.AreEqual(InventoryManager.k_MaxSlotCount, inventory.ItemCount);
            Assert.AreEqual(empty, loadout.CurrentWeaponId);

            Assert.AreEqual(1, inventory.Remove(firstMaterial, 1));
            yield return null;
            Assert.AreEqual(1, inventory.GetCount(starterWeapon, ItemCategory.Weapon));
            Assert.AreEqual(starterWeapon, loadout.CurrentWeaponId);
            Assert.AreSame(starterWeaponGear, GameManager.Equipment.GetHolder(_knight.Actor.Hash).Weapon);
            Assert.IsFalse(GameManager.CombatLoadout.IsInitialized);
            Assert.IsTrue(loadout.TryEquipWeapon(ownedWeapon));
            Assert.IsTrue(loadout.TryClearSpell(0));
            Assert.IsTrue(loadout.TrySelectSpellSlot(2));
            Assert.AreEqual(1, inventory.Remove(starterWeapon, 1));

            _savePath = Path.Combine(Path.GetTempPath(), "PlayerLoadoutMigration-" + System.Guid.NewGuid().ToString("N"));
            SaveDataStore disk = new SaveDataStore(_savePath);
            Assert.IsTrue(disk.TryWriteToDisk(GameManager.Saves.Save(0)));
            _knight.gameObject.SetActive(false);
            Object.Destroy(GameManager.Instance.gameObject);
            yield return null;
            CreateWorld();
            SaveSlotData restored = disk.ReadFromDisk(0);
            Assert.IsNotNull(restored);
            GameManager.Saves.SetSlotData(0, restored);
            Assert.IsTrue(GameManager.Saves.Load(0));
            inventory = GameManager.Inventory;
            loadout = CreateStarterLoadout();
            yield return null;

            Assert.IsFalse(GameManager.CombatLoadout.IsInitialized);
            Assert.AreEqual(ownedWeapon, loadout.CurrentWeaponId);
            Assert.AreEqual(0, inventory.GetCount(starterWeapon, ItemCategory.Weapon), "The vacated slot is available to the remaining starters.");
            Assert.AreEqual(1, inventory.GetCount(ownedWeapon, ItemCategory.Weapon));
            Assert.AreEqual(starterCore, loadout.CurrentCoreId);
            Assert.AreSame(coreGear, GameManager.Equipment.GetHolder(_knight.Actor.Hash).Core);
            Assert.AreEqual(1, inventory.Remove(firstMaterial + 1, 1));
            yield return null;

            Assert.IsTrue(GameManager.CombatLoadout.IsInitialized);
            Assert.AreEqual(InventoryManager.k_MaxSlotCount, inventory.ItemCount);
            Assert.AreEqual(1, inventory.GetCount(firstMaterial + 2, ItemCategory.Material));
            Assert.AreEqual(0, inventory.GetCount(starterWeapon, ItemCategory.Weapon));
            Assert.AreEqual(1, inventory.GetCount(ownedWeapon, ItemCategory.Weapon));
            Assert.AreEqual(1, inventory.GetCount(starterCore, ItemCategory.Core));
            Assert.AreEqual(1, inventory.GetCount(starterSpell, ItemCategory.PlayerMagic));
            Assert.AreEqual(ownedWeapon, loadout.CurrentWeaponId);
            Assert.AreEqual(empty, loadout.GetSpellId(0));
            Assert.AreEqual(2, loadout.ActiveSpellSlot);
        }

        [UnityTest]
        public IEnumerator LoadoutWeight_WhenEquipmentChangesAndSlotReloads_RecalculatesFromCurrentGear()
        {
            const int swordId = 1801, bowId = 1802, firstCoreId = 1803, nextCoreId = 1804;
            EquipmentDefinition sword = CreateGear(EquipSlot.Weapon, 0, weight: 8);
            EquipmentDefinition bow = CreateGear(EquipSlot.Weapon, 0, weight: 12);
            EquipmentDefinition firstCore = CreateGear(EquipSlot.Core, 0, weight: 3);
            EquipmentDefinition nextCore = CreateGear(EquipSlot.Core, 0, weight: 5);
            AttackInfo swordAttack = CreateAttack("Sword", AttackCategory.Melee);
            swordAttack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee, localCenter = new Vector3(0f, 0.8f, 1.2f), halfExtents = Vector3.one,
            };
            PlayerCombatLoadout3D loadout = CreateKnight(
                weapons: new[] { Weapon(swordId, sword, swordAttack), Weapon(bowId, bow, CreateProjectile("Bow", AttackCategory.Ranged)) },
                cores: new[] { Core(firstCoreId, firstCore), Core(nextCoreId, nextCore) });
            yield return null;
            int owner = _knight.Actor.Hash;
            Assert.AreEqual(0f, GameManager.Data.GetEquipmentStatus(owner).totalWeight);

            Assert.AreEqual(1, GameManager.Inventory.Add(swordId, ItemCategory.Weapon, 1, 1));
            Assert.AreEqual(1, GameManager.Inventory.Add(bowId, ItemCategory.Weapon, 1, 1));
            Assert.AreEqual(1, GameManager.Inventory.Add(firstCoreId, ItemCategory.Core, 1, 1));
            Assert.AreEqual(1, GameManager.Inventory.Add(nextCoreId, ItemCategory.Core, 1, 1));
            Assert.IsTrue(loadout.TryEquipWeapon(swordId));
            Assert.IsTrue(loadout.TryEquipCore(firstCoreId));
            Assert.AreEqual(11f, GameManager.Data.GetEquipmentStatus(owner).totalWeight);
            Assert.IsNotNull(GameManager.Saves.Save(0));

            for (int i = 0; i < 2; i++)
            {
                Assert.IsTrue(loadout.TryEquipWeapon(bowId));
                Assert.IsTrue(loadout.TryEquipCore(nextCoreId));
                Assert.AreEqual(17f, GameManager.Data.GetEquipmentStatus(owner).totalWeight);
                Assert.IsTrue(GameManager.Saves.Load(0));
                Assert.AreEqual(swordId, loadout.CurrentWeaponId);
                Assert.AreEqual(firstCoreId, loadout.CurrentCoreId);
                Assert.AreEqual(11f, GameManager.Data.GetEquipmentStatus(owner).totalWeight);
            }
        }

        [UnityTest]
        public IEnumerator LoadoutSkill_LegacySpellSlotsRoundTripWithoutSupplyingWeaponActions()
        {
            const int quickId = 1805, heavyId = 1806;
            AttackInfo quick = CreateProjectile("Quick spell", AttackCategory.Magic, mpCost: 6, windup: k_CastWindup);
            AttackInfo heavy = CreateProjectile("Heavy spell", AttackCategory.Magic, mpCost: 9, windup: k_CastWindup);
            heavy.damageMultiplier = 2f;
            const int catalystId = 1807;
            PlayerCombatLoadout3D loadout = CreateKnight(weapons: new[] { Weapon(catalystId, CreateCatalyst(),
                CreateProjectile("Light", AttackCategory.Ranged)) }, spells: new[] { Spell(quickId, quick), Spell(heavyId, heavy) });
            GameManager.Inventory.Add(catalystId, ItemCategory.Weapon, 1, 1);
            Assert.IsTrue(loadout.TryEquipWeapon(catalystId));
            CharacterActor3D first = CreateTarget("Heavy spell target", Vector3.forward * 5f);
            CharacterActor3D second = CreateTarget("Quick spell target", new Vector3(4f, 0f, 5f));
            yield return new WaitForFixedUpdate();
            yield return null;
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            SetMp(40);

            Assert.AreEqual(1, GameManager.Inventory.Add(quickId, ItemCategory.PlayerMagic, 1, 1));
            Assert.AreEqual(1, GameManager.Inventory.Add(heavyId, ItemCategory.Consumable, 1, 1));
            Assert.IsFalse(loadout.TryAssignSpell(1, heavyId));
            Assert.AreEqual(1, GameManager.Inventory.Add(heavyId, ItemCategory.PlayerMagic, 1, 1));
            Assert.IsTrue(loadout.TryAssignSpell(0, quickId));
            Assert.IsTrue(loadout.TryAssignSpell(1, heavyId));
            Assert.IsTrue(loadout.TrySelectSpellSlot(1));
            GameManager.Saves.Save(0);

            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(40f, Mp());
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            execution.Tick(k_CastWindup);
            Fly();
            Assert.AreEqual(100, Hp(first));
            execution.Tick(0.5f);

            Assert.IsTrue(loadout.TryClearSpell(1));
            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            AssertNoCast(execution, 40);
            Assert.IsTrue(loadout.TrySelectSpellSlot(0));
            first.transform.position += Vector3.left * 4f;
            second.transform.position = Vector3.forward * 5f;

            Tap(GamepadButton.RightTrigger);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(40f, Mp());
            execution.Tick(k_CastWindup);
            Fly();
            Assert.AreEqual(100, Hp(second));
            execution.Tick(0.5f);

            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.AreEqual(1, loadout.ActiveSpellSlot);
            Assert.AreEqual(heavyId, loadout.GetSpellId(1));
        }

        private void AssertNoCast(ActionExecutionSystem execution, float expectedMp)
        {
            Assert.AreEqual(expectedMp, Mp());
            Assert.IsFalse(execution.GetPrimary(_knight.Actor.Hash, out _));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        private float Mp() => GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp;
        private void SetMp(float value) => GameManager.Data.GetResources(_knight.Actor.Hash).currentMp = value;
        private static int Hp(CharacterActor3D actor) => GameManager.Data.GetVitals(actor.Actor.Hash).currentHp;

        private void Fly()
        {
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            GameManager.Projectiles3D.SimulationTick(0.65f);
        }

        private void Tap(GamepadButton button)
        {
            SetButton(button, true);
            SetButton(button, false);
        }

        private void SetButton(GamepadButton button, bool pressed)
        {
            InputSystem.QueueStateEvent(_pad, button == GamepadButton.LeftTrigger
                ? new GamepadState { leftTrigger = pressed ? 1f : 0f } : button == GamepadButton.RightTrigger
                ? new GamepadState { rightTrigger = pressed ? 1f : 0f } : new GamepadState().WithButton(button, pressed));
            InputSystem.Update();
        }

        private CharacterActor3D CreateTarget(string label, Vector3 position)
        {
            CharacterActor3D target = CreateActor(label, position, CharacterBelong.Enemy, CharacterFeature.Minion);
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            target.gameObject.SetActive(true);
            return target;
        }

        private CharacterActor3D CreateActor(string label, Vector3 position, CharacterBelong belong, CharacterFeature feature)
        {
            GameObject root = new GameObject(label);
            root.SetActive(false);
            root.layer = k_ActorLayer;
            root.transform.position = position;
            CharacterController body = root.AddComponent<CharacterController>();
            body.center = Vector3.up * 0.8f;
            body.height = 1.6f;
            body.radius = 0.3f;
            CharacterActor3D actor = root.AddComponent<CharacterActor3D>();
            CharacterInfo definition = TestSceneHelper.CreateTestCharacterInfo(belong, feature);
            definition.baseDefense = default;
            actor.SetCharacterInfoForTest(definition);
            _assets.Add(definition);
            return actor;
        }

        private AttackInfo CreateProjectile(string label, AttackCategory category, int mpCost = 0, float windup = 0f)
        {
            AttackInfo attack = CreateAttack(label, category, windup);
            attack.mpCost = mpCost;
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile, localCenter = new Vector3(0f, 0.85f, 0.5f),
                projectileRadius = 0.1f, targetLayers = 1 << k_ActorLayer, obstructionLayers = 1,
            };
            attack.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true, trajectory = BulletMoveType.Straight, speed = 10f, lifetime = 2f,
            };
            return attack;
        }

        private AttackInfo CreateAttack(string label, AttackCategory category, float windup = 0f)
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { preMotionDuration = windup, activeMotionDuration = 0.15f, recoveryDuration = 0.1f };
            _assets.Add(motion);
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            attack.attackName = label;
            attack.category = category;
            attack.motion = motion;
            attack.damageMultiplier = 1f;
            attack.attackElement = Element.Slash;
            _assets.Add(attack);
            return attack;
        }

        private EquipmentDefinition CreateCatalyst(AttackInfo heavy = null)
        {
            EquipmentDefinition weapon = CreateGear(EquipSlot.Weapon, 0);
            SetField(weapon, "_isCatalyst", true);
            if (heavy != null) { SetField(weapon, "_weaponActions", new WeaponActions { heavy = heavy }); }
            return weapon;
        }

        private EquipmentDefinition CreateGear(EquipSlot slot, int attackBonus, AbilityFlag flags = AbilityFlag.None, int weight = 0)
        {
            EquipmentDefinition gear = ScriptableObject.CreateInstance<EquipmentDefinition>();
            SetField(gear, "_slot", slot);
            SetField(gear, "_weight", weight);
            SetField(gear, "_grantedFlags", flags);
            SetField(gear, "_statModifiers", new EquipmentStatModifiers { attackBonus = new ElementalStatus { slash = attackBonus } });
            _assets.Add(gear);
            return gear;
        }

        private static PlayerCombatLoadout3D.WeaponOption Weapon(int id, EquipmentDefinition equipment, AttackInfo attack)
        {
            PlayerCombatLoadout3D.WeaponOption option = new PlayerCombatLoadout3D.WeaponOption();
            SetField(option, "itemId", id);
            SetField(option, "equipment", equipment);
            SetField(option, "attack", attack);
            return option;
        }

        private static PlayerCombatLoadout3D.CoreOption Core(int id, EquipmentDefinition equipment)
        {
            PlayerCombatLoadout3D.CoreOption option = new PlayerCombatLoadout3D.CoreOption();
            SetField(option, "itemId", id);
            SetField(option, "equipment", equipment);
            return option;
        }

        private static PlayerCombatLoadout3D.SpellOption Spell(int id, AttackInfo attack)
        {
            PlayerCombatLoadout3D.SpellOption option = new PlayerCombatLoadout3D.SpellOption();
            SetField(option, "itemId", id);
            SetField(option, "attack", attack);
            return option;
        }

        private static void SetField(object target, string name, object value)
            => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }
}
