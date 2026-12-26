#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionLoadoutPanel3DPlayTests
    {
        private const int k_Sword = 1;
        private const int k_OtherWeapon = 2;
        private const int k_UnownedWeapon = 3;
        private const int k_Core = 4;
        private const int k_Spell = 5;
        private const int k_Shield = 6;
        private const int k_UnownedShield = 7;

        private readonly List<ScriptableObject> _assets = new List<ScriptableObject>();
        private readonly List<InputDevice> _devices = new List<InputDevice>();
        private GameObject _knightObject;
        private GameObject _hud;
        private InputSettings.EditorInputBehaviorInPlayMode _previousEditorInputBehavior;
        private InputSettings.BackgroundBehavior _previousBackgroundBehavior;
        private bool _previousRunInBackground;
        private bool _restoreInputSettings;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_hud != null) { Object.Destroy(_hud); }
            if (_knightObject != null) { Object.Destroy(_knightObject); }
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
            foreach (InputDevice device in _devices)
            {
                if (device.added) { InputSystem.RemoveDevice(device); }
            }
            _devices.Clear();
            if (_restoreInputSettings)
            {
                InputSettings settings = InputSystem.settings;
                settings.editorInputBehaviorInPlayMode = _previousEditorInputBehavior;
                settings.backgroundBehavior = _previousBackgroundBehavior;
                Application.runInBackground = _previousRunInBackground;
                _restoreInputSettings = false;
            }
        }

        [UnityTest]
        public IEnumerator GrowthTab_AtLevelCap_OnlyAllocatedPointsLimitEachButton()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            EnableBatchInput();
            Keyboard keyboard = AddDevice<Keyboard>();
            Mouse mouse = AddDevice<Mouse>();
            InputActionAsset actions = InputActionAsset.FromJson(AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                "Assets/InputSystem_Actions.inputactions").ToJson());
            _assets.Add(actions);
            PlayerCombatLoadout3D loadout = CreateKnight(actions, out CharacterActor3D knight, out PlayerInput input,
                out PlayerProgression3D growth);
            _knightObject.SetActive(true);
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            UIDocument document = CreatePanel(loadout);
            yield return null;

            Assert.IsTrue(growth.TryAwardExploration("growth-ui-cap", 1000000));
            Assert.AreEqual(99, growth.Level);
            for (int i = 0; i < 99; i++) { Assert.IsTrue(growth.TryAllocatePoint(StatType.Vit)); }
            EquipmentDefinition gear = Gear(EquipSlot.Core);
            SetField(gear, "_statModifiers", new EquipmentStatModifiers { attributes = new StatModifier { str = 100, vit = -5 } });
            GameManager.Equipment.Equip(knight.Actor.Hash, gear);
            Tap(keyboard, new KeyboardState(Key.Tab), new KeyboardState());
            yield return null;
            VisualElement root = document.rootVisualElement;
            Submit(root, "loadout-tab-growth");
            Assert.AreEqual("Lv. 99", root.Query<Label>().ToList().Find(label => label.text?.StartsWith("Lv. ") == true).text);
            Assert.AreEqual("残り 195 pt", root.Q<Label>("loadout-points").text);
            Assert.IsFalse(root.Q<Button>("loadout-stat-Vit").enabledInHierarchy);
            Assert.IsTrue(root.Q<Button>("loadout-stat-Str").enabledInHierarchy);
            Submit(root, "loadout-stat-Str");
            Assert.AreEqual(1, growth.AllocatedStats.str);
            Assert.AreEqual(194, growth.AvailablePoints);
            Assert.IsFalse(root.Q<Button>("loadout-stat-Vit").enabledInHierarchy);
        }

        [UnityTest]
        public IEnumerator GrowthTab_WhenPartyEarnsExperienceUpdatesBeforeAndAfterLevelUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            EnableBatchInput();
            Keyboard keyboard = AddDevice<Keyboard>();
            Mouse mouse = AddDevice<Mouse>();
            InputActionAsset actions = InputActionAsset.FromJson(AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions").ToJson());
            _assets.Add(actions);
            PlayerCombatLoadout3D loadout = CreateKnight(actions, out CharacterActor3D knight, out PlayerInput input, out PlayerProgression3D growth);
            CharacterActor3D sister = CreatePartyMember("Sister", CharacterBelong.Ally, CharacterFeature.Companion, Vector3.left * 2f);
            CharacterActor3D enemy = CreatePartyMember("Target", CharacterBelong.Enemy, CharacterFeature.Minion, Vector3.forward * 3f);
            SetField(growth, "companion", sister);
            SetField(enemy.gameObject.AddComponent<DefeatExperience3D>(), "experience", 100);
            _knightObject.SetActive(true);
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            UIDocument document = CreatePanel(loadout);
            yield return null;

            Tap(keyboard, new KeyboardState(Key.Tab), new KeyboardState());
            yield return null;
            VisualElement root = document.rootVisualElement;
            Assert.AreEqual("UI", input.currentActionMap.name);
            Submit(root, "loadout-tab-growth");
            Assert.AreEqual("残り 0 pt", root.Q<Label>("loadout-points").text);
            Assert.IsFalse(root.Q<Button>("loadout-stat-Vit").enabledInHierarchy);
            Assert.IsTrue(growth.TryAwardExploration("growth-ui-survey", 25));
            yield return null;
            yield return null;
            Assert.That(root.Query<Label>().ToList().Find(label => label.text?.StartsWith("Lv. ") == true).text, Does.Contain("25/100"));
            Assert.IsFalse(root.Q<Button>("loadout-stat-Vit").enabledInHierarchy);
            AttackMotionData motion = new AttackMotionData { attackElement = Element.Slash, motionValue = 100f };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(sister.ObjectHash, motion, GameManager.Data, GameManager.Actors, out AttackContext captured));
            DamageData hit = CombatDataHelper.BuildDamageData(sister.ObjectHash, enemy.ObjectHash, motion, captured.AttackStats);
            captured.ApplyTo(ref hit, enemy.Actor);
            Assert.IsTrue(enemy.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, sister.transform.position).isKill);
            yield return null;
            yield return null;
            Assert.That(root.Query<Label>().ToList().Find(label => label.text?.StartsWith("Lv. ") == true).text, Does.Contain("Lv. 2").And.Contain("25/200"));
            for (int points = 3; points > 0; points--)
            {
                Assert.AreEqual($"残り {points} pt", root.Q<Label>("loadout-points").text);
                Submit(root, "loadout-stat-Vit");
            }
            Assert.AreEqual(0, growth.AvailablePoints);
            Assert.AreEqual(3, growth.AllocatedStats.vit);
            Assert.IsFalse(root.Q<Button>("loadout-stat-Vit").enabledInHierarchy);
        }

        private CharacterActor3D CreatePartyMember(string label, CharacterBelong side, CharacterFeature role, Vector3 position)
        {
            var member = new GameObject(label);
            member.transform.SetParent(_knightObject.transform, false);
            member.transform.localPosition = position;
            var actor = member.AddComponent<CharacterActor3D>();
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(side, role);
            _assets.Add(info);
            actor.SetCharacterInfoForTest(info);
            return actor;
        }

        [UnityTest]
        public IEnumerator FieldLoadout_WhenOpenedFromKeyboardOrPad_EquipsOwnedItemsAndSpendsEarnedPoints()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            string actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions").ToJson();
            EnableBatchInput();
            Keyboard keyboard = AddDevice<Keyboard>();
            Mouse mouse = AddDevice<Mouse>();
            Gamepad gamepad = AddDevice<Gamepad>();

            InputActionAsset bindings = InputActionAsset.FromJson(actions);
            _assets.Add(bindings);
            AttackInfo slash = AssetDatabase.LoadAssetAtPath<AttackInfo>("Assets/MyAsset/Data/PLACEHOLDER_KnightSword3D.asset");
            AttackInfo bolt = AssetDatabase.LoadAssetAtPath<AttackInfo>("Assets/MyAsset/Data/PLACEHOLDER_Bolt3D.asset");
            Assert.IsNotNull(slash);
            Assert.IsNotNull(bolt);
            EquipmentDefinition sword = Gear(EquipSlot.Weapon);
            var weaponArt = Object.Instantiate(slash);
            var shieldArt = Object.Instantiate(slash);
            var coreArt = Object.Instantiate(slash);
            _assets.Add(weaponArt);
            _assets.Add(shieldArt);
            _assets.Add(coreArt);
            weaponArt.attackName = "踏み込み斬り";
            weaponArt.mpCost = 5;
            shieldArt.attackName = "盾打撃";
            shieldArt.equipmentSource = AttackEquipmentSource.Shield;
            coreArt.attackName = "コア技";
            coreArt.chargeTimeMin = 0.25f;
            coreArt.chargeTimeMax = 1f;
            coreArt.chargeDamageMultiplier = 2f;
            coreArt.transitions = new[]
            {
                new ActionTransitionDefinition { trigger = ActionSignalKind.LightAttackInput, next = slash, onCompletion = true },
                new ActionTransitionDefinition { trigger = ActionSignalKind.HeavyAttackInput, next = weaponArt, onCompletion = true },
            };
            SetField(sword, "_weaponActions", new WeaponActions { technique = weaponArt });
            EquipmentDefinition otherWeapon = Gear(EquipSlot.Weapon);
            EquipmentDefinition core = Gear(EquipSlot.Core);
            SetField(core, "_weight", 18);
            SetField(sword, "_coreActions", new[] { new CoreWeaponActions { core = core,
                actions = new WeaponActions { technique = coreArt } } });
            EquipmentDefinition shield = Gear(EquipSlot.Shield);
            SetField(shield, "_statModifiers", new EquipmentStatModifiers
            {
                overridesGuard = true,
                guardStats = new GuardStats { guardStrength = 45f, slashCut = 0.75f, guardDirection = GuardDirection.Front },
            });
            PlayerCombatLoadout3D loadout = CreateKnight(bindings, out CharacterActor3D knight,
                out PlayerInput input, out PlayerProgression3D progression);
            typeof(Game.Core.CharacterInfo).GetField("baseEquipmentWeightCapacity")?.SetValue(knight.Definition, 15f);
            typeof(Game.Core.CharacterInfo).GetField("equipmentWeightCapacityPerStr")?.SetValue(knight.Definition, 2f);
            GameObject shieldVisual = new GameObject("Shield display");
            shieldVisual.transform.SetParent(knight.transform, false);
            PlayerCombatLoadout3D.ShieldOption shieldOption = Option<PlayerCombatLoadout3D.ShieldOption>(k_Shield, "盾", shield);
            SetField(shieldOption, "visual", shieldVisual);
            SetField(shieldOption, "technique", shieldArt);
            SetField(loadout, "shields", new[] { shieldOption,
                Option<PlayerCombatLoadout3D.ShieldOption>(k_UnownedShield, "未取得の盾", Gear(EquipSlot.Shield)) });
            SetField(loadout, "weapons", new[]
            {
                Option<PlayerCombatLoadout3D.WeaponOption>(k_Sword, "剣", sword, slash),
                Option<PlayerCombatLoadout3D.WeaponOption>(k_OtherWeapon, "予備武器", otherWeapon, slash),
                Option<PlayerCombatLoadout3D.WeaponOption>(k_UnownedWeapon, "未取得の武器", Gear(EquipSlot.Weapon), slash),
            });
            SetField(loadout, "cores", new[] { Option<PlayerCombatLoadout3D.CoreOption>(k_Core, "魔物のコア", core) });
            SetField(loadout, "spells", new[] { Option<PlayerCombatLoadout3D.SpellOption>(k_Spell, "追尾弾", attack: bolt) });
            SetField(loadout, "startingWeaponId", k_Sword);
            GameManager.Inventory.Add(k_Sword, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(k_OtherWeapon, ItemCategory.Weapon, 1, 1);
            GameManager.Inventory.Add(k_Core, ItemCategory.Core, 1, 1);
            GameManager.Inventory.Add(k_Spell, ItemCategory.PlayerMagic, 1, 1);
            GameManager.Inventory.Add(k_Shield, ItemCategory.Shield, 1, 1);
            _knightObject.SetActive(true);
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            UIDocument document = CreatePanel(loadout);
            yield return null;

            Assert.IsTrue(progression.TryAwardExploration("loadout-ui-test.discovered", 100));
            int startingHp = GameManager.Data.GetVitals(knight.Actor.Hash).maxHp;
            VisualElement root = document.rootVisualElement;
            Assert.IsNull(root.Q("expedition-loadout"));

            Tap(keyboard, new KeyboardState(Key.Tab), new KeyboardState());
            input.SwitchCurrentActionMap("UI");
            input.SwitchCurrentActionMap("Player");
            yield return null;
            Assert.IsNull(root.Q("expedition-loadout"));

            Tap(keyboard, new KeyboardState(Key.Tab), new KeyboardState());
            yield return null;
            Assert.AreEqual("UI", input.currentActionMap.name);
            Assert.IsNull(root.Q<Button>($"loadout-weapon-{k_UnownedWeapon}"));
            Submit(root, $"loadout-weapon-{k_OtherWeapon}");
            string GuardText() => root.Q<Label>("loadout-active-guard")?.text;
            string TechniqueText() => root.Q<Label>("loadout-active-technique")?.text;
            Assert.AreEqual(k_OtherWeapon, loadout.CurrentWeaponId);
            StringAssert.Contains("なし", TechniqueText());
            Assert.AreSame(otherWeapon, GameManager.Equipment.GetHolder(knight.Actor.Hash).Weapon);

            Submit(root, "loadout-weapon-slot-1");
            Assert.IsFalse(root.Q<Button>("loadout-weapon-activate").enabledInHierarchy);
            Submit(root, $"loadout-weapon-{k_Sword}");
            Assert.AreSame(otherWeapon, GameManager.Equipment.GetHolder(knight.Actor.Hash).Weapon);
            Submit(root, "loadout-weapon-activate");
            Assert.AreEqual(1, loadout.ActiveWeaponSlot);
            Assert.AreSame(sword, GameManager.Equipment.GetHolder(knight.Actor.Hash).Weapon);

            Assert.IsFalse(shieldVisual.activeSelf);
            StringAssert.Contains("踏み込み斬り", TechniqueText());
            StringAssert.Contains("MP 5", TechniqueText());
            StringAssert.DoesNotContain("弱派生", TechniqueText());
            float unarmedCut = GameManager.Data.GetCombatStats(knight.Actor.Hash).guardStats.slashCut;
            Submit(root, "loadout-tab-shields");
            Assert.IsNull(root.Q<Button>($"loadout-shield-{k_UnownedShield}"));
            Submit(root, $"loadout-shield-{k_Shield}");
            Assert.AreSame(shield, GameManager.Equipment.GetHolder(knight.Actor.Hash).Shield);
            Assert.AreEqual(0.75f, GameManager.Data.GetCombatStats(knight.Actor.Hash).guardStats.slashCut);
            Assert.IsTrue(shieldVisual.activeSelf);
            StringAssert.Contains("盾打撃", TechniqueText());
            StringAssert.Contains("左手", GuardText());
            StringAssert.Contains("受け値 45", GuardText());
            StringAssert.Contains("斬 75%", GuardText());
            Submit(root, "loadout-shield-clear");
            StringAssert.Contains("左手（素体）", GuardText());
            StringAssert.Contains("踏み込み斬り", TechniqueText());
            Assert.IsNull(GameManager.Equipment.GetHolder(knight.Actor.Hash).Shield);
            Assert.AreEqual(unarmedCut, GameManager.Data.GetCombatStats(knight.Actor.Hash).guardStats.slashCut);
            Assert.IsFalse(shieldVisual.activeSelf);

            Submit(root, "loadout-tab-cores");
            Submit(root, $"loadout-core-{k_Core}");
            Assert.AreEqual(k_Core, loadout.CurrentCoreId);
            StringAssert.Contains("コア技", TechniqueText());
            StringAssert.Contains("溜め可", TechniqueText());
            StringAssert.Contains($"弱派生 {slash.attackName}", TechniqueText());
            StringAssert.Contains("強派生 踏み込み斬り", TechniqueText());
            Assert.AreSame(core, GameManager.Equipment.GetHolder(knight.Actor.Hash).Core);
            Submit(root, "loadout-core-clear");
            Assert.IsNull(GameManager.Equipment.GetHolder(knight.Actor.Hash).Core);
            StringAssert.Contains("踏み込み斬り", TechniqueText());
            Submit(root, $"loadout-core-{k_Core}");

            Submit(root, "loadout-tab-magic");
            Submit(root, "loadout-magic-slot-2");
            Submit(root, $"loadout-magic-{k_Spell}");
            Assert.AreEqual(2, loadout.ActiveSpellSlot);
            Assert.AreEqual(k_Spell, loadout.GetSpellId(2));
            Assert.AreEqual("枠 3　追尾弾", root.Q<Button>("loadout-magic-slot-2").text);
            Submit(root, "loadout-magic-clear");
            Assert.That(loadout.GetSpellId(2), Is.Negative);
            Submit(root, $"loadout-magic-{k_Spell}");

            Submit(root, "loadout-tab-growth");
            Label weight = root.Q<Label>("loadout-equipment-weight");
            Assert.IsNotNull(weight);
            Assert.AreEqual("重量 18 / 15", weight.text);
            Assert.AreEqual("残り 3 pt", root.Q<Label>("loadout-points").text);
            Submit(root, "loadout-stat-Vit");
            Assert.AreEqual("残り 2 pt", root.Q<Label>("loadout-points").text);
            Assert.AreEqual(1, progression.AllocatedStats.vit);
            Assert.AreEqual(startingHp + LevelUpLogic.k_HpPerVit, GameManager.Data.GetVitals(knight.Actor.Hash).maxHp);
            Submit(root, "loadout-stat-Str");
            Assert.AreEqual("重量 18 / 17", root.Q<Label>("loadout-equipment-weight").text);
            Cancel(root.Q<Button>("loadout-stat-Vit"));
            Assert.IsNull(root.Q("expedition-loadout"));
            Assert.AreEqual("Player", input.currentActionMap.name);

            input.SwitchCurrentControlScheme("Gamepad", gamepad);
            yield return HoldLoadout(gamepad);
            yield return null;
            Assert.AreEqual("UI", input.currentActionMap.name);
            Assert.AreEqual("残り 1 pt", root.Q<Label>("loadout-points").text);
            float timeScale = Time.timeScale;
            try
            {
                Time.timeScale = 0f;
                yield return null;

                Assert.That(root.Q("expedition-loadout"), Is.Not.Null);
                Assert.AreEqual("UI", input.currentActionMap.name);
                Submit(root, "loadout-stat-Vit");
                Assert.AreEqual(2, progression.AllocatedStats.vit);
                Cancel(root.Q<Button>("loadout-stat-Vit"));
                Assert.IsNull(root.Q("expedition-loadout"));
                Assert.AreEqual("Player", input.currentActionMap.name);
                Assert.AreEqual(0f, Time.timeScale);
            }
            finally { Time.timeScale = timeScale; }

            yield return HoldLoadout(gamepad);
            yield return null;
            Assert.AreEqual("UI", input.currentActionMap.name);
            Submit(root, "loadout-tab-shields");
            Submit(root, "loadout-close");
            Assert.AreEqual("Player", input.currentActionMap.name);

            SetField(loadout, "shields", System.Array.Empty<PlayerCombatLoadout3D.ShieldOption>());
            yield return HoldLoadout(gamepad);
            yield return null;
            Assert.AreEqual(DisplayStyle.None, root.Q<Button>("loadout-tab-shields").style.display.value);
            Assert.IsNull(root.Q<Button>("loadout-shield-clear"));
            Assert.IsNotNull(root.Q<Button>("loadout-weapon-slot-0"));
        }

        [UnityTest]
        public IEnumerator FieldCooperation_OnlyEquippedWarpOffersBothDestinationsOnKeyboardAndGamepad()
        {
            const int wardId = 4243;
            const int warpId = 4244;
            const string warpButton = "loadout-cooperation-4244";
            const string besideButton = "loadout-warp-beside-sister";
            const string behindButton = "loadout-warp-behind-locked-enemy";
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            EnableBatchInput();
            Keyboard keyboard = AddDevice<Keyboard>();
            Mouse mouse = AddDevice<Mouse>();
            Gamepad gamepad = AddDevice<Gamepad>();
            InputActionAsset bindings = InputActionAsset.FromJson(
                AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions").ToJson());
            _assets.Add(bindings);
            PlayerCombatLoadout3D loadout = CreateKnight(bindings, out _, out PlayerInput input, out _);
            var ward = Option<PlayerCombatLoadout3D.CooperationOption>(wardId, "反射盾");
            SetField(ward, "effectKind", PlayerCombatLoadout3D.CooperationEffectKind.ReflectionShield);
            SetField(ward, "shieldDuration", 1f);
            SetField(ward, "shieldRadius", 1f);
            var warp = Option<PlayerCombatLoadout3D.CooperationOption>(warpId, "連携ワープ");
            SetField(warp, "effectKind", PlayerCombatLoadout3D.CooperationEffectKind.Warp);
            SetField(loadout, "cooperationOptions", new[] { ward, warp });
            SetField(loadout, "startingCooperationId", wardId);
            Assert.AreEqual(1, GameManager.Inventory.Add(wardId, ItemCategory.CompanionMagic, 1, 1));
            _knightObject.SetActive(true);
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            UIDocument document = CreatePanel(loadout);
            yield return null;
            VisualElement root = document.rootVisualElement;

            Tap(keyboard, new KeyboardState(Key.Tab), new KeyboardState());
            yield return null;
            Submit(root, "loadout-tab-cooperation");
            Assert.IsNull(root.Q<Button>(warpButton));
            Assert.That(root.Q<Label>("loadout-warp-hint")?.text, Does.Contain("連携ワープ").And.Contain("商人"));
            Assert.IsNull(root.Q<Button>(besideButton));
            Assert.AreEqual(1, GameManager.Inventory.Add(warpId, ItemCategory.CompanionMagic, 1, 1));
            Submit(root, "loadout-tab-cooperation");
            Assert.IsNotNull(root.Q<Button>(warpButton));
            Assert.IsNull(root.Q("loadout-warp-hint"));
            Assert.IsNull(root.Q<Button>(behindButton), "Owning the warp alone must not expose its settings.");

            Submit(root, warpButton);
            Assert.AreEqual("シスターのそば（選択中）", root.Q<Button>(besideButton).text);
            Submit(root, "loadout-coop-step-add");
            Submit(root, "loadout-coop-step-primary-0");
            Assert.That(root.Q<Button>("loadout-coop-step-primary-0").text, Does.Contain("ロック中の敵"));
            Submit(root, "loadout-coop-step-add");
            Submit(root, "loadout-coop-step-backup-1");
            Assert.IsNotNull(root.Q<Button>("loadout-coop-step-primary-1"));
            Submit(root, "loadout-coop-step-remove-1");
            Submit(root, "loadout-coop-step-remove-0");
            Assert.IsNull(root.Q<Button>("loadout-coop-step-primary-0"));

            Assert.AreEqual("ロック中の敵の背後", root.Q<Button>(behindButton).text);
            Submit(root, behindButton);
            Assert.AreEqual(CooperationWarpDestination.BehindLockedEnemy, loadout.CurrentWarpDestination);
            Assert.AreEqual("ロック中の敵の背後（選択中）", root.Q<Button>(behindButton).text);
            Cancel(root.Q<Button>(behindButton));

            input.SwitchCurrentControlScheme("Gamepad", gamepad);
            yield return HoldLoadout(gamepad);
            yield return null;
            Assert.AreEqual("UI", input.currentActionMap.name);
            Assert.AreEqual("ロック中の敵の背後（選択中）", root.Q<Button>(behindButton).text);
            Submit(root, besideButton);
            Assert.AreEqual(CooperationWarpDestination.BesideSister, loadout.CurrentWarpDestination);
            Assert.AreEqual("シスターのそば（選択中）", root.Q<Button>(besideButton).text);
            Submit(root, "loadout-cooperation-4243");
            Assert.IsNull(root.Q<Button>(besideButton));
            Assert.IsNull(root.Q<Button>(behindButton));

            Submit(root, warpButton);
            Assert.AreEqual(1, GameManager.Inventory.Remove(warpId, 1));
            Submit(root, behindButton);
            Assert.AreEqual(CooperationWarpDestination.BesideSister, loadout.CurrentWarpDestination);
            Assert.IsNull(root.Q<Button>(behindButton), "A stale button cannot change the setting after losing the item.");
            Assert.AreEqual(1, GameManager.Inventory.Add(warpId, ItemCategory.CompanionMagic, 1, 1));
            yield return null;
            Button focusedDestination = root.Q<Button>(besideButton);
            Assert.IsNotNull(focusedDestination);
            focusedDestination.Focus();
            Assert.IsTrue(loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            yield return null;
            yield return null;
            Assert.AreSame(root.Q<Button>(besideButton), root.panel.focusController.focusedElement,
                "Changing the selected destination externally must preserve the focused button.");

            Assert.IsTrue(loadout.TryEquipCooperation(wardId));
            yield return null;
            yield return null;
            Assert.IsNull(root.Q<Button>(besideButton), "An open page must hide the destination when the equipped action changes.");
            Assert.AreSame(root.Q<Button>("loadout-tab-cooperation"), root.panel.focusController.focusedElement);
            Cancel(root.Q<Button>("loadout-cooperation-4243"));
            Assert.AreEqual("Player", input.currentActionMap.name);
        }

        private void EnableBatchInput()
        {
            InputSettings settings = InputSystem.settings;
            _previousEditorInputBehavior = settings.editorInputBehaviorInPlayMode;
            _previousBackgroundBehavior = settings.backgroundBehavior;
            _previousRunInBackground = Application.runInBackground;
            _restoreInputSettings = true;
            // Batch mode has no focused Game View, so synthetic keyboard events need player routing.
            Application.runInBackground = true;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        }

        private TDevice AddDevice<TDevice>() where TDevice : InputDevice
        {
            TDevice device = InputSystem.AddDevice<TDevice>();
            _devices.Add(device);
            return device;
        }

        [UnityTest]
        public IEnumerator FieldGrowth_AllocatedEndAndEquipmentRecomputeStaminaWithoutRefilling()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            string actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions").ToJson();
            EnableBatchInput();
            Keyboard keyboard = AddDevice<Keyboard>();
            Mouse mouse = AddDevice<Mouse>();
            InputActionAsset bindings = InputActionAsset.FromJson(actions);
            _assets.Add(bindings);
            PlayerCombatLoadout3D loadout = CreateKnight(bindings, out CharacterActor3D knight,
                out PlayerInput input, out PlayerProgression3D progression);
            Game.Core.CharacterInfo definition = knight.Definition;
            definition.baseAttributes = new StatModifier { end = 5 };
            definition.maxStamina = 100f;
            definition.staminaRecoveryRate = 5f;
            definition.staminaRecoveryDelay = 1f;

            // 追加の作者設定がない修正前も、実際の配分と結果の比較まで実行する。
            typeof(Game.Core.CharacterInfo).GetField("maxStaminaPerEnd")?.SetValue(definition, 3f);
            typeof(Game.Core.CharacterInfo).GetField("staminaRecoveryRatePerEnd")?.SetValue(definition, 2f);

            _knightObject.SetActive(true);
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            UIDocument document = CreatePanel(loadout);
            yield return null;

            int owner = knight.Actor.Hash;
            SaveManager saves = GameManager.Saves;
            Assert.IsNotNull(saves.Save(0));
            AssertStamina(100f, 5f, 100f);
            Assert.IsTrue(progression.TryAwardExploration("end-ui-test.discovery", 100));
            GameManager.Data.GetResources(owner).currentStamina = 40f;
            Tap(keyboard, new KeyboardState(Key.Tab), new KeyboardState());
            yield return null;
            VisualElement root = document.rootVisualElement;
            Assert.AreEqual("UI", input.currentActionMap.name);
            Submit(root, "loadout-tab-growth");
            Submit(root, "loadout-stat-End");
            Assert.AreEqual(1, progression.AllocatedStats.end);
            AssertStamina(103f, 7f, 40f);
            Submit(root, "loadout-close");

            knight.RecoverStamina(0.1f, dodging: false);
            AssertStamina(103f, 7f, 40f);
            knight.RecoverStamina(2f, dodging: false);
            AssertStamina(103f, 7f, 47f);

            EquipmentDefinition core = Gear(EquipSlot.Core);
            SetField(core, "_statModifiers", new EquipmentStatModifiers
            {
                attributes = new StatModifier { end = 2 }, bonusStamina = 4f,
            });
            GameManager.Equipment.Equip(owner, core);
            AssertStamina(113f, 11f, 47f);
            GameManager.Equipment.Unequip(owner, EquipSlot.Core);
            AssertStamina(103f, 7f, 47f);

            Assert.IsNotNull(saves.Save(1));
            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual(0, progression.AllocatedStats.end);
            AssertStamina(100f, 5f, 47f);
            Assert.IsTrue(saves.Load(1));
            Assert.AreEqual(1, progression.AllocatedStats.end);
            AssertStamina(103f, 7f, 47f);

            void AssertStamina(float max, float recoveryRate, float current)
            {
                CharacterVitals vitals = GameManager.Data.GetVitals(owner);
                Assert.That(vitals.maxStamina, Is.EqualTo(max).Within(0.001f));
                Assert.That(vitals.staminaRecoveryRate, Is.EqualTo(recoveryRate).Within(0.001f));
                Assert.That(vitals.currentStamina, Is.EqualTo(current).Within(0.001f));
            }
        }

        private PlayerCombatLoadout3D CreateKnight(InputActionAsset actions, out CharacterActor3D knight,
            out PlayerInput input, out PlayerProgression3D progression)
        {
            _knightObject = new GameObject("Loadout test knight");
            _knightObject.SetActive(false);
            knight = _knightObject.AddComponent<CharacterActor3D>();
            Game.Core.CharacterInfo character = TestSceneHelper.CreateTestCharacterInfo();
            _assets.Add(character);
            knight.SetCharacterInfoForTest(character);
            input = _knightObject.AddComponent<PlayerInput>();
            input.actions = actions;
            input.defaultActionMap = "Player";
            input.neverAutoSwitchControlSchemes = true;
            progression = _knightObject.AddComponent<PlayerProgression3D>();
            return _knightObject.AddComponent<PlayerCombatLoadout3D>();
        }

        private UIDocument CreatePanel(PlayerCombatLoadout3D loadout)
        {
            _hud = new GameObject("Expedition loadout panel");
            _hud.SetActive(false);
            UIDocument document = _hud.AddComponent<UIDocument>();
            document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/MyAsset/UI/GamePanelSettings.asset");
            ExpeditionLoadoutPanel3D panel = _hud.AddComponent<ExpeditionLoadoutPanel3D>();
            SetField(panel, "loadout", loadout);
            SetField(panel, "preparationTemplate", AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/MyAsset/UI/ExpeditionPreparationTabs.uxml"));
            _hud.SetActive(true);
            return document;
        }

        private EquipmentDefinition Gear(EquipSlot slot)
        {
            EquipmentDefinition definition = ScriptableObject.CreateInstance<EquipmentDefinition>();
            _assets.Add(definition);
            SetField(definition, "_slot", slot);
            return definition;
        }

        private static T Option<T>(int itemId, string title, EquipmentDefinition equipment = null, AttackInfo attack = null)
        {
            object option = System.Activator.CreateInstance(typeof(T));
            SetField(option, "itemId", itemId);
            SetField(option, "displayName", title);
            if (equipment != null) { SetField(option, "equipment", equipment); }
            if (attack != null) { SetField(option, "attack", attack); }
            return (T)option;
        }

        private static void SetField(object target, string name, object value)
            => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);

        private static IEnumerator HoldLoadout(Gamepad gamepad)
        {
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.Select));
            InputSystem.Update();
            yield return new WaitForSecondsRealtime(.42f);
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            InputSystem.Update();
        }

        private static void Tap<TState>(InputDevice device, TState pressed, TState released) where TState : struct, IInputStateTypeInfo
        {
            InputSystem.QueueStateEvent(device, pressed);
            InputSystem.Update();
            InputSystem.QueueStateEvent(device, released);
            InputSystem.Update();
        }

        private static void Submit(VisualElement root, string id)
        {
            Button button = root.Q<Button>(id);
            Assert.IsNotNull(button, id);
            Assert.IsTrue(button.enabledInHierarchy, id);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        private static void Cancel(Button button)
        {
            Assert.IsNotNull(button);
            using NavigationCancelEvent cancel = NavigationCancelEvent.GetPooled();
            cancel.target = button;
            button.SendEvent(cancel);
        }
    }
}
#endif
