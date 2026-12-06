#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionAutosave3DPlayTests
    {
        private const string k_Origin = "Assets/Scenes/StreamingAreaA3DTestScene.unity";
        private const string k_Destination = "Assets/Scenes/StreamingAreaB3DTestScene.unity";
        private const string k_Checkpoint = "autosave-test-checkpoint";
        private const string k_Completion = "autosave-encounter-complete";
        private const int k_ActiveSlot = 1;

        private Scene _origin;
        private string _directory;
        private SaveDataStore _store;
        private LevelStreamingController _streaming;
        private ExpeditionSavePoint3D _checkpoint;
        private CharacterActor3D _knight;
        private CharacterInfo _knightInfo;
        private EncounterSession3D _encounter;
        private ChallengeDefinition _challenge;
        private ExpeditionAutosave3D _autosave;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _directory = Path.Combine(Path.GetTempPath(), nameof(ExpeditionAutosave3DPlayTests), Guid.NewGuid().ToString("N"));
            _store = new SaveDataStore(_directory);
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_Origin, new LoadSceneParameters(LoadSceneMode.Additive));
            _origin = SceneManager.GetSceneByPath(k_Origin);
            Assert.IsTrue(_origin.isLoaded);

            GameObject world = NewInactiveRoot("Autosave game world");
            _streaming = world.AddComponent<LevelStreamingController>();
            TestSceneHelper.UseEditorStreamingScenes(_streaming, k_Origin, k_Destination);
            SerializedObject config = new SerializedObject(_streaming);
            config.FindProperty("persistentSceneName").stringValue = _origin.name;
            config.ApplyModifiedPropertiesWithoutUndo();
            world.AddComponent<GameManager>();
            world.SetActive(true);
            GameManager.Instance.enabled = false;
            GameManager.Saves.SetActiveSlot(k_ActiveSlot);

            GameObject knight = NewInactiveRoot("Autosave knight");
            knight.transform.position = Vector3.right * 10f;
            _knight = knight.AddComponent<CharacterActor3D>();
            _knightInfo = TestSceneHelper.CreateTestCharacterInfo();
            _knight.SetCharacterInfoForTest(_knightInfo);
            knight.SetActive(true);

            GameObject marker = NewInactiveRoot("Autosave anchor");
            _checkpoint = marker.AddComponent<ExpeditionSavePoint3D>();
            _checkpoint.SetStoreForTest(_store);
            config = new SerializedObject(marker.GetComponent<NpcInteraction3D>());
            config.FindProperty("interactionType").intValue = (int)InteractionType.SavePoint;
            config.ApplyModifiedPropertiesWithoutUndo();
            config = new SerializedObject(_checkpoint);
            config.FindProperty("savePointId").stringValue = k_Checkpoint;
            config.FindProperty("knight").objectReferenceValue = _knight;
            config.FindProperty("respawnAnchor").objectReferenceValue = marker.transform;
            config.ApplyModifiedPropertiesWithoutUndo();
            marker.SetActive(true);

            GameObject encounter = NewInactiveRoot("Autosave encounter");
            _encounter = encounter.AddComponent<EncounterSession3D>();
            _challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
            _encounter.ConfigureForTest(_knight, _challenge);
            encounter.SetActive(true);

            GameObject source = NewInactiveRoot("Authored autosave hooks");
            _autosave = source.AddComponent<ExpeditionAutosave3D>();
            config = new SerializedObject(_autosave);
            config.FindProperty("savePoint").objectReferenceValue = _checkpoint;
            SerializedProperty areas = config.FindProperty("areaPaths");
            areas.arraySize = 1;
            areas.GetArrayElementAtIndex(0).stringValue = k_Destination;
            SerializedProperty encounters = config.FindProperty("encounters");
            encounters.arraySize = 1;
            encounters.GetArrayElementAtIndex(0).objectReferenceValue = _encounter;
            config.ApplyModifiedPropertiesWithoutUndo();
            source.SetActive(true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Scene destination = SceneManager.GetSceneByPath(k_Destination);
            if (destination.isLoaded) { yield return SceneManager.UnloadSceneAsync(destination); }
            if (_origin.isLoaded) { yield return SceneManager.UnloadSceneAsync(_origin); }
            Object.Destroy(_knightInfo);
            Object.Destroy(_challenge);
            TestSceneHelper.Cleanup();
            if (Directory.Exists(_directory)) { Directory.Delete(_directory, recursive: true); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator Autosave_WhenConfiguredAreaFinishesLoading_SavesCurrentVitalsWithoutResting()
        {
            Assert.IsFalse(_checkpoint.GetComponent<NpcInteraction3D>().CanInteract(_knight.Actor.Hash));
            int owner = _knight.Actor.Hash;
            GameManager.Data.GetResources(owner).currentHp = 37;
            GameManager.Data.GetResources(owner).currentMp = 14f;
            GameManager.Data.GetResources(owner).currentStamina = 31f;
            GameManager.Data.GetResources(owner).currentArmor = 0f;
            int manualSaves = 0;
            int rests = 0;
            _checkpoint.Saved.AddListener(() => manualSaves++);
            using var restSubscription = GameManager.Events.OnSavePointUsed.Subscribe(_ => rests++);

            Assert.IsTrue(_streaming.RequestAreaLoad(k_Destination));
            Assert.IsFalse(_store.HasSlotFile(k_ActiveSlot));
            yield return WaitForSave();

            Assert.IsTrue(SceneManager.GetSceneByPath(k_Destination).isLoaded);
            Assert.IsFalse(_store.HasSlotFile(0));
            Assert.AreEqual(0, manualSaves);
            Assert.AreEqual(0, rests);
            Assert.AreEqual(0UL, GameManager.Saves.LoadRevision);
            CharacterVitals current = GameManager.Data.GetVitals(_knight.Actor.Hash);
            Assert.AreEqual(37, current.currentHp);
            Assert.AreEqual(14f, current.currentMp);
            Assert.AreEqual(31f, current.currentStamina);
            using var resumed = new GameManagerCore();
            resumed.Saves.SetActiveSlot(k_ActiveSlot);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, _store, k_Origin, k_Checkpoint,
                out ExpeditionCheckpoint.Resources saved));
            Assert.AreEqual(37, saved.Hp);
            Assert.AreEqual(14f, saved.Mp);
            Assert.AreEqual(31f, saved.Stamina);
        }

        [UnityTest]
        public IEnumerator Autosave_WhenEncounterCompletes_CapturesCompletionAndDropsRequestsFromStaleSlotOrActor()
        {
            Assert.IsTrue(_encounter.TryStartEncounter());
            _encounter.AbortEncounter();
            yield return null;
            yield return null;
            Assert.IsFalse(_store.HasSlotFile(k_ActiveSlot));

            _encounter.Ended += state =>
            {
                if (state == ChallengeState.Completed) { GameManager.Flags.SetGlobalFlag(k_Completion, true); }
            };
            CompleteEncounter();
            Assert.IsFalse(_store.HasSlotFile(k_ActiveSlot));
            yield return _autosave.WaitForPendingSave();
            using var resumed = new GameManagerCore();
            resumed.Saves.SetActiveSlot(k_ActiveSlot);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, _store, k_Origin, k_Checkpoint, out _));
            Assert.IsTrue(resumed.Flags.GetGlobalFlag(k_Completion));

            SaveManager saves = GameManager.Saves;
            SaveSlotData original = saves.GetSlotData(k_ActiveSlot);
            Assert.IsNotNull(original);
            CompleteEncounter();
            saves.SetActiveSlot(2);
            yield return _autosave.WaitForPendingSave();
            Assert.IsFalse(_store.HasSlotFile(2));
            Assert.AreSame(original, saves.GetSlotData(k_ActiveSlot));

            saves.SetActiveSlot(k_ActiveSlot);
            CompleteEncounter();
            saves.SetActiveSlot(2);
            saves.SetActiveSlot(k_ActiveSlot);
            yield return _autosave.WaitForPendingSave();
            Assert.AreSame(original, saves.GetSlotData(k_ActiveSlot));

            CompleteEncounter();
            ActorRef before = _knight.Actor;
            _knight.enabled = false;
            _knight.enabled = true;
            Assert.AreNotEqual(before, _knight.Actor);
            yield return _autosave.WaitForPendingSave();
            Assert.AreSame(original, saves.GetSlotData(k_ActiveSlot));
        }

        [UnityTest]
        public IEnumerator Autosave_WhenSameSlotIsChangedLater_LeavesTheNewerWriteOrDeletionInPlace()
        {
            SaveManager saves = GameManager.Saves;
            CompleteEncounter();
            Assert.IsTrue(saves.DeleteSaveData(k_ActiveSlot));
            yield return null;
            yield return null;
            Assert.IsFalse(_store.HasSlotFile(k_ActiveSlot), "Deleting an empty slot also cancels pending writes.");

            CompleteEncounter();
            saves.SetSlotData(k_ActiveSlot, new SaveSlotData(k_ActiveSlot));
            saves.SetSlotData(k_ActiveSlot, null);
            yield return null;
            yield return null;
            Assert.IsFalse(_store.HasSlotFile(k_ActiveSlot), "Replacing the slot and returning to its old value is still a change.");

            CompleteEncounter();
            GameManager.Data.GetResources(_knight.Actor.Hash).currentHp = 37;
            CharacterVitals vitals = GameManager.Data.GetVitals(_knight.Actor.Hash);
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(saves, _store, k_Origin, k_Checkpoint, vitals, out _));
            SaveSlotData manual = saves.GetSlotData(k_ActiveSlot);
            yield return null;
            yield return null;
            Assert.AreSame(manual, saves.GetSlotData(k_ActiveSlot), "The later manual save wins.");

            SaveDataStore otherStore = new SaveDataStore(Path.Combine(_directory, "."));
            SaveSlotData diskReplacement = new SaveSlotData(k_ActiveSlot);
            diskReplacement.entries["LaterSave"] = true;
            CompleteEncounter();
            Assert.IsTrue(otherStore.TryWriteToDisk(diskReplacement));
            yield return null;
            yield return null;
            Assert.AreEqual(true, _store.ReadFromDisk(k_ActiveSlot).entries["LaterSave"]);

            CompleteEncounter();
            otherStore.DeleteSlot(k_ActiveSlot);
            yield return null;
            yield return null;
            Assert.IsNull(_store.ReadFromDisk(k_ActiveSlot), "A disk-only deletion also wins.");
        }

        [UnityTest]
        public IEnumerator Autosave_WhenTriggerIsDisabledInCompletion_SavesAfterLaterRewards()
        {
            _encounter.Ended += state =>
            {
                if (state != ChallengeState.Completed) { return; }
                _autosave.enabled = false;
                GameManager.Flags.SetGlobalFlag(k_Completion, true);
            };

            CompleteEncounter();
            Assert.IsFalse(_autosave.isActiveAndEnabled);
            Assert.IsFalse(_store.HasSlotFile(k_ActiveSlot));
            yield return WaitForSave();

            using var resumed = new GameManagerCore();
            resumed.Saves.SetActiveSlot(k_ActiveSlot);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, _store, k_Origin, k_Checkpoint, out _));
            Assert.IsTrue(resumed.Flags.GetGlobalFlag(k_Completion));
        }

        [UnityTest]
        public IEnumerator Autosave_SlowStorageKeepsFramesAdvancingAndFlushesAnOverlappingVictory()
        {
            using var entered = new System.Threading.ManualResetEventSlim();
            using var release = new System.Threading.ManualResetEventSlim();
            int mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            int workerThread = mainThread;
            _store.AutosavePreparedForTest = () =>
            {
                workerThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                entered.Set();
                if (!release.Wait(System.TimeSpan.FromSeconds(5))) { throw new System.TimeoutException(); }
            };

            int owner = _knight.Actor.Hash;
            try
            {
                GameManager.Data.GetResources(owner).currentHp = 34;
                CompleteEncounter();
                float timeout = Time.realtimeSinceStartup + 4f;
                while (!entered.IsSet && Time.realtimeSinceStartup < timeout) { yield return null; }
                Assert.IsTrue(entered.IsSet);
                Assert.AreNotEqual(mainThread, workerThread);
                int before = Time.frameCount;
                yield return null;
                yield return null;
                Assert.Greater(Time.frameCount, before);
                Assert.IsFalse(_store.HasSlotFile(k_ActiveSlot));
                Assert.IsTrue(_autosave.WaitForPendingSave().MoveNext());

                CompleteEncounter();
                GameManager.Data.GetResources(owner).currentHp = 26;
                GameManager.Flags.SetGlobalFlag(k_Completion, true);
            }
            finally
            {
                _store.AutosavePreparedForTest = null;
                release.Set();
            }

            yield return _autosave.WaitForPendingSave();
            using var resumed = new GameManagerCore();
            resumed.Saves.SetActiveSlot(k_ActiveSlot);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, _store, k_Origin, k_Checkpoint,
                out ExpeditionCheckpoint.Resources saved));
            Assert.AreEqual(26, saved.Hp);
            Assert.IsTrue(resumed.Flags.GetGlobalFlag(k_Completion));
        }

        [UnityTest]
        public IEnumerator Autosave_DestroyedRunnerCleansItsStagedFileAndTheSurvivingDeviceSavesTheNewWorld()
        {
            using var entered = new System.Threading.ManualResetEventSlim();
            using var release = new System.Threading.ManualResetEventSlim();
            _store.AutosavePreparedForTest = () =>
            {
                entered.Set();
                if (!release.Wait(System.TimeSpan.FromSeconds(15))) { throw new System.TimeoutException(); }
            };
            string savesDir = Path.Combine(_directory, "saves");
            string oldTemp = null;
            try
            {
                CompleteEncounter();
                float deadline = Time.realtimeSinceStartup + 5f;
                while (!entered.IsSet && Time.realtimeSinceStartup < deadline) { yield return null; }
                Assert.IsTrue(entered.IsSet);
                string[] staged = Directory.GetFiles(savesDir, "*.tmp");
                Assert.AreEqual(1, staged.Length);
                oldTemp = staged[0];

                _knight.enabled = false;
                Object.Destroy(GameManager.Instance.gameObject);
                yield return null;
                Assert.IsNull(GameManager.Instance);
                Assert.IsTrue(_autosave.isActiveAndEnabled);
                TestSceneHelper.CreateGameManager();
                GameManager.Instance.enabled = false;
                GameManager.Saves.SetActiveSlot(2);
                _knight.enabled = true;
                GameManager.Data.GetResources(_knight.Actor.Hash).currentHp = 23;
                _store.AutosavePreparedForTest = null;
                CompleteEncounter();
            }
            finally
            {
                _store.AutosavePreparedForTest = null;
                release.Set();
            }

            yield return _autosave.WaitForPendingSave();
            float cleanupDeadline = Time.realtimeSinceStartup + 5f;
            while (File.Exists(oldTemp) && Time.realtimeSinceStartup < cleanupDeadline) { yield return null; }
            Assert.IsFalse(File.Exists(oldTemp));
            Assert.IsFalse(_store.HasSlotFile(k_ActiveSlot));
            using var resumed = new GameManagerCore();
            resumed.Saves.SetActiveSlot(2);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, _store, k_Origin, k_Checkpoint,
                out ExpeditionCheckpoint.Resources saved));
            Assert.AreEqual(23, saved.Hp);
        }

        [UnityTest]
        public IEnumerator Autosave_DestroyingDeviceAfterDiskPromotionStillPublishesToItsSurvivingManager()
        {
            using var replaced = new System.Threading.ManualResetEventSlim();
            using var release = new System.Threading.ManualResetEventSlim();
            _store.AutosaveReplacedForTest = () =>
            {
                replaced.Set();
                if (!release.Wait(System.TimeSpan.FromSeconds(15))) { throw new System.TimeoutException(); }
            };
            SaveManager saves = GameManager.Saves;
            try
            {
                CompleteEncounter();
                float deadline = Time.realtimeSinceStartup + 5f;
                while (!replaced.IsSet && Time.realtimeSinceStartup < deadline) { yield return null; }
                Assert.IsTrue(replaced.IsSet);
                Assert.IsTrue(_store.HasSlotFile(k_ActiveSlot));
                Assert.IsNull(saves.GetSlotData(k_ActiveSlot));
                Object.Destroy(_autosave.gameObject);
                yield return null;
                Assert.IsTrue(_autosave == null);
                saves.SetActiveSlot(2);
            }
            finally
            {
                _store.AutosaveReplacedForTest = null;
                release.Set();
            }

            float publicationDeadline = Time.realtimeSinceStartup + 5f;
            while (saves.GetSlotData(k_ActiveSlot) == null && Time.realtimeSinceStartup < publicationDeadline) { yield return null; }
            Assert.IsTrue(saves.HasSaveData(k_ActiveSlot));
            Assert.AreEqual(_store.ReadFromDisk(k_ActiveSlot).timestamp, saves.GetSlotData(k_ActiveSlot).timestamp);
            Assert.IsTrue(saves.GetSlotData(k_ActiveSlot).entries.ContainsKey(ExpeditionCheckpoint.k_SaveId));
            Assert.AreEqual(2, saves.ActiveSlotIndex);
            Assert.IsFalse(saves.HasSaveData(2));
        }

        [UnityTest]
        public IEnumerator Autosave_WhenPreparingAnIntentionalUnload_WritesBeforeTheCheckpointAndKnightLeave()
        {
            GameManager.Data.GetResources(_knight.Actor.Hash).currentHp = 37;
            GameManager.Data.GetResources(_knight.Actor.Hash).currentMp = 14f;
            _encounter.Ended += state =>
            {
                if (state == ChallengeState.Completed) { GameManager.Instance.StartCoroutine(UnloadAfterSave()); }
            };
            _encounter.Ended += state =>
            {
                if (state == ChallengeState.Completed) { GameManager.Flags.SetGlobalFlag(k_Completion, true); }
            };

            CompleteEncounter();
            Assert.IsTrue(_origin.isLoaded);
            float timeout = Time.realtimeSinceStartup + 5f;
            while (_origin.isLoaded && Time.realtimeSinceStartup < timeout) { yield return null; }
            Assert.IsFalse(_origin.isLoaded);

            using var resumed = new GameManagerCore();
            resumed.Saves.SetActiveSlot(k_ActiveSlot);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, _store, k_Origin, k_Checkpoint,
                out ExpeditionCheckpoint.Resources resources));
            Assert.AreEqual(37, resources.Hp);
            Assert.AreEqual(14f, resources.Mp);
            Assert.IsTrue(resumed.Flags.GetGlobalFlag(k_Completion));
        }

        private IEnumerator UnloadAfterSave()
        {
            yield return _autosave.WaitForPendingSave();
            yield return SceneManager.UnloadSceneAsync(_origin);
        }

        private void CompleteEncounter()
        {
            Assert.IsTrue(_encounter.TryStartEncounter());
            _encounter.CompleteEncounter();
            Assert.AreEqual(ChallengeState.Completed, _encounter.Result.state);
        }

        private IEnumerator WaitForSave()
        {
            float timeout = Time.realtimeSinceStartup + 5f;
            while (!_store.HasSlotFile(k_ActiveSlot) && Time.realtimeSinceStartup < timeout) { yield return null; }
            Assert.IsTrue(_store.HasSlotFile(k_ActiveSlot), "The configured trigger must write the active slot.");
        }

        private GameObject NewInactiveRoot(string name)
        {
            GameObject root = new GameObject(name);
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, _origin);
            return root;
        }
    }
}
#endif
