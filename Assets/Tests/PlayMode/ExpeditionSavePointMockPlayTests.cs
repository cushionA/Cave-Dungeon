#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionSavePointMockPlayTests
    {
        private const string k_Mock = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private Scene _mock;
        private Scene _previous;
        private string _saveFolder;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            _previous = SceneManager.GetActiveScene();
            _saveFolder = Path.Combine(Application.temporaryCachePath, "ExpeditionCheckpointTests", Guid.NewGuid().ToString("N"));
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return UnloadMock();
            if (Directory.Exists(_saveFolder)) { Directory.Delete(_saveFolder, recursive: true); }
        }

        [UnityTest]
        public IEnumerator AuthoredSavePoint_WhenActiveAtStartup_RestoresFirstCycleAtTheSamePoint()
            => SaveAndReopen(activateBeforeStart: true);

        [UnityTest]
        public IEnumerator AuthoredSavePoint_WhenMadeActiveAfterStartup_RestoresFirstCycleAtTheSamePoint()
            => SaveAndReopen(activateBeforeStart: false);

        [UnityTest]
        public IEnumerator SisterBlessing_AltarRecalculatesSisterOnceAndRestoresTheSameLevel()
        {
            SaveDataStore store = new SaveDataStore(_saveFolder);
            yield return LoadMock(store, activateBeforeStart: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            ExpeditionSavePoint3D altar = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            Transform anchor = altar.transform.Find("Resume anchor");
            ExpeditionSavePoint3D.PlaceKnight(knight, anchor.position, anchor.rotation);
            int initialMp = GameManager.Data.GetVitals(sister.Actor.Hash).maxMp;
            CompanionMpManager mp = sister.GetComponent<CompanionController3D>().GetDamageBarrier(sister.Actor);
            Assert.AreEqual(50, initialMp);
            Assert.AreEqual(175, mp.MaxReserveMp);
            Assert.AreEqual(0.3f, GameManager.Data.GetCombatStats(sister.Actor.Hash).guardStats.guardStrength);
            int knightMp = GameManager.Data.GetVitals(knight.Actor.Hash).maxMp;
            SisterProgression blessing = GameManager.SisterProgression;
            Assert.IsTrue(blessing.RecordDefeat("reach01/captain"));
            Assert.AreEqual(initialMp, GameManager.Data.GetVitals(sister.Actor.Hash).maxMp);
            Assert.IsTrue(altar.TrySaveCurrentSlot());
            Assert.AreEqual(1, blessing.Level, "手動セーブだけでは加護を取り戻さない");
            blessing.AdvanceAtAltar();
            Assert.AreEqual(2, blessing.Level);
            Assert.AreEqual(80, GameManager.Data.GetVitals(sister.Actor.Hash).maxMp);
            Assert.AreEqual(GameManager.SisterProgression.GuardStrength,
                GameManager.Data.GetCombatStats(sister.Actor.Hash).guardStats.guardStrength);
            Assert.AreEqual(280, mp.MaxReserveMp);
            mp.RestoreReserveMp(500);
            Assert.AreEqual(280, mp.ReserveMp);
            Assert.AreEqual(knightMp, GameManager.Data.GetVitals(knight.Actor.Hash).maxMp);
            Assert.IsTrue(altar.TrySaveCurrentSlot());
            Assert.AreEqual(80, GameManager.Data.GetVitals(sister.Actor.Hash).maxMp);
            yield return UnloadMock();
            yield return LoadMock(store, activateBeforeStart: true);
            yield return new WaitForFixedUpdate();
            sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            Assert.AreEqual(2, GameManager.SisterProgression.Level);
            Assert.AreEqual(1, GameManager.SisterProgression.DefeatCount);
            mp = sister.GetComponent<CompanionController3D>().GetDamageBarrier(sister.Actor);
            Assert.AreEqual(280, mp.MaxReserveMp);
            Assert.That(mp.ReserveMp, Is.GreaterThan(175));
            Assert.AreEqual(80, GameManager.Data.GetVitals(sister.Actor.Hash).maxMp);
            Assert.AreEqual(GameManager.SisterProgression.GuardStrength,
                GameManager.Data.GetCombatStats(sister.Actor.Hash).guardStats.guardStrength);
        }

        [UnityTest]
        public IEnumerator AuthoredSavePoint_WhenDiskWriteFails_DoesNotUnlockTravel()
        {
            SaveDataStore store = new SaveDataStore(_saveFolder);
            yield return LoadMock(store, activateBeforeStart: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D checkpoint = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            ExpeditionFastTravelPoint3D point = checkpoint.GetComponent<ExpeditionFastTravelPoint3D>();
            knight.transform.position = checkpoint.transform.Find("Resume anchor").position;
            Physics.SyncTransforms();
            Assert.That(point.TryGetVisitKey(knight, out string visitKey), Is.True);

            Directory.CreateDirectory(_saveFolder);
            string blocked = Path.Combine(_saveFolder, "blocked-save-directory");
            File.WriteAllText(blocked, string.Empty);
            checkpoint.SetStoreForTest(new SaveDataStore(blocked));
            bool saveFailed = false;
            checkpoint.SaveFailed.AddListener(() => saveFailed = true);
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\] 一時ファイル書き込みに失敗しました"));
            GameManager.SisterProgression.RecordDefeat("reach01/captain");
            checkpoint.SaveCurrentSlot();

            Assert.AreEqual(1, GameManager.SisterProgression.Level);
            Assert.AreEqual(2, GameManager.SisterProgression.PendingLevel);
            Assert.That(saveFailed, Is.True);
            Assert.That(GameManager.Flags.GetGlobalFlag(visitKey), Is.False);
            Assert.That(knight.GetComponent<ExpeditionFastTravel3D>().IsOpen, Is.False);
            Assert.That(GameManager.Saves.HasSaveData(0), Is.False);
        }

        [UnityTest]
        public IEnumerator Resume_AfterLastLoadedObserverReregistersKnight_UsesFinalGrowthAndCoreLimits()
        {
            SaveDataStore store = new SaveDataStore(_saveFolder);
            yield return LoadMock(store, activateBeforeStart: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D checkpoint = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            Transform anchor = checkpoint.transform.Find("Resume anchor");
            ExpeditionSavePoint3D.PlaceKnight(knight, anchor.position, anchor.rotation);
            PlayerProgression3D growth = knight.GetComponent<PlayerProgression3D>();
            Assert.IsTrue(growth.TryAwardExploration("restore-reregister", 100));
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Vit));
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            GameManager.Inventory.Add(4212, ItemCategory.Core, 1, 1);
            GameManager.Data.GetResources(knight.Actor.Hash).currentMp = 12;
            Assert.IsTrue(loadout.TryEquipCore(4212));
            Assert.AreEqual(12, GameManager.Data.GetVitals(knight.Actor.Hash).currentMp);
            Assert.AreEqual(55, GameManager.Data.GetVitals(knight.Actor.Hash).maxMp);
            Assert.IsTrue(checkpoint.TrySaveCurrentSlot());
            int finalHp = GameManager.Data.GetVitals(knight.Actor.Hash).maxHp;
            Assert.AreEqual(55, GameManager.Data.GetVitals(knight.Actor.Hash).currentMp);
            int slot = GameManager.Saves.ActiveSlotIndex;

            foreach (int savedMp in new[] { 55, 12, 70 })
            {
                if (savedMp != 55)
                {
                    GameManager.Data.GetResources(knight.Actor.Hash).currentHp = 7;
                    GameManager.Data.GetResources(knight.Actor.Hash).currentMp = savedMp;
                    Assert.IsTrue(checkpoint.TryAutosaveCurrentSlot(knight.Actor));
                }
                ActorRef original = knight.Actor;
                ExpeditionSlot launch = ExpeditionLaunch.ReadSlot(store, slot, path => path == k_Mock);
                GameManager.Saves.Loaded += Reregister;
                try { Assert.IsTrue(checkpoint.TryRestoreFromTitle(GameManager.Saves, launch)); }
                finally { GameManager.Saves.Loaded -= Reregister; }
                Assert.AreNotEqual(original, knight.Actor);
                Assert.AreEqual(4212, loadout.CurrentCoreId);
                CharacterVitals restored = GameManager.Data.GetVitals(knight.Actor.Hash);
                Assert.AreEqual(finalHp, restored.maxHp);
                Assert.AreEqual(savedMp == 55 ? finalHp : 7, restored.currentHp);
                Assert.AreEqual(55, restored.maxMp);
                Assert.AreEqual(Math.Min(55, savedMp), restored.currentMp);
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            }

            void Reregister(int _)
            {
                knight.gameObject.SetActive(false);
                knight.gameObject.SetActive(true);
            }
        }

        [UnityTest]
        public IEnumerator AuthoredRetry_WhenDiskWriteFails_RestoresLiveKnightAndCanCommitOnce()
        {
            SaveDataStore store = new SaveDataStore(_saveFolder);
            yield return LoadMock(store, activateBeforeStart: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D checkpoint = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            Transform anchor = checkpoint.transform.Find("Resume anchor");
            ExpeditionSavePoint3D.PlaceKnight(knight, anchor.position, anchor.rotation);
            GameManager.Currency.Add(120);
            Assert.IsTrue(checkpoint.GetComponent<NpcInteraction3D>().TryInteract(knight));
            int slot = GameManager.Saves.ActiveSlotIndex;
            string slotPath = Path.Combine(_saveFolder, "saves", $"slot_{slot}.json");
            string originalSave = File.ReadAllText(slotPath);
            string backupPath = slotPath + SaveDataStore.k_BackupExtension;
            ulong originalLoad = GameManager.Saves.LoadRevision;
            Assert.IsTrue(ExpeditionRetry.TryPrepare(store, slot, 67, path => path == k_Mock, out ExpeditionRetry retry));
            ExpeditionSlot launch = ExpeditionLaunch.ReadSlot(store, slot, path => path == k_Mock);

            Vector3 originalPosition = anchor.position + new Vector3(1f, 0f, 2f);
            Quaternion originalRotation = Quaternion.Euler(0f, 67f, 0f);
            ExpeditionSavePoint3D.PlaceKnight(knight, originalPosition, originalRotation);
            ActorRef originalActor = knight.Actor;
            CharacterVitals originalVitals = GameManager.Data.GetVitals(originalActor.Hash);
            originalVitals.currentHp = 7;
            originalVitals.currentMp = Math.Min(1, originalVitals.maxMp);
            originalVitals.currentStamina = 8f;
            originalVitals.currentArmor = Math.Min(1f, originalVitals.maxArmor);
            GameManager.Data.SetVitals(originalActor.Hash, originalVitals);
            GameManager.Currency.Add(30);

            string blockedTempPath = slotPath + SaveDataStore.k_TempExtension;
            Directory.CreateDirectory(blockedTempPath);
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\] 一時ファイル書き込みに失敗しました"));
            Assert.IsFalse(checkpoint.TryRestoreFromTitle(GameManager.Saves, launch, retry));
            Assert.That(File.ReadAllText(slotPath), Is.EqualTo(originalSave));
            Assert.That(File.Exists(backupPath), Is.False);
            Assert.That(GameManager.Saves.LoadRevision, Is.EqualTo(originalLoad));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(150));
            Assert.That(knight.Actor, Is.EqualTo(originalActor));
            Assert.That(Vector3.Distance(knight.transform.position, originalPosition), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(knight.transform.rotation, originalRotation), Is.LessThan(0.01f));
            CharacterVitals rolledBack = GameManager.Data.GetVitals(originalActor.Hash);
            Assert.That(rolledBack.currentHp, Is.EqualTo(originalVitals.currentHp));
            Assert.That(rolledBack.currentMp, Is.EqualTo(originalVitals.currentMp));
            Assert.That(rolledBack.currentStamina, Is.EqualTo(originalVitals.currentStamina));
            Assert.That(rolledBack.currentArmor, Is.EqualTo(originalVitals.currentArmor));

            Directory.Delete(blockedTempPath);
            Assert.IsTrue(checkpoint.TryRestoreFromTitle(GameManager.Saves, launch, retry));
            Assert.That(Vector3.Distance(knight.transform.position, anchor.position), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(knight.transform.rotation, anchor.rotation), Is.LessThan(0.01f));
            AssertRecovered(knight);
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(54));
            Assert.That(store.ReadFromDisk(slot)?.entries[GameManager.Currency.SaveId], Is.EqualTo(54));
            Assert.That(File.ReadAllText(backupPath), Is.EqualTo(originalSave));
            Assert.That(GameManager.Saves.LoadRevision, Is.EqualTo(originalLoad + 1));
            Assert.IsFalse(checkpoint.TryRestoreFromTitle(GameManager.Saves, launch, retry));
            Assert.That(File.ReadAllText(backupPath), Is.EqualTo(originalSave));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        private IEnumerator SaveAndReopen(bool activateBeforeStart)
        {
            SaveDataStore store = new SaveDataStore(_saveFolder);
            yield return LoadMock(store, activateBeforeStart: true);

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D checkpoint = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            NpcInteraction3D interaction = checkpoint.GetComponent<NpcInteraction3D>();
            Assert.That(interaction.InteractionType, Is.EqualTo(InteractionType.SavePoint));
            SerializedProperty targets = new SerializedObject(knight.GetComponent<PlayerCharacterInput3D>()).FindProperty("interactionTargets");
            Assert.That(Enumerable.Range(0, targets.arraySize)
                .Any(index => targets.GetArrayElementAtIndex(index).objectReferenceValue == interaction), Is.True);

            Vector3 respawn = checkpoint.transform.Find("Resume anchor").position;
            knight.transform.position = respawn;
            Physics.SyncTransforms();
            GameManager.Data.GetResources(knight.Actor.Hash).currentHp = 1;
            GameManager.Data.GetResources(knight.Actor.Hash).currentMp = 0;
            GameManager.Data.GetResources(knight.Actor.Hash).currentStamina = 0f;
            GameManager.Flags.SetGlobalFlag("checkpoint-test", true);
            Assert.That(checkpoint.GetComponent<ExpeditionFastTravelPoint3D>().TryGetVisitKey(knight,
                out string visitKey), Is.True);
            Assert.That(visitKey, Is.EqualTo("expedition.fast-travel.visited.expedition.mock.trailhead"));

            Assert.That(interaction.TryInteract(knight), Is.True);
            Assert.That(store.ReadFromDisk(0)?.entries.ContainsKey(ExpeditionCheckpoint.k_SaveId), Is.True);
            Assert.That(GameManager.Flags.GetGlobalFlag(visitKey), Is.True);
            AssertRecovered(knight);
            Assert.That(checkpoint.GetComponentInChildren<TextMesh>().text, Is.EqualTo("SAVED"));

            yield return UnloadMock();
            yield return LoadMock(store, activateBeforeStart);
            knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            if (!activateBeforeStart)
            {
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(_previous));
                Assert.That(GameManager.Saves.LoadRevision, Is.Zero);
                Assert.That(GameManager.Flags.GetGlobalFlag("checkpoint-test"), Is.False);
                Assert.That(SceneManager.SetActiveScene(_mock), Is.True);
            }

            Assert.That(GameManager.Saves.LoadRevision, Is.EqualTo(1UL));
            Assert.That(GameManager.Playthrough.CycleNumber, Is.EqualTo(1));
            Assert.That(GameManager.Flags.GetGlobalFlag("checkpoint-test"), Is.True);
            Assert.That(GameManager.Flags.GetGlobalFlag(visitKey), Is.True);
            Assert.That(Vector3.Distance(knight.transform.position, respawn), Is.LessThan(0.01f));
            AssertRecovered(knight);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        private IEnumerator LoadMock(SaveDataStore store, bool activateBeforeStart)
        {
            void ConfigureBeforeStart(Scene scene, LoadSceneMode _)
            {
                if (scene.path != k_Mock) { return; }
                _mock = scene;
                Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point").SetStoreForTest(store);
                Find<ExpeditionNextPlaythroughPanel>("Expedition next playthrough").SetStoreForTest(store);
                if (activateBeforeStart) { Assert.That(SceneManager.SetActiveScene(_mock), Is.True); }
            }

            SceneManager.sceneLoaded += ConfigureBeforeStart;
            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_Mock, new LoadSceneParameters(LoadSceneMode.Additive));
                yield return null;
            }
            finally { SceneManager.sceneLoaded -= ConfigureBeforeStart; }
        }

        private IEnumerator UnloadMock()
        {
            if (_previous.isLoaded) { SceneManager.SetActiveScene(_previous); }
            if (_mock.isLoaded) { yield return SceneManager.UnloadSceneAsync(_mock); }
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private T Find<T>(string name) where T : Component => _mock.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).Single(component => component.name == name);

        private static void AssertRecovered(CharacterActor3D knight)
        {
            CharacterVitals vitals = GameManager.Data.GetVitals(knight.Actor.Hash);
            Assert.That(vitals.currentHp, Is.EqualTo(vitals.maxHp));
            Assert.That(vitals.currentMp, Is.EqualTo(vitals.maxMp));
            Assert.That(vitals.currentStamina, Is.EqualTo(vitals.maxStamina));
        }
    }
}
#endif
