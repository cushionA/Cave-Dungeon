#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        private const string k_Title = "Assets/Scenes/ExpeditionTitle.unity";
        private const string k_Mock = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private const string k_Point = "expedition.mock.trailhead";
        private const string k_Flag = "expedition.title-test";
        private const int k_WoundedHp = 37;
        private const float k_SpentMp = 12f;
        private Scene _testScene;
        private Scene _title;
        private string _folder;
        private SaveDataStore _store;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            _testScene = SceneManager.GetActiveScene();
            _folder = Path.Combine(Application.temporaryCachePath, "ExpeditionTitleTests", Guid.NewGuid().ToString("N"));
            _store = new SaveDataStore(_folder);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_title.isLoaded)
            {
                SceneManager.SetActiveScene(_testScene);
                yield return SceneManager.UnloadSceneAsync(_title);
            }
            yield return UnloadJourney();
            yield return UnloadWorld();
            if (Directory.Exists(_folder)) { Directory.Delete(_folder, recursive: true); }
        }

        [Serializable]
        private sealed class PausedLegacyListing
        {
            internal static Action WhenRead;

            [System.Runtime.Serialization.OnDeserialized]
            private void OnRead(System.Runtime.Serialization.StreamingContext context) => WhenRead?.Invoke();
        }

        [UnityTest]
        public IEnumerator Title_SettingsRemainsInteractiveWhileLegacySlotsAreStillBeingChecked()
        {
            WriteCheckpoint(0, k_Point);
            SaveTypeRegistry.RegisterType<PausedLegacyListing>();
            SaveSlotData saved = _store.ReadFromDisk(0);
            saved.entries["PausedLegacyListing"] = new PausedLegacyListing();
            _store.WriteToDisk(saved);
            string path = SlotFile(0);
            string indexed = File.ReadAllText(path);
            int firstLine = indexed.IndexOf('\n');
            Assert.That(indexed.Substring(0, firstLine), Does.Contain("\"expeditionSummary\""));
            File.WriteAllText(path, "{" + indexed.Substring(firstLine));

            var started = new System.Threading.Tasks.TaskCompletionSource<bool>();
            var release = new System.Threading.Tasks.TaskCompletionSource<bool>();
            PausedLegacyListing.WhenRead = () =>
            {
                started.TrySetResult(true);
                release.Task.Wait(TimeSpan.FromSeconds(10));
            };
            try
            {
                yield return LoadTitle(waitForSlots: false);
                yield return WaitFor(() => started.Task.IsCompleted, "Legacy validation should be running.");
                Assert.That(Slot(0), Is.Null);
                Assert.That(TitleRoot().Q("expedition-slots-loading"), Is.Not.Null);
                ConfigPanelTestInput.Submit(TitleRoot().Q<Button>("title-config-open"));
                Assert.That(TitleRoot().Q("config-panel"), Is.Not.Null);
                release.TrySetResult(true);
                yield return WaitFor(() => Slot(0) != null, "Slot results should arrive behind the settings panel.");
                Assert.That(TitleRoot().Q("config-panel"), Is.Not.Null);
                ConfigPanelTestInput.Submit(TitleRoot().Q<Button>("config-close"));
                Assert.That(Slot(0).enabledInHierarchy, Is.True);
                Assert.That(Slot(0).text, Is.EqualTo("つづきから"));
            }
            finally
            {
                release.TrySetResult(true);
                PausedLegacyListing.WhenRead = null;
            }
        }

        [UnityTest]
        public IEnumerator Title_FailedFullReadDisablesThatVersionUntilReplaced()
        {
            WriteCheckpoint(0, k_Point);
            SaveTypeRegistry.RegisterType<PausedLegacyListing>();
            SaveSlotData valid = _store.ReadFromDisk(0);
            valid.entries["refusedOnRestore"] = new PausedLegacyListing();
            Assert.IsTrue(_store.TryWriteToDisk(valid));
            File.Delete(SlotFile(0) + SaveDataStore.k_BackupExtension);
            PausedLegacyListing.WhenRead = () => throw new FormatException("Invalid saved payload");
            try
            {
                yield return LoadTitle();
                Assert.That(Slot(0).enabledInHierarchy, Is.True, "The indexed route is valid before opening the full payload.");
                ConfigPanelTestInput.Submit(Slot(0));
                yield return WaitFor(() => Slot(0) != null && !Slot(0).enabledInHierarchy,
                    "This rejected file should no longer offer Continue.");
                Assert.That(TitleRoot().Q<Label>("expedition-title-status").text, Is.EqualTo("このスロットを開けませんでした。"));
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(_title));

                valid.entries.Remove("refusedOnRestore");
                Assert.IsTrue(_store.TryWriteToDisk(valid));
                var title = Find<ExpeditionTitle3D>(_title, "Expedition title");
                title.enabled = false;
                title.enabled = true;
                yield return WaitFor(() => Slot(0)?.enabledInHierarchy == true, "Replacement content should be selectable again.");
            }
            finally { PausedLegacyListing.WhenRead = null; }
        }

        [UnityTest]
        public IEnumerator Title_SlotLabelShowsSavedPlayTimeAndAuthoredLocationOnlyOnTheSavedSlot()
        {
            WriteCheckpoint(1, k_Point, playSeconds: 3723f);
            yield return LoadTitle();

            yield return null;
            Button settings = TitleRoot().Q<Button>("title-config-open");
            ExpeditionMenuSkinPlayTests.AssertReadableMenuButton(Slot(0), settings.parent);
            ExpeditionMenuSkinPlayTests.AssertReadableMenuButton(Slot(1), settings.parent);
            ExpeditionMenuSkinPlayTests.AssertReadableMenuButton(settings, settings.parent);

            string saved = Slot(1).parent.Q<Label>().text;
            Assert.That(saved, Does.EndWith("　1:02　坑道の入口"));
            Assert.That(Slot(0).parent.Q<Label>().text, Does.EndWith("空きスロット"));
        }

        [UnityTest]
        public IEnumerator Title_NewGameAndContinue_OpenSelectedSlotAndRestoreTheAuthoredAnchor()
        {
            Assert.That(SceneUtility.GetBuildIndexByScenePath(k_Mock), Is.EqualTo(-1));
            WriteCheckpoint(0, k_Point);
            string beforeOtherSlot = File.ReadAllText(SlotFile(0));
            yield return LoadTitle();
            Assert.That(Slot(0).text, Is.EqualTo("つづきから"));
            Assert.That(Slot(1).text, Is.EqualTo("はじめから"));
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The selected empty slot should start the expedition.");
            Assert.That(GameManager.ResolveCombatPrefab3D("d5a11a461223b1241986230b56e5e789", null), Is.Not.Null,
                "The expedition must already own its preloaded projectile visuals on arrival.");
            Assert.That(GameManager.Saves.ActiveSlotIndex, Is.EqualTo(1));
            Assert.That(GameManager.Saves.LoadRevision, Is.Zero);
            Assert.That(GameManager.Flags.GetGlobalFlag(k_Flag), Is.False);
            Assert.That(_store.HasSlotFile(1), Is.False);

            Scene world = SceneManager.GetActiveScene();
            CharacterActor3D knight = Find<CharacterActor3D>(world, "[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>(world, "[PLACEHOLDER] Expedition save point");
            Vector3 anchor = point.transform.Find("Resume anchor").position;
            knight.transform.position = anchor;
            Physics.SyncTransforms();
            GameManager.Flags.SetGlobalFlag(k_Flag, true);
            Assert.That(point.GetComponent<NpcInteraction3D>().TryInteract(knight), Is.True);
            Assert.That(_store.HasSlotFile(1), Is.True);
            GameManager.Data.GetResources(knight.Actor.Hash).currentHp = k_WoundedHp;
            GameManager.Data.GetResources(knight.Actor.Hash).currentMp = k_SpentMp;
            Assert.That(point.TryAutosaveCurrentSlot(knight.Actor), Is.True);

            yield return UnloadWorld();
            yield return LoadTitle();
            Assert.That(Slot(1).text, Is.EqualTo("つづきから"));
            bool placedBeforeNotification = false;
            ActorRef registeredBeforeNotification = default;
            void ObserveResume(Scene loaded, LoadSceneMode _)
            {
                if (ExpeditionSceneLoading.CanonicalPath(loaded.path) != k_Mock) { return; }
                CharacterActor3D candidate = Find<CharacterActor3D>(loaded, "[PLACEHOLDER] Knight");
                GameManager.Saves.Loaded += slot =>
                {
                    placedBeforeNotification = slot == 1 && Vector3.Distance(candidate.transform.position, anchor) < 0.01f;
                    registeredBeforeNotification = candidate.Actor;
                    candidate.gameObject.SetActive(false);
                    candidate.gameObject.SetActive(true);
                };
            }

            SceneManager.sceneLoaded += ObserveResume;
            try
            {
                Submit(Slot(1));
                yield return WaitFor(WorldStarted, "Continue should reopen the world from the selected slot.");
            }
            finally { SceneManager.sceneLoaded -= ObserveResume; }

            world = SceneManager.GetActiveScene();
            knight = Find<CharacterActor3D>(world, "[PLACEHOLDER] Knight");
            Assert.That(placedBeforeNotification, Is.True);
            Assert.That(registeredBeforeNotification.IsValid, Is.True);
            Assert.That(knight.Actor, Is.Not.EqualTo(registeredBeforeNotification));
            Assert.That(GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, Is.EqualTo(k_WoundedHp));
            Assert.That(GameManager.Data.GetVitals(knight.Actor.Hash).currentMp, Is.EqualTo(k_SpentMp));
            Assert.That(GameManager.Saves.ActiveSlotIndex, Is.EqualTo(1));
            Assert.That(GameManager.Saves.LoadRevision, Is.EqualTo(1UL));
            Assert.That(GameManager.Flags.GetGlobalFlag(k_Flag), Is.True);
            Assert.That(Vector3.Distance(knight.transform.position, anchor), Is.LessThan(0.08f));
            Assert.That(File.ReadAllText(SlotFile(0)), Is.EqualTo(beforeOtherSlot));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return VerifySentinelStartsOnArenaEntry(world, knight);
        }

        [UnityTest]
        public IEnumerator Title_ContinueKeepsTheEmptyActiveHandSelectedInThePreparationMenu()
        {
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The expedition must start.");
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Scene scene = SceneManager.GetActiveScene();
            CharacterActor3D knight = Find<CharacterActor3D>(scene, "[PLACEHOLDER] Knight");
            UIDocument document = Find<UIDocument>(scene, "Expedition loadout and growth");
            ExpeditionLoadoutPanel3D preparation = document.GetComponent<ExpeditionLoadoutPanel3D>();
            yield return WaitFor(() => preparation.HasPreparationTemplates, "The new expedition must load the preparation menu.");
            preparation.Open();
            VisualElement menu = document.rootVisualElement;
            ConfigPanelTestInput.Submit(menu.Q<Button>("loadout-weapon-slot-0"));
            ConfigPanelTestInput.Submit(menu.Q<Button>("loadout-weapon-clear"));
            ConfigPanelTestInput.Submit(menu.Q<Button>("loadout-weapon-slot-1"));
            ConfigPanelTestInput.Submit(menu.Q<Button>("loadout-weapon-4202"));
            Assert.That(menu.Q<Button>("loadout-weapon-slot-0").text, Does.Contain("（使用中）"));
            ConfigPanelTestInput.Submit(menu.Q<Button>("loadout-close"));
            Assert.AreEqual(-1, knight.GetComponent<PlayerCombatLoadout3D>().CurrentWeaponId);
            float weight = GameManager.Data.GetEquipmentStatus(knight.Actor.Hash).totalWeight;
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>(scene, "[PLACEHOLDER] Expedition save point");
            knight.transform.position = point.transform.Find("Resume anchor").position;
            Physics.SyncTransforms();
            Assert.IsTrue(point.TrySaveCurrentSlot());

            yield return UnloadWorld();
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "Continue must reload the saved equipment.");
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            scene = SceneManager.GetActiveScene();
            knight = Find<CharacterActor3D>(scene, "[PLACEHOLDER] Knight");
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            Assert.AreEqual(0, loadout.ActiveWeaponSlot);
            Assert.AreEqual(-1, loadout.CurrentWeaponId);
            Assert.AreEqual(4202, loadout.GetWeaponId(1));
            Assert.IsNull(loadout.ResolveWeaponAttack());
            Assert.IsNull(GameManager.Equipment.GetHolder(knight.Actor.Hash).Weapon);
            Assert.IsFalse(loadout.Weapons.Any(option => option.Visual != null && option.Visual.activeSelf));
            Assert.AreEqual(weight, GameManager.Data.GetEquipmentStatus(knight.Actor.Hash).totalWeight);
            document = Find<UIDocument>(scene, "Expedition loadout and growth");
            preparation = document.GetComponent<ExpeditionLoadoutPanel3D>();
            yield return WaitFor(() => preparation.HasPreparationTemplates, "Continue must load the preparation menu.");
            preparation.Open();
            menu = document.rootVisualElement;
            Assert.That(menu.Q<Button>("loadout-weapon-slot-0").text, Does.Contain("（使用中）"));
            ConfigPanelTestInput.Submit(menu.Q<Button>("loadout-close"));
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(knight.Actor.Hash, true, out _));
        }

        [UnityTest]
        public IEnumerator Title_InvalidGrowthReturnsToTitleWithoutChangingEitherFile()
        {
            WriteCheckpoint(2, k_Point);
            SaveSlotData saved = _store.ReadFromDisk(2);
            saved.entries["LevelUpLogic"] = new LevelUpSaveData { level = 1, allocatedStats = new StatModifier { vit = 100 } };
            Assert.IsTrue(_store.TryWriteToDisk(saved));
            string main = File.ReadAllText(SlotFile(2));
            string backup = File.ReadAllText(SlotFile(2) + SaveDataStore.k_BackupExtension);
            yield return LoadTitle();
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[SaveManager\].*スロットの事前検証に失敗しました"));
            Submit(Slot(2));
            yield return WaitFor(() => TitleRoot().Q<Label>("expedition-title-status").text == "このスロットを開けませんでした。",
                "Invalid level data must reject the entire expedition.");
            Assert.IsFalse(FindLoadedExpedition().isLoaded);
            Assert.IsNull(GameManager.Instance);
            Assert.AreEqual(main, File.ReadAllText(SlotFile(2)));
            Assert.AreEqual(backup, File.ReadAllText(SlotFile(2) + SaveDataStore.k_BackupExtension));
        }

        [UnityTest]
        public IEnumerator Title_WhenSavedPointIsNotAuthored_ReturnsToTitleWithoutOverwritingTheSlot()
        {
            WriteCheckpoint(2, "missing.authored.point");
            string previous = File.ReadAllText(SlotFile(2));
            yield return LoadTitle();
            Assert.That(Slot(2).text, Is.EqualTo("つづきから"));
            Submit(Slot(2));
            yield return WaitFor(() => TitleRoot().Q<Label>("expedition-title-status").text == "このスロットを開けませんでした。",
                "A saved point missing from the destination scene should leave the player at the title.");

            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(_title));
            Assert.That(FindLoadedExpedition().isLoaded, Is.False);
            Assert.That(GameManager.Instance, Is.Null);
            Assert.That(File.ReadAllText(SlotFile(2)), Is.EqualTo(previous));
        }

        [UnityTest]
        public IEnumerator Defeat_BeforeFirstSaveReturnsToTitleAndCanRestartTheEmptySlot()
            => ReturnFromDefeatWithoutCheckpoint(nextCycle: false);

        [UnityTest]
        public IEnumerator Defeat_BeforeFirstCheckpointOfNextCycleCanContinueItsStartRecord()
            => ReturnFromDefeatWithoutCheckpoint(nextCycle: true);

        private IEnumerator ReturnFromDefeatWithoutCheckpoint(bool nextCycle)
        {
            WriteCheckpoint(0, k_Point);
            string other = File.ReadAllText(SlotFile(0));
            if (nextCycle)
            {
                using GameManagerCore source = new GameManagerCore();
                source.Saves.SetActiveSlot(1);
                source.NextPlaythrough.MarkCleared();
                Assert.IsTrue(source.NextPlaythrough.TryBeginNextPlaythrough(1, source.Saves.LoadRevision,
                    1, k_Mock, _store));
            }
            string previous = nextCycle ? File.ReadAllText(SlotFile(1)) : null;
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The selected slot must start.");
            Scene defeated = SceneManager.GetActiveScene();
            DefeatKnight(defeated);
            ConfigPanelTestInput.Submit(Find<UIDocument>(defeated, "Expedition next playthrough")
                .rootVisualElement.Q<Button>("expedition-defeat-retry"));
            yield return WaitFor(() => ExpeditionSceneLoading.CanonicalPath(SceneManager.GetActiveScene().path) == k_Title && !defeated.isLoaded
                && GameManager.Instance == null, "A defeat before a checkpoint must return to the slot list.");
            _title = SceneManager.GetActiveScene();
            yield return WaitFor(() => Slot(1)?.enabledInHierarchy == true, "The original slot must be selectable.");
            Assert.AreEqual(nextCycle ? "つづきから" : "はじめから", Slot(1).text);
            Assert.IsTrue(TitlePresentation().All(behaviour => behaviour.isActiveAndEnabled));
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "A living knight should start from the selected slot.");
            Assert.IsTrue(Find<CharacterActor3D>(SceneManager.GetActiveScene(), "[PLACEHOLDER] Knight").IsAlive);
            Assert.AreEqual(nextCycle ? 2 : 1, GameManager.Playthrough.CycleNumber);
            Assert.AreEqual(1, GameManager.Saves.ActiveSlotIndex);
            Assert.AreEqual(previous, File.Exists(SlotFile(1)) ? File.ReadAllText(SlotFile(1)) : null);
            Assert.AreEqual(other, File.ReadAllText(SlotFile(0)));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        [UnityTest]
        public IEnumerator Defeat_AfterNextCycleReloadRetriesTheCurrentCheckpointAndAppliesOnePenalty()
        {
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The first expedition must start.");
            Scene first = SceneManager.GetActiveScene();
            void UseCurrentStore(Scene scene, LoadSceneMode mode)
            {
                if (mode != LoadSceneMode.Single || ExpeditionSceneLoading.CanonicalPath(scene.path) != k_Mock) { return; }
                _testScene = SceneManager.CreateScene(nameof(Defeat_AfterNextCycleReloadRetriesTheCurrentCheckpointAndAppliesOnePenalty));
                ExpeditionEvent3DScenePlayTests.UseSaveStore(scene, _store);
            }
            SceneManager.sceneLoaded += UseCurrentStore;
            try
            {
                ExpeditionNextPlaythroughPanel panel = Find<ExpeditionNextPlaythroughPanel>(first, "Expedition next playthrough");
                panel.MarkCampaignCleared();
                VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
                ConfigPanelTestInput.Submit(root.Q<Button>("next-cycle-open"));
                ConfigPanelTestInput.Submit(root.Q<Button>("next-cycle-confirm"));
                yield return WaitFor(() => !first.isLoaded && ExpeditionSceneLoading.CanonicalPath(SceneManager.GetActiveScene().path) == k_Mock,
                    "The second expedition must replace the first scene.");
                yield return null;
            }
            finally { SceneManager.sceneLoaded -= UseCurrentStore; }

            Scene second = SceneManager.GetActiveScene();
            CharacterActor3D knight = Find<CharacterActor3D>(second, "[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>(second, "[PLACEHOLDER] Expedition save point");
            Transform anchor = point.transform.Find("Resume anchor");
            Vector3 expectedPosition = anchor.position;
            ExpeditionSavePoint3D.PlaceKnight(knight, anchor.position, anchor.rotation);
            GameManager.Currency.Add(50);
            int balance = GameManager.Currency.Balance;
            Assert.IsTrue(point.TrySaveCurrentSlot());
            Assert.AreEqual(2, GameManager.Playthrough.CycleNumber);
            DefeatKnight(second);
            Button retry = Find<UIDocument>(second, "Expedition next playthrough").rootVisualElement.Q<Button>("expedition-defeat-retry");
            Assert.IsNotNull(retry);
            ConfigPanelTestInput.Submit(retry);
            yield return WaitFor(() => WorldStarted() && SceneManager.GetActiveScene() != second,
                "Retry should return to the second cycle's checkpoint.");
            CharacterActor3D resumed = Find<CharacterActor3D>(SceneManager.GetActiveScene(), "[PLACEHOLDER] Knight");
            Assert.IsTrue(resumed.IsAlive);
            Assert.Less(Vector3.Distance(expectedPosition, resumed.transform.position), 0.35f);
            Assert.AreEqual(2, GameManager.Playthrough.CycleNumber);
            Assert.AreEqual(1, GameManager.Saves.ActiveSlotIndex);
            int expectedBalance = balance - balance / 5;
            Assert.AreEqual(expectedBalance, GameManager.Currency.Balance);
            Assert.AreEqual(expectedBalance, _store.ReadFromDisk(1).entries[GameManager.Currency.SaveId]);
            Assert.IsFalse(_store.HasSlotFile(0));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        [UnityTest]
        public IEnumerator Defeat_AcceptingReturnDisablesSlotsThatFinishedListingBeforeHandoff()
        {
            WriteCheckpoint(0, k_Point);
            yield return LoadTitle();
            Submit(Slot(0));
            yield return WaitFor(WorldStarted, "The expedition must start.");
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            GameManager world = GameManager.Instance;

            // 敗北側の引き継ぎより先に、加算ロードしたタイトルの一覧表示を完了させる。
            yield return LoadTitle(activate: false);
            Assert.IsTrue(world.OriginScene.isLoaded);
            Assert.AreSame(world, GameManager.Instance);
            Assert.AreEqual(world.OriginScene, SceneManager.GetActiveScene());
            Button oldSlot = Slot(1);
            Button settings = TitleRoot().Q<Button>("title-config-open");
            Assert.IsTrue(oldSlot.enabledInHierarchy);
            Assert.AreEqual("はじめから", oldSlot.text);
            WriteCheckpoint(1, k_Point);
            ExpeditionTitle3D title = Find<ExpeditionTitle3D>(_title, "Expedition title");
            Assert.IsTrue(title.TryAcceptRetry(null, _store, world, () => true));
            Assert.IsFalse(oldSlot.enabledInHierarchy);
            Assert.IsFalse(settings.enabledInHierarchy);
            yield return WaitFor(() => GameManager.Instance == null && Slot(1)?.enabledInHierarchy == true,
                "The refreshed slots must be selectable once the world has retired.");
            Assert.AreNotSame(oldSlot, Slot(1));
            Assert.AreEqual("つづきから", Slot(1).text);
        }

        [UnityTest]
        public IEnumerator Defeat_WhenAcceptedCheckpointIsReplacedRestoresNormalSlotSelection()
        {
            WriteCheckpoint(0, k_Point);
            WriteCheckpoint(1, k_Point);
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The expedition must start.");
            Scene defeated = SceneManager.GetActiveScene();
            DefeatKnight(defeated);
            string imported = null;
            void ReplaceDuringRetirement(Scene closed)
            {
                if (closed != defeated) { return; }
                _title = SceneManager.GetActiveScene();
                SaveSlotData changed = _store.ReadFromDisk(1);
                changed.entries["replacement"] = "external";
                Assert.IsTrue(_store.TryWriteToDisk(changed));
                imported = File.ReadAllText(SlotFile(1));
            }
            SceneManager.sceneUnloaded += ReplaceDuringRetirement;
            try
            {
                ConfigPanelTestInput.Submit(Find<UIDocument>(defeated, "Expedition next playthrough")
                    .rootVisualElement.Q<Button>("expedition-defeat-retry"));
                yield return WaitFor(() => imported != null && GameManager.Instance == null
                    && Slot(0)?.enabledInHierarchy == true, "The stale reservation must release the entire slot list.");
            }
            finally { SceneManager.sceneUnloaded -= ReplaceDuringRetirement; }
            Assert.AreEqual("つづきから", Slot(1).text);
            Submit(Slot(0));
            yield return WaitFor(WorldStarted, "Another checkpoint must be selectable.");
            Assert.AreEqual(0, GameManager.Saves.ActiveSlotIndex);
            Assert.AreEqual(imported, File.ReadAllText(SlotFile(1)));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        [UnityTest]
        public IEnumerator Defeat_MerchantDraughtSaleRestoresThreeAndExcludesOneCoinFromRetryAndDisk()
        {
            WriteCheckpoint(1, k_Point);
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "通常遠征を開始する");
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Scene world = SceneManager.GetActiveScene();
            Assert.AreEqual(3, GameManager.Inventory.Add(4101, ItemCategory.Consumable, 3, 99));
            Assert.AreEqual(3, GameManager.Inventory.GetConsumableCount(4101));
            Assert.IsTrue(Find<ExpeditionSavePoint3D>(world, "[PLACEHOLDER] Expedition save point").TrySaveCurrentSlot());
            GameManager.Currency.Add(67);
            Assert.AreEqual(67, GameManager.Currency.Balance);
            CharacterActor3D knight = Find<CharacterActor3D>(world, "[PLACEHOLDER] Knight");
            NpcInteraction3D merchant = Find<NpcInteraction3D>(world, "[PLACEHOLDER] Expedition mock merchant");
            ExpeditionSavePoint3D.PlaceKnight(knight, merchant.transform.position + new Vector3(0f, .05f, -.65f), Quaternion.identity);
            Assert.IsTrue(merchant.TryInteract(knight));
            VisualElement shop = Find<UIDocument>(world, "Expedition mock shop panel").rootVisualElement.Q("expedition-shop");
            ConfigPanelTestInput.Submit(shop.Q<Button>("shop-sell-0"));
            Assert.AreEqual(68, GameManager.Currency.Balance);
            Assert.AreEqual(2, GameManager.Inventory.GetConsumableCount(4101));
            ConfigPanelTestInput.Submit(shop.Q<Button>("shop-close"));

            DefeatKnight(world);
            yield return new WaitForFixedUpdate();
            Button retry = Find<UIDocument>(world, "Expedition next playthrough")
                .rootVisualElement.Q<Button>("expedition-defeat-retry");
            Assert.IsTrue(retry.enabledInHierarchy);
            ConfigPanelTestInput.Submit(retry);
            yield return WaitFor(() => WorldStarted() && SceneManager.GetActiveScene() != world, "同じ枠の野営地に戻る");
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.AreEqual(1, GameManager.Saves.ActiveSlotIndex);
            Assert.AreEqual(3, GameManager.Inventory.GetConsumableCount(4101));
            Assert.AreEqual(54, GameManager.Currency.Balance, "売却前の67円から敗北分13円だけを引く");
            Assert.AreEqual(54, _store.ReadFromDisk(1).entries[GameManager.Currency.SaveId]);
        }

        [UnityTest]
        public IEnumerator Defeat_ExplicitRetryReopensTheSameSlotWithANewKnightAndOneCurrencyPenalty()
        {
            WriteCheckpoint(0, k_Point);
            WriteCheckpoint(1, k_Point);
            string unrelatedSlot = File.ReadAllText(SlotFile(0));
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The defeated expedition must start from its authored checkpoint.");

            Scene originalWorld = SceneManager.GetActiveScene();
            GameManager defeatedManager = GameManager.Instance;
            UIDocument squadDocument = Find<UIDocument>(originalWorld, "Expedition squad panel");
            yield return WaitFor(() => squadDocument.visualTreeAsset != null, "The reinforcement menu template should load.");
            yield return UniTask.ToCoroutine(defeatedManager.PreloadCombatAssetsAsync);
            Assert.AreEqual(1, GameManager.Inventory.Add(4101, ItemCategory.Consumable, 1, 10));
            int savedPotions = GameManager.Inventory.GetConsumableCount(4101);
            List<ExpeditionSummonDeployment3D.DeployedSummon> priorSummons = PrepareRosterBeforeDefeat(originalWorld);
            ActorRef oldOpponent = Find<CharacterActor3D>(originalWorld, "[PLACEHOLDER] Drill opponent").Actor;
            Assert.IsTrue(GameManager.Actors.IsCurrent(oldOpponent));
            VisualElement oldHud = Find<UIDocument>(originalWorld, "[PLACEHOLDER] 3D warning HUD").rootVisualElement;
            ActorRef attacker = Find<CharacterActor3D>(originalWorld, "[PLACEHOLDER] Knight").Actor;
            GameManager.Events.FireDamageDealt(new DamageResult
            {
                attackerRef = attacker, defenderRef = oldOpponent, totalDamage = 19,
            }, attacker.Hash, oldOpponent.Hash);
            Assert.IsNotNull(oldHud.Q("hud-damage-0"));
            string original = File.ReadAllText(SlotFile(1));
            GameManager.Currency.Add(67);
            Assert.IsTrue(ShopLogic.TrySell(GameManager.Currency, GameManager.Inventory, 4101, ItemCategory.Consumable, 20));
            Transform originalBody = Find<CharacterActor3D>(originalWorld, "[PLACEHOLDER] Knight").transform.Find("Knight pose");
            Quaternion standing = originalBody.localRotation;
            ExpeditionNextPlaythroughPanel cycle = Find<ExpeditionNextPlaythroughPanel>(originalWorld, "Expedition next playthrough");
            cycle.MarkCampaignCleared();
            VisualElement root = cycle.GetComponent<UIDocument>().rootVisualElement;
            Button open = root.Q<Button>("next-cycle-open");
            Button confirm = root.Q<Button>("next-cycle-confirm");
            ConfigPanelTestInput.Submit(open);
            Assert.AreEqual(DisplayStyle.Flex, confirm.style.display.value);

            (ActorRef fallen, ActorRef previousBoss) = DefeatKnight(originalWorld);
            Assert.AreEqual(DisplayStyle.None, confirm.style.display.value, "敗北と同時に次周の確認を閉じる");
            ConfigPanelTestInput.Submit(confirm);
            ConfigPanelTestInput.Submit(open);
            Assert.AreEqual(DisplayStyle.None, open.style.display.value);
            Assert.AreEqual(DisplayStyle.None, confirm.style.display.value);
            Assert.AreEqual(1, GameManager.Playthrough.CycleNumber);
            Assert.AreEqual(original, File.ReadAllText(SlotFile(1)));
            Quaternion defeatedPose = originalBody.localRotation;
            Assert.That(Quaternion.Angle(standing, defeatedPose), Is.GreaterThan(65f));
            GameManager.Events.FireCharacterDeath(fallen, previousBoss);
            yield return new WaitForFixedUpdate();

            Assert.That(GameManager.Instance, Is.SameAs(defeatedManager));
            Assert.That(Quaternion.Angle(defeatedPose, originalBody.localRotation), Is.LessThan(1f));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(75));
            Assert.That(File.ReadAllText(SlotFile(1)), Is.EqualTo(original));
            Button retry = Find<UIDocument>(originalWorld, "Expedition next playthrough")
                .rootVisualElement.Q<Button>("expedition-defeat-retry");
            Assert.That(retry?.enabledInHierarchy, Is.True, "A native knight defeat must expose explicit retry.");

            void ObserveRetryTitle(Scene scene, LoadSceneMode _)
            {
                if (ExpeditionSceneLoading.CanonicalPath(scene.path) == k_Title) { _title = scene; }
            }

            SceneManager.sceneLoaded += ObserveRetryTitle;
            AsyncOperationHandle<SceneInstance> titleLoad;
            try
            {
                using NavigationSubmitEvent first = NavigationSubmitEvent.GetPooled();
                first.target = retry;
                retry.SendEvent(first);
                titleLoad = GetCatalogRetryLoad(originalWorld);
                Assert.That(titleLoad.IsValid(), Is.True);
                using NavigationSubmitEvent repeated = NavigationSubmitEvent.GetPooled();
                repeated.target = retry;
                retry.SendEvent(repeated);
                yield return WaitFor(() => WorldStarted() && SceneManager.GetActiveScene() != originalWorld && !titleLoad.IsValid(),
                    "Explicit retry should replace the old expedition using the same slot.");
            }
            finally { SceneManager.sceneLoaded -= ObserveRetryTitle; }

            Scene world = SceneManager.GetActiveScene();
            CharacterActor3D resumed = Find<CharacterActor3D>(world, "[PLACEHOLDER] Knight");
            CharacterActor3D resetBoss = Find<CharacterActor3D>(world, "[PLACEHOLDER] Cave Sentinel");
            Transform anchor = Find<ExpeditionSavePoint3D>(world, "[PLACEHOLDER] Expedition save point")
                .transform.Find("Resume anchor");
            Assert.That(originalWorld.isLoaded, Is.False);
            Assert.That(GameManager.Instance, Is.Not.SameAs(defeatedManager));
            Assert.IsNull(oldHud.Q("hud-damage-0"));
            Assert.IsNull(Find<UIDocument>(world, "[PLACEHOLDER] 3D warning HUD").rootVisualElement.Q("hud-damage-0"));
            Assert.That(GameManager.Saves.ActiveSlotIndex, Is.EqualTo(1));
            Assert.That(resumed.Actor, Is.Not.EqualTo(fallen));
            Assert.That(Quaternion.Angle(standing, resumed.transform.Find("Knight pose").localRotation), Is.LessThan(1f));
            Assert.That(resumed.IsAlive, Is.True);
            CharacterVitals respawn = GameManager.Data.GetVitals(resumed.Actor.Hash);
            Assert.AreEqual(respawn.maxHp, respawn.currentHp, "敗北後は保存時のHPにかかわらず全快する");
            Assert.AreEqual(k_SpentMp, respawn.currentMp);
            Assert.That(Vector3.Distance(resumed.transform.position, anchor.position), Is.LessThan(0.08f));
            Assert.That(resetBoss.Actor, Is.Not.EqualTo(previousBoss));
            Assert.That(resetBoss.IsAlive, Is.True);
            Assert.AreEqual(savedPotions, GameManager.Inventory.GetConsumableCount(4101));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(54));
            Assert.That(_store.ReadFromDisk(1).entries[GameManager.Currency.SaveId], Is.EqualTo(54));
            Assert.That(File.ReadAllText(SlotFile(0)), Is.EqualTo(unrelatedSlot));

            Assert.IsFalse(Find<EncounterGoal3D>(world, "Reinforcement drill").IsRunning);
            Assert.IsFalse(Find<ExpeditionEncounterBudget3D>(world, "Reinforcement drill").IsOpen);
            Assert.IsFalse(Find<CharacterActor3D>(world, "[PLACEHOLDER] Drill opponent").gameObject.activeInHierarchy);
            Assert.IsFalse(GameManager.Actors.IsCurrent(oldOpponent));
            foreach (ExpeditionSummonDeployment3D.DeployedSummon unit in priorSummons)
            {
                Assert.IsFalse(GameManager.Actors.IsCurrent(unit.Actor));
            }

            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.That(squad.ConfirmedCount, Is.EqualTo(1));
            Assert.That(squad.Confirmed.Single().SpeciesId, Is.EqualTo("goblin-engineer"));
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>(world, "[PLACEHOLDER] Expedition sister");
            Assert.That(deployment.ActiveCount, Is.Zero);
            Assert.IsTrue(deployment.TryDeployConfirmed());
            var redeployed = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(redeployed);
            Assert.That(redeployed, Has.Count.EqualTo(1));
            Assert.IsFalse(redeployed[0].IsReinforcement);
            Assert.IsTrue(GameManager.Actors.IsCurrent(redeployed[0].Actor));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return VerifySentinelStartsOnArenaEntry(world, resumed);
        }

        private static IEnumerator VerifySentinelStartsOnArenaEntry(Scene world, CharacterActor3D knight)
        {
            BossEncounter3D encounter = Find<BossEncounter3D>(world, "Cave Sentinel encounter");
            Assert.IsFalse(encounter.IsRunning, "セーブ地点ではボス戦を始めない");
            Assert.AreEqual(-1, encounter.CurrentPhase);

            Bounds floor = Find<Collider>(world, "Sentinel arena floor").bounds;
            Vector3 feet = floor.center;
            feet.y = floor.max.y;
            ExpeditionSavePoint3D.PlaceKnight(knight, feet, Quaternion.identity);
            for (int tick = 0; tick < 10 && !encounter.IsRunning; tick++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(encounter.IsRunning, "再開後もボス部屋の床に立つと戦闘が始まる");
            Assert.AreEqual(0, encounter.CurrentPhase);
        }

        [UnityTest]
        public IEnumerator Defeat_WhenStagedTitleIsDisabledOnActivation_KeepsTheFallenWorldAndSlot()
        {
            WriteCheckpoint(1, k_Point);
            string original = File.ReadAllText(SlotFile(1));
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The expedition must already be active before staging a retry.");

            Scene originalWorld = SceneManager.GetActiveScene();
            GameManager defeatedManager = GameManager.Instance;
            GameManager.Currency.Add(67);
            DefeatKnight(originalWorld);
            Button retry = Find<UIDocument>(originalWorld, "Expedition next playthrough")
                .rootVisualElement.Q<Button>("expedition-defeat-retry");
            Assert.That(retry?.enabledInHierarchy, Is.True);

            bool disabledTitle = false;
            void DisableTitleOnActivation(Scene _, Scene current)
            {
                if (ExpeditionSceneLoading.CanonicalPath(current.path) != k_Title) { return; }
                _title = current;
                Find<ExpeditionTitle3D>(current, "Expedition title").gameObject.SetActive(false);
                disabledTitle = true;
            }

            SceneManager.activeSceneChanged += DisableTitleOnActivation;
            try
            {
                using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
                submit.target = retry;
                retry.SendEvent(submit);
                AsyncOperationHandle<SceneInstance> titleLoad = GetCatalogRetryLoad(originalWorld);
                Assert.That(titleLoad.IsValid(), Is.True);
                yield return WaitFor(() => disabledTitle && !_title.isLoaded && !titleLoad.IsValid() && retry.enabledInHierarchy,
                    "Disabling a title during activation should discard only that title and release its load.");
            }
            finally { SceneManager.activeSceneChanged -= DisableTitleOnActivation; }

            Assert.That(originalWorld.isLoaded, Is.True);
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(originalWorld));
            Assert.That(GameManager.Instance, Is.SameAs(defeatedManager));
            Assert.That(defeatedManager.isActiveAndEnabled, Is.True);
            Assert.That(GameManager.LevelStreaming.isActiveAndEnabled, Is.True);
            Assert.That(GameManager.Saves.ActiveSlotIndex, Is.EqualTo(1));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(67));
            Assert.That(File.ReadAllText(SlotFile(1)), Is.EqualTo(original));
            Assert.That(retry.enabledInHierarchy, Is.True);
        }

        [UnityTest]
        public IEnumerator Defeat_WhenOwnerIsDestroyedDuringCatalogLoad_ReleasesTheTitleAndKeepsTheWorld()
        {
            WriteCheckpoint(1, k_Point);
            string original = File.ReadAllText(SlotFile(1));
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The expedition must already be active before requesting retry.");

            Scene originalWorld = SceneManager.GetActiveScene();
            GameManager defeatedManager = GameManager.Instance;
            DefeatKnight(originalWorld);
            Button retry = Find<UIDocument>(originalWorld, "Expedition next playthrough")
                .rootVisualElement.Q<Button>("expedition-defeat-retry");
            Assert.That(retry?.enabledInHierarchy, Is.True);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = retry;
            retry.SendEvent(submit);

            AsyncOperationHandle<SceneInstance> titleLoad = GetCatalogRetryLoad(originalWorld);
            Assert.That(titleLoad.IsValid() && !titleLoad.IsDone, Is.True);
            UnityEngine.Object.DestroyImmediate(Find<ExpeditionDefeat3D>(originalWorld, "Expedition next playthrough"));

            yield return WaitFor(() => !titleLoad.IsValid() && !SceneManager.GetSceneByPath(k_Title).isLoaded,
                "Destroying the requester should retire the exact in-flight title.");
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(originalWorld));
            Assert.That(GameManager.Instance, Is.SameAs(defeatedManager));
            Assert.That(File.ReadAllText(SlotFile(1)), Is.EqualTo(original));
        }

        [UnityTest]
        public IEnumerator Defeat_WhenAcceptedTitleIsDisabled_ClosesTheOldWorldAndWaitsForExplicitRetry()
        {
            WriteCheckpoint(1, k_Point);
            string original = File.ReadAllText(SlotFile(1));
            yield return LoadTitle();
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The expedition must already be active before staging a retry.");

            Scene originalWorld = SceneManager.GetActiveScene();
            GameManager.Currency.Add(67);
            DefeatKnight(originalWorld);
            Button retry = Find<UIDocument>(originalWorld, "Expedition next playthrough")
                .rootVisualElement.Q<Button>("expedition-defeat-retry");
            Assert.That(retry?.enabledInHierarchy, Is.True);

            GameObject titleObject = null;
            void DisableTitleDuringRetirement(Scene closed)
            {
                if (closed != originalWorld) { return; }
                _title = SceneManager.GetActiveScene();
                Assert.That(_title.path, Is.EqualTo(k_Title));
                titleObject = Find<ExpeditionTitle3D>(_title, "Expedition title").gameObject;
                titleObject.SetActive(false);
            }

            SceneManager.sceneUnloaded += DisableTitleDuringRetirement;
            try
            {
                using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
                submit.target = retry;
                retry.SendEvent(submit);
                yield return WaitFor(() => titleObject != null && GameManager.Instance == null,
                    "The old expedition should finish unloading while the title object is disabled.");
            }
            finally { SceneManager.sceneUnloaded -= DisableTitleDuringRetirement; }

            Assert.That(originalWorld.isLoaded, Is.False);
            Assert.That(File.ReadAllText(SlotFile(1)), Is.EqualTo(original));
            titleObject.SetActive(true);
            yield return WaitFor(() => Slot(1)?.enabledInHierarchy == true, "The enabled title should offer the pending retry.");
            Assert.That(GameManager.Instance, Is.Null);
            Assert.That(Slot(1).text, Is.EqualTo("再挑戦"));
            Assert.IsTrue(TitlePresentation().All(behaviour => behaviour.isActiveAndEnabled));
            Submit(Slot(1));
            yield return WaitFor(WorldStarted, "The player should be able to retry after re-enabling the title.");
            Assert.That(GameManager.Saves.ActiveSlotIndex, Is.EqualTo(1));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(54));
        }

        [UnityTest]
        public IEnumerator Title_WhenSavedProgressChangesDuringContinue_RequiresReselection()
            => RejectChangedSlot(continueExisting: true);

        [UnityTest]
        public IEnumerator Title_WhenAnEmptySlotIsFilledDuringNewGame_RequiresReselection()
            => RejectChangedSlot(continueExisting: false);

        [UnityTest]
        public IEnumerator Title_WhenAListenerWritesDuringWorldActivation_RequiresReselection()
            => RejectChangedSlot(continueExisting: true, writeOnActivation: true);

        private IEnumerator RejectChangedSlot(bool continueExisting, bool writeOnActivation = false)
        {
            const int slot = 1;
            if (continueExisting) { WriteCheckpoint(slot, k_Point); }
            yield return LoadTitle();
            Behaviour[] presentation = TitlePresentation();
            Assert.That(presentation.All(component => component.isActiveAndEnabled), Is.True);
            bool requestedLoadApplied = false;
            string editedContents = null;
            void ChangeSlot(Scene scene)
            {
                if (ExpeditionSceneLoading.CanonicalPath(scene.path) != k_Mock) { return; }
                Assert.That(presentation.Any(component => component.isActiveAndEnabled), Is.False);
                GameManager.Saves.Loaded += _ => requestedLoadApplied = true;
                if (!continueExisting) { WriteCheckpoint(slot, k_Point); }
                SaveSlotData changed = _store.ReadFromDisk(slot);
                // Keep the original timestamp and destination while changing the actual saved progress.
                changed.entries["newer.external.progress"] = 7;
                Assert.That(_store.TryWriteToDisk(changed), Is.True);
                editedContents = File.ReadAllText(SlotFile(slot));
            }

            void WriteDuringLoad(Scene scene, LoadSceneMode _) => ChangeSlot(scene);
            void WriteDuringActivation(Scene _, Scene scene) => ChangeSlot(scene);

            if (writeOnActivation) { SceneManager.activeSceneChanged += WriteDuringActivation; }
            else { SceneManager.sceneLoaded += WriteDuringLoad; }
            try
            {
                Submit(Slot(slot));
                yield return WaitFor(() => TitleRoot().Q<Label>("expedition-title-status").text
                    == "セーブが変更されました。スロットを選び直してください。", "The changed slot should remain at the title.");
            }
            finally
            {
                SceneManager.sceneLoaded -= WriteDuringLoad;
                SceneManager.activeSceneChanged -= WriteDuringActivation;
            }

            Assert.That(requestedLoadApplied, Is.False);
            Assert.That(GameManager.Instance, Is.Null);
            Assert.That(FindLoadedExpedition().isLoaded, Is.False);
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(_title));
            Assert.That(presentation.All(component => component.isActiveAndEnabled), Is.True);
            Assert.That(Slot(slot).text, Is.EqualTo("つづきから"));
            Assert.That(editedContents, Is.Not.Null);
            Assert.That(File.ReadAllText(SlotFile(slot)), Is.EqualTo(editedContents));
        }

        [UnityTest]
        public IEnumerator Title_WhenDisabledDuringLaunch_RetiresTheUncommittedWorldAndRestoresTheMenu()
        {
            WriteCheckpoint(0, k_Point);
            yield return LoadTitle();
            Behaviour[] presentation = TitlePresentation();
            GameObject titleObject = Find<ExpeditionTitle3D>(_title, "Expedition title").gameObject;
            bool worldLoaded = false;
            bool requestedLoadApplied = false;
            void ObserveWorld(Scene scene, LoadSceneMode _)
            {
                if (ExpeditionSceneLoading.CanonicalPath(scene.path) != k_Mock) { return; }
                worldLoaded = true;
                GameManager.Saves.Loaded += _ => requestedLoadApplied = true;
                titleObject.SetActive(false);
            }

            SceneManager.sceneLoaded += ObserveWorld;
            try
            {
                Submit(Slot(0));
                yield return WaitFor(() => worldLoaded && !FindLoadedExpedition().isLoaded
                    && GameManager.Instance == null, "Disabling the title should retire the in-flight world.");
            }
            finally { SceneManager.sceneLoaded -= ObserveWorld; }

            Assert.That(requestedLoadApplied, Is.False);
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(_title));
            titleObject.SetActive(true);
            yield return WaitFor(() => Slot(0)?.enabledInHierarchy == true, "Re-enabling the title should give back its slots.");
            Assert.That(presentation.All(component => component.isActiveAndEnabled), Is.True);
            Assert.That(Slot(0).text, Is.EqualTo("つづきから"));
        }

        [UnityTest]
        public IEnumerator Title_WhenAnotherWorldStartsDuringContinue_LeavesItsManagerAndSlotAlone()
        {
            WriteCheckpoint(1, k_Point);
            string checkpoint = File.ReadAllText(SlotFile(1));
            yield return LoadTitle();

            Submit(Slot(1));
            GameObject otherWorld = new GameObject("Unrelated game world");
            otherWorld.SetActive(false);
            SceneManager.MoveGameObjectToScene(otherWorld, _testScene);
            GameManager otherManager = otherWorld.AddComponent<GameManager>();
            otherWorld.SetActive(true);
            Assert.That(GameManager.Instance, Is.SameAs(otherManager));
            Assert.That(SceneManager.SetActiveScene(_testScene), Is.True);
            GameManager.Saves.SetActiveSlot(2);

            yield return WaitFor(() => _title.isLoaded && TitleRoot().Q<Label>("expedition-title-status").text
                == "このスロットを開けませんでした。", "Continue should leave the other world running.");

            Assert.That(GameManager.Instance, Is.SameAs(otherManager));
            Assert.That(GameManager.Saves.ActiveSlotIndex, Is.EqualTo(2));
            Assert.That(GameManager.Saves.LoadRevision, Is.Zero);
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(_testScene));
            Assert.That(FindLoadedExpedition().isLoaded, Is.False);
            Assert.That(File.ReadAllText(SlotFile(1)), Is.EqualTo(checkpoint));
        }

        private IEnumerator LoadTitle(bool waitForSlots = true, string titlePath = k_Title, bool activate = true)
        {
            void Configure(Scene scene, LoadSceneMode _)
            {
                if (ExpeditionSceneLoading.CanonicalPath(scene.path) != titlePath) { return; }
                _title = scene;
                Find<ExpeditionTitle3D>(scene, "Expedition title").SetStoreForTest(_store);
                if (activate) { Assert.That(SceneManager.SetActiveScene(scene), Is.True); }
            }

            SceneManager.sceneLoaded += Configure;
            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(titlePath, new LoadSceneParameters(LoadSceneMode.Additive));
                yield return null;
            }
            finally { SceneManager.sceneLoaded -= Configure; }
            Assert.That(_title.isLoaded, Is.True);
            VisualElement root = TitleRoot();
            Assert.That(root.panel, Is.Not.Null, "The authored title must be attached to a runtime panel.");
            yield return WaitFor(() => root.Q<Button>("title-config-open")?.enabledInHierarchy == true,
                "The title's settings template should load independently of the slot list.");
            if (waitForSlots)
            {
                yield return WaitFor(() => Slot(0) != null, "The title should publish its checked slots.");
                Assert.That(Slot(0).panel, Is.SameAs(root.panel));
            }
        }

        private IEnumerator UnloadWorld()
        {
            Scene world = FindLoadedExpedition();
            if (world.isLoaded)
            {
                SceneManager.SetActiveScene(_testScene);
                yield return SceneManager.UnloadSceneAsync(world);
            }
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private bool WorldStarted() => ExpeditionSceneLoading.CanonicalPath(SceneManager.GetActiveScene().path) == k_Mock && !_title.isLoaded;

        private static Scene FindLoadedExpedition()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && ExpeditionSceneLoading.CanonicalPath(scene.path) == k_Mock) { return scene; }
            }
            return default;
        }

        private static List<ExpeditionSummonDeployment3D.DeployedSummon> PrepareRosterBeforeDefeat(Scene world)
        {
            const string engineer = "goblin-engineer";
            const string report = "test.mine-survey.report";
            var savedRoster = new[] { new ExpeditionSquad.Selection(engineer, 1) };
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(report,
                new[] { new ExpeditionAidUnlocks.Completion(report, engineer) }));
            Assert.IsTrue(squad.TryConfirm(savedRoster));
            ExpeditionSavePoint3D checkpoint = Find<ExpeditionSavePoint3D>(world, "[PLACEHOLDER] Expedition save point");
            Assert.IsTrue(checkpoint.TrySaveCurrentSlot());
            ActorRef knight = Find<CharacterActor3D>(world, "[PLACEHOLDER] Knight").Actor;
            GameManager.Data.GetResources(knight.Hash).currentHp = 70;
            GameManager.Data.GetResources(knight.Hash).currentMp = k_SpentMp;
            Assert.IsTrue(checkpoint.TryAutosaveCurrentSlot(knight));

            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(engineer, 2) }));
            ExpeditionReinforcementDrill3D drill = Find<ExpeditionReinforcementDrill3D>(world, "Reinforcement drill");
            drill.Open();
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>(world, "[PLACEHOLDER] Expedition sister");
            Assert.IsTrue(deployment.TryDeployConfirmed());
            Assert.IsTrue(drill.GetComponent<ExpeditionEncounterBudget3D>().TryDeployReinforcements(savedRoster));
            Find<ExpeditionSquadPanel>(world, "Expedition squad panel").Close();
            var deployed = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(deployed);
            Assert.That(deployed.Count(unit => !unit.IsReinforcement), Is.EqualTo(2));
            Assert.That(deployed.Count(unit => unit.IsReinforcement), Is.EqualTo(1));
            return deployed;
        }

        private static (ActorRef Knight, ActorRef Boss) DefeatKnight(Scene world, CharacterActor3D boss = null)
        {
            CharacterActor3D knight = Find<CharacterActor3D>(world, "[PLACEHOLDER] Knight");
            if (boss == null) { boss = Find<CharacterActor3D>(world, "[PLACEHOLDER] Cave Sentinel"); }
            ActorRef fallen = knight.Actor;
            ActorRef attacker = boss.Actor;
            AttackMotionData motion = new AttackMotionData { motionValue = 1000f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(boss.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData damage = CombatDataHelper.BuildDamageData(boss.ObjectHash, knight.ObjectHash, motion, context.AttackStats);
            context.ApplyTo(ref damage, fallen);
            Assert.IsTrue(knight.GetComponent<DamageReceiver>().ReceiveDamage3D(damage, boss.transform.position).isKill);
            return (fallen, attacker);
        }

        private void WriteCheckpoint(int slot, string point, float playSeconds = 0f)
        {
            using var source = new GameManagerCore();
            source.Saves.SetActiveSlot(slot);
            source.PlayTime.Add(playSeconds);
            source.Flags.SetGlobalFlag(k_Flag, true);
            var vitals = new CharacterVitals { currentHp = 30, maxHp = 30, maxMp = 12, maxStamina = 20f };
            Assert.That(ExpeditionCheckpoint.TrySaveCurrentSlot(source.Saves, _store, k_Mock, point, vitals, out _), Is.True);
        }

        private string SlotFile(int slot) => Path.Combine(_folder, "saves", $"slot_{slot}.json");

        private VisualElement TitleRoot() => Find<UIDocument>(_title, "Expedition title").rootVisualElement;

        private Button Slot(int slot) => TitleRoot()?.Q<Button>($"expedition-slot-{slot}");

        private Behaviour[] TitlePresentation()
        {
            GameObject events = Find<Transform>(_title, "Expedition title UI events").gameObject;
            Behaviour[] presentation = events.GetComponents<Behaviour>()
                .Append(Find<AudioListener>(_title, "Title camera"))
                .Append(Find<AudioSource>(_title, "Title camera")).ToArray();
            Assert.That(presentation, Has.Length.EqualTo(4));
            return presentation;
        }

        private static T Find<T>(Scene scene, string name) where T : Component => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).Single(component => component.name == name);

        private static AsyncOperationHandle<SceneInstance> GetCatalogRetryLoad(Scene origin)
        {
            ExpeditionDefeat3D defeat = Find<ExpeditionDefeat3D>(origin, "Expedition next playthrough");
            return (AsyncOperationHandle<SceneInstance>)typeof(ExpeditionDefeat3D)
                .GetField("_catalogTitleLoad", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(defeat);
        }

        private void Submit(Button button)
        {
            Assert.That(button.enabledInHierarchy, Is.True);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
            Assert.That(TitleRoot().Q<Label>("expedition-title-status").text, Is.EqualTo("読み込み中…"),
                $"Submitting {button.name} should reach the title's launch callback.");
        }

        private IEnumerator WaitFor(Func<bool> condition, string message, float timeoutSeconds = 8f)
        {
            float timeout = Time.realtimeSinceStartup + timeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < timeout) { yield return null; }
            if (condition()) { yield break; }
            string titleStatus = _title.isLoaded ? TitleRoot()?.Q<Label>("expedition-title-status")?.text : "unloaded";
            Assert.Fail($"{message} Active scene was '{SceneManager.GetActiveScene().path}'. "
                + $"Expedition loaded = {FindLoadedExpedition().isLoaded}, title status = '{titleStatus}'.");
        }
    }
}
#endif
