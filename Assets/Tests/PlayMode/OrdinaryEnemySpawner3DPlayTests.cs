#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed partial class OrdinaryEnemySpawner3DPlayTests
    {
        private const string k_Origin = "Assets/Scenes/StreamingAreaA3DTestScene.unity";
        private const string k_Area = "Assets/Scenes/StreamingAreaB3DTestScene.unity";
        private static readonly Vector3 k_Home = new Vector3(100f, 2f, 100f);

        private Scene _origin;
        private string _directory;
        private SaveDataStore _store;
        private LevelStreamingController _streaming;
        private CharacterActor3D _knight;
        private CharacterActor3D _prototype;
        private CharacterInfo _knightInfo;
        private CharacterInfo _enemyInfo;
        private ExpeditionSavePoint3D _checkpoint;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _directory = Path.Combine(Path.GetTempPath(), nameof(OrdinaryEnemySpawner3DPlayTests), Guid.NewGuid().ToString("N"));
            _store = new SaveDataStore(_directory);
            yield return TestSceneHelper.LoadEditorScene(k_Origin);
            _origin = SceneManager.GetSceneByPath(k_Origin);

            GameObject world = NewInactiveRoot(_origin, "Ordinary enemy test world");
            _streaming = world.AddComponent<LevelStreamingController>();
            TestSceneHelper.UseEditorStreamingScenes(_streaming, k_Origin, k_Area);
            SerializedObject settings = new SerializedObject(_streaming);
            settings.FindProperty("persistentSceneName").stringValue = _origin.name;
            settings.ApplyModifiedPropertiesWithoutUndo();
            world.AddComponent<GameManager>();
            world.SetActive(true);

            _knightInfo = TestSceneHelper.CreateTestCharacterInfo();
            _enemyInfo = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Enemy, CharacterFeature.Minion);
            _knight = CreateActor("Spawn test knight", _knightInfo, k_Home);
            _knight.gameObject.SetActive(true);
            _prototype = CreateActor("Inactive enemy prefab source", _enemyInfo, k_Home);

            GameObject marker = NewInactiveRoot(_origin, "Spawn test checkpoint");
            marker.transform.position = k_Home;
            _checkpoint = marker.AddComponent<ExpeditionSavePoint3D>();
            _checkpoint.SetStoreForTest(_store);
            settings = new SerializedObject(marker.GetComponent<NpcInteraction3D>());
            settings.FindProperty("interactionType").intValue = (int)InteractionType.SavePoint;
            settings.ApplyModifiedPropertiesWithoutUndo();
            settings = new SerializedObject(_checkpoint);
            settings.FindProperty("savePointId").stringValue = "spawn-test-checkpoint";
            settings.FindProperty("knight").objectReferenceValue = _knight;
            settings.FindProperty("respawnAnchor").objectReferenceValue = marker.transform;
            settings.ApplyModifiedPropertiesWithoutUndo();
            marker.SetActive(true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Scene area = SceneManager.GetSceneByPath(k_Area);
            if (area.isLoaded) { yield return SceneManager.UnloadSceneAsync(area); }
            if (_origin.isLoaded) { yield return SceneManager.UnloadSceneAsync(_origin); }
            TestSceneHelper.Cleanup();
            Object.Destroy(_knightInfo);
            Object.Destroy(_enemyInfo);
            if (Directory.Exists(_directory)) { Directory.Delete(_directory, recursive: true); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator SisterBlessing_OnlyMarkedPlacementsCountOnceAndSavingDoesNotPromote()
        {
            _knight.gameObject.AddComponent<PlayerProgression3D>();
            _prototype.gameObject.AddComponent<DefeatExperience3D>();
            OrdinaryEnemySpawner3D spawner = CreateSpawner(_origin, 3,
                ("captain", Vector3.forward, EnemyRespawnPolicy.Never),
                ("marked", Vector3.back, EnemyRespawnPolicy.OnRest),
                ("another", Vector3.left, EnemyRespawnPolicy.Never));
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("captain", out CharacterActor3D ordinary));
            Assert.IsTrue(spawner.TryGetActiveActor("marked", out CharacterActor3D first));
            Assert.IsTrue(spawner.TryGetActiveActor("another", out CharacterActor3D second));
            Defeat(ordinary);
            SisterProgression blessing = GameManager.SisterProgression;
            Assert.AreEqual(0, blessing.DefeatCount, "名前や再出現の有無だけで強敵にはならない");
            Assert.IsEmpty(GameManager.Instance.RecentShardDrops);
            Vector3 firstPosition = first.Motor.FeetPosition;
            Vector3 secondPosition = second.Motor.FeetPosition;
            Defeat(first);
            Defeat(second);
            Assert.AreEqual(2, blessing.ShardCount);
            Assert.AreEqual(2, GameManager.Instance.RecentShardDrops.Count);
            Assert.AreEqual(firstPosition, GameManager.Instance.RecentShardDrops[0].feet);
            Assert.AreEqual(secondPosition, GameManager.Instance.RecentShardDrops[1].feet);
            Assert.AreEqual(1, blessing.Level);
            Assert.IsTrue(_checkpoint.TryAutosaveCurrentSlot(_knight.Actor));
            Assert.AreEqual(1, blessing.Level);
            Assert.IsTrue(_checkpoint.TrySaveCurrentSlot());
            Assert.AreEqual(1, blessing.Level);
            Assert.IsFalse(blessing.CanPray);
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("marked", out CharacterActor3D respawned));
            int notices = GameManager.Instance.RecentShardDrops.Count;
            Defeat(respawned);
            Assert.AreEqual(2, blessing.DefeatCount);
            Assert.AreEqual(notices, GameManager.Instance.RecentShardDrops.Count);
        }

        [UnityTest]
        public IEnumerator Spawner_WhenCrossingRangeAndCapacity_ReusesOnlyOneActorWithANewGeneration()
        {
            MoveKnight(k_Home + Vector3.right * 6f);
            OrdinaryEnemySpawner3D spawner = CreateSpawner(_origin, 1,
                ("first", Vector3.zero, EnemyRespawnPolicy.OnRest),
                ("second", Vector3.right, EnemyRespawnPolicy.OnRest));
            yield return WaitForScan();
            Assert.IsFalse(spawner.TryGetActiveActor("first", out _));
            Assert.IsFalse(spawner.TryGetActiveActor("second", out _));

            MoveKnight(k_Home);
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("first", out CharacterActor3D actor));
            Assert.IsFalse(spawner.TryGetActiveActor("second", out _));
            ActorRef first = actor.Actor;

            MoveKnight(k_Home + Vector3.right * 2.5f);
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("first", out CharacterActor3D inHysteresis));
            Assert.AreEqual(first, inHysteresis.Actor);
            Assert.IsFalse(spawner.TryGetActiveActor("second", out _));

            MoveKnight(k_Home + Vector3.right * 6f);
            yield return WaitForScan();
            Assert.IsFalse(GameManager.Actors.IsCurrent(first));
            Assert.IsFalse(GameManager.Data.TryGetValue(first.Hash, out _));
            Assert.IsFalse(actor.gameObject.activeSelf);

            MoveKnight(k_Home);
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("first", out CharacterActor3D reused));
            Assert.AreSame(actor, reused);
            Assert.AreEqual(first.Hash, reused.Actor.Hash);
            Assert.AreNotEqual(first.Generation, reused.Actor.Generation);
            Assert.IsFalse(spawner.TryGetActiveActor("second", out _));
        }

        [UnityTest]
        public IEnumerator Spawner_WhenRestingAfterMixedDefeats_OnlyOrdinaryRespawnAndNeverSurvivesDiskReload()
        {
            OrdinaryEnemySpawner3D spawner = CreateSpawner(_origin, 2,
                ("ordinary", Vector3.forward, EnemyRespawnPolicy.OnRest),
                ("unique", Vector3.back, EnemyRespawnPolicy.Never));
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("ordinary", out CharacterActor3D ordinary));
            Assert.IsTrue(spawner.TryGetActiveActor("unique", out CharacterActor3D unique));
            ActorRef original = ordinary.Actor;

            GameManager.Flags.SwitchMap("unrelated-map");
            Defeat(ordinary);
            Defeat(unique);
            string flag = OrdinaryEnemySpawner3D.DefeatFlagId("unique");
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Origin, flag));
            Assert.IsFalse(GameManager.Flags.GetLocalFlag("unrelated-map", flag));
            yield return WaitForScan();
            Assert.IsFalse(spawner.TryGetActiveActor("ordinary", out _));
            Assert.IsFalse(spawner.TryGetActiveActor("unique", out _));

            Assert.IsTrue(_checkpoint.TrySaveCurrentSlot());
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("ordinary", out CharacterActor3D respawned));
            Assert.Greater(respawned.Actor.Generation, original.Generation);
            CharacterVitals respawnedVitals = GameManager.Data.GetVitals(respawned.Actor.Hash);
            Assert.AreEqual(respawnedVitals.maxHp, respawnedVitals.currentHp);
            Assert.IsFalse(spawner.TryGetActiveActor("unique", out _));

            int slot = GameManager.Saves.ActiveSlotIndex;
            SaveSlotData saved = _store.ReadFromDisk(slot);
            Assert.IsNotNull(saved);
            GameManager.Flags.SetLocalFlag(k_Origin, flag, false);
            GameManager.Saves.SetSlotData(slot, saved);
            Assert.IsTrue(GameManager.Saves.Load(slot));
            yield return WaitForScan();
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Origin, flag));
            Assert.IsFalse(spawner.TryGetActiveActor("unique", out _));

            GameManager.NextPlaythrough.MarkCleared();
            Assert.IsTrue(GameManager.NextPlaythrough.TryBeginNextPlaythrough(slot, GameManager.Saves.LoadRevision,
                GameManager.Playthrough.CycleNumber, k_Origin, _store));
            yield return WaitForScan();
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(k_Origin, flag));
            Assert.IsTrue(spawner.TryGetActiveActor("unique", out CharacterActor3D nextCycleEnemy));
            Assert.IsTrue(nextCycleEnemy.IsAlive);
        }

        [UnityTest]
        public IEnumerator Spawner_WhenRestPrecedesAnOldActorsDefeat_OnlyNeverRecordsTheDefeat()
        {
            OrdinaryEnemySpawner3D spawner = CreateSpawner(_origin, 2,
                ("ordinary", Vector3.forward, EnemyRespawnPolicy.OnRest),
                ("unique", Vector3.back, EnemyRespawnPolicy.Never));
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("ordinary", out CharacterActor3D ordinary));
            Assert.IsTrue(spawner.TryGetActiveActor("unique", out CharacterActor3D unique));
            ActorRef oldOrdinary = ordinary.Actor;

            Assert.IsTrue(_checkpoint.TrySaveCurrentSlot());
            // A previous attack can still resolve before the spawner's next scan.
            Defeat(ordinary);
            Defeat(unique);
            yield return WaitForScan();

            Assert.IsTrue(spawner.TryGetActiveActor("ordinary", out CharacterActor3D respawned));
            Assert.IsTrue(respawned.IsAlive);
            Assert.Greater(respawned.Actor.Generation, oldOrdinary.Generation);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Origin, OrdinaryEnemySpawner3D.DefeatFlagId("unique")));
            Assert.IsFalse(spawner.TryGetActiveActor("unique", out _));
        }

        [UnityTest]
        public IEnumerator Spawner_WhenPrefabFieldReferencesALiveSceneEnemy_DoesNotCloneOrTakeOwnership()
        {
            _prototype.gameObject.SetActive(true);
            ActorRef original = _prototype.Actor;
            LogAssert.Expect(LogType.Warning, "[OrdinaryEnemySpawner3D] 無効か重複した出現地点 'placed'。");
            OrdinaryEnemySpawner3D spawner = CreateSpawner(_origin, 1,
                ("placed", Vector3.forward, EnemyRespawnPolicy.OnRest));
            yield return WaitForScan();

            Assert.IsFalse(spawner.TryGetActiveActor("placed", out _));
            Assert.IsTrue(GameManager.Actors.IsCurrent(original));
            Assert.AreEqual(original, _prototype.Actor);
        }

        [UnityTest]
        public IEnumerator Spawner_WhenOwnedAreaUnloads_CleansPoolAndKeepsDefeatsUntilRest()
        {
            yield return TestSceneHelper.LoadEditorScene(k_Area);
            Scene external = SceneManager.GetSceneByPath(k_Area);
            OrdinaryEnemySpawner3D externalSpawner = CreateSpawner(external, 1,
                ("external", Vector3.forward, EnemyRespawnPolicy.OnRest));
            yield return WaitForScan();
            Assert.IsFalse(externalSpawner.TryGetActiveActor("external", out _));
            yield return SceneManager.UnloadSceneAsync(external);

            Assert.IsTrue(_streaming.RequestAreaLoad(k_Area));
            yield return WaitForArea(true);
            Scene area = SceneManager.GetSceneByPath(k_Area);
            OrdinaryEnemySpawner3D spawner = CreateSpawner(area, 3,
                ("ordinary", Vector3.zero, EnemyRespawnPolicy.OnRest),
                ("unique", Vector3.right, EnemyRespawnPolicy.Never),
                ("live", Vector3.back, EnemyRespawnPolicy.OnRest));
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("ordinary", out CharacterActor3D ordinary));
            Assert.IsTrue(spawner.TryGetActiveActor("unique", out CharacterActor3D unique));
            Assert.IsTrue(spawner.TryGetActiveActor("live", out CharacterActor3D live));
            ActorRef liveRef = live.Actor;
            Defeat(ordinary);
            Defeat(unique);
            yield return WaitForScan();
            Assert.IsFalse(ordinary.gameObject.activeSelf);
            Assert.That(ordinary.gameObject.scene, Is.EqualTo(area));

            Assert.IsTrue(_streaming.Orchestrator.TryActivateLoadedArea(k_Origin));
            Assert.IsTrue(_streaming.RequestAreaUnload(k_Area));
            yield return WaitForArea(false);
            Assert.IsTrue(spawner == null && ordinary == null && unique == null && live == null);
            Assert.IsFalse(GameManager.Actors.IsCurrent(liveRef));
            Assert.IsFalse(GameManager.Data.TryGetValue(liveRef.Hash, out _));

            Assert.IsTrue(_streaming.RequestAreaLoad(k_Area));
            yield return WaitForArea(true);
            spawner = CreateSpawner(SceneManager.GetSceneByPath(k_Area), 2,
                ("ordinary", Vector3.zero, EnemyRespawnPolicy.OnRest),
                ("unique", Vector3.right, EnemyRespawnPolicy.Never));
            yield return WaitForScan();
            Assert.IsFalse(spawner.TryGetActiveActor("ordinary", out _));
            Assert.IsFalse(spawner.TryGetActiveActor("unique", out _));
            Assert.IsTrue(_checkpoint.TrySaveCurrentSlot());
            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("ordinary", out _));
            Assert.IsFalse(spawner.TryGetActiveActor("unique", out _));
        }

        private IEnumerator WaitForArea(bool loaded)
        {
            yield return new WaitUntil(() => _streaming.Orchestrator.IsLoaded(k_Area) == loaded
                && SceneManager.GetSceneByPath(k_Area).isLoaded == loaded, TimeSpan.FromSeconds(8),
                () => Assert.Fail($"Area did not reach loaded={loaded}."));
            yield return null;
        }

        private static IEnumerator WaitForScan()
        {
            float end = Time.time + 0.12f;
            yield return new WaitUntil(() => Time.time >= end, TimeSpan.FromSeconds(5),
                () => Assert.Fail("The spawner did not get gameplay time to scan."));
        }

        private void Defeat(CharacterActor3D enemy)
        {
            AttackContext strike = AttackContext.Capture(_knight.Actor, new ElementalStatus { fire = 1000 },
                1f, CharacterBelong.Ally, null);
            DamageData damage = new DamageData { motionValue = 1f, attackElement = Element.Fire };
            strike.ApplyTo(ref damage, enemy.Actor);
            Assert.IsTrue(enemy.Damageable.ReceiveExplosionDamage3D(damage, _knight.transform.position,
                enemy.gameObject.scene.GetPhysicsScene()).isKill);
        }

        private OrdinaryEnemySpawner3D CreateSpawner(Scene scene, int maxAlive,
            params (string id, Vector3 offset, EnemyRespawnPolicy respawn)[] points)
            => CreateSpawner(scene, maxAlive, null, points);

        private OrdinaryEnemySpawner3D CreateSpawner(Scene scene, int maxAlive, AreaEntry3D firstEntry,
            params (string id, Vector3 offset, EnemyRespawnPolicy respawn)[] points)
        {
            GameObject root = NewInactiveRoot(scene, "Ordinary enemy spawner");
            OrdinaryEnemySpawner3D spawner = root.AddComponent<OrdinaryEnemySpawner3D>();
            SerializedObject settings = new SerializedObject(spawner);
            settings.FindProperty("maxAlive").intValue = maxAlive;
            settings.FindProperty("scanInterval").floatValue = 0.04f;
            settings.FindProperty("despawnMultiplier").floatValue = 1.5f;
            SerializedProperty entries = settings.FindProperty("spawnPoints");
            entries.arraySize = points.Length;
            for (int i = 0; i < points.Length; i++)
            {
                GameObject pose = new GameObject(points[i].id);
                pose.transform.SetParent(root.transform, false);
                pose.transform.position = k_Home + points[i].offset;
                SerializedProperty point = entries.GetArrayElementAtIndex(i);
                point.FindPropertyRelative("id").stringValue = points[i].id;
                point.FindPropertyRelative("pose").objectReferenceValue = pose.transform;
                point.FindPropertyRelative("prefab").objectReferenceValue = _prototype;
                point.FindPropertyRelative("activateRange").floatValue = 2f;
                point.FindPropertyRelative("respawn").enumValueIndex = (int)points[i].respawn;
                if (points[i].id is "marked" or "another")
                {
                    point.FindPropertyRelative("isStrongEnemy").boolValue = true;
                }
                if (i == 0 && firstEntry != null)
                {
                    point.FindPropertyRelative("entry").objectReferenceValue = firstEntry;
                }
            }
            settings.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(true);
            return spawner;
        }

        private CharacterActor3D CreateActor(string name, CharacterInfo definition, Vector3 position)
        {
            GameObject root = NewInactiveRoot(_origin, name);
            root.transform.position = position;
            CharacterActor3D actor = root.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(definition);
            return actor;
        }

        private void MoveKnight(Vector3 position) => ExpeditionSavePoint3D.PlaceKnight(_knight, position, Quaternion.identity);

        private static GameObject NewInactiveRoot(Scene scene, string name)
        {
            GameObject root = new GameObject(name);
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, scene);
            return root;
        }
    }
}
#endif
