#if UNITY_EDITOR
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionShop3DPlayTests
    {
        private const int k_ItemId = 1702;
        private const int k_BuyPrice = 25;
        private const int k_SellPrice = 10;
        private const int k_StartingBalance = 87;

        private readonly InputTestFixture _devices = new ProjectWideInputTestFixture();
        private bool _mockDevices;
        private Scene _room;
        private Scene _originalScene;
        private InputActionAsset _actions;
        private Keyboard _keyboard;
        private PlayerInput _input;
        private CharacterActor3D _knight;
        private Game.Core.CharacterInfo _info;
        private readonly System.Collections.Generic.List<Game.Core.CharacterInfo> _rewardDefinitions = new();
        private UIDocument _document;
        private NpcInteraction3D _merchant;
        private ExpeditionShopCatalog3D _catalog;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;

            InputActionAsset source = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions");
            Assert.IsNotNull(source);
            string shippedActions = source.ToJson();
            _devices.Setup();
            _mockDevices = true;
            _actions = InputActionAsset.FromJson(shippedActions);
            _keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();

            _originalScene = SceneManager.GetActiveScene();
            _room = SceneManager.CreateScene(nameof(ExpeditionShop3DPlayTests), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            Assert.IsTrue(SceneManager.SetActiveScene(_room));
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;

            GameObject floor = new GameObject("Shop floor");
            floor.transform.position = Vector3.down * 0.5f;
            floor.AddComponent<BoxCollider>().size = new Vector3(12f, 1f, 12f);
            GameObject body = new GameObject("Shop knight");
            body.SetActive(false);
            CharacterController controller = body.AddComponent<CharacterController>();
            controller.center = Vector3.up * 0.8f;
            controller.height = 1.6f;
            controller.radius = 0.3f;
            _knight = body.AddComponent<CharacterActor3D>();
            _info = TestSceneHelper.CreateTestCharacterInfo();
            _knight.SetCharacterInfoForTest(_info);
            _input = body.AddComponent<PlayerInput>();
            _input.actions = _actions;
            _input.defaultActionMap = "Player";
            _input.neverAutoSwitchControlSchemes = true;
            PlayerCharacterInput3D adapter = body.AddComponent<PlayerCharacterInput3D>();

            GameObject hud = new GameObject("Shop panel");
            hud.SetActive(false);
            _document = hud.AddComponent<UIDocument>();
            _document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/MyAsset/UI/GamePanelSettings.asset");
            Assert.IsNotNull(_document.panelSettings);
            ExpeditionShopPanel3D panel = hud.AddComponent<ExpeditionShopPanel3D>();

            GameObject merchant = new GameObject("Shop merchant");
            merchant.SetActive(false);
            merchant.transform.position = Vector3.forward;
            _merchant = merchant.AddComponent<NpcInteraction3D>();
            SetField(_merchant, "interactionType", InteractionType.Shop);
            ExpeditionShop3D shop = merchant.AddComponent<ExpeditionShop3D>();
            _catalog = ScriptableObject.CreateInstance<ExpeditionShopCatalog3D>();
            SetField(_catalog, "listings", new[]
            {
                new ExpeditionShopCatalog3D.Listing(k_ItemId, ItemCategory.Consumable, "回復薬", k_BuyPrice, 3),
            });
            SetField(shop, "catalog", _catalog);
            SetField(shop, "panel", panel);
            SetField(adapter, "interactionTargets", new[] { _merchant });

            hud.SetActive(true);
            merchant.SetActive(true);
            body.SetActive(true);
            _input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, mouse);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_originalScene.isLoaded) { SceneManager.SetActiveScene(_originalScene); }
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            if (_catalog != null) { Object.Destroy(_catalog); }
            if (_actions != null) { Object.Destroy(_actions); }
            if (_info != null) { Object.Destroy(_info); }
            foreach (Game.Core.CharacterInfo definition in _rewardDefinitions) { Object.Destroy(definition); }
            _rewardDefinitions.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
            if (_mockDevices)
            {
                _devices.TearDown();
                _mockDevices = false;
            }
        }

        [UnityTest]
        public IEnumerator Shop_WhenAnAllyDefeatsAnEnemyRefreshesBalanceWithoutReopening()
        {
            PlayerProgression3D growth = _knight.gameObject.AddComponent<PlayerProgression3D>();
            CharacterActor3D sister = AddRewardActor("Sister", CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = AddRewardActor("Shop reward", CharacterBelong.Enemy, CharacterFeature.Minion);
            SetField(growth, "companion", sister);
            DefeatExperience3D reward = enemy.gameObject.AddComponent<DefeatExperience3D>();
            SetField(reward, "currencyMin", 35);
            SetField(reward, "currencyMax", 35);
            yield return null;
            OpenFromMerchant();
            AssertShopShowsBalance(0);
            AttackMotionData motion = new AttackMotionData { attackElement = Element.Slash, motionValue = 100f };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(sister.ObjectHash, motion, GameManager.Data, GameManager.Actors, out AttackContext captured));
            DamageData hit = CombatDataHelper.BuildDamageData(sister.ObjectHash, enemy.ObjectHash, motion, captured.AttackStats);
            captured.ApplyTo(ref hit, enemy.Actor);
            Assert.IsTrue(enemy.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, sister.transform.position).isKill);
            yield return null;
            yield return null;
            AssertShopShowsBalance(35);
            Submit(ButtonNamed("shop-close"));
            OpenFromMerchant();
            AssertShopShowsBalance(35);
            Submit(ButtonNamed("shop-buy-0"));
            AssertShopShowsBalance(35 - k_BuyPrice);
        }

        private CharacterActor3D AddRewardActor(string actorName, CharacterBelong side, CharacterFeature role)
        {
            GameObject body = new GameObject(actorName);
            body.SetActive(false);
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(side, role);
            _rewardDefinitions.Add(info);
            actor.SetCharacterInfoForTest(info);
            body.SetActive(true);
            return actor;
        }

        [UnityTest]
        public IEnumerator Shop_WhenKnightTradesFromTheMerchant_RestoresBalanceAndExactItemInTheSameSlot()
        {
            GameManager.Currency.Add(k_StartingBalance);
            Assert.That(GameManager.Inventory.Add(k_ItemId, ItemCategory.Material, 2, 3), Is.EqualTo(2));
            Assert.IsTrue(_merchant.CanInteract(_knight.Actor.Hash));
            Assert.IsFalse(ShopIsVisible());

            PressInteract(true);
            Assert.IsFalse(ShopIsVisible());
            _devices.currentTime += InputSystem.settings.defaultHoldTime + 0.05;
            InputSystem.Update();
            PressInteract(false);
            yield return new WaitForFixedUpdate();

            AssertShopShowsBalance(k_StartingBalance);
            Submit(ButtonNamed("shop-buy-0"));
            AssertTradeState(k_StartingBalance - k_BuyPrice, 1, 2);
            Submit(ButtonNamed("shop-buy-0"));
            Submit(ButtonNamed("shop-sell-0"));
            const int savedBalance = k_StartingBalance - 2 * k_BuyPrice + k_SellPrice;
            AssertTradeState(savedBalance, 1, 2);
            AssertShopShowsBalance(savedBalance);
            Assert.That(GameManager.Saves.Save(0), Is.Not.Null);

            Button previousBuyButton = ButtonNamed("shop-buy-0");
            GameManager.Saves.SetSlotData(1, new SaveSlotData(1));
            Assert.IsTrue(GameManager.Saves.Load(1));
            AssertTradeState(0, 0, 0);
            GameManager.Currency.Add(k_StartingBalance);
            SubmitIfAvailable(previousBuyButton);
            AssertTradeState(k_StartingBalance, 0, 0);
            yield return null;
            Assert.IsFalse(ShopIsVisible());

            Assert.IsTrue(GameManager.Saves.Load(0));
            AssertTradeState(savedBalance, 1, 2);
            OpenFromMerchant();
            AssertShopShowsBalance(savedBalance);
            Submit(ButtonNamed("shop-close"));
            Assert.IsFalse(ShopIsVisible());
        }

        [UnityTest]
        public IEnumerator Shop_WhenBalanceOrInventoryCapacityIsInsufficient_LeavesBothUnchanged()
        {
            const int shortBalance = k_BuyPrice - 1;
            GameManager.Currency.Add(k_BuyPrice);
            OpenFromMerchant();
            AssertShopShowsBalance(k_BuyPrice);
            Button affordable = ButtonNamed("shop-buy-0");
            Assert.IsTrue(affordable.enabledInHierarchy);
            Assert.IsTrue(GameManager.Currency.TrySpend(1));
            SubmitIfAvailable(affordable);
            SubmitIfAvailable(ButtonNamed("shop-sell-0"));
            AssertTradeState(shortBalance, 0, 0);
            Submit(ButtonNamed("shop-close"));

            GameManager.Currency.Add(k_StartingBalance - shortBalance);
            OpenFromMerchant();
            AssertShopShowsBalance(k_StartingBalance);
            Button withRoom = ButtonNamed("shop-buy-0");
            Assert.IsTrue(withRoom.enabledInHierarchy);
            InventoryManager inventory = GameManager.Inventory;
            for (int index = 0; index < InventoryManager.k_MaxSlotCount; index++)
            {
                Assert.That(inventory.Add(3000 + index, ItemCategory.Material, 1, 1), Is.EqualTo(1));
            }
            SubmitIfAvailable(withRoom);
            AssertTradeState(k_StartingBalance, 0, 0);
            Assert.That(inventory.ItemCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));
            Assert.That(inventory.GetCount(3000, ItemCategory.Material), Is.EqualTo(1));

            Assert.That(inventory.Remove(3000, 1), Is.EqualTo(1));
            Submit(ButtonNamed("shop-close"));
            OpenFromMerchant();
            Submit(ButtonNamed("shop-buy-0"));
            AssertTradeState(k_StartingBalance - k_BuyPrice, 1, 0);
            Assert.That(inventory.ItemCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Shop_DefinitionListingUsesCanonicalItemWhilePreservingFiniteStockAndPrice()
        {
            ConsumableDefinition potion = AssetDatabase.LoadAssetAtPath<ConsumableDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_HealingDraught3D.asset");
            Assert.IsNotNull(potion);
            ExpeditionShop3D shop = _merchant.GetComponent<ExpeditionShop3D>();
            SetField(shop, "storeId", "defined-test-stock");
            object defined = new ExpeditionShopCatalog3D.Listing(k_ItemId, ItemCategory.Material, "Raw legacy fallback", 25, 1);
            SetField(defined, "hasLimitedStock", true);
            SetField(defined, "stockLimit", 1);
            SetField(defined, "listingId", "fixed-potion-stock");
            typeof(ExpeditionShopCatalog3D.Listing).GetField("useConsumableDefinition", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(defined, true);
            typeof(ExpeditionShopCatalog3D.Listing).GetField("consumable", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(defined, potion);

            object broken = new ExpeditionShopCatalog3D.Listing(k_ItemId, ItemCategory.Consumable, "Broken reference", 20, 99);
            typeof(ExpeditionShopCatalog3D.Listing).GetField("useConsumableDefinition", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(broken, true);
            var resolved = (ExpeditionShopCatalog3D.Listing)defined;
            Assert.That(resolved.MaxStack, Is.EqualTo(potion.MaxStack));
            SetField(_catalog, "listings", new[] { resolved, (ExpeditionShopCatalog3D.Listing)broken });
            GameManager.Currency.Add(60);
            GameManager.Inventory.Add(potion.ItemId, ItemCategory.Consumable, potion.MaxStack - 1, potion.MaxStack);
            OpenFromMerchant();
            Label row = _document.rootVisualElement.Q<Label>("shop-owned-0");
            Assert.That(row.text, Is.EqualTo($"{potion.DisplayName}　所持 {potion.MaxStack - 1}　在庫 1"));
            Assert.IsNull(_document.rootVisualElement.Q<Button>("shop-buy-1"));
            Button buy = ButtonNamed("shop-buy-0");
            Assert.That(buy.text, Is.EqualTo("買う 25"));
            Submit(buy);
            Assert.AreEqual(35, GameManager.Currency.Balance);
            Assert.AreEqual(potion.MaxStack, GameManager.Inventory.GetConsumableCount(potion.ItemId));
            var stack = GameManager.Inventory.GetByCategory(ItemCategory.Consumable)[0];
            Assert.AreEqual(potion.MaxStack, stack.maxStack);
            Assert.AreEqual(0, GameManager.Inventory.GetCount(k_ItemId, ItemCategory.Material));
            Assert.IsFalse(buy.enabledInHierarchy);
            Submit(ButtonNamed("shop-close"));
            OpenFromMerchant();
            Assert.IsFalse(ButtonNamed("shop-buy-0").enabledInHierarchy);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Shop_FiniteStockSurvivesReopeningAndSlotLoadWithoutSharingAcrossStores()
        {
            ExpeditionShop3D firstShop = _merchant.GetComponent<ExpeditionShop3D>();
            SetField(firstShop, "storeId", "supply-north");
            object listing = new ExpeditionShopCatalog3D.Listing(k_ItemId, ItemCategory.Consumable, "回復薬", k_BuyPrice, 3);
            SetField(listing, "hasLimitedStock", true);
            SetField(listing, "stockLimit", 1);
            SetField(listing, "listingId", "draught");
            SetField(_catalog, "listings", new[] { (ExpeditionShopCatalog3D.Listing)listing });
            GameManager.Currency.Add(k_BuyPrice - 1);
            OpenFromMerchant();
            Button buy = ButtonNamed("shop-buy-0");
            Submit(buy);
            AssertTradeState(k_BuyPrice - 1, 0, 0);
            Assert.IsTrue(buy.enabledInHierarchy);

            GameManager.Currency.Add(k_StartingBalance - k_BuyPrice + 1);
            for (int index = 0; index < InventoryManager.k_MaxSlotCount; index++)
            {
                Assert.That(GameManager.Inventory.Add(3000 + index, ItemCategory.Material, 1, 1), Is.EqualTo(1));
            }
            Submit(buy);
            AssertTradeState(k_StartingBalance, 0, 0);
            Assert.IsTrue(buy.enabledInHierarchy);
            Assert.That(GameManager.Inventory.Remove(3000, 1), Is.EqualTo(1));

            Submit(buy);
            AssertTradeState(k_StartingBalance - k_BuyPrice, 1, 0);
            Assert.IsFalse(buy.enabledInHierarchy);
            SubmitIfAvailable(buy);
            AssertTradeState(k_StartingBalance - k_BuyPrice, 1, 0);
            Submit(ButtonNamed("shop-sell-0"));
            Assert.IsFalse(buy.enabledInHierarchy, "売却は補充しない");
            Submit(ButtonNamed("shop-close"));

            OpenFromMerchant();
            Assert.IsFalse(ButtonNamed("shop-buy-0").enabledInHierarchy);
            Submit(ButtonNamed("shop-close"));
            SaveSlotData exhausted = GameManager.Saves.Save(0);
            Assert.IsNotNull(exhausted);

            GameObject other = new GameObject("Other shop merchant");
            other.transform.position = _merchant.transform.position;
            NpcInteraction3D otherInteraction = other.AddComponent<NpcInteraction3D>();
            SetField(otherInteraction, "interactionType", InteractionType.Shop);
            ExpeditionShop3D otherShop = other.AddComponent<ExpeditionShop3D>();
            SetField(otherShop, "storeId", "supply-south");
            SetField(otherShop, "catalog", _catalog);
            SetField(otherShop, "panel", _document.GetComponent<ExpeditionShopPanel3D>());
            otherInteraction.Interact(_knight.Actor.Hash);
            Assert.IsTrue(ButtonNamed("shop-buy-0").enabledInHierarchy);
            Submit(ButtonNamed("shop-close"));

            GameManager.Saves.SetSlotData(1, new SaveSlotData(1));
            Assert.IsTrue(GameManager.Saves.Load(1));
            OpenFromMerchant();
            Assert.IsTrue(ButtonNamed("shop-buy-0").enabledInHierarchy, "旧セーブには有限在庫の記録がない");
            Submit(ButtonNamed("shop-close"));

            string directory = Path.Combine(Path.GetTempPath(), "CaveShopStock-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var store = new SaveDataStore(directory);
                Assert.IsTrue(store.TryWriteToDisk(exhausted));
                SaveSlotData fromDisk = store.ReadFromDisk(0);
                Assert.IsNotNull(fromDisk);
                GameManager.Saves.SetSlotData(0, fromDisk);
                Assert.IsTrue(GameManager.Saves.Load(0));
                OpenFromMerchant();
                Assert.IsFalse(ButtonNamed("shop-buy-0").enabledInHierarchy);
                AssertTradeState(k_StartingBalance - k_BuyPrice + k_SellPrice, 0, 0);
            }
            finally
            {
                if (Directory.Exists(directory)) { Directory.Delete(directory, true); }
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator Shop_WhenInputOrActorLifetimeChanges_RejectsPreviouslyOpenedControls()
        {
            GameManager.Currency.Add(k_StartingBalance);
            OpenFromMerchant();
            Button beforeMapSwitch = ButtonNamed("shop-buy-0");
            _input.SwitchCurrentActionMap("Player");
            _input.SwitchCurrentActionMap("UI");
            Submit(beforeMapSwitch);
            AssertTradeState(k_StartingBalance, 0, 0);
            Assert.IsFalse(ShopIsVisible());
            Assert.That(_input.currentActionMap.name, Is.EqualTo("UI"));

            _input.SwitchCurrentActionMap("Player");
            OpenFromMerchant();
            Button beforeRegistration = ButtonNamed("shop-buy-0");
            ActorRef previousActor = _knight.Actor;
            _knight.enabled = false;
            _knight.enabled = true;
            Assert.That(_knight.Actor, Is.Not.EqualTo(previousActor));
            Submit(beforeRegistration);
            AssertTradeState(k_StartingBalance, 0, 0);
            Assert.IsFalse(ShopIsVisible());
            Assert.That(_input.currentActionMap.name, Is.EqualTo("Player"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Shop_WhenInputIsSuspended_ClosesAndReturnsToGameplayWhenInputResumes()
        {
            GameManager.Currency.Add(k_StartingBalance);
            OpenFromMerchant();
            _input.DeactivateInput();
            yield return null;
            Assert.IsFalse(ShopIsVisible());
            Assert.IsFalse(_input.inputIsActive);
            _input.ActivateInput();
            Assert.That(_input.currentActionMap.name, Is.EqualTo("Player"));

            OpenFromMerchant();
            Button beforeSuspension = ButtonNamed("shop-buy-0");
            _input.DeactivateInput();
            _input.ActivateInput();
            Submit(beforeSuspension);
            AssertTradeState(k_StartingBalance, 0, 0);
            Assert.IsFalse(ShopIsVisible());
            Assert.That(_input.currentActionMap.name, Is.EqualTo("Player"));
        }

        [UnityTest]
        public IEnumerator Shop_PurchaseFlagsUseMerchantSceneAndRejectAStaleBuyWithoutBlockingSales()
        {
            const int allItem = k_ItemId + 1;
            const int anyItem = k_ItemId + 2;
            const string globalId = "test.shop.global";
            const string localId = "test.shop.local";
            const string otherMap = "test.other-shop-area";
            FlagCondition global = new FlagCondition(FlagConditionScope.Global, globalId);
            FlagCondition local = new FlagCondition(FlagConditionScope.MapLocal, localId);
            SetField(_catalog, "listings", new[]
            {
                new ExpeditionShopCatalog3D.Listing(k_ItemId, ItemCategory.Consumable, "通常品", k_BuyPrice, 3),
                new ExpeditionShopCatalog3D.Listing(allItem, ItemCategory.Consumable, "両方の条件", k_BuyPrice, 3,
                    new FlagConditionSet(FlagConditionMode.All, global, local)),
                new ExpeditionShopCatalog3D.Listing(anyItem, ItemCategory.Consumable, "いずれかの条件", k_BuyPrice, 3,
                    new FlagConditionSet(FlagConditionMode.Any, global, local)),
            });

            FlagManager flags = GameManager.Flags;
            SaveManager saves = GameManager.Saves;
            InventoryManager inventory = GameManager.Inventory;
            CurrencyManager currency = GameManager.Currency;
            currency.Add(k_StartingBalance);
            Assert.That(inventory.Add(allItem, ItemCategory.Consumable, 1, 3), Is.EqualTo(1));
            flags.SwitchMap(otherMap);
            flags.SetLocalFlag(otherMap, localId, true);
            Assert.That(saves.Save(0), Is.Not.Null);
            OpenFromMerchant();

            Button standard = ButtonNamed("shop-buy-0");
            Button all = ButtonNamed("shop-buy-1");
            Button any = ButtonNamed("shop-buy-2");
            Assert.That(standard.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(all.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(any.style.display.value, Is.EqualTo(DisplayStyle.None));

            flags.SetGlobalFlag(globalId, true);
            yield return null;
            Assert.That(all.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(any.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            flags.SetLocalFlag(_room.name, localId, true);
            yield return null;
            Assert.That(all.style.display.value, Is.Not.EqualTo(DisplayStyle.None));

            flags.SetGlobalFlag(globalId, false);
            Submit(all);
            Assert.That(inventory.GetCount(allItem, ItemCategory.Consumable), Is.EqualTo(1));
            Assert.That(currency.Balance, Is.EqualTo(k_StartingBalance));
            Submit(ButtonNamed("shop-sell-1"));
            Assert.That(inventory.GetCount(allItem, ItemCategory.Consumable), Is.Zero);
            Assert.That(currency.Balance, Is.EqualTo(k_StartingBalance + k_SellPrice));

            flags.SetGlobalFlag(globalId, true);
            yield return null;
            Submit(all);
            Assert.That(inventory.GetCount(allItem, ItemCategory.Consumable), Is.EqualTo(1));
            Assert.That(currency.Balance, Is.EqualTo(k_StartingBalance + k_SellPrice - k_BuyPrice));
            Assert.That(saves.Save(1), Is.Not.Null);
            Assert.IsTrue(saves.Load(0));
            SubmitIfAvailable(all);
            Assert.That(currency.Balance, Is.EqualTo(k_StartingBalance));
            yield return null;
            Assert.IsFalse(ShopIsVisible());
            OpenFromMerchant();
            Assert.That(ButtonNamed("shop-buy-1").style.display.value, Is.EqualTo(DisplayStyle.None));
            Submit(ButtonNamed("shop-close"));

            Assert.IsTrue(saves.Load(1));
            OpenFromMerchant();
            Assert.That(ButtonNamed("shop-buy-1").style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Submit(ButtonNamed("shop-close"));
        }

        [UnityTest]
        public IEnumerator Shop_SoldItemCanBeBoughtBackAtTheSalePriceUntilALoad()
        {
            GameManager.Currency.Add(k_StartingBalance);
            Assert.That(GameManager.Saves.Save(0), Is.Not.Null);
            OpenFromMerchant();
            Assert.IsNull(ShopRoot.Q<Button>("shop-buyback-0"));
            Submit(ButtonNamed("shop-buy-0"));
            Submit(ButtonNamed("shop-sell-0"));
            const int afterSale = k_StartingBalance - k_BuyPrice + k_SellPrice;
            AssertTradeState(afterSale, 0, 0);
            StringAssert.Contains(k_SellPrice.ToString(CultureInfo.InvariantCulture), ButtonNamed("shop-buyback-0").text);

            Submit(ButtonNamed("shop-close"));
            yield return null;
            OpenFromMerchant();
            Submit(ButtonNamed("shop-buyback-0"));
            AssertTradeState(afterSale - k_SellPrice, 1, 0);
            AssertShopShowsBalance(afterSale - k_SellPrice);
            Assert.IsNull(ShopRoot.Q<Button>("shop-buyback-0"), "買い戻した品は一覧から消える");

            Submit(ButtonNamed("shop-sell-0"));
            Assert.IsNotNull(ShopRoot.Q<Button>("shop-buyback-0"));
            Submit(ButtonNamed("shop-close"));
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return null;
            OpenFromMerchant();
            Assert.IsNull(ShopRoot.Q<Button>("shop-buyback-0"), "ロードすると買い戻せない");
            Submit(ButtonNamed("shop-close"));
        }

        private VisualElement ShopRoot => _document.rootVisualElement.Q<VisualElement>("expedition-shop");

        private bool ShopIsVisible()
        {
            VisualElement shop = ShopRoot;
            return shop != null && shop.visible && shop.style.display.value != DisplayStyle.None;
        }

        private void OpenFromMerchant()
        {
            IInteractable merchant = _merchant;
            Assert.IsTrue(merchant.CanInteract(_knight.Actor.Hash));
            merchant.Interact(_knight.Actor.Hash);
        }

        private void AssertShopShowsBalance(int expected)
        {
            Assert.IsTrue(ShopIsVisible());
            Label balance = ShopRoot.Q<Label>("shop-balance");
            Assert.IsNotNull(balance);
            Assert.That(balance.text, Does.Contain(expected.ToString(CultureInfo.InvariantCulture)));
            Assert.IsNotNull(ShopRoot.Q<Label>("shop-status"));
        }

        private static void AssertTradeState(int balance, int consumables, int materials)
        {
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(balance));
            Assert.That(GameManager.Inventory.GetCount(k_ItemId, ItemCategory.Consumable), Is.EqualTo(consumables));
            Assert.That(GameManager.Inventory.GetCount(k_ItemId, ItemCategory.Material), Is.EqualTo(materials));
        }

        private Button ButtonNamed(string name)
        {
            Button button = ShopRoot?.Q<Button>(name);
            Assert.IsNotNull(button, name);
            return button;
        }

        private static void Submit(Button button)
        {
            Assert.IsTrue(button.enabledInHierarchy);
            Assert.IsNotNull(button.panel);
            using NavigationSubmitEvent evt = NavigationSubmitEvent.GetPooled();
            evt.target = button;
            button.SendEvent(evt);
        }

        private static void SubmitIfAvailable(Button button)
        {
            if (button.panel != null && button.enabledInHierarchy) { Submit(button); }
        }

        private void PressInteract(bool pressed)
        {
            InputSystem.QueueStateEvent(_keyboard, pressed ? new KeyboardState(Key.E) : new KeyboardState());
            InputSystem.Update();
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, name);
            field.SetValue(target, value);
        }
    }
}
#endif
