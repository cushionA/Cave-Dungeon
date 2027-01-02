#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using Unity.PerformanceTesting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private const string k_Mock = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private const string k_PassageA = "Assets/Scenes/StreamingAreaA3DTestScene.unity";
        private const string k_PassageB = "Assets/Scenes/StreamingAreaB3DTestScene.unity";
        private readonly HashSet<GameObject> _existingVendorSaves = new HashSet<GameObject>();
        private Scene _mock;
        private string _saveDirectory;
        private InputTestFixture _pickupDevices;
        private InputActionAsset _pickupActions;
        private readonly List<InputDevice> _devicesBeforeLoad = new();

        [UnityTearDown]
        public IEnumerator UnloadMock()
        {
            foreach (string path in new[] { k_Grotto, k_PassageA, k_PassageB })
            {
                Scene passage = SceneManager.GetSceneByPath(path);
                if (passage.isLoaded) { yield return SceneManager.UnloadSceneAsync(passage); }
            }
            if (_mock.isLoaded)
            {
                // An authored new cycle loads in Single mode, which removes the test runner's initial scene.
                if (SceneManager.loadedSceneCount == 1)
                {
                    SceneManager.SetActiveScene(SceneManager.CreateScene("Expedition PlayMode test staging"));
                }
                yield return SceneManager.UnloadSceneAsync(_mock);
            }
            foreach (GameObject root in ExpeditionEvent3DScenePlayTests.VendorSaveRoots())
            {
                if (!_existingVendorSaves.Contains(root)) { Object.Destroy(root); }
            }
            _existingVendorSaves.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
            if (_pickupActions != null) { Object.Destroy(_pickupActions); _pickupActions = null; }
            _pickupDevices?.TearDown();
            _pickupDevices = null;
            foreach (InputDevice device in _devicesBeforeLoad)
            {
                if (device.added) { InputSystem.RemoveDevice(device); }
            }
            _devicesBeforeLoad.Clear();
            if (Directory.Exists(_saveDirectory)) { Directory.Delete(_saveDirectory, recursive: true); }
        }

        // バッチ実行ではEditorが入力デバイスを持たない。シーンの読み込み前に加え、PlayerInputが有効化時にユーザーを作れるようにする。
        private T AddDeviceBeforeLoad<T>() where T : InputDevice
        {
            T device = InputSystem.AddDevice<T>();
            _devicesBeforeLoad.Add(device);
            return device;
        }

        private static void AssertPostProcessingAvailable()
        {
            var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            Assert.IsNotNull(pipeline);
            var renderer = pipeline.rendererDataList[0] as UniversalRendererData;
            Assert.IsNotNull(renderer);
            Assert.IsNotNull(renderer.postProcessData, "遠征カメラのポストプロセスに必要なデータがありません");
        }

        [UnityTest]
        public IEnumerator ExpeditionCamera_UsesUniversalRendererAndDrawsTheMine()
        {
            yield return LoadMock(makeActive: true);
            Camera camera = Find<Camera>("Main Camera");
            Assert.IsInstanceOf<UniversalRenderer>(camera.GetUniversalAdditionalCameraData().scriptableRenderer);
            AssertPostProcessingAvailable();
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.Ignore("描画の検証には Graphics Device が必要です。");
            }

            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture target = RenderTexture.GetTemporary(160, 90, 24, RenderTextureFormat.ARGB32);
            Texture2D pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                Color32[] colors = pixels.GetPixels32();
                Assert.That(colors.Distinct().Take(16).Count(), Is.EqualTo(16), "描画が単色になっている");
                Assert.That(colors.Count(c => c.r > 245 && c.g < 10 && c.b > 245),
                    Is.LessThan(colors.Length / 10), "エラーシェーダーの色が広がっている");
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(pixels);
            }
        }

        [UnityTest]
        public IEnumerator AuthoredReturnBoundary_ReversingInsideOverlapRestoresThePassage()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            LevelStreamingController streaming = GameManager.LevelStreaming;
            var arrivals = new List<string>();
            var departures = new List<string>();
            streaming.Orchestrator.OnAreaLoadCompleted += arrivals.Add;
            streaming.Orchestrator.OnAreaUnloadCompleted += departures.Add;

            yield return WalkForward(knight, 1f);
            yield return WaitForArea(streaming, k_PassageA);
            yield return WalkForward(knight, 5.8f);
            yield return WaitForArea(streaming, k_PassageB);
            yield return WalkForward(knight, 9.05f);
            // 南向きの境界（中心z=8.7）を出る前に引き返す。新しいOnTriggerEnterは発生しない。
            for (int step = 0; step < 5; step++)
            {
                knight.Motor.Simulate(Vector3.back, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            float deadline = Time.realtimeSinceStartup + 5f;
            while (arrivals.Count < 3 && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.That(departures, Is.EqualTo(new[] { k_PassageA }));
            Assert.That(arrivals, Is.EqualTo(new[] { k_PassageA, k_PassageB, k_PassageA }));
            Assert.AreEqual(k_PassageA, streaming.Orchestrator.ActiveScene);
            Assert.IsTrue(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_SisterWardsKnightAndNativeRouteStreamsBothPassages()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            CompanionController3D companion = sister.GetComponent<CompanionController3D>();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            PlayerCharacterInput3D input = knight.GetComponent<PlayerCharacterInput3D>();
            Assert.IsNotNull(companion);
            Assert.IsNotNull(streaming);
            Assert.IsTrue(knight.IsAlive);
            Assert.IsTrue(sister.IsAlive);
            ActorRef knightRef = knight.Actor;
            ActorRef sisterRef = sister.Actor;
            float sisterStart = sister.transform.position.z;
            input.enabled = false;

            bool warded = false;
            for (int step = 0; step < 100 && !warded; step++)
            {
                knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                warded = companion.TryCooperate(knight);
                if (!warded) { yield return new WaitForFixedUpdate(); }
            }
            Assert.IsTrue(warded);
            Assert.IsTrue(companion.IsCooperating);
            Assert.That(GameManager.Data.GetStatusEffects(knightRef.Hash).DefenseMultiplier, Is.GreaterThan(1f));

            yield return WalkForward(knight, 1f);
            yield return WaitForArea(streaming, k_PassageA);
            yield return WalkForward(knight, 5.8f);
            yield return WaitForArea(streaming, k_PassageB);
            Assert.IsTrue(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
            Assert.That(sister.transform.position.z, Is.GreaterThan(sisterStart + 5f));

            yield return WalkForward(knight, 9.7f);
            float deadline = Time.realtimeSinceStartup + 5f;
            while (streaming.Orchestrator.IsLoaded(k_PassageA) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
            Scene passageB = SceneManager.GetSceneByPath(k_PassageB);
            Assert.IsTrue(passageB.isLoaded);
            Assert.IsTrue(knight.Motor.IsGrounded);
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(passageB));
            Assert.That(knight.Actor, Is.EqualTo(knightRef));
            Assert.That(sister.Actor, Is.EqualTo(sisterRef));
            Assert.That(knight.gameObject.scene, Is.EqualTo(_mock));
            Assert.That(sister.gameObject.scene, Is.EqualTo(_mock));

            BossEncounter3D encounter = Find<BossEncounter3D>("Cave Sentinel encounter");
            CharacterActor3D sentinel = Find<CharacterActor3D>("[PLACEHOLDER] Cave Sentinel");
            UIDocument cycleDocument = Find<UIDocument>("Expedition next playthrough");
            Button nextCycle = cycleDocument.rootVisualElement.Q<Button>("next-cycle-open");
            Assert.IsNotNull(nextCycle);
            Assert.That(nextCycle.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.IsFalse(encounter.IsRunning, "ボス戦はボス部屋の床に立つまで始まらない");

            yield return WalkForward(knight, sentinel.transform.position.z - 1.75f);
            Assert.IsTrue(knight.Motor.IsGrounded);
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(_mock));
            Assert.IsTrue(encounter.IsRunning);

            const int healingDraughtId = 4101;
            InventoryManager inventory = GameManager.Inventory;
            int carriedPotions = inventory.GetConsumableCount(healingDraughtId);
            yield return DefeatSentinel(knight, input, sentinel);

            Assert.IsFalse(sentinel.IsAlive);
            Assert.That(encounter.Result.state, Is.EqualTo(ChallengeState.Completed));
            PlayerProgression3D growth = knight.GetComponent<PlayerProgression3D>();
            Assert.AreEqual(2, growth.Level);
            Assert.AreEqual(150, growth.CurrentExp);
            Assert.That(inventory.GetConsumableCount(healingDraughtId), Is.EqualTo(carriedPotions));
            yield return WalkNear(knight, sentinel.Motor.FeetPosition + Vector3.back);
            float nearest = float.PositiveInfinity;
            Assert.IsTrue(WorldItemPickup3D.TryFindInteraction(knight, ref nearest, out NpcInteraction3D loot));
            Assert.IsTrue(loot.TryInteract(knight));
            Assert.That(inventory.GetConsumableCount(healingDraughtId), Is.EqualTo(carriedPotions + 1));
            Assert.IsFalse(loot.TryInteract(knight));
            yield return null;
            Assert.IsTrue(GameManager.NextPlaythrough.CanBeginNext);
            Assert.That(nextCycle.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_RestoresTheSistersConfirmedTacticsInEachSlot()
        {
            yield return LoadMock();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CompanionController3D sister = Find<CompanionController3D>("[PLACEHOLDER] Expedition sister");
            CompanionAIConfig tactic = sister.GetAIConfig();
            Assert.IsNotEmpty(tactic.modes);

            tactic.modes[0].modeName = "先行探索";
            sister.ConfirmAIConfig(tactic);
            GameManager.Saves.Save(0);
            tactic.modes[0].modeName = "護衛";
            sister.ConfirmAIConfig(tactic);
            GameManager.Saves.Save(1);

            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.AreEqual("先行探索", sister.GetAIConfig().modes[0].modeName);
            Assert.IsTrue(GameManager.Saves.Load(1));
            Assert.AreEqual("護衛", sister.GetAIConfig().modes[0].modeName);
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_WeaponTableRestoresBothSlotsAndTheActiveWeapon()
        {
            const int swordId = 4201;
            const int crossbowId = 4202;
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            PlayerInput input = knight.GetComponent<PlayerInput>();
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            UIDocument document = Find<UIDocument>("Expedition loadout and growth");
            NpcInteraction3D table = Find<NpcInteraction3D>("Expedition equipment table");
            int hash = knight.Actor.Hash;
            Assert.AreEqual(swordId, loadout.GetWeaponId(0));
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.GetWeaponId(1));

            yield return WalkNear(knight, table.transform.position);
            Assert.IsTrue(table.CanInteract(hash));
            table.Interact(hash);
            VisualElement root = document.rootVisualElement;
            Submit(root, "loadout-weapon-slot-1");
            Submit(root, $"loadout-weapon-{crossbowId}");
            Assert.AreEqual(swordId, loadout.CurrentWeaponId);
            Submit(root, "loadout-weapon-activate");
            Assert.AreEqual(crossbowId, loadout.CurrentWeaponId);

            SaveManager saves = GameManager.Saves;
            Assert.IsNotNull(saves.Save(0));
            Submit(root, "loadout-weapon-slot-0");
            Submit(root, "loadout-weapon-activate");
            Assert.AreEqual(swordId, loadout.CurrentWeaponId);
            Submit(root, "loadout-weapon-slot-1");
            Submit(root, "loadout-weapon-clear");
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.GetWeaponId(1));

            Assert.IsTrue(saves.Load(0));
            yield return null;
            Assert.AreEqual("Player", input.currentActionMap.name);
            Assert.AreEqual(swordId, loadout.GetWeaponId(0));
            Assert.AreEqual(crossbowId, loadout.GetWeaponId(1));
            Assert.AreEqual(1, loadout.ActiveWeaponSlot);

            PlayerCombatLoadout3D.WeaponOption crossbow = loadout.Weapons.Single(option => option.ItemId == crossbowId);
            Assert.AreSame(crossbow.Equipment, GameManager.Equipment.GetHolder(hash).Weapon);
            Assert.AreSame(crossbow.Attack, loadout.ResolveWeaponAttack());
            Assert.IsTrue(table.CanInteract(hash));
            table.Interact(hash);
            Assert.AreEqual("UI", input.currentActionMap.name);
            Assert.That(root.Q<Button>("loadout-weapon-slot-1").text, Does.Contain("（使用中）"));
            Submit(root, "loadout-close");
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_EquipmentTableAndSurveyLeadToPlayerGrowth()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            PlayerInput input = knight.GetComponent<PlayerInput>();
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            PlayerProgression3D progression = knight.GetComponent<PlayerProgression3D>();
            UIDocument document = Find<UIDocument>("Expedition loadout and growth");
            NpcInteraction3D table = Find<NpcInteraction3D>("Expedition equipment table");
            int hash = knight.Actor.Hash;
            Assert.AreEqual(4201, loadout.CurrentWeaponId);
            Assert.AreEqual(4211, loadout.CurrentCoreId);
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.GetSpellId(0));
            Assert.IsTrue(loadout.OwnsWeapon(4205));
            Assert.AreEqual(4241, loadout.CurrentCooperationId);
            Assert.AreEqual(1, progression.Level);
            int intelligence = GameManager.Data.GetAttributes(hash).intel;

            yield return WalkNear(knight, table.transform.position);
            Assert.IsTrue(table.CanInteract(hash));
            table.Interact(hash);
            Assert.AreEqual("UI", input.currentActionMap.name);
            VisualElement root = document.rootVisualElement;
            Submit(root, "loadout-weapon-4202");
            Assert.AreEqual(4202, loadout.CurrentWeaponId);
            Submit(root, "loadout-tab-cores");
            Submit(root, "loadout-core-4212");
            Assert.AreEqual(4212, loadout.CurrentCoreId);
            Assert.AreEqual(intelligence + 4, GameManager.Data.GetAttributes(hash).intel);
            Assert.IsNull(root.Q<Button>("loadout-tab-magic"));
            Submit(root, "loadout-tab-cooperation");
            Assert.IsNull(root.Q<Label>("loadout-cooperation-empty"));
            Assert.AreEqual("防御支援", root.Q<Button>("loadout-cooperation-4241")?.text);
            Assert.AreEqual("攻撃支援", root.Q<Button>("loadout-cooperation-4242")?.text);
            Submit(root, "loadout-cooperation-4242");
            Assert.AreEqual(4242, loadout.CurrentCooperationId);
            Assert.AreEqual(1, GameManager.Inventory.Remove(4242, 1));
            Submit(root, "loadout-tab-cores");
            Submit(root, "loadout-tab-cooperation");
            Assert.AreEqual("連携が未装備です", root.Q<Label>("loadout-cooperation-empty")?.text);
            Assert.IsNull(root.Q<Button>("loadout-cooperation-4242"));
            Submit(root, "loadout-cooperation-4241");
            Assert.AreEqual(4241, loadout.CurrentCooperationId);
            Assert.IsNull(root.Q<Label>("loadout-cooperation-empty"));
            Submit(root, "loadout-close");
            Assert.AreEqual("Player", input.currentActionMap.name);

            ExplorationExperience3D survey = Find<ExplorationExperience3D>("Survey point");
            yield return WalkNear(knight, survey.transform.position);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(2, progression.Level);
            Assert.AreEqual(3, progression.AvailablePoints);
            int strength = GameManager.Data.GetAttributes(hash).str;

            document.GetComponent<ExpeditionLoadoutPanel3D>().Open();
            Submit(root, "loadout-tab-growth");
            Submit(root, "loadout-stat-Str");
            Assert.AreEqual(2, progression.AvailablePoints);
            Assert.AreEqual(strength + 1, GameManager.Data.GetAttributes(hash).str);
            Submit(root, "loadout-close");
            Assert.AreEqual("Player", input.currentActionMap.name);
        }

        [UnityTest]
        public IEnumerator WorldPickups_UnlockWeaponCoreAndSpellAndRememberLootedChest()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            ExpeditionLoadoutPanel3D panel = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            Assert.That(GameManager.Inventory.Remove(4202, 1), Is.EqualTo(1));
            Assert.That(GameManager.Inventory.Remove(4212, 1), Is.EqualTo(1));
            Assert.IsFalse(loadout.OwnsWeapon(4202));
            Assert.IsFalse(loadout.OwnsCore(4212));
            Assert.IsFalse(loadout.OwnsSpell(4222));

            Vector3 nearKnight = knight.Motor.FeetPosition + Vector3.right * 0.5f;
            NpcInteraction3D pickup = AddLoot(nearKnight, "mock.world.weapon", false,
                new ItemEntry { itemId = 4202, category = ItemCategory.Weapon, count = 1, maxStack = 1 });
            ItemEntry core = new ItemEntry { itemId = 4212, category = ItemCategory.Core, count = 1, maxStack = 1 };
            ItemEntry spell = new ItemEntry { itemId = 4222, category = ItemCategory.PlayerMagic, count = 1, maxStack = 1 };
            NpcInteraction3D chest = AddLoot(nearKnight, "mock.world.chest", true, core, spell);

            float maxDistance = float.PositiveInfinity;
            Assert.IsTrue(WorldItemPickup3D.TryFindInteraction(knight, ref maxDistance, out NpcInteraction3D found));
            Assert.That(found, Is.SameAs(pickup));
            Assert.That(found.InteractionType, Is.EqualTo(InteractionType.ItemPickup));
            Assert.IsTrue(found.TryInteract(knight));
            Assert.IsFalse(found.TryInteract(knight));

            Assert.That(chest.InteractionType, Is.EqualTo(InteractionType.Chest));
            Assert.IsTrue(chest.TryInteract(knight));
            Assert.IsTrue(loadout.OwnsWeapon(4202));
            Assert.IsTrue(loadout.OwnsCore(4212));
            Assert.IsTrue(loadout.OwnsSpell(4222));
            Assert.That(GameManager.Saves.Save(0), Is.Not.Null);
            Object.Destroy(chest.gameObject);
            yield return null;

            chest = AddLoot(nearKnight, "mock.world.chest", true, spell, core);
            Assert.IsFalse(chest.TryInteract(knight));
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.IsFalse(chest.TryInteract(knight));

            panel.Open();
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            Assert.That(root.Q<Button>("loadout-weapon-4202"), Is.Not.Null);
            Submit(root, "loadout-tab-cores");
            Assert.That(root.Q<Button>("loadout-core-4212"), Is.Not.Null);
            Assert.IsNull(root.Q<Button>("loadout-tab-magic"));
            Submit(root, "loadout-close");
        }

        [UnityTest]
        public IEnumerator StarterSupplies_LoadAnotherSlot_RestoresOnlyUnclaimedStock()
        {
            yield return LoadMock();
            yield return new WaitForFixedUpdate();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            NpcInteraction3D supply = Find<NpcInteraction3D>("Healing draught supplies");
            InventoryManager inventory = GameManager.Inventory;
            Assert.IsNotNull(GameManager.Saves.Save(0));
            int slots = InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount - 1;
            Assert.AreEqual(slots, inventory.Add(8791, ItemCategory.Material, slots, 1));
            Assert.AreEqual(98, inventory.Add(4101, ItemCategory.Consumable, 98, 99));
            Take();
            Assert.AreEqual(99, inventory.GetConsumableCount(4101));
            Assert.IsNotNull(GameManager.Saves.Save(1));

            Assert.IsTrue(GameManager.Saves.Load(0));
            Take();
            Assert.AreEqual(3, inventory.GetConsumableCount(4101));
            Assert.IsFalse(supply.gameObject.activeSelf);
            Assert.IsNotNull(GameManager.Saves.Save(0));

            Assert.IsTrue(GameManager.Saves.Load(1));
            Assert.AreEqual(1, inventory.Remove(8791, 1));
            Take();
            Assert.AreEqual(101, inventory.GetConsumableCount(4101));
            Assert.IsFalse(supply.gameObject.activeSelf);

            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.AreEqual(3, inventory.GetConsumableCount(4101));
            Assert.IsFalse(supply.gameObject.activeSelf);

            void Take()
            {
                ExpeditionSavePoint3D.PlaceKnight(knight, supply.transform.position + Vector3.up * .04f, Quaternion.identity);
                Assert.IsTrue(supply.TryInteract(knight));
            }
        }

        [UnityTest]
        public IEnumerator StarterSupplies_WhenOnlyPartFitsNotifyOnceAndAllowCollectingTheRemainder()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            yield return new WaitForFixedUpdate();

            InventoryManager inventory = GameManager.Inventory;
            int notices = 0;
            knight.InventoryPickupFull += () => notices++;
            const int filler = 8791;
            foreach ((string name, int id, int amount) in new[] { ("Healing draught supplies", 4101, 3), ("Ember flask supplies", 4102, 2) })
            {
                NpcInteraction3D supplies = Find<NpcInteraction3D>(name);
                ConsumableDefinition item = knight.GetComponent<PlayerItemUse3D>().Items.Single(option => option.ItemId == id);
                int openSlots = InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount;
                if (openSlots == 0) { inventory.Remove(filler, 1); }
                Assert.AreEqual(item.MaxStack - 1, inventory.Add(id, ItemCategory.Consumable, item.MaxStack - 1, item.MaxStack));
                int missing = InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount;
                Assert.AreEqual(missing, inventory.Add(filler, ItemCategory.Material, missing, 1));
                ExpeditionSavePoint3D.PlaceKnight(knight, supplies.transform.position + Vector3.up * .04f, knight.transform.rotation);
                Assert.IsTrue(supplies.CanInteract(knight.Actor.Hash));
                int previous = notices;
                yield return HoldPickupKey(keyboard);
                Assert.AreEqual(previous, notices, "A partial pickup must stay quiet.");
                Assert.AreEqual(item.MaxStack, inventory.GetConsumableCount(id));
                yield return HoldPickupKey(keyboard);
                Assert.AreEqual(previous + 1, notices);
                Assert.IsTrue(HasPickupAlert("所持品に空きがありません。"));
                Assert.IsTrue(supplies.gameObject.activeSelf);
                Assert.AreEqual(1, inventory.Remove(filler, 1));
                yield return HoldPickupKey(keyboard);
                Assert.AreEqual(item.MaxStack + amount - 1, inventory.GetConsumableCount(id));
                Assert.AreEqual(previous + 1, notices);
                Assert.IsFalse(supplies.gameObject.activeSelf);
            }
        }

        [UnityTest]
        public IEnumerator AuthoredSupplyChest_WhenTheInventoryIsFull_KeepsItsReceiptAndShowsTheDialogueAlert()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            yield return new WaitForFixedUpdate();

            NpcInteraction3D chest = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition supply chest");
            WorldItemPickup3D pickup = chest.GetComponent<WorldItemPickup3D>();
            GameObject marker = (GameObject)new SerializedObject(pickup).FindProperty("availableVisual").objectReferenceValue;
            yield return WalkNear(knight, chest.transform.position + Vector3.back * 0.5f);
            Assert.IsTrue(chest.CanInteract(knight.Actor.Hash));

            const int filler = 994;
            const string placementId = "expedition.mock.supply-chest";
            const string fullMessage = "所持品に空きがありません。";
            ItemEntry potion = new ItemEntry { itemId = 4101, category = ItemCategory.Consumable, count = 2, maxStack = 99 };
            InventoryManager inventory = GameManager.Inventory;
            Assert.That(inventory.Add(1102, ItemCategory.KeyItem, 1, 1), Is.EqualTo(1));
            Assert.That(inventory.Add(4101, ItemCategory.Consumable, 98, 99), Is.EqualTo(98));
            int missing = InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount;
            Assert.That(inventory.Add(filler, ItemCategory.Material, missing, 1), Is.EqualTo(missing));
            Assert.That(inventory.RegularSlotCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));

            yield return HoldPickupKey(keyboard);
            Assert.That(inventory.GetConsumableCount(4101), Is.EqualTo(99));
            Assert.That(GameManager.WorldItems.GetRemaining(placementId, potion), Is.EqualTo(1));
            Assert.IsTrue(marker.activeInHierarchy);
            Assert.IsFalse(HasPickupAlert(fullMessage));

            yield return HoldPickupKey(keyboard);
            for (int i = 0; i < 15 && !HasPickupAlert(fullMessage); i++) { yield return null; }
            Assert.IsTrue(HasPickupAlert(fullMessage), "実E長押しで既存アラートが満杯を伝える");
            Assert.That(inventory.GetConsumableCount(4101), Is.EqualTo(99));
            Assert.That(GameManager.WorldItems.GetRemaining(placementId, potion), Is.EqualTo(1));
            Assert.IsTrue(marker.activeInHierarchy);
            Assert.IsTrue(chest.CanInteract(knight.Actor.Hash));

            Assert.That(inventory.Remove(filler, 3), Is.EqualTo(3));
            yield return HoldPickupKey(keyboard);
            Assert.That(inventory.GetConsumableCount(4101), Is.EqualTo(100));
            Assert.That(GameManager.WorldItems.GetRemaining(placementId, potion), Is.Zero);
            Assert.That(inventory.GetCount(4213, ItemCategory.Core), Is.EqualTo(1));
            Assert.That(inventory.GetCount(4223, ItemCategory.PlayerMagic), Is.Zero);
            Assert.That(inventory.GetCount(4231, ItemCategory.Shield), Is.EqualTo(1));
            Assert.AreEqual(0, inventory.GetCount(4224, ItemCategory.PlayerMagic));
            Assert.AreEqual(0, inventory.GetCount(4232, ItemCategory.Shield));
            Assert.IsTrue(marker.activeInHierarchy);
            Assert.AreEqual(1, inventory.Remove(filler, 1));
            yield return HoldPickupKey(keyboard);
            Assert.AreEqual(1, inventory.GetCount(4232, ItemCategory.Shield));
            Assert.IsFalse(marker.activeInHierarchy);
        }

        [UnityTest]
        public IEnumerator AuthoredSupplyChest_WhenOnlyAcknowledgedGearFits_StillShowsTheFullAlert()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            yield return new WaitForFixedUpdate();

            NpcInteraction3D chest = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition supply chest");
            yield return WalkNear(knight, chest.transform.position + Vector3.back * 0.5f);
            Assert.IsTrue(chest.CanInteract(knight.Actor.Hash));

            const int filler = 994;
            const string placement = "expedition.mock.supply-chest";
            const string fullMessage = "所持品に空きがありません。";
            var gear = new[]
            {
                new ItemEntry { itemId = 4213, category = ItemCategory.Core, count = 1, maxStack = 1 },
                new ItemEntry { itemId = 4231, category = ItemCategory.Shield, count = 1, maxStack = 1 },
                new ItemEntry { itemId = 4232, category = ItemCategory.Shield, count = 1, maxStack = 1 },
            };
            var potion = new ItemEntry { itemId = 4101, category = ItemCategory.Consumable, count = 2, maxStack = 99 };
            InventoryManager inventory = GameManager.Inventory;
            foreach (ItemEntry row in gear) { Assert.That(inventory.Add(row.itemId, row.category, 1, 1), Is.EqualTo(1)); }
            Assert.That(inventory.Add(potion.itemId, potion.category, 99, 99), Is.EqualTo(99));
            int empty = InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount;
            Assert.That(inventory.Add(filler, ItemCategory.Material, empty, 1), Is.EqualTo(empty));

            yield return HoldPickupKey(keyboard);
            foreach (ItemEntry row in gear)
            {
                Assert.That(inventory.GetCount(row.itemId, row.category), Is.EqualTo(1));
                Assert.That(GameManager.WorldItems.GetRemaining(placement, row), Is.Zero);
            }
            Assert.That(inventory.GetConsumableCount(potion.itemId), Is.EqualTo(99));
            Assert.That(GameManager.WorldItems.GetRemaining(placement, potion), Is.EqualTo(2));
            Assert.IsTrue(chest.CanInteract(knight.Actor.Hash));
            for (int i = 0; i < 15 && !HasPickupAlert(fullMessage); i++) { yield return null; }
            Assert.IsTrue(HasPickupAlert(fullMessage), "受領記録だけが進んでも、入らなかった消耗品の満杯を伝える");

            Assert.That(inventory.Remove(filler, 1), Is.EqualTo(1));
            yield return HoldPickupKey(keyboard);
            Assert.That(inventory.GetConsumableCount(potion.itemId), Is.EqualTo(101));
            Assert.That(GameManager.WorldItems.GetRemaining(placement, potion), Is.Zero);
            Assert.IsFalse(chest.CanInteract(knight.Actor.Hash));
        }

        [UnityTest]
        public IEnumerator AuthoredFloorWeapon_WhenAlreadyOwned_ShowsReasonAndKeepsItsReceipt()
            => CheckAlreadyOwnedPickup(spawnDrop: false);

        [UnityTest]
        public IEnumerator SpawnedWeaponDrop_WhenAlreadyOwned_ShowsReasonAndRemainsUntilReload()
            => CheckAlreadyOwnedPickup(spawnDrop: true);

        private IEnumerator CheckAlreadyOwnedPickup(bool spawnDrop)
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            yield return new WaitForFixedUpdate();

            const string placementId = "expedition.mock.weapon-cache";
            const string ownedMessage = "すでに所持しています。";
            var item = new ItemEntry { itemId = 4203, category = ItemCategory.Weapon, count = 1, maxStack = 1 };
            InventoryManager inventory = GameManager.Inventory;
            Assert.That(inventory.Add(item.itemId, item.category, 1, 1), Is.EqualTo(1));
            Assert.Less(inventory.RegularSlotCount, InventoryManager.k_MaxSlotCount);
            Assert.IsNotNull(GameManager.Saves.Save(0));

            NpcInteraction3D weapon = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition weapon pickup");
            yield return WalkNear(knight, weapon.transform.position + Vector3.back * 0.5f);
            if (spawnDrop)
            {
                weapon.gameObject.SetActive(false);
                WorldItemPickup3D drop = WorldItemPickup3D.Spawn(_mock, knight.Motor.FeetPosition + Vector3.right * 0.3f, item);
                Assert.IsNotNull(drop);
                weapon = drop.GetComponent<NpcInteraction3D>();
            }
            Assert.IsTrue(weapon.CanInteract(knight.Actor.Hash));

            yield return HoldPickupKey(keyboard);
            for (int i = 0; i < 15 && !HasPickupAlert(ownedMessage); i++) { yield return null; }
            Assert.IsTrue(HasPickupAlert(ownedMessage), "The real pickup should explain why the owned weapon cannot be added.");
            Assert.That(inventory.GetCount(item.itemId, item.category), Is.EqualTo(1));
            Assert.That(GameManager.WorldItems.GetRemaining(placementId, item), Is.EqualTo(1));
            Assert.IsTrue(weapon.CanInteract(knight.Actor.Hash));

            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return null;
            if (spawnDrop) { Assert.IsTrue(weapon == null); }
            else { Assert.IsTrue(weapon.CanInteract(knight.Actor.Hash)); }
        }

        private void ConfigurePickupKeyboard(CharacterActor3D knight, Keyboard keyboard, Mouse mouse)
        {
            // 通知は表示だけを確かめる。別のUIアセットのポインター入力は模擬デバイスに接続しない。
            Find<InputSystemUIInputModule>("Expedition UI Events").enabled = false;
            PlayerInput input = knight.GetComponent<PlayerInput>();
            // 複製時に空になる SendMessages の名前キャッシュを経由せず、実際の Interact コールバックで検証する。
            input.notificationBehavior = PlayerNotifications.InvokeCSharpEvents;
            _pickupActions = InputActionAsset.FromJson(input.actions.ToJson());
            input.actions = _pickupActions;
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            // 試験の移動はWalkNearが担当する。作者のInteractと長押しだけを監視する。
            foreach (InputAction action in input.currentActionMap.actions)
            {
                if (action.name != "Interact") { action.Disable(); }
            }
            _pickupDevices.ScheduleFocusChangedEvent(true);
        }

        private IEnumerator HoldPickupKey(Keyboard keyboard)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            InputSystem.Update();
            // InputTestFixtureの時計は描画更新ごとに進むため、実時間の待機ではHold成立を保証できない。
            _pickupDevices.currentTime += InputSystem.settings.defaultHoldTime + 0.05;
            InputSystem.Update();
            Assert.AreEqual(InputActionPhase.Performed, _pickupActions.FindAction("Player/Interact", true).phase);
            yield return new WaitForFixedUpdate();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            yield return null;
        }

        private static bool HasPickupAlert(string message) => Object.FindObjectsByType<UIDocument>()
            .Select(document => document.rootVisualElement?.Q<Label>("AlertLabel"))
            .Any(label => label != null && label.style.display.value == DisplayStyle.Flex && label.text == message);

        [UnityTest]
        public IEnumerator SupplyChest_WhenPotionRowChangesToDefinition_PreservesLegacyReceipt()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            ConsumableDefinition potion = AssetDatabase.LoadAssetAtPath<ConsumableDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_HealingDraught3D.asset");
            Assert.That(potion, Is.Not.Null);
            Assert.That(potion.ItemId, Is.EqualTo(4101));
            Assert.That(potion.MaxStack, Is.EqualTo(99));

            const int fillerId = 4000;
            const string placementId = "test.supply-chest";
            Vector3 position = knight.Motor.FeetPosition + Vector3.right * 0.5f;
            InventoryManager inventory = GameManager.Inventory;
            Assert.That(inventory.Add(4101, ItemCategory.Consumable, 98, 99), Is.EqualTo(98));
            int openSlots = InventoryManager.k_MaxSlotCount - inventory.ItemCount;
            Assert.That(inventory.Add(fillerId, ItemCategory.Material, openSlots, 1), Is.EqualTo(openSlots));

            NpcInteraction3D legacyChest = AddLoot(position, placementId, true,
                new ItemEntry { itemId = 4101, category = ItemCategory.Consumable, count = 2, maxStack = 99 });
            Assert.IsTrue(legacyChest.TryInteract(knight));
            Assert.That(inventory.GetConsumableCount(4101), Is.EqualTo(99));
            Assert.IsFalse(legacyChest.TryInteract(knight));
            Assert.That(GameManager.Saves.Save(0), Is.Not.Null);
            Object.Destroy(legacyChest.gameObject);
            yield return null;

            NpcInteraction3D chest = AddLootWithConsumable(position, placementId, potion, 2);
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.That(inventory.Remove(4101, 99), Is.EqualTo(99));
            Assert.IsTrue(chest.TryInteract(knight));
            ItemEntry received = inventory.GetByCategory(ItemCategory.Consumable).Single();
            Assert.That(received.itemId, Is.EqualTo(4101));
            Assert.That(received.count, Is.EqualTo(1));
            Assert.That(received.maxStack, Is.EqualTo(99));
            Assert.IsFalse(chest.TryInteract(knight));

            Assert.IsTrue(GameManager.ConsumableBelt.TryAssign(0, 4101));
            Assert.IsTrue(GameManager.ConsumableBelt.TrySelect(0));
            Assert.IsTrue(knight.GetComponent<PlayerItemUse3D>().TryUseActive());
        }

        [UnityTest]
        public IEnumerator SpawnedPickup_WhenSlotChangesBeforeLookup_SelectsTheCurrentDrop()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            SaveManager saves = GameManager.Saves;
            var item = new ItemEntry { itemId = 9431, category = ItemCategory.Material, count = 1, maxStack = 1 };
            Vector3 feet = knight.Motor.FeetPosition;
            WorldItemPickup3D stale = WorldItemPickup3D.Spawn(_mock, feet, item);
            Assert.IsNotNull(stale);
            Assert.That(saves.ActiveSlotIndex, Is.Not.EqualTo(1));
            saves.SetActiveSlot(1);
            WorldItemPickup3D current = WorldItemPickup3D.Spawn(_mock, feet + Vector3.right * 0.2f, item);
            Assert.IsNotNull(current);

            float nearest = 1f;
            Assert.IsTrue(WorldItemPickup3D.TryFindInteraction(knight, ref nearest, out NpcInteraction3D target));
            Assert.AreSame(current.GetComponent<NpcInteraction3D>(), target);
            Assert.IsTrue(target.TryInteract(knight));
            Assert.That(GameManager.Inventory.GetCount(item.itemId, item.category), Is.EqualTo(1));
            yield return null;
            Assert.IsTrue(stale == null);
        }

        [UnityTest]
        public IEnumerator SpawnedPickup_WhenTheSlotIsReloaded_RemovesUnclaimedDrop()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            WorldItemPickup3D drop = WorldItemPickup3D.Spawn(_mock, knight.Motor.FeetPosition,
                new ItemEntry { itemId = 999, category = ItemCategory.Material, count = 1, maxStack = 1 });
            Assert.That(drop, Is.Not.Null);
            Assert.IsTrue(drop.GetComponent<NpcInteraction3D>().CanInteract(knight.Actor.Hash));
            Assert.That(GameManager.Saves.Save(0), Is.Not.Null);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return null;
            Assert.IsTrue(drop == null);
            Assert.That(GameManager.Inventory.GetCount(999, ItemCategory.Material), Is.Zero);
        }

        [UnityTest]
        public IEnumerator RespawningPickup_WhenDisabledDuringSlotLoad_UsesTheNewSlotsInitialQuantity()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ItemEntry item = new ItemEntry { itemId = 991, category = ItemCategory.Material, count = 2, maxStack = 2 };
            NpcInteraction3D source = AddLoot(knight.Motor.FeetPosition, "mock.world.repeatable", true, true, item);
            Assert.IsTrue(source.TryInteract(knight));
            Assert.That(GameManager.Inventory.GetCount(item.itemId, item.category), Is.EqualTo(2));
            Assert.IsFalse(source.CanInteract(knight.Actor.Hash));

            source.gameObject.SetActive(false);
            GameManager.Saves.SetSlotData(1, new SaveSlotData(1));
            Assert.IsTrue(GameManager.Saves.Load(1));
            Assert.That(GameManager.Inventory.GetCount(item.itemId, item.category), Is.Zero);

            source.gameObject.SetActive(true);
            Assert.IsTrue(source.TryInteract(knight));
            Assert.That(GameManager.Inventory.GetCount(item.itemId, item.category), Is.EqualTo(2));
            Assert.IsFalse(source.CanInteract(knight.Actor.Hash));
        }

        [UnityTest]
        public IEnumerator SpawnedPickup_WhenDisabledDuringSlotLoad_DoesNotSurviveTheReload()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ItemEntry item = new ItemEntry { itemId = 992, category = ItemCategory.Material, count = 2, maxStack = 2 };
            WorldItemPickup3D drop = WorldItemPickup3D.Spawn(_mock, knight.Motor.FeetPosition, item);
            Assert.That(drop, Is.Not.Null);
            drop.gameObject.SetActive(false);

            GameManager.Saves.SetSlotData(1, new SaveSlotData(1));
            Assert.IsTrue(GameManager.Saves.Load(1));
            yield return null;

            Assert.IsTrue(drop == null);
            Assert.That(GameManager.Inventory.GetCount(item.itemId, item.category), Is.Zero);
        }

        [UnityTest]
        public IEnumerator Chest_WhenOnlyPartFits_RemainsInteractableAndNotifiesOnceWhenEmpty()
        {
            yield return LoadMock();

            const int filler = 994;
            const string completed = "mock.world.chest-claimed";
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ItemEntry item = new ItemEntry { itemId = 993, category = ItemCategory.Material, count = 2, maxStack = 1 };
            InventoryManager inventory = GameManager.Inventory;
            int fill = InventoryManager.k_MaxSlotCount - inventory.ItemCount - 1;
            Assert.That(inventory.Add(filler, ItemCategory.Material, fill, 1), Is.EqualTo(fill));
            NpcInteraction3D chest = AddLoot(knight.Motor.FeetPosition, "mock.world.partial", true, item);
            UnityEvent onInteracted = (UnityEvent)typeof(NpcInteraction3D).GetField("onInteracted",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(chest);
            int notified = 0;
            onInteracted.AddListener(() =>
            {
                notified++;
                GameManager.Flags.SetGlobalFlag(completed, true);
                chest.gameObject.SetActive(false);
            });

            Assert.IsTrue(chest.TryInteract(knight));
            Assert.That(inventory.GetCount(item.itemId, item.category), Is.EqualTo(1));
            Assert.IsTrue(chest.CanInteract(knight.Actor.Hash));
            Assert.IsFalse(chest.TryInteract(knight));
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(completed));
            Assert.That(notified, Is.Zero);

            Assert.That(inventory.Remove(filler, 1), Is.EqualTo(1));
            Assert.IsTrue(chest.TryInteract(knight));
            Assert.That(inventory.GetCount(item.itemId, item.category), Is.EqualTo(2));
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag(completed));
            Assert.That(notified, Is.EqualTo(1));
            chest.gameObject.SetActive(true);
            Assert.IsFalse(chest.TryInteract(knight));
            Assert.That(notified, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator AreaPickup_RequiresManagedActivationAcrossScenes()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            LevelStreamingController streaming = GameManager.LevelStreaming;
            ItemEntry item = new ItemEntry { itemId = 995, category = ItemCategory.Material, count = 1, maxStack = 1 };
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_PassageA, new LoadSceneParameters(LoadSceneMode.Additive));
            Scene area = SceneManager.GetSceneByPath(k_PassageA);
            Assert.That(area.GetPhysicsScene(), Is.EqualTo(_mock.GetPhysicsScene()));
            NpcInteraction3D pickup = AddLoot(knight.Motor.FeetPosition, "mock.world.area", false, item);
            SceneManager.MoveGameObjectToScene(pickup.gameObject, area);
            Assert.IsFalse(pickup.TryInteract(knight), "Sharing the physics scene does not make this unmanaged area reachable.");
            yield return SceneManager.UnloadSceneAsync(area);

            Assert.That(streaming.Orchestrator.RequestAreaPreload(k_PassageA), Is.Not.Null);
            yield return WaitForArea(streaming, k_PassageA);
            area = SceneManager.GetSceneByPath(k_PassageA);
            pickup = AddLoot(knight.Motor.FeetPosition, "mock.world.area", false, item);
            SceneManager.MoveGameObjectToScene(pickup.gameObject, area);
            Assert.IsFalse(pickup.TryInteract(knight), "A preloaded area is not available before arrival.");
            Assert.IsTrue(streaming.Orchestrator.TryActivateLoadedArea(k_PassageA));
            Assert.IsTrue(pickup.TryInteract(knight));
            Assert.That(GameManager.Inventory.GetCount(item.itemId, item.category), Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator AuthoredSupplyChest_ExistingSlotKeepsSelectionsAndOnlyCollectsNewItemsOnce()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            NpcInteraction3D chest = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition supply chest");
            InventoryManager inventory = GameManager.Inventory;
            const string placement = "expedition.mock.supply-chest";

            // 追加前の枠では初期配布と旧4品の受領が完了しており、惑わしのコアは未所持。
            Assert.IsTrue(GameManager.CombatLoadout.IsInitialized);
            Assert.AreEqual(1, inventory.Remove(4214, 1));
            ItemEntry potion = new ItemEntry { itemId = 4101, category = ItemCategory.Consumable, count = 2, maxStack = 99 };
            Assert.AreEqual(2, GameManager.WorldItems.Collect(placement, potion));
            Assert.IsTrue(ShopLogic.TrySell(GameManager.Currency, inventory, 4101, ItemCategory.Consumable, 10));
            int remainingPotions = inventory.GetConsumableCount(4101);
            foreach (ItemEntry item in new[]
            {
                new ItemEntry { itemId = 4213, category = ItemCategory.Core, count = 1, maxStack = 1 },
                new ItemEntry { itemId = 4231, category = ItemCategory.Shield, count = 1, maxStack = 1 },
            })
            {
                Assert.AreEqual(1, GameManager.WorldItems.Collect(placement, item));
            }
            Assert.IsTrue(loadout.TryEquipWeapon(4202));
            Assert.IsTrue(loadout.TryEquipCore(4213));
            Assert.IsTrue(loadout.TryEquipShield(4231));
            Assert.AreEqual(1, inventory.Add(4223, ItemCategory.PlayerMagic, 1, 1)); // 旧版の所持品
            Assert.IsTrue(GameManager.CombatLoadout.TryAssignSpell(1, 4223));
            Assert.IsTrue(GameManager.CombatLoadout.TrySelectSpellSlot(1));
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CheckSelection();
            Assert.IsFalse(loadout.OwnsCore(4214));
            Assert.IsFalse(loadout.OwnsSpell(4224));
            Assert.IsFalse(loadout.OwnsShield(4232));
            yield return WalkNear(knight, chest.transform.position);
            Assert.IsTrue(chest.TryInteract(knight));
            Assert.IsTrue(loadout.OwnsCore(4214));
            Assert.IsFalse(loadout.OwnsSpell(4224));
            Assert.IsTrue(loadout.OwnsShield(4232));
            Assert.IsFalse(ShopLogic.TrySell(GameManager.Currency, inventory, 4214, ItemCategory.Core, 10));
            CheckSelection();
            Assert.IsFalse(chest.TryInteract(knight));

            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return WalkNear(knight, chest.transform.position);
            Assert.IsFalse(chest.TryInteract(knight));
            Assert.AreEqual(1, inventory.GetCount(4214, ItemCategory.Core));
            Assert.AreEqual(0, inventory.GetCount(4224, ItemCategory.PlayerMagic));
            Assert.AreEqual(1, inventory.GetCount(4232, ItemCategory.Shield));
            CheckSelection();

            void CheckSelection()
            {
                Assert.AreEqual(4202, loadout.CurrentWeaponId);
                Assert.AreEqual(4213, loadout.CurrentCoreId);
                Assert.AreEqual(4231, loadout.CurrentShieldId);
                Assert.AreEqual(1, loadout.ActiveSpellSlot);
                Assert.AreEqual(4223, loadout.GetSpellId(1));
                Assert.AreEqual(remainingPotions, inventory.GetConsumableCount(4101));
            }
        }

        [UnityTest]
        public IEnumerator AuthoredSupplyChest_WithAlreadyOwnedEquipment_RecordsEachRewardOnlyOnInteraction()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            NpcInteraction3D chest = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition supply chest");
            WorldItemPickup3D pickup = chest.GetComponent<WorldItemPickup3D>();
            GameObject marker = (GameObject)new SerializedObject(pickup).FindProperty("availableVisual").objectReferenceValue;
            yield return WalkNear(knight, chest.transform.position);

            const string placement = "expedition.mock.supply-chest";
            const int filler = 1944;
            var equipment = new[]
            {
                new ItemEntry { itemId = 4213, category = ItemCategory.Core, count = 1, maxStack = 1 },
                new ItemEntry { itemId = 4231, category = ItemCategory.Shield, count = 1, maxStack = 1 },
                new ItemEntry { itemId = 4232, category = ItemCategory.Shield, count = 1, maxStack = 1 },
            };
            var potion = new ItemEntry { itemId = 4101, category = ItemCategory.Consumable, count = 2, maxStack = 99 };
            InventoryManager inventory = GameManager.Inventory;
            foreach (ItemEntry item in equipment)
            {
                Assert.That(inventory.Add(item.itemId, item.category, 1, 1), Is.EqualTo(1));
            }
            Assert.That(inventory.Add(potion.itemId, potion.category, 99, 99), Is.EqualTo(99));
            int emptySlots = InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount;
            Assert.That(inventory.Add(filler, ItemCategory.Material, emptySlots, 1), Is.EqualTo(emptySlots));
            UnityEvent completed = (UnityEvent)typeof(NpcInteraction3D).GetField("onInteracted",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(chest);
            int completions = 0;
            completed.AddListener(() => completions++);

            Assert.IsTrue(chest.CanInteract(knight.Actor.Hash));
            foreach (ItemEntry item in equipment)
            {
                Assert.That(GameManager.WorldItems.GetRemaining(placement, item), Is.EqualTo(1));
            }
            ItemEntry starter = new ItemEntry { itemId = 4214, category = ItemCategory.Core, count = 1, maxStack = 1 };
            Assert.AreEqual(1, inventory.GetCount(starter.itemId, starter.category));
            Assert.AreEqual(1, GameManager.WorldItems.GetRemaining(placement, starter));
            Assert.IsTrue(chest.TryInteract(knight), "所持済みの装備を同じ個数のまま受領済みにする");
            Assert.AreEqual(1, inventory.GetCount(starter.itemId, starter.category));
            Assert.AreEqual(0, GameManager.WorldItems.GetRemaining(placement, starter));
            foreach (ItemEntry item in equipment)
            {
                Assert.That(inventory.GetCount(item.itemId, item.category), Is.EqualTo(1));
                Assert.That(GameManager.WorldItems.GetRemaining(placement, item), Is.Zero);
            }
            Assert.That(GameManager.WorldItems.GetRemaining(placement, potion), Is.EqualTo(2));
            Assert.IsTrue(marker.activeInHierarchy);
            Assert.That(completions, Is.Zero);
            Assert.IsFalse(chest.TryInteract(knight));

            Assert.That(inventory.Remove(filler, 1), Is.EqualTo(1));
            Assert.IsTrue(chest.TryInteract(knight));
            Assert.That(inventory.GetConsumableCount(potion.itemId), Is.EqualTo(101));
            Assert.That(completions, Is.EqualTo(1));
            Assert.IsFalse(marker.activeInHierarchy);
            Assert.IsFalse(chest.CanInteract(knight.Actor.Hash));

            SaveManager saves = GameManager.Saves;
            Assert.IsNotNull(saves.Save(0));
            Assert.IsTrue(saves.Load(0));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsFalse(chest.TryInteract(knight));
            Assert.That(completions, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator AuthoredWorldLoot_ShieldFromSupplyChestCanBeEquippedAndRestored()
        {
            const int shieldId = 4231;
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            PlayerCombatLoadout3D.ShieldOption option = loadout.Shields.Single(item => item.ItemId == shieldId);
            GameObject shieldVisual = option.Visual;
            Assert.IsNotNull(shieldVisual, "The practice shield must reference its authored plate.");
            Assert.That(shieldVisual.transform.parent.name, Is.EqualTo("Left arm"));
            Assert.That(shieldVisual.transform.parent.IsChildOf(knight.transform), Is.True);
            Assert.That(shieldVisual.GetComponentsInChildren<MeshRenderer>(true), Is.Not.Empty);
            Assert.That(shieldVisual.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(shieldVisual.activeSelf, Is.False);
            SaveManager saves = GameManager.Saves;
            Assert.IsNotNull(saves.Save(1));
            NpcInteraction3D chest = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition supply chest");
            NpcInteraction3D table = Find<NpcInteraction3D>("Expedition equipment table");
            VisualElement root = Find<UIDocument>("Expedition loadout and growth").rootVisualElement;
            Assert.That(GameManager.Inventory.GetCount(shieldId, ItemCategory.Shield), Is.Zero);

            yield return WalkNear(knight, chest.transform.position);
            Assert.IsTrue(chest.TryInteract(knight));
            Assert.That(GameManager.Inventory.GetCount(shieldId, ItemCategory.Shield), Is.EqualTo(1));
            Assert.IsFalse(chest.TryInteract(knight));

            yield return WalkNear(knight, table.transform.position);
            Assert.IsTrue(table.TryInteract(knight));
            Submit(root, "loadout-tab-shields");
            Submit(root, $"loadout-shield-{shieldId}");
            Assert.AreEqual(shieldId, loadout.CurrentShieldId);
            EquipmentDefinition shield = option.Equipment;
            Assert.That(shieldVisual.activeInHierarchy, Is.True);
            int owner = knight.Actor.Hash;
            Assert.AreSame(shield, GameManager.Equipment.GetHolder(owner).Shield);
            Assert.IsNotNull(saves.Save(0));

            Assert.IsTrue(loadout.OwnsShield(4232));
            Submit(root, "loadout-shield-4232");
            Assert.AreEqual(4232, loadout.CurrentShieldId);
            Assert.AreEqual(4f, GameManager.Data.GetEquipmentStatus(owner).totalWeight);
            Assert.AreEqual("踏み込み斬り", loadout.ResolveTechnique(knight.Actor).attackName);
            string info = ExpeditionEquipmentDescription.FromLoadout(loadout, ItemCategory.Shield, 4232);
            StringAssert.Contains("武器技を優先", info);
            StringAssert.Contains("受け値 40%", info);
            StringAssert.Contains("物理 60%", info);
            Submit(root, "loadout-shield-clear");
            Assert.IsNull(GameManager.Equipment.GetHolder(owner).Shield);
            Assert.That(shieldVisual.activeSelf, Is.False);
            Assert.IsTrue(saves.Load(0));
            yield return null;
            Assert.IsNull(root.Q("expedition-loadout"));
            Assert.AreEqual(shieldId, loadout.CurrentShieldId);
            Assert.AreSame(shield, GameManager.Equipment.GetHolder(owner).Shield);
            Assert.That(GameManager.Inventory.GetCount(shieldId, ItemCategory.Shield), Is.EqualTo(1));
            Assert.That(shieldVisual.activeInHierarchy, Is.True);

            Assert.IsTrue(loadout.TrySwitchGrip(knight.Actor));
            Assert.AreEqual(GripMode.TwoHanded, GameManager.Data.GetEquipmentStatus(owner).gripMode);
            Assert.AreEqual(shieldId, loadout.CurrentShieldId);
            Assert.IsNull(GameManager.Equipment.GetHolder(owner).Shield);
            Assert.That(shieldVisual.activeSelf, Is.False);
            Assert.IsTrue(saves.Load(0));
            yield return null;
            Assert.AreEqual(GripMode.OneHanded, GameManager.Data.GetEquipmentStatus(owner).gripMode);
            Assert.AreSame(shield, GameManager.Equipment.GetHolder(owner).Shield);
            Assert.That(shieldVisual.activeInHierarchy, Is.True);
            Assert.IsTrue(saves.Load(1));
            yield return null;
            Assert.IsNull(GameManager.Equipment.GetHolder(owner).Shield);
            Assert.That(shieldVisual.activeSelf, Is.False);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        [UnityTest]
        public IEnumerator AuthoredWorldLoot_ExpeditionMockMakesPreviouslyUnownedEquipmentSelectable()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            Assert.IsFalse(loadout.OwnsWeapon(4203));
            Assert.IsFalse(loadout.OwnsCore(4213));
            Assert.IsFalse(loadout.OwnsSpell(4223));
            Assert.IsFalse(loadout.OwnsSpell(4224));

            NpcInteraction3D[] interactions = _mock.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<NpcInteraction3D>(true)).ToArray();
            NpcInteraction3D weapon = interactions.SingleOrDefault(item => item.name == "[PLACEHOLDER] Expedition weapon pickup");
            NpcInteraction3D chest = interactions.SingleOrDefault(item => item.name == "[PLACEHOLDER] Expedition supply chest");
            Assert.IsNotNull(weapon, "The mock scene needs an authored weapon pickup.");
            Assert.IsNotNull(chest, "The mock scene needs an authored chest.");

            yield return WalkNear(knight, weapon.transform.position);
            Assert.IsTrue(weapon.TryInteract(knight));
            yield return WalkNear(knight, chest.transform.position);
            int potions = GameManager.Inventory.GetConsumableCount(4101);
            Assert.IsTrue(chest.TryInteract(knight));
            Assert.That(GameManager.Inventory.GetConsumableCount(4101), Is.EqualTo(potions + 2));
            Assert.IsFalse(chest.TryInteract(knight));

            ExpeditionLoadoutPanel3D panel = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            panel.Open();
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            Submit(root, "loadout-weapon-4203");
            Assert.That(loadout.CurrentWeaponId, Is.EqualTo(4203));
            Submit(root, "loadout-tab-cores");
            Submit(root, "loadout-core-4213");
            Assert.That(loadout.CurrentCoreId, Is.EqualTo(4213));
            Assert.IsNull(root.Q<Button>("loadout-tab-magic"));
            Submit(root, "loadout-close");
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_ReflectionDrillReturnsAHostileBoltToItsCaster()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            CompanionController3D sister = Find<CompanionController3D>("[PLACEHOLDER] Expedition sister");
            ActorRef sisterRef = sister.GetComponent<CharacterActor3D>().Actor;
            ExpeditionLoadoutPanel3D panel = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            panel.Open();
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            Submit(root, "loadout-tab-cooperation");
            Assert.AreEqual("反射盾", root.Q<Button>("loadout-cooperation-4243")?.text);
            Submit(root, "loadout-cooperation-4243");
            Submit(root, "loadout-close");

            int knightHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            bool reflected = false;
            using var observation = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                if (change.result.defenderRef == caster.Actor && change.result.attackerRef == sisterRef
                    && change.result.actionInstanceId == 0 && change.result.totalDamage > 0) { reflected = true; }
            });

            // この位置は試射範囲の外。最後に射手の前まで西へ進む。
            yield return WalkNear(knight, new Vector3(-1.9f, 0f, -1.7f));
            yield return WalkNear(knight, caster.transform.position + Vector3.right * 2.6f);
            Vector3 facing = Vector3.ProjectOnPlane(caster.transform.position - knight.transform.position, Vector3.up);
            knight.transform.rotation = Quaternion.LookRotation(facing);
            Assert.IsTrue(sister.TryCooperate(knight));

            for (int step = 0; step < 200 && !reflected; step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(reflected);
            Assert.AreEqual(knightHp, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp);
        }

        [UnityTest, Performance, Category("ExpeditionSummonProfile")]
        public IEnumerator SummonLifecycleProfile_MeasuresReinforcementAtThreeActorCapacity()
        {
            yield return LoadMock(makeActive: true);
            ExpeditionSummonLifecycleProfile.PrepareTwoEngineers();
            var deployment = Find<ExpeditionSummonDeployment3D>("[PLACEHOLDER] Expedition sister");
            var drill = Find<ExpeditionReinforcementDrill3D>("Reinforcement drill");
            var budget = drill.GetComponent<ExpeditionEncounterBudget3D>();
            var requested = new[] { new ExpeditionSquad.Selection(ExpeditionSummonLifecycleProfile.Species, 1) };
            var units = new List<ExpeditionSummonDeployment3D.DeployedSummon>(3);
            Assert.IsTrue(deployment.TryDeployConfirmed());
            deployment.CopyActiveSummons(units);
            Assert.AreEqual(2, units.Count);
            ActorRef first = units[0].Actor;
            ActorRef second = units[1].Actor;
            var deploy = new ExpeditionSummonLifecycleProfile("Expedition.Reinforcement");
            var withdraw = new ExpeditionSummonLifecycleProfile("Expedition.Withdraw");
            float originalScale = Time.timeScale;
            try
            {
                Time.timeScale = 0f;
                for (int i = -ExpeditionSummonLifecycleProfile.Warmup; i < ExpeditionSummonLifecycleProfile.Samples; i++)
                {
                    bool measured = i >= 0;
                    drill.Open();
                    Assert.IsTrue(budget.CanDeployReinforcements);
                    deploy.Begin();
                    bool deployed = budget.TryDeployReinforcements(requested);
                    deploy.End(measured);
                    Assert.IsTrue(deployed);
                    deployment.CopyActiveSummons(units);
                    Assert.AreEqual(3, units.Count);
                    ActorRef temporary = units[2].Actor;
                    Assert.IsTrue(units[2].IsReinforcement);
                    Assert.IsTrue(GameManager.Actors.IsCurrent(temporary));
                    deploy.ObserveModel((CharacterActor3D)GameManager.Data.GetManaged(temporary.Hash), measured);
                    yield return null;
                    deploy.ObserveEditorFrame(measured);
                    withdraw.Begin();
                    drill.Withdraw();
                    withdraw.End(measured);
                    deployment.CopyActiveSummons(units);
                    Assert.AreEqual(2, units.Count);
                    Assert.AreEqual(first, units[0].Actor);
                    Assert.AreEqual(second, units[1].Actor);
                    Assert.IsFalse(GameManager.Actors.IsCurrent(temporary));
                    yield return null;
                    withdraw.ObserveEditorFrame(measured);
                }
            }
            finally { Time.timeScale = originalScale; }
        }

        [UnityTest]
        public IEnumerator AuthoredReinforcementDrill_UsesPreparedDeckAndRetiresOnlyTemporarySummons()
        {
            const string species = "goblin-engineer";
            const string questCompletion = "test.mine-survey.report";
            yield return LoadMock(makeActive: true);

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerCharacterInput3D controls = knight.GetComponent<PlayerCharacterInput3D>();
            controls.enabled = false;
            EncounterGoal3D drill = Find<EncounterGoal3D>("Reinforcement drill");
            BossEncounter3D boss = Find<BossEncounter3D>("Cave Sentinel encounter");
            NpcInteraction3D muster = Find<NpcInteraction3D>("Drill muster post");
            NpcInteraction3D retreat = Find<NpcInteraction3D>("Drill retreat post");
            SerializedProperty targets = new SerializedObject(controls).FindProperty("interactionTargets");
            UnityEngine.Object[] authoredTargets = Enumerable.Range(0, targets.arraySize)
                .Select(index => targets.GetArrayElementAtIndex(index).objectReferenceValue).ToArray();
            CollectionAssert.Contains(authoredTargets, muster);
            CollectionAssert.Contains(authoredTargets, retreat);
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>("[PLACEHOLDER] Expedition sister");
            ExpeditionSquadPanel panel = Find<ExpeditionSquadPanel>("Expedition squad panel");
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.That(drill.Traits, Is.EqualTo(EncounterTraits.GroupBattle));
            Assert.That(boss.Traits, Is.EqualTo(EncounterTraits.Boss));

            yield return WalkNear(knight, muster.transform.position);
            Assert.IsTrue(muster.CanInteract(knight.Actor.Hash));
            muster.Interact(knight.Actor.Hash);
            Assert.IsFalse(drill.IsRunning);
            Assert.IsFalse(panel.isActiveAndEnabled);

            // The authored quest fixture covers earning this same completion through dialogue.
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(questCompletion,
                new[] { new ExpeditionAidUnlocks.Completion(questCompletion, species) }));
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 2) }));
            muster.Interact(knight.Actor.Hash);
            Assert.IsTrue(drill.IsRunning);
            Assert.IsTrue(panel.isActiveAndEnabled);
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            Submit(root, "expedition-reinforcements");
            Submit(root, "expedition-increase");
            Assert.IsFalse(root.Q<Button>("expedition-increase").enabledInHierarchy);
            Submit(root, "expedition-preset-save");
            Submit(root, "expedition-decrease");
            Submit(root, "expedition-preset-load");
            Assert.That(root.Q<Label>("expedition-count").text, Is.EqualTo("体数 1 / 1"));

            // Deploy the normal group and reinforcement in one tick so both original points are occupied.
            Assert.IsTrue(deployment.TryDeployConfirmed());
            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            ActorRef[] normal = summons.Select(unit => unit.Actor).ToArray();
            Assert.That(normal, Has.Length.EqualTo(2));
            Submit(root, "expedition-confirm");
            deployment.CopyActiveSummons(summons);
            ActorRef reinforcement = summons.Single(unit => unit.IsReinforcement).Actor;
            Assert.That(summons.Count, Is.EqualTo(3));
            Assert.IsFalse(normal.Contains(reinforcement));
            CharacterActor3D extra = (CharacterActor3D)GameManager.Data.GetManaged(reinforcement.Hash);
            Assert.IsTrue(Find<EncounterCombat3D>("Reinforcement drill").Drives(extra));
            Vector3 reservedPoint = Find<Transform>("Drill reserve deployment").position;
            Assert.That(Vector3.Distance(extra.Motor.FeetPosition, reservedPoint), Is.LessThan(0.1f));
            Assert.IsFalse(root.Q<Button>("expedition-confirm").enabledInHierarchy);
            Submit(root, "expedition-close");

            yield return WalkNear(knight, Find<Transform>("Drill goal").position);
            yield return new WaitForFixedUpdate();
            Assert.That(drill.Result.state, Is.EqualTo(ChallengeState.Completed));
            VerifyNormalGroup();
            Assert.IsFalse(GameManager.Actors.IsCurrent(reinforcement));

            yield return WalkNear(knight, muster.transform.position);
            muster.Interact(knight.Actor.Hash);
            Assert.IsTrue(drill.IsRunning);
            root = panel.GetComponent<UIDocument>().rootVisualElement;
            Submit(root, "expedition-reinforcements");
            Submit(root, "expedition-preset-load");
            Submit(root, "expedition-confirm");
            deployment.CopyActiveSummons(summons);
            ActorRef retry = summons.Single(unit => unit.IsReinforcement).Actor;
            Assert.That(retry, Is.Not.EqualTo(reinforcement));
            Submit(root, "expedition-close");

            yield return WalkNear(knight, retreat.transform.position);
            Assert.IsTrue(retreat.CanInteract(knight.Actor.Hash));
            retreat.Interact(knight.Actor.Hash);
            Assert.That(drill.Result.state, Is.EqualTo(ChallengeState.Failed));
            VerifyNormalGroup();
            Assert.IsFalse(GameManager.Actors.IsCurrent(retry));
            Assert.That(boss.Result.state, Is.EqualTo(ChallengeState.Ready), "訓練の失敗はボス部屋の外のボス戦を始めも終えもしない");

            void VerifyNormalGroup()
            {
                deployment.CopyActiveSummons(summons);
                Assert.That(summons.Select(unit => unit.Actor), Is.EquivalentTo(normal));
                Assert.That(squad.ConfirmedCount, Is.EqualTo(2));
            }
        }

        [UnityTest]
        public IEnumerator AuthoredReinforcementDrill_WhenPanelIsDestroyed_TearsDownTheAttemptOnce()
        {
            const string species = "goblin-engineer";
            const string questCompletion = "test.mine-survey.report";
            yield return LoadMock(makeActive: true);

            ExpeditionReinforcementDrill3D drill = Find<ExpeditionReinforcementDrill3D>("Reinforcement drill");
            EncounterGoal3D encounter = drill.GetComponent<EncounterGoal3D>();
            ExpeditionEncounterBudget3D budget = drill.GetComponent<ExpeditionEncounterBudget3D>();
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>("[PLACEHOLDER] Expedition sister");
            ExpeditionSquadPanel panel = Find<ExpeditionSquadPanel>("Expedition squad panel");
            GameObject opponent = Find<Transform>("[PLACEHOLDER] Drill opponent").gameObject;
            List<ChallengeState> endings = new();
            encounter.Ended += endings.Add;

            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(questCompletion,
                new[] { new ExpeditionAidUnlocks.Completion(questCompletion, species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());
            drill.Open();
            Assert.IsTrue(panel.isActiveAndEnabled);
            Assert.IsTrue(opponent.activeSelf);
            Assert.IsTrue(budget.TryDeployReinforcements(new[] { new ExpeditionSquad.Selection(species, 1) }));
            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            ActorRef normal = summons.Single(unit => !unit.IsReinforcement).Actor;
            ActorRef reinforcement = summons.Single(unit => unit.IsReinforcement).Actor;

            UnityEngine.Object.Destroy(panel.gameObject);
            yield return null;
            Assert.IsTrue(panel == null);
            Assert.IsTrue(encounter.IsRunning);
            drill.enabled = false;
            Assert.IsFalse(opponent.activeSelf);
            Assert.IsFalse(budget.IsOpen);
            Assert.IsTrue(GameManager.Actors.IsCurrent(normal));
            Assert.IsFalse(GameManager.Actors.IsCurrent(reinforcement));

            yield return SceneManager.UnloadSceneAsync(_mock);
            CollectionAssert.AreEqual(new[] { ChallengeState.Failed }, endings);
        }

        private IEnumerator ReachAndDefeatSentinel()
        {
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerCharacterInput3D input = knight.GetComponent<PlayerCharacterInput3D>();
            input.enabled = false;
            BossEncounter3D encounter = Find<BossEncounter3D>("Cave Sentinel encounter");
            CharacterActor3D sentinel = Find<CharacterActor3D>("[PLACEHOLDER] Cave Sentinel");
            Assert.IsFalse(encounter.IsRunning);
            Assert.IsTrue(sentinel.IsAlive);

            LevelStreamingController streaming = GameManager.LevelStreaming;
            yield return WalkForward(knight, 1f);
            yield return WaitForArea(streaming, k_PassageA);
            yield return WalkForward(knight, 5.8f);
            yield return WaitForArea(streaming, k_PassageB);
            yield return WalkForward(knight, sentinel.transform.position.z - 1.75f);
            Assert.IsTrue(knight.Motor.IsGrounded);
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(_mock));
            Assert.IsTrue(encounter.IsRunning);
            yield return DefeatSentinel(knight, input, sentinel);
            Assert.IsFalse(sentinel.IsAlive);
            Assert.That(encounter.Result.state, Is.EqualTo(ChallengeState.Completed));
        }

        [UnityTest]
        public IEnumerator NextPlaythrough_ProgressionKeyFromConfiguredChestCanBeCollectedAgain()
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            const int keyId = 9130;
            const int materialId = 9131;
            NpcInteraction3D chest = AddLoot(knight.Motor.FeetPosition + Vector3.right * 0.5f, "fixture/entrance/key", true,
                new ItemEntry { itemId = keyId, category = ItemCategory.KeyItem, count = 1, maxStack = 1 },
                new ItemEntry { itemId = materialId, category = ItemCategory.Material, count = 2, maxStack = 99 });
            Assert.IsTrue(chest.TryInteract(knight));
            Assert.IsFalse(chest.TryInteract(knight));
            Assert.AreEqual(1, GameManager.Inventory.GetCount(keyId, ItemCategory.KeyItem));
            Assert.AreEqual(2, GameManager.Inventory.GetCount(materialId, ItemCategory.Material));
            int equippedWeapon = GameManager.CombatLoadout.WeaponId;
            Assert.AreNotEqual(PlayerCombatLoadoutSelection.k_EmptyItem, equippedWeapon);

            SaveManager saves = GameManager.Saves;
            var store = new SaveDataStore(_saveDirectory);
            GameManager.NextPlaythrough.MarkCleared();
            Assert.IsTrue(GameManager.NextPlaythrough.TryBeginNextPlaythrough(saves.ActiveSlotIndex, saves.LoadRevision, 1, k_Mock, store));
            Assert.AreEqual(0, GameManager.Inventory.GetCount(keyId, ItemCategory.KeyItem));
            Assert.AreEqual(equippedWeapon, GameManager.CombatLoadout.WeaponId);
            Assert.IsTrue(chest.TryInteract(knight));
            Assert.IsFalse(chest.TryInteract(knight));
            Assert.AreEqual(1, GameManager.Inventory.GetCount(keyId, ItemCategory.KeyItem));
            Assert.AreEqual(2, GameManager.Inventory.GetCount(materialId, ItemCategory.Material));
        }

        private NpcInteraction3D AddLoot(Vector3 position, string id, bool chest, params ItemEntry[] items) =>
            AddLoot(position, id, chest, false, items);

        private NpcInteraction3D AddLoot(Vector3 position, string id, bool chest, bool respawnOnAreaReload, params ItemEntry[] items) =>
            AddLoot(position, id, chest, respawnOnAreaReload, items, null);

        private NpcInteraction3D AddLootWithConsumable(Vector3 position, string id, ConsumableDefinition item, int count) =>
            AddLoot(position, id, true, false, new[] { new ItemEntry { count = count } }, item);

        private NpcInteraction3D AddLoot(Vector3 position, string id, bool chest, bool respawnOnAreaReload,
            ItemEntry[] items, ConsumableDefinition consumable)
        {
            GameObject root = new GameObject(id);
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, _mock);
            root.transform.position = position;
            WorldItemPickup3D pickup = root.AddComponent<WorldItemPickup3D>();
            SerializedObject serialized = new SerializedObject(pickup);
            serialized.FindProperty("placementId").stringValue = id;
            serialized.FindProperty("chest").boolValue = chest;
            serialized.FindProperty("respawnOnAreaReload").boolValue = respawnOnAreaReload;
            SerializedProperty grants = serialized.FindProperty("items");
            grants.arraySize = items.Length;
            for (int index = 0; index < items.Length; index++)
            {
                SerializedProperty row = grants.GetArrayElementAtIndex(index);
                if (consumable != null)
                {
                    SerializedProperty source = row.FindPropertyRelative("useConsumableDefinition");
                    Assert.That(source, Is.Not.Null);
                    source.boolValue = true;
                    row.FindPropertyRelative("consumable").objectReferenceValue = consumable;
                    row.FindPropertyRelative("count").intValue = items[index].count;
                    continue;
                }
                row.FindPropertyRelative("itemId").intValue = items[index].itemId;
                row.FindPropertyRelative("category").enumValueIndex = (int)items[index].category;
                row.FindPropertyRelative("count").intValue = items[index].count;
                row.FindPropertyRelative("maxStack").intValue = items[index].maxStack;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(true);
            return root.GetComponent<NpcInteraction3D>();
        }

        [UnityTest]
        public IEnumerator AuthoredMockMerchant_ReopeningSlotDoesNotReplenishSoldDraughts()
        {
            SaveSlotData saved = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt != 0) { yield return UnloadMock(); }
                AddDeviceBeforeLoad<Gamepad>();
                yield return LoadMock(makeActive: true);
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
                if (saved != null)
                {
                    GameManager.Saves.SetSlotData(0, saved);
                    Assert.IsTrue(GameManager.Saves.Load(0));
                    yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
                }
                CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
                NpcInteraction3D supply = Find<NpcInteraction3D>("Healing draught supplies");
                PlaceKnight(knight, supply.transform.position + new Vector3(0f, 0.05f, -0.65f));
                Assert.AreEqual(attempt == 0, supply.TryInteract(knight));
                int remaining = new[] { 3, 2, 0 }[attempt];
                Assert.AreEqual(remaining, GameManager.Inventory.GetConsumableCount(4101));
                Assert.AreEqual(3 - remaining, GameManager.Currency.Balance);
                if (remaining == 0) { yield break; }

                Interact("[PLACEHOLDER] Expedition mock merchant");
                VisualElement shop = Find<UIDocument>("Expedition mock shop panel").rootVisualElement.Q("expedition-shop");
                Assert.AreEqual("売る 1", shop.Q<Button>("shop-sell-0").text);
                for (int i = 0; i <= attempt; i++) { Submit(shop, "shop-sell-0"); }
                Assert.AreEqual(remaining - attempt - 1, GameManager.Inventory.GetConsumableCount(4101));
                Assert.AreEqual(attempt == 0 ? 1 : 3, GameManager.Currency.Balance);
                Submit(shop, "shop-close");
                saved = GameManager.Saves.Save(0);
                Assert.IsNotNull(saved);

                void Interact(string name)
                {
                    NpcInteraction3D target = Find<NpcInteraction3D>(name);
                    PlaceKnight(knight, target.transform.position + new Vector3(0f, 0.05f, -0.65f));
                    Assert.IsTrue(target.TryInteract(knight), name);
                }
            }
        }

        [UnityTest]
        public IEnumerator AuthoredMockMerchant_WhenKnightHoldsInteract_OpensItsSampleCatalog()
        {
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerInput input = knight.GetComponent<PlayerInput>();
            NpcInteraction3D merchant = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition mock merchant");
            NpcInteraction3D supplies = Find<NpcInteraction3D>("Healing draught supplies");
            UIDocument document = Find<UIDocument>("Expedition mock shop panel");
            VisualElement root = document.rootVisualElement;
            Assert.That(merchant.InteractionType, Is.EqualTo(InteractionType.Shop));
            Assert.IsNotNull(merchant.GetComponent<ExpeditionShop3D>());
            Assert.IsNotNull(root);

            int initialHealing = GameManager.Inventory.GetCount(4101, ItemCategory.Consumable);
            PlaceNear(supplies);
            Assert.IsTrue(supplies.CanInteract(knight.Actor.Hash));
            supplies.Interact(knight.Actor.Hash);
            Assert.That(GameManager.Inventory.GetCount(4101, ItemCategory.Consumable), Is.EqualTo(initialHealing + 3));
            PlaceNear(merchant);
            Assert.IsTrue(merchant.CanInteract(knight.Actor.Hash));

            try
            {
                input.SwitchCurrentControlScheme("Gamepad", pad);
                Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.East));
                InputSystem.Update();
                Assert.IsNull(root.Q<VisualElement>("expedition-shop"));
                yield return new WaitForSecondsRealtime(InputSystem.settings.defaultHoldTime + 0.1f);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.Update();
                yield return new WaitForFixedUpdate();

                VisualElement shop = root.Q<VisualElement>("expedition-shop");
                Assert.IsNotNull(shop);
                Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
                ConsumableDefinition potion = AssetDatabase.LoadAssetAtPath<ConsumableDefinition>(
                    "Assets/MyAsset/Data/PLACEHOLDER_HealingDraught3D.asset");
                Assert.IsNotNull(potion);
                Assert.That(shop.Q<Label>("shop-owned-0").text, Is.EqualTo($"{potion.DisplayName}　所持 {initialHealing + 3}"));
                Assert.That(shop.Q<Button>("shop-buy-0").text, Is.EqualTo("買う 20"));
                Assert.That(shop.Q<Label>("shop-owned-1").text, Does.Contain("坑道の重弩"));
                Assert.IsNotNull(shop.Q<Button>("shop-sell-0"));
                Assert.IsNull(shop.Q<Button>("shop-sell-1"));

                GameManager.Currency.Add(20);
                int balance = GameManager.Currency.Balance;
                Submit(shop, "shop-sell-0");
                Submit(shop, "shop-sell-0");
                Submit(shop, "shop-sell-0");
                Assert.That(GameManager.Currency.Balance, Is.EqualTo(balance + 3));
                Assert.That(GameManager.Inventory.GetCount(4101, ItemCategory.Consumable), Is.EqualTo(initialHealing));
                Submit(shop, "shop-buy-0");
                Assert.That(GameManager.Currency.Balance, Is.EqualTo(balance - 17));
                Assert.That(GameManager.Inventory.GetCount(4101, ItemCategory.Consumable), Is.EqualTo(initialHealing + 1));
                Submit(shop, "shop-close");
                Assert.IsNull(root.Q<VisualElement>("expedition-shop"));
                Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
            }
            finally { InputSystem.RemoveDevice(pad); }

            void PlaceNear(NpcInteraction3D marker)
            {
                knight.Body.enabled = false;
                knight.transform.position = marker.transform.position + new Vector3(0f, 0.05f, -0.65f);
                knight.Body.enabled = true;
                Physics.SyncTransforms();
            }
        }

        [UnityTest]
        public IEnumerator AuthoredItemViews_ItemsTabControlsShopAndLoadoutWithoutBuyingOrEquipping()
        {
            yield return LoadMock();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var merchant = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition mock merchant");
            var table = Find<NpcInteraction3D>("Expedition equipment table");
            var shop = Find<UIDocument>("Expedition mock shop panel").rootVisualElement;
            var preparation = Find<UIDocument>("Expedition loadout and growth").rootVisualElement;
            const string preference = "CaveDungeon.Items.DisplayMode";
            bool hadPreference = PlayerPrefs.HasKey(preference);
            int savedValue = PlayerPrefs.GetInt(preference);
            ExpeditionItemDisplayMode originalMode = ExpeditionItemDisplaySettings.Mode;
            int originalBalance = GameManager.Currency.Balance;
            int originalWeapon = knight.GetComponent<PlayerCombatLoadout3D>().CurrentWeaponId;
            try
            {
                ExpeditionItemDisplaySettings.Mode = ExpeditionItemDisplayMode.Details;
                PlaceKnight(knight, table.transform.position + new Vector3(0f, 0.05f, -0.65f));
                Assert.IsTrue(table.TryInteract(knight));
                var sword = preparation.Q("item-display-Weapon-4201");
                Assert.IsNotNull(sword);
                Assert.That(sword.Q<Label>("item-display-details").text, Does.Contain("重量"));

                Assert.IsTrue(GameManager.SisterProgression.RecordDefeat("captain/3"));
                Submit(preparation, "prep-tab-items");
                yield return null;
                Submit(preparation, "item-display-mode");
                Assert.That(ExpeditionItemDisplaySettings.Mode, Is.EqualTo(ExpeditionItemDisplayMode.IconAndFlavor));
                VisualElement shards = preparation.Q("inventory-blessing-shards");
                shards.Focus();
                yield return null;
                Assert.That(preparation.Q("inventory-details").Q<Label>("item-display-flavor").text, Does.Contain("祭壇"));
                Assert.That(shards.Q<Label>("inventory-shard-progress").text, Does.Contain("許しを得る → Lv.2"));
                Submit(preparation, "prep-tab-loadout");
                yield return null;
                sword = preparation.Q("prep-preview").Q("item-display-Weapon-4201");
                Assert.That(sword.Q<Label>("item-display-flavor").style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.IsNotNull(preparation.Q("prep-preview-header").Q<Image>().sprite);
                Submit(preparation, "loadout-close");

                PlaceKnight(knight, merchant.transform.position + new Vector3(0f, 0.05f, -0.65f));
                Assert.IsTrue(merchant.TryInteract(knight));
                var potion = shop.Q("item-display-Consumable-4101");
                Assert.IsNotNull(potion);
                Assert.That(potion.Q<Label>("item-display-flavor").style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(potion.Q<Label>("item-display-flavor").text, Is.Not.Empty);
                Assert.IsNotNull(potion.Q<Image>("item-display-icon").sprite);
                Assert.IsNull(shop.Q<Button>("item-display-mode"));
                Assert.That(GameManager.Currency.Balance, Is.EqualTo(originalBalance));
                Assert.That(knight.GetComponent<PlayerCombatLoadout3D>().CurrentWeaponId, Is.EqualTo(originalWeapon));
            }
            finally
            {
                ExpeditionItemDisplaySettings.Mode = originalMode;
                if (hadPreference) { PlayerPrefs.SetInt(preference, savedValue); }
                else { PlayerPrefs.DeleteKey(preference); }
                PlayerPrefs.Save();
            }
        }

        [UnityTest]
        public IEnumerator AuthoredWarp_MerchantAndEquipmentTableLeadToGamepadWarpBesideSister()
        {
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            PlayerInput input = knight.GetComponent<PlayerInput>();
            NpcInteraction3D merchant = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition mock merchant");
            NpcInteraction3D table = Find<NpcInteraction3D>("Expedition equipment table");
            VisualElement shop = Find<UIDocument>("Expedition mock shop panel").rootVisualElement;
            VisualElement preparation = Find<UIDocument>("Expedition loadout and growth").rootVisualElement;
            InputSettings settings = InputSystem.settings;
            var previousRouting = settings.editorInputBehaviorInPlayMode;
            var previousFocus = settings.backgroundBehavior;
            bool previousRunInBackground = Application.runInBackground;
            try
            {
                // バッチ実行にはフォーカスされたGame Viewがないため、模擬パッドの入力をゲームへ送る。
                Application.runInBackground = true;
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                input.SwitchCurrentControlScheme("Gamepad", pad);
                PlaceKnight(knight, merchant.transform.position + new Vector3(0f, 0.05f, -0.65f));
                Assert.IsTrue(merchant.TryInteract(knight));
                Assert.That(shop.Q<Label>("shop-owned-2").text, Does.Contain("連携ワープ"));
                Assert.IsFalse(loadout.OwnsCooperation(4244));
                GameManager.Currency.Add(20);
                int beforePurchase = GameManager.Currency.Balance;
                Submit(shop, "shop-buy-2");
                Assert.IsTrue(loadout.OwnsCooperation(4244));
                Assert.AreEqual(beforePurchase - 20, GameManager.Currency.Balance);
                Submit(shop, "shop-close");

                PlaceKnight(knight, table.transform.position + new Vector3(0f, 0.05f, -0.65f));
                Assert.IsTrue(table.TryInteract(knight));
                Assert.AreEqual("UI", input.currentActionMap.name);
                Submit(preparation, "loadout-tab-cooperation");
                Submit(preparation, "loadout-cooperation-4244");
                Submit(preparation, "loadout-warp-beside-sister");
                Assert.AreEqual(CooperationWarpDestination.BesideSister, loadout.CurrentWarpDestination);
                Submit(preparation, "loadout-close");
                Assert.AreEqual("Player", input.currentActionMap.name);
                yield return new WaitForFixedUpdate();

                Vector3 departure = knight.Motor.FeetPosition;
                Vector3 caster = sister.Motor.FeetPosition;
                Assert.That(Vector3.Distance(departure, caster), Is.GreaterThan(2f));
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadRight));
                InputSystem.Update();
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.Update();
                yield return new WaitForFixedUpdate();

                Assert.That(sister.GetComponent<CompanionController3D>().CooperationCooldownRemaining, Is.Positive);
                Assert.That(Vector3.Distance(departure, knight.Motor.FeetPosition), Is.GreaterThan(0.5f));
                Assert.That(Vector3.Distance(knight.Motor.FeetPosition, sister.Motor.FeetPosition), Is.InRange(1f, 2f));
                Assert.That(Vector3.Distance(caster, sister.Motor.FeetPosition), Is.LessThan(0.3f));
                Assert.IsTrue(_mock.GetPhysicsScene().Raycast(knight.Motor.FeetPosition + Vector3.up * 0.2f,
                    Vector3.down, out RaycastHit floor, 0.45f, knight.Motor.GroundLayers, QueryTriggerInteraction.Ignore));
                Assert.AreEqual(_mock, floor.collider.gameObject.scene);
            }
            finally
            {
                InputSystem.RemoveDevice(pad);
                settings.editorInputBehaviorInPlayMode = previousRouting;
                settings.backgroundBehavior = previousFocus;
                Application.runInBackground = previousRunInBackground;
            }
        }

        [UnityTest]
        public IEnumerator AuthoredMockMerchant_UnlocksHeavyCrossbowAfterRealQuestAndSentinelAndRestoresListingPerSlot()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();

            const int heavyCrossbowId = 4203;
            const int price = 35;
            const string bossFlag = "expedition.mock.sentinel.defeated";
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerCharacterInput3D controls = knight.GetComponent<PlayerCharacterInput3D>();
            controls.enabled = false;
            NpcInteraction3D merchant = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition mock merchant");
            VisualElement root = Find<UIDocument>("Expedition mock shop panel").rootVisualElement;
            FlagManager flags = GameManager.Flags;
            SaveManager saves = GameManager.Saves;
            // The authored boss autosaves to the active slot. Keep the two earlier snapshots in other slots.
            saves.SetActiveSlot(2);
            Assert.That(GameManager.Playthrough.CycleNumber, Is.EqualTo(1));
            Assert.IsFalse(GameManager.ExpeditionAid.IsUnlocked("goblin-engineer"));
            Assert.IsFalse(flags.GetLocalFlag(k_Mock, bossFlag));
            Assert.AreEqual(1, GameManager.Inventory.GetCount(4202, ItemCategory.Weapon));
            Assert.AreEqual(0, GameManager.Inventory.GetCount(heavyCrossbowId, ItemCategory.Weapon));
            AssertHeavyCrossbowAvailability(false);
            int originalCount = GameManager.Inventory.GetCount(heavyCrossbowId, ItemCategory.Weapon);
            int originalBalance = GameManager.Currency.Balance;
            Assert.That(saves.Save(0), Is.Not.Null);

            System.Type questType = System.Type.GetType("Game.Runtime.ExpeditionQuestGiver, Assembly-CSharp", throwOnError: true);
            Component quest = _mock.GetRootGameObjects().SelectMany(item => item.GetComponentsInChildren(questType, true)).Single();
            SerializedObject questSettings = new SerializedObject(quest);
            BoxCollider objective = (BoxCollider)questSettings.FindProperty("objective").objectReferenceValue;
            Assert.IsNotNull(objective);
            Assert.IsTrue((bool)questType.GetMethod("TryAccept").Invoke(quest, null));
            Vector3 center = objective.transform.TransformPoint(objective.center);
            PlaceKnight(knight, center - knight.Body.transform.TransformVector(knight.Body.center));
            yield return new WaitForFixedUpdate();
            Assert.That(questType.GetProperty("Stage").GetValue(quest), Is.EqualTo(2));
            Assert.IsTrue((bool)questType.GetMethod("TryReport").Invoke(quest, null));
            yield return null;
            Assert.That(questType.GetProperty("Stage").GetValue(quest), Is.EqualTo(3));
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked("goblin-engineer"));
            Assert.IsFalse(flags.GetLocalFlag(k_Mock, bossFlag));
            Assert.That(saves.Save(1), Is.Not.Null);
            AssertHeavyCrossbowAvailability(false);

            BossEncounter3D encounter = Find<BossEncounter3D>("Cave Sentinel encounter");
            CharacterActor3D sentinel = Find<CharacterActor3D>("[PLACEHOLDER] Cave Sentinel");
            Assert.IsFalse(encounter.IsRunning);
            PlaceKnight(knight, sentinel.Motor.FeetPosition + Vector3.back * 1.6f + Vector3.up * 0.04f);
            for (int i = 0; i < 10 && !encounter.IsRunning; i++)
            {
                knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(encounter.IsRunning, $"ground={knight.Motor.Ground.Surface}");
            yield return DefeatSentinel(knight, controls, sentinel);
            Assert.IsFalse(sentinel.IsAlive);
            Assert.That(encounter.Result.state, Is.EqualTo(ChallengeState.Completed));
            Assert.IsTrue(flags.GetLocalFlag(k_Mock, bossFlag));
            AssertHeavyCrossbowAvailability(true);

            GameManager.Currency.Add(price);
            Assert.That(saves.Save(2), Is.Not.Null);
            OpenMerchant();
            VisualElement panel = root.Q<VisualElement>("expedition-shop");
            Button buy = panel.Q<Button>("shop-buy-1");
            Assert.That(buy.text, Is.EqualTo("買う 35"));
            int count = GameManager.Inventory.GetCount(heavyCrossbowId, ItemCategory.Weapon);
            int balance = GameManager.Currency.Balance;
            Submit(panel, "shop-buy-1");
            Assert.That(GameManager.Inventory.GetCount(heavyCrossbowId, ItemCategory.Weapon), Is.EqualTo(count + 1));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(balance - price));
            Assert.That(panel.Q<Label>("shop-status").text, Is.EqualTo("購入しました"));

            GameManager.Currency.Add(price);
            int balanceBeforeRepeat = GameManager.Currency.Balance;
            Submit(panel, "shop-buy-1");
            Assert.That(panel.Q<Label>("shop-status").text, Is.EqualTo("すでに所持しています"));
            Assert.That(GameManager.Inventory.GetCount(heavyCrossbowId, ItemCategory.Weapon), Is.EqualTo(count + 1));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(balanceBeforeRepeat));

            Assert.IsTrue(saves.Load(0));
            Assert.IsFalse(flags.GetLocalFlag(k_Mock, bossFlag));
            Assert.IsFalse(GameManager.ExpeditionAid.IsUnlocked("goblin-engineer"));
            using (NavigationSubmitEvent stale = NavigationSubmitEvent.GetPooled())
            {
                stale.target = buy;
                buy.SendEvent(stale);
            }
            Assert.That(GameManager.Inventory.GetCount(heavyCrossbowId, ItemCategory.Weapon), Is.EqualTo(originalCount));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(originalBalance));
            yield return null;
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsNull(root.Q<VisualElement>("expedition-shop"));
            AssertHeavyCrossbowAvailability(false);

            Assert.IsTrue(saves.Load(1));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked("goblin-engineer"));
            Assert.IsFalse(flags.GetLocalFlag(k_Mock, bossFlag));
            AssertHeavyCrossbowAvailability(false);

            Assert.IsTrue(saves.Load(2));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked("goblin-engineer"));
            Assert.IsTrue(flags.GetLocalFlag(k_Mock, bossFlag));
            AssertHeavyCrossbowAvailability(true);

            void OpenMerchant()
            {
                PlaceKnight(knight, merchant.transform.position + new Vector3(0f, 0.05f, -0.65f));
                Assert.IsTrue(merchant.TryInteract(knight));
            }

            void AssertHeavyCrossbowAvailability(bool expected)
            {
                OpenMerchant();
                VisualElement shop = root.Q<VisualElement>("expedition-shop");
                Assert.IsNotNull(shop);
                Assert.That(shop.Q<Button>("shop-buy-0").style.display.value, Is.Not.EqualTo(DisplayStyle.None));
                Assert.That(shop.Q<Button>("shop-buy-1").style.display.value != DisplayStyle.None, Is.EqualTo(expected));
                Submit(shop, "shop-close");
            }
        }

        private static void PlaceKnight(CharacterActor3D knight, Vector3 position)
        {
            knight.Body.enabled = false;
            knight.transform.position = position;
            knight.Body.enabled = true;
            Physics.SyncTransforms();
        }

        private static IEnumerator DefeatSentinel(CharacterActor3D knight, PlayerCharacterInput3D input, CharacterActor3D sentinel)
        {
            AttackInfo sword = new SerializedObject(input).FindProperty("attack3D").objectReferenceValue as AttackInfo;
            Assert.IsNotNull(sword);
            Assert.That(sword.attack3D.shape, Is.EqualTo(AttackShape3D.Melee));
            GameActionRuntime actions = GameManager.Actions;
            for (int strike = 0; strike < 16 && sentinel.IsAlive; strike++)
            {
                int healthBefore = GameManager.Data.GetVitals(sentinel.ObjectHash).currentHp;
                Assert.IsTrue(actions.Execute3D(knight, sword, out long instanceId));
                for (int step = 0; step < 60 && actions.Execution.TryGetInstance(instanceId, out _); step++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsFalse(actions.Execution.TryGetInstance(instanceId, out _));
                if (!sentinel.gameObject.activeInHierarchy)
                {
                    Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Mock, "expedition.mock.sentinel.defeated"));
                    Assert.IsFalse(sentinel.IsAlive);
                    yield break;
                }
                Assert.That(GameManager.Data.GetVitals(sentinel.ObjectHash).currentHp, Is.LessThan(healthBefore));
            }
        }

        [UnityTest]
        public IEnumerator AuthoredExplorationFocus_EngineerReportsAndHitsTheSelectedCaster()
            => RunAuthoredExplorationFocus(loseSupport: false);

        [UnityTest]
        public IEnumerator AuthoredExplorationFocus_WhenEngineersSupportIsDisabled_WaitsForGroundAndHitsUnderSameOrder()
            => RunAuthoredExplorationFocus(loseSupport: true);

        private IEnumerator RunAuthoredExplorationFocus(bool loseSupport)
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>("[PLACEHOLDER] Expedition sister");

            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());
            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            ActorRef engineer = summons.Single(unit => !unit.IsReinforcement).Actor;
            ActorRef target = caster.Actor;
            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable receiptListener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            var hits = new List<DamageResult>();
            using System.IDisposable hitListener = GameManager.Events.OnDamageDealt.Subscribe(hit =>
            {
                if (hit.result.attackerRef == engineer && hit.result.defenderRef == target) { hits.Add(hit.result); }
            });
            var freeze = new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f };
            Assert.IsTrue(GameManager.StatusEffects.Apply(engineer.Hash, freeze));
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, target));
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.FocusFire));
            Assert.IsFalse(deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, target, aimRange: 0.5f));
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.FocusFire));
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(1));
            Assert.That(receipts[0].Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            Assert.That(receipts[0].Recipient, Is.EqualTo(engineer));
            long firstOrder = receipts[0].OrderId;

            if (loseSupport)
            {
                Assert.True(MultiLockTargeting3D.TryGetActor(engineer, out CharacterActor3D shooter));
                EncounterCombatant3D combatant = shooter.GetComponent<EncounterCombatant3D>();
                Vector3 castFeet = caster.Motor.FeetPosition;
                Vector3 towardKnight = knight.Motor.FeetPosition - castFeet;
                towardKnight.y = 0f;
                Vector3 standing = castFeet + towardKnight.normalized * 2f + Vector3.up;
                var supportObject = new GameObject("Engineer test support");
                SceneManager.MoveGameObjectToScene(supportObject, _mock);
                supportObject.layer = LayerMask.NameToLayer("Ground");
                supportObject.transform.position = standing - Vector3.up * 0.1f;
                BoxCollider support = supportObject.AddComponent<BoxCollider>();
                support.size = new Vector3(2f, 0.2f, 2f);
                PlaceOnSupport();

                int starts = 0;
                using System.IDisposable attemptListener = GameManager.Events.OnActionExecution.Subscribe(notice =>
                {
                    if (notice.kind == ActionSignalKind.Started && notice.execution.ownerRef == engineer
                        && notice.execution.targetRef == target) { starts++; }
                });
                support.enabled = false;
                Assert.That(shooter.Motor.IsGrounded, Is.True, "The last movement sample still has support.");
                Assert.IsTrue(GameManager.StatusEffects.Remove(engineer.Hash, StatusEffectId.Freeze));
                yield return new WaitForFixedUpdate();
                Assert.That(starts, Is.Zero, "An invalid support must not authorize a native attack slot.");
                Assert.That(hits, Is.Empty);
                Assert.That(shooter.Motor.IsGrounded, Is.False);
                yield return new WaitForFixedUpdate();
                Assert.That(starts, Is.Zero);
                Assert.That(receipts.Last().OrderId, Is.EqualTo(firstOrder));
                Assert.That(receipts.Last().Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));

                support.enabled = true;
                PlaceOnSupport();

                void PlaceOnSupport()
                {
                    shooter.Motor.enabled = false;
                    shooter.transform.position = standing + Vector3.up * 0.08f;
                    Physics.SyncTransforms();
                    shooter.Motor.enabled = true;
                    for (int step = 0; step < 12; step++) { shooter.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
                    Assert.That(shooter.Motor.Ground.Surface, Is.SameAs(support));
                    Assert.That(Vector3.Distance(shooter.Motor.FeetPosition, caster.Motor.FeetPosition),
                        Is.LessThan(combatant.AttackRange));
                    Assert.True(CompanionTactics3D.CanSee(shooter, caster, combatant.AttackRange, LayerMask.GetMask("Ground")));
                }
            }
            else { Assert.IsTrue(GameManager.StatusEffects.Remove(engineer.Hash, StatusEffectId.Freeze)); }
            int fullHp = GameManager.Data.GetVitals(target.Hash).currentHp;
            for (int step = 0; step < 200 && hits.Count == 0; step++) { yield return new WaitForFixedUpdate(); }
            Assert.That(hits, Is.Not.Empty);
            Assert.That(GameManager.Data.GetVitals(target.Hash).currentHp, Is.LessThan(fullHp));
            Assert.That(receipts.Exists(receipt => receipt.OrderId == firstOrder
                && receipt.Status == FieldOrderReceiptStatus.Accepted), Is.True);
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.FocusFire));
            if (loseSupport) { yield break; }

            caster.gameObject.SetActive(false);
            caster.gameObject.SetActive(true);
            Assert.That(caster.Actor, Is.Not.EqualTo(target));
            yield return new WaitForFixedUpdate();
            Assert.That(deployment.ActiveExplorationOrder, Is.Null);
            Assert.That(receipts.FindAll(receipt => receipt.OrderId == firstOrder
                && receipt.Status == FieldOrderReceiptStatus.Failed), Has.Count.EqualTo(1));
            Assert.IsFalse(deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, target));

            Assert.IsTrue(GameManager.StatusEffects.Apply(engineer.Hash, freeze));
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, caster.Actor));
            yield return new WaitForFixedUpdate();
            long nextOrder = receipts.Last().OrderId;
            Assert.That(nextOrder, Is.GreaterThan(firstOrder));
            Assert.That(receipts.Last().Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.That(deployment.ActiveExplorationOrder, Is.Null);
            Assert.That(receipts.Last().OrderId, Is.EqualTo(nextOrder));
            Assert.That(receipts.Last().Status, Is.EqualTo(FieldOrderReceiptStatus.Cancelled));
        }

        [UnityTest]
        public IEnumerator AuthoredModeSync_WaitsForBoundaryAndRestoresTheLatestSisterPreset()
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var companion = sister.GetComponent<CompanionController3D>();
            var deployment = sister.GetComponent<ExpeditionSummonDeployment3D>();
            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());
            CompanionAIConfig config = companion.GetAIConfig();
            const string guardId = "test.expedition.mode-sync-guard";
            const string followId = "test.expedition.mode-sync-follow";
            AIMode follow = config.modes[0];
            follow.modeId = followId;
            AIMode guard = new AIMode
            {
                modeId = guardId,
                modeName = "任務の間だけ防御",
                actionRules = System.Array.Empty<AIRule>(),
                actions = new[] { new ActionSlot { execType = ActionExecType.Sustained,
                    paramId = (int)SustainedAction.Guard, paramValue = 0.2f } },
                defaultActionIndex = 0,
            };
            config.modes = new[] { follow, guard };
            companion.SetAIConfig(config);
            yield return new WaitForFixedUpdate();

            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable receiptListener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipt =>
            {
                if (receipt.Action == BroadcastAction.ModeSync) { receipts.Add(receipt); }
            });
            Assert.IsFalse(deployment.TryIssueExplorationOrder(knight, BroadcastAction.ModeSync));
            var freeze = new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f };
            Assert.IsTrue(GameManager.StatusEffects.Apply(sister.Actor.Hash, freeze));
            Assert.IsTrue(Issue(guardId));
            for (int i = 0; i < 3; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(companion.ActiveModeIndex, Is.Zero);
            Assert.That(receipts.Single().Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            ActorRef recipient = sister.Actor;
            Assert.That(receipts.Single().Recipient, Is.EqualTo(recipient));
            Assert.That(receipts.Single().Issuer, Is.EqualTo(FieldOrderIssuer.CompanionAI));
            long firstId = receipts.Single().OrderId;
            Assert.IsTrue(GameManager.StatusEffects.Remove(recipient.Hash, StatusEffectId.Freeze));
            for (int i = 0; i < 40 && !GameManager.Data.GetDefenseState(recipient.Hash).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(companion.ActiveModeIndex, Is.EqualTo(1));
            Assert.IsTrue(GameManager.Data.GetDefenseState(recipient.Hash).isGuarding);
            Assert.That(receipts.Count(r => r.OrderId == firstId && r.Status == FieldOrderReceiptStatus.Accepted), Is.EqualTo(1));

            Assert.IsFalse(Issue("test.expedition.unknown-mode"));
            Assert.IsTrue(Issue(guardId));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(recipient.Hash).isGuarding);
            Assert.IsFalse(receipts.Any(r => r.OrderId != firstId && r.Status == FieldOrderReceiptStatus.Accepted));
            for (int i = 0; i < 40 && !receipts.Any(r => r.OrderId != firstId && r.Status == FieldOrderReceiptStatus.Accepted); i++)
            {
                yield return new WaitForFixedUpdate();
            }
            long secondId = receipts.Single(r => r.OrderId != firstId && r.Status == FieldOrderReceiptStatus.Accepted).OrderId;
            FieldOrderReceipt oldEnd = receipts.Single(r => r.OrderId == firstId && r.Status == FieldOrderReceiptStatus.Cancelled);
            GameManager.Events.FireFieldOrderReceipt(oldEnd);
            yield return new WaitForFixedUpdate();
            Assert.That(companion.ActiveModeIndex, Is.EqualTo(1));
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.ModeSync));

            AIMode latestFollow = follow;
            latestFollow.modeId = "test.expedition.mode-sync-latest-follow";
            latestFollow.modeName = "更新した同行";
            config.modes = new[] { latestFollow, follow, guard };
            companion.SetAIConfig(config);
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.ReleaseOrder));
            for (int i = 0; i < 40 && companion.ActiveModeIndex != 0; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(companion.ActiveModeIndex, Is.Zero);
            Assert.IsFalse(GameManager.Data.GetDefenseState(recipient.Hash).isGuarding);
            Assert.That(companion.GetAIConfig().modes[0].modeId, Is.EqualTo(latestFollow.modeId));
            Assert.That(receipts.Count(r => r.OrderId == secondId && r.Status == FieldOrderReceiptStatus.Cancelled), Is.EqualTo(1));

            bool Issue(string modeId)
            {
                var method = typeof(ExpeditionSummonDeployment3D).GetMethod("TryIssueExplorationModeSync",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(method, "The authored Sister order needs the native ModeSync intake.");
                return (bool)method.Invoke(deployment, new object[] { companion, modeId });
            }
        }

        [UnityTest]
        public IEnumerator AuthoredModeSync_ReleaseLetsTheCurrentSustainedIdleExpire()
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var companion = sister.GetComponent<CompanionController3D>();
            var deployment = sister.GetComponent<ExpeditionSummonDeployment3D>();
            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());

            const float duration = 0.3f;
            const string idleId = "test.expedition.mode-sync-idle";
            CompanionAIConfig config = companion.GetAIConfig();
            config.modes = new[]
            {
                new AIMode { modeId = "test.expedition.mode-sync-base", defaultActionIndex = -1 },
                new AIMode
                {
                    modeId = idleId,
                    modeName = "任務中は待機",
                    actionRules = System.Array.Empty<AIRule>(),
                    actions = new[] { new ActionSlot
                    {
                        execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Idle, paramValue = duration,
                    } },
                    defaultActionIndex = 0,
                    judgeInterval = new Vector2(0.02f, 0.02f),
                },
            };
            config.modeTransitionRules = System.Array.Empty<ModeTransitionRule>();
            companion.SetAIConfig(config);
            yield return new WaitForFixedUpdate();

            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            var issueMode = typeof(ExpeditionSummonDeployment3D).GetMethod("TryIssueExplorationModeSync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(issueMode);
            Assert.IsTrue((bool)issueMode.Invoke(deployment, new object[] { companion, idleId }));
            for (int i = 0; i < 30 && companion.ActiveModeIndex != 1; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(1, companion.ActiveModeIndex);
            FieldOrderReceipt accepted = receipts.Single(receipt => receipt.Recipient == sister.Actor
                && receipt.Action == BroadcastAction.ModeSync && receipt.Status == FieldOrderReceiptStatus.Accepted);

            Vector3 before = sister.Motor.FeetPosition;
            double releasedAt = Time.fixedTimeAsDouble;
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, companion.ActiveModeIndex, "Release must preserve the already accepted Idle at its boundary.");
            Assert.That(Vector3.ProjectOnPlane(sister.Motor.FeetPosition - before, Vector3.up).sqrMagnitude,
                Is.LessThan(0.0001f));
            Assert.That(receipts.Count(receipt => receipt.OrderId == accepted.OrderId
                && receipt.Status == FieldOrderReceiptStatus.Cancelled), Is.EqualTo(1));

            while (Time.fixedTimeAsDouble < releasedAt + duration * 3f && companion.ActiveModeIndex != 0)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsNull(deployment.ActiveExplorationOrder);
            Assert.AreEqual(0, companion.ActiveModeIndex, "The released Idle must expire without scheduling itself again.");
        }

        [UnityTest]
        public IEnumerator AuthoredDialogueModeSync_RestoresFollowWhenTheProtectedKnightReregisters()
            => VerifyAuthoredDialogueModeSync(loseTarget: true);

        [UnityTest]
        public IEnumerator AuthoredDialogueModeSync_RestoresFollowAfterTheSceneDeadline()
            => VerifyAuthoredDialogueModeSync(loseTarget: false);

        [UnityTest]
        public IEnumerator AuthoredDialogueModeSync_ZeroDurationHoldsAndManualDefendKeepsItsReceipts()
            => VerifyAuthoredDialogueModeSync(loseTarget: false, verifyManualPriority: true);

        [UnityTest]
        public IEnumerator AuthoredDialogueModeSync_UnchangedGuardSaveKeepsDeploymentOrder()
            => VerifyAuthoredDialogueModeSync(loseTarget: false, saveGuard: true);

        private IEnumerator VerifyAuthoredDialogueModeSync(bool loseTarget, bool verifyManualPriority = false, bool saveGuard = false)
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var companion = sister.GetComponent<CompanionController3D>();
            if (saveGuard)
            {
                string id = companion.GetAIConfig().modes[1].modeId;
                var editor = Find<CompanionAISettingsController>("Expedition companion AI settings");
                editor.OpenFor(companion);
                yield return null;
                var root = editor.GetComponent<UIDocument>().rootVisualElement;
                Submit(root, "mode-edit-1");
                SelectTacticsOption(root, "保存");
                Submit(root, "save-button");
                Submit(root, "back-button");
                Assert.AreEqual(id, companion.GetAIConfig().modes[1].modeId);
            }
            var deployment = sister.GetComponent<ExpeditionSummonDeployment3D>();
            var npc = sister.GetComponent<NpcInteraction3D>();
            System.Type dialogueActions = ExpeditionQuest3DScenePlayTests.FindIntegrationType("Game.Runtime.ExpeditionDialogueActions");
            Component deploymentAction = sister.GetComponent(dialogueActions);
            Assert.IsFalse((bool)dialogueActions.GetMethod("TryDeployConfirmed").Invoke(deploymentAction, null));
            Assert.IsNull(deployment.ActiveExplorationOrder);
            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            ActorRef sisterRef = sister.Actor;
            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipt =>
            {
                if (receipt.Action == BroadcastAction.ModeSync || (verifyManualPriority && receipt.Action == BroadcastAction.DefendPoint))
                {
                    receipts.Add(receipt);
                }
            });
            float authoredDuration = new SerializedObject(deployment).FindProperty("dialogueDeploymentModeSeconds").floatValue;
            if (verifyManualPriority)
            {
                Assert.That(authoredDuration, Is.Positive);
                var settings = new SerializedObject(deployment);
                settings.FindProperty("dialogueDeploymentModeSeconds").floatValue = 0f;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }

            yield return WalkNear(knight, npc.transform.position + Vector3.back);
            Assert.IsTrue(npc.CanInteract(knight.Actor.Hash));
            Assert.IsTrue(GameManager.StatusEffects.Apply(sisterRef.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f }));
            System.Type dialogue = ExpeditionQuest3DScenePlayTests.FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            float timeScale = Time.timeScale;
            double dialogueStartedAt = Time.fixedTimeAsDouble;
            try
            {
                npc.Interact(knight.Actor.Hash);
                yield return ExpeditionQuest3DScenePlayTests.ChooseResponse(dialogue, "ExpeditionTryDeployConfirmed");
                yield return ExpeditionQuest3DScenePlayTests.CloseConversation(dialogue);
            }
            finally
            {
                if (ExpeditionQuest3DScenePlayTests.IsConversationActive(dialogue))
                {
                    dialogue.GetMethod("StopConversation").Invoke(null, null);
                }
                Time.timeScale = timeScale;
            }

            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            ActorRef scout = summons.Single().Actor;
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.ModeSync),
                "The authored dialogue's deployment-success event should send ModeSync.");
            for (int i = 0; i < 10 && receipts.Count == 0; i++) { yield return new WaitForFixedUpdate(); }
            FieldOrderReceipt pending = receipts.Single();
            Assert.That(pending.Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            Assert.That(pending.Source, Is.EqualTo(sisterRef));
            Assert.That(pending.Recipient, Is.EqualTo(sisterRef));
            Assert.That(companion.ActiveModeIndex, Is.Zero);
            Assert.IsTrue(GameManager.StatusEffects.Remove(sisterRef.Hash, StatusEffectId.Freeze));

            for (int i = 0; i < 40 && !GameManager.Data.GetDefenseState(sisterRef.Hash).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(companion.ActiveModeIndex, Is.EqualTo(1));
            Assert.IsTrue(GameManager.Data.GetDefenseState(sisterRef.Hash).isGuarding);
            Assert.That(receipts.Count(r => r.OrderId == pending.OrderId && r.Status == FieldOrderReceiptStatus.Accepted), Is.EqualTo(1));

            if (verifyManualPriority)
            {
                while (Time.fixedTimeAsDouble - dialogueStartedAt <= authoredDuration + 0.1d)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.ModeSync));
                Physics.SyncTransforms();
                Assert.IsTrue(knight.gameObject.scene.GetPhysicsScene().Raycast(
                    knight.Motor.FeetPosition + Vector3.up, Vector3.down, out RaycastHit ground, 2f,
                    LayerMask.GetMask("Ground"), QueryTriggerInteraction.Ignore));
                Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.DefendPoint,
                    position: ground.point, surface: ground.collider));
                for (int i = 0; i < 20 && !receipts.Any(r => r.Action == BroadcastAction.DefendPoint); i++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(receipts.Count(r => r.OrderId == pending.OrderId && r.Status == FieldOrderReceiptStatus.Cancelled), Is.EqualTo(1));
                FieldOrderReceipt defend = receipts.First(r => r.Action == BroadcastAction.DefendPoint);
                Assert.That(defend.Source, Is.EqualTo(knight.Actor));

                // 作者が登録した出撃成功イベントへ、同じ成功を再通知する。
                var binding = dialogueActions.GetField("onDeploymentResult",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(binding);
                var result = (UnityEngine.Events.UnityEvent<bool>)binding.GetValue(deploymentAction);
                Assert.That(result.GetPersistentEventCount(), Is.EqualTo(1));
                result.Invoke(true);
                yield return new WaitForFixedUpdate();
                Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.DefendPoint));
                Assert.IsFalse(receipts.Any(r => r.Action == BroadcastAction.ModeSync && r.OrderId != pending.OrderId));
                Assert.IsFalse(receipts.Any(r => r.OrderId == defend.OrderId && r.Status == FieldOrderReceiptStatus.Cancelled));
                yield break;
            }

            if (loseTarget)
            {
                ActorRef priorKnight = knight.Actor;
                knight.gameObject.SetActive(false);
                knight.gameObject.SetActive(true);
                Assert.That(knight.Actor, Is.Not.EqualTo(priorKnight));
                yield return new WaitForFixedUpdate();
                Assert.That(deployment.ActiveExplorationOrder, Is.Null);
                Assert.That(companion.ActiveModeIndex, Is.EqualTo(1), "The in-progress Guard keeps its native action boundary.");
            }
            else
            {
                for (int i = 0; i < 180 && deployment.ActiveExplorationOrder.HasValue; i++) { yield return new WaitForFixedUpdate(); }
                Assert.That(deployment.ActiveExplorationOrder, Is.Null);
                Assert.That(authoredDuration, Is.Positive);
                Assert.That(Time.fixedTimeAsDouble - dialogueStartedAt, Is.InRange(authoredDuration - 0.05d, authoredDuration + 0.2d));
            }

            for (int i = 0; i < 40 && companion.ActiveModeIndex != 0; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(companion.ActiveModeIndex, Is.Zero);
            Assert.IsFalse(GameManager.Data.GetDefenseState(sisterRef.Hash).isGuarding);
            FieldOrderReceiptStatus expected = loseTarget ? FieldOrderReceiptStatus.Failed : FieldOrderReceiptStatus.Cancelled;
            Assert.That(receipts.Count(r => r.OrderId == pending.OrderId && r.Status == expected), Is.EqualTo(1));
            Assert.That(sister.Actor, Is.EqualTo(sisterRef));
            deployment.CopyActiveSummons(summons);
            Assert.That(summons.Single().Actor, Is.EqualTo(scout));
        }

        private IEnumerator LoadMock(bool makeActive = false)
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _existingVendorSaves.Clear();
            _existingVendorSaves.UnionWith(ExpeditionEvent3DScenePlayTests.VendorSaveRoots());
            _saveDirectory = Path.Combine(Application.temporaryCachePath, nameof(ExpeditionMock3DScenePlayTests),
                System.Guid.NewGuid().ToString("N"));
            var store = new SaveDataStore(_saveDirectory);
            void Configure(Scene scene, LoadSceneMode _)
            {
                if (scene.path != k_Mock) { return; }
                _mock = scene;
                ExpeditionEvent3DScenePlayTests.UseSaveStore(scene, store);
                if (makeActive) { Assert.IsTrue(SceneManager.SetActiveScene(scene)); }
            }

            SceneManager.sceneLoaded += Configure;
            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_Mock, new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitForFixedUpdate();
                ExpeditionLoadoutPanel3D preparation = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
                UIDocument hud = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD");
                UIDocument tactics = Find<UIDocument>("Expedition companion AI settings");
                UIDocument squad = Find<UIDocument>("Expedition squad panel");
                yield return new WaitUntil(() => preparation.HasPreparationTemplates && hud.visualTreeAsset != null
                    && tactics.visualTreeAsset != null && squad.visualTreeAsset != null, System.TimeSpan.FromSeconds(8),
                    () => Assert.Fail("The authored expedition's menu templates did not load."));
            }
            finally { SceneManager.sceneLoaded -= Configure; }
        }

        private T Find<T>(string name) where T : Component => _mock.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true))
            .Single(item => item.name == name);

        private static void Submit(VisualElement root, string name)
        {
            Button button = root.Q<Button>(name);
            Assert.IsNotNull(button, name);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        private static IEnumerator WalkNear(CharacterActor3D knight, Vector3 destination)
        {
            for (int step = 0; step < 250; step++)
            {
                Vector3 offset = destination - knight.Motor.FeetPosition;
                offset.y = 0f;
                if (offset.sqrMagnitude < 0.16f) { yield break; }
                knight.Motor.Simulate(offset.normalized, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.Fail($"Could not reach {destination} from {knight.Motor.FeetPosition}.");
        }

        private static IEnumerator WalkForward(CharacterActor3D knight, float targetZ)
        {
            for (int step = 0; step < 350 && knight.transform.position.z < targetZ; step++)
            {
                knight.Motor.Simulate(Vector3.forward, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(knight.transform.position.z, Is.GreaterThanOrEqualTo(targetZ));
        }

        private static IEnumerator WaitForArea(LevelStreamingController streaming, string path)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!streaming.Orchestrator.IsLoaded(path) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsTrue(streaming.Orchestrator.IsLoaded(path));
            Assert.IsTrue(SceneManager.GetSceneByPath(path).isLoaded);
        }
    }
}
#endif
