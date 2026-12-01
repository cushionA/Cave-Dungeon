using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class LevelStreaming3DPlayTests
    {
        private const string k_AreaA = "Assets/Scenes/StreamingAreaA3DTestScene.unity";
        private const string k_AreaB = "Assets/Scenes/StreamingAreaB3DTestScene.unity";
        private const string k_NotRegistered = "Assets/Scenes/StreamingMissingTestScene.unity";
        private readonly List<CharacterInfo> _characters = new List<CharacterInfo>();
        private Scene _origin;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (string path in new[] { k_AreaA, k_AreaB })
            {
                Scene area = SceneManager.GetSceneByPath(path);
                if (area.isLoaded) { yield return SceneManager.UnloadSceneAsync(area); }
            }
            if (_origin.isLoaded) { yield return SceneManager.UnloadSceneAsync(_origin); }
            foreach (CharacterInfo info in _characters) { Object.Destroy(info); }
            _characters.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator NativeBoundary_StreamsActualAdjacentAreasAndPreservesPersistentKnight()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(LevelStreaming3DPlayTests));
            LevelStreamingController streaming = CreateStreaming();
            CreateOriginGeometry();
            CharacterActor3D knight = CreateActor("Native Knight", CharacterFeature.Player, new Vector3(0f, 0.04f, 1.2f));
            CharacterActor3D companion = CreateActor("Native Companion", CharacterFeature.Companion, new Vector3(1.3f, 0.04f, -2f));
            Assert.That(knight.Actor.IsValid, Is.True);
            ActorRef registration = knight.Actor;
            var started = new List<string>();
            var loaded = new List<string>();
            var unloaded = new List<string>();
            using var starts = GameManager.Events.OnSceneLoadStarted.Subscribe(started.Add);
            streaming.Orchestrator.OnAreaLoadCompleted += loaded.Add;
            streaming.Orchestrator.OnAreaUnloadCompleted += unloaded.Add;

            yield return DriveTo(companion, 1.15f);
            yield return DriveTo(knight, -1.4f);
            Assert.That(started, Is.Empty, "A companion and a knight crossing against the configured direction must leave the boundary idle.");

            LogAssert.Expect(LogType.Error, $"[LevelStreamingController] Scene load failed for '{k_NotRegistered}'. No fallback scene configured.");
            Assert.IsTrue(streaming.RequestAreaLoad(k_NotRegistered));
            yield return DriveTo(knight, 1.25f);
            yield return WaitForSceneChange(loaded, k_AreaA);
            Scene areaA = SceneManager.GetSceneByPath(k_AreaA);
            Assert.That(areaA.isLoaded, Is.True);
            Assert.That(areaA.GetPhysicsScene(), Is.EqualTo(_origin.GetPhysicsScene()));
            Assert.That(streaming.Orchestrator.ActiveScene, Is.EqualTo(k_AreaA));
            Assert.That(streaming.RequestAreaUnload(_origin.name), Is.False);

            yield return DriveTo(knight, 5.8f);
            yield return WaitForSceneChange(loaded, k_AreaB);
            Scene areaB = SceneManager.GetSceneByPath(k_AreaB);
            Assert.That(areaB.isLoaded, Is.True);
            Assert.That(areaB.GetPhysicsScene(), Is.EqualTo(_origin.GetPhysicsScene()));
            Assert.That(areaA.isLoaded, Is.True, "The entering area must coexist with the area behind until the exit boundary.");
            Assert.That(streaming.Orchestrator.ActiveScene, Is.EqualTo(k_AreaB));

            yield return DriveTo(knight, 9.7f);
            yield return WaitForSceneChange(unloaded, k_AreaA);
            Assert.That(SceneManager.GetSceneByPath(k_AreaA).isLoaded, Is.False);
            Assert.That(areaB.isLoaded, Is.True);
            Assert.That(_origin.isLoaded, Is.True);
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(areaB));
            Assert.That(knight.Actor, Is.EqualTo(registration));
            Assert.That(knight.gameObject.scene, Is.EqualTo(_origin));
            Assert.That(started, Is.EqualTo(new[] { k_NotRegistered, k_AreaA, k_AreaB }));
            Assert.That(loaded, Is.EqualTo(new[] { k_AreaA, k_AreaB }));
            Assert.That(unloaded, Is.EqualTo(new[] { k_AreaA }));

            yield return SceneManager.UnloadSceneAsync(areaB);
            Assert.That(streaming.Orchestrator.IsLoaded(k_AreaB), Is.False);
            Assert.That(streaming.Orchestrator.ActiveScene, Is.EqualTo(_origin.name));
            Assert.That(unloaded, Is.EqualTo(new[] { k_AreaA }));
            Assert.That(streaming.RequestAreaLoad(k_AreaB), Is.True);
            float reloadDeadline = Time.realtimeSinceStartup + 5f;
            while (loaded.Count < 3 && Time.realtimeSinceStartup < reloadDeadline) { yield return null; }
            Assert.That(loaded, Is.EqualTo(new[] { k_AreaA, k_AreaB, k_AreaB }));
            Assert.That(SceneManager.GetSceneByPath(k_AreaB).isLoaded, Is.True);
        }

        [UnityTest]
        public IEnumerator StoryFlags_WhilePreloadingRestoringAndUnloading_FollowTheLiveArea()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(LevelStreaming3DPlayTests));
            LevelStreamingOrchestrator streaming = CreateStreaming().Orchestrator;
            FlagManager flags = GameManager.Flags;
            SaveManager saves = GameManager.Saves;
            Assert.AreEqual(_origin.name, flags.CurrentMapId);
            flags.SetLocalFlag("gate-ready", true);
            saves.Save(0);

            Assert.IsNotNull(streaming.RequestAreaPreload(k_AreaA));
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!streaming.IsLoaded(k_AreaA) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsTrue(streaming.IsLoaded(k_AreaA));
            Assert.AreEqual(_origin.name, flags.CurrentMapId);
            Assert.IsTrue(flags.GetLocalFlag("gate-ready"));

            Assert.IsTrue(streaming.TryActivateLoadedArea(k_AreaA));
            Assert.AreEqual(k_AreaA, flags.CurrentMapId);
            Assert.IsFalse(flags.GetLocalFlag("gate-ready"));
            flags.SetLocalFlag("gate-ready", true);
            saves.Save(1);

            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual(k_AreaA, flags.CurrentMapId);
            Assert.IsFalse(flags.GetLocalFlag("gate-ready"));
            Assert.IsTrue(saves.Load(1));
            Assert.IsTrue(flags.GetLocalFlag("gate-ready"));

            yield return SceneManager.UnloadSceneAsync(SceneManager.GetSceneByPath(k_AreaA));
            Assert.AreEqual(_origin.name, flags.CurrentMapId);
            Assert.IsTrue(flags.GetLocalFlag("gate-ready"));
        }

        [UnityTest]
        public IEnumerator StoryFlagBindings_ProjectSceneObjectsAndPreserveClaimedRewardsAcrossSlots()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(LevelStreaming3DPlayTests));
            CreateStreaming();
            GameObject gate = NewRoot("Closed gate", Vector3.zero);
            GameObject reward = NewRoot("Unclaimed chest", Vector3.forward);
            FlagCondition quest = new FlagCondition(FlagConditionScope.Global, "quest-complete");
            FlagCondition boss = new FlagCondition(FlagConditionScope.MapLocal, "boss-defeated");
            FlagCondition unclaimed = new FlagCondition(FlagConditionScope.MapLocal, "chest-claimed", expectedValue: false);
            ExpeditionFlagState3D gateState = CreateFlagState(new FlagConditionSet(FlagConditionMode.All, quest, boss), gate, false);
            FlagConditionSet rewardConditions = new FlagConditionSet(FlagConditionMode.All, quest, boss, unclaimed);
            ExpeditionFlagState3D rewardState = CreateFlagState(rewardConditions, reward, true);
            Assert.IsTrue(gate.activeSelf);
            Assert.IsFalse(reward.activeSelf);
            SaveManager saves = GameManager.Saves;
            saves.Save(0);

            gateState.MarkGlobalFlag("quest-complete");
            GameManager.Flags.SwitchMap("another-loaded-area");
            GameManager.Flags.SetLocalFlag("boss-defeated", true);
            yield return null;
            Assert.IsTrue(gate.activeSelf);
            Assert.IsFalse(reward.activeSelf);

            gateState.MarkLocalFlag("boss-defeated");
            yield return null;
            Assert.IsFalse(gate.activeSelf);
            Assert.IsTrue(reward.activeSelf);
            rewardState.MarkLocalFlag("chest-claimed");
            yield return null;
            Assert.IsFalse(reward.activeSelf);
            saves.Save(1);

            Object.Destroy(rewardState.gameObject);
            yield return null;
            CreateFlagState(rewardConditions, reward, true);
            Assert.IsFalse(reward.activeSelf);
            Assert.IsTrue(saves.Load(0));
            yield return null;
            Assert.IsTrue(gate.activeSelf);
            Assert.IsFalse(reward.activeSelf);
            Assert.IsTrue(saves.Load(1));
            yield return null;
            Assert.IsFalse(gate.activeSelf);
            Assert.IsFalse(reward.activeSelf);
        }

        [UnityTest]
        public IEnumerator AuthoredAreaBSideLane_ProjectsItsScopedFlagsAndPreservesChestReceipt()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(LevelStreaming3DPlayTests));
            LevelStreamingOrchestrator streaming = CreateStreaming().Orchestrator;
            const string questFlag = "expedition.ally.unlocked.goblin-engineer";
            const string localFlag = "test.streaming.optional-chest-ready";
            const int potionId = 4101;
            Vector3 claimantPosition = new Vector3(-1.8f, 0.04f, 10.35f);
            CharacterActor3D knight = CreateActor("Native Knight", CharacterFeature.Player, claimantPosition);
            FlagManager flags = GameManager.Flags;
            SaveManager saves = GameManager.Saves;

            yield return PreloadArea(k_AreaA);
            yield return PreloadArea(k_AreaB);
            Assert.IsTrue(streaming.TryActivateLoadedArea(k_AreaB));
            Scene areaB = SceneManager.GetSceneByPath(k_AreaB);
            var (chest, gate, enemy) = FindSideLane(areaB);
            int before = GameManager.Inventory.GetConsumableCount(potionId);
            AssertSideLane(false, false);
            Assert.That(saves.Save(0), Is.Not.Null);

            flags.SetGlobalFlag(questFlag, true);
            flags.SetLocalFlag(k_AreaA, localFlag, true);
            yield return null;
            AssertSideLane(false, false);
            Assert.AreEqual(before, GameManager.Inventory.GetConsumableCount(potionId));

            ExpeditionFlagState3D binding = chest.GetComponentInParent<ExpeditionFlagState3D>(true);
            Assert.IsTrue(binding.isActiveAndEnabled);
            flags.SetGlobalFlag(questFlag, false);
            binding.MarkLocalFlag(localFlag);
            Assert.IsTrue(flags.GetLocalFlag(k_AreaB, localFlag));
            yield return null;
            AssertSideLane(false, false);

            flags.SetGlobalFlag(questFlag, true);
            yield return null;
            AssertSideLane(true, true);
            Assert.That(saves.Save(1), Is.Not.Null);
            Assert.IsTrue(chest.TryInteract(knight));
            Assert.AreEqual(before + 1, GameManager.Inventory.GetConsumableCount(potionId));
            AssertSideLane(true, false);
            ActorRef claimedSlotEnemy = enemy.Actor;
            Assert.That(saves.Save(2), Is.Not.Null);

            yield return SceneManager.UnloadSceneAsync(areaB);
            Assert.IsFalse(streaming.IsLoaded(k_AreaB));
            Assert.IsFalse(GameManager.Actors.IsCurrent(claimedSlotEnemy));
            Assert.IsTrue(saves.Load(2));
            yield return PreloadArea(k_AreaB);
            Assert.IsTrue(streaming.TryActivateLoadedArea(k_AreaB));
            (chest, gate, enemy) = FindSideLane(SceneManager.GetSceneByPath(k_AreaB));
            AssertSideLane(true, false);
            ActorRef reloadedEnemy = enemy.Actor;
            Assert.AreNotEqual(claimedSlotEnemy, reloadedEnemy);
            Assert.AreEqual(before + 1, GameManager.Inventory.GetConsumableCount(potionId));

            Assert.IsTrue(saves.Load(0));
            yield return null;
            AssertSideLane(false, false);
            Assert.IsFalse(GameManager.Actors.IsCurrent(reloadedEnemy));
            Assert.AreEqual(before, GameManager.Inventory.GetConsumableCount(potionId));

            Assert.IsTrue(saves.Load(1));
            yield return null;
            AssertSideLane(true, true);
            Assert.AreNotEqual(reloadedEnemy, enemy.Actor);
            Assert.AreEqual(before, GameManager.Inventory.GetConsumableCount(potionId));

            IEnumerator PreloadArea(string path)
            {
                Assert.IsNotNull(streaming.RequestAreaPreload(path));
                float deadline = Time.realtimeSinceStartup + 5f;
                while (!streaming.IsLoaded(path) && Time.realtimeSinceStartup < deadline) { yield return null; }
                Assert.IsTrue(streaming.IsLoaded(path), path);
            }

            static (NpcInteraction3D chest, BoxCollider gate, CharacterActor3D enemy) FindSideLane(Scene area)
            {
                GameObject binding = area.GetRootGameObjects().Single(root => root.name == "[TEST] Area B reward flag binding");
                Assert.IsTrue(binding.GetComponent<ExpeditionFlagState3D>().isActiveAndEnabled);
                NpcInteraction3D chest = binding.transform.Find("[TEST] Area B optional flag chest").GetComponent<NpcInteraction3D>();
                BoxCollider gate = binding.transform.Find("[TEST] Area B optional closed gate").GetComponent<BoxCollider>();
                CharacterActor3D enemy = binding.transform.Find("[TEST] Area B optional vanguard").GetComponent<CharacterActor3D>();
                return (chest, gate, enemy);
            }

            void AssertSideLane(bool active, bool claimable)
            {
                Assert.AreEqual(active, chest.gameObject.activeInHierarchy);
                Assert.AreEqual(!active, gate.gameObject.activeInHierarchy, "The closed gate tracks the story conditions.");
                Assert.AreEqual(active, enemy.gameObject.activeInHierarchy, "The vanguard tracks the story conditions.");
                Assert.AreEqual(active, enemy.Actor.IsValid);
                if (active)
                {
                    ActorRef actor = enemy.Actor;
                    Assert.IsTrue(GameManager.Actors.IsCurrent(actor));
                    Assert.AreSame(enemy, GameManager.Data.GetManaged(actor.Hash));
                    Assert.IsTrue(enemy.IsAlive);
                    Assert.AreNotEqual(0, (int)(GameManager.Data.GetFlags(actor.Hash).Belong & CharacterBelong.Enemy));
                }

                BoxCollider marker = chest.GetComponentInChildren<BoxCollider>(true);
                Assert.AreEqual(claimable, marker.gameObject.activeInHierarchy);
                Physics.SyncTransforms();
                Vector3 gateApproach = gate.transform.position + Vector3.back;
                Assert.AreEqual(!active, RayHits(gate, gateApproach));
                gateApproach.x = 0f;
                Assert.IsFalse(RayHits(gate, gateApproach), "The main passage stays clear.");
                Assert.AreEqual(claimable, RayHits(marker, chest.transform.position + Vector3.up * 0.25f + Vector3.back));
                Assert.AreEqual(claimable, chest.CanInteract(knight.ObjectHash));
                if (!claimable) { Assert.IsFalse(chest.TryInteract(knight)); }
            }

            static bool RayHits(Collider target, Vector3 origin) =>
                Physics.RaycastAll(new Ray(origin, Vector3.forward), 2f, Physics.AllLayers, QueryTriggerInteraction.Ignore)
                    .Any(hit => hit.collider == target);
        }

        [UnityTest]
        public IEnumerator StoryFlagBinding_DisabledAcrossSlotLoadProjectsCurrentFlagsOnEnable()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _origin = SceneManager.CreateScene(nameof(LevelStreaming3DPlayTests));
            CreateStreaming();
            GameObject barrier = NewRoot("Flagged barrier", Vector3.zero);
            const string accessFlag = "route-open";
            var condition = new FlagCondition(FlagConditionScope.MapLocal, accessFlag);
            ExpeditionFlagState3D binding = CreateFlagState(new FlagConditionSet(FlagConditionMode.All, condition),
                barrier, false);
            SaveManager saves = GameManager.Saves;
            Assert.That(barrier.activeSelf, Is.True);
            Assert.That(saves.Save(0), Is.Not.Null);

            binding.MarkLocalFlag(accessFlag);
            yield return null;
            Assert.That(barrier.activeSelf, Is.False);
            Assert.That(saves.Save(1), Is.Not.Null);

            binding.gameObject.SetActive(false);
            Assert.That(saves.Load(0), Is.True);
            yield return null;
            Assert.That(barrier.activeSelf, Is.False);
            binding.gameObject.SetActive(true);
            Assert.That(barrier.activeSelf, Is.True);

            binding.gameObject.SetActive(false);
            Assert.That(saves.Load(1), Is.True);
            yield return null;
            Assert.That(barrier.activeSelf, Is.True);
            binding.gameObject.SetActive(true);
            Assert.That(barrier.activeSelf, Is.False);
        }

        private ExpeditionFlagState3D CreateFlagState(FlagConditionSet conditions, GameObject target, bool activeWhenMet)
        {
            GameObject root = NewRoot("Story flag bindings", Vector3.zero);
            root.SetActive(false);
            ExpeditionFlagState3D state = root.AddComponent<ExpeditionFlagState3D>();
            SetField(state, "conditions", conditions);
            SetField(state, activeWhenMet ? "activeWhenMet" : "activeWhenUnmet", new[] { target });
            root.SetActive(true);
            return state;
        }

        private LevelStreamingController CreateStreaming()
        {
            GameObject manager = NewRoot("Streaming test GameManager", Vector3.zero);
            manager.SetActive(false);
            LevelStreamingController streaming = manager.AddComponent<LevelStreamingController>();
            SetField(streaming, "persistentSceneName", _origin.name);
            manager.AddComponent<GameManager>();
            manager.SetActive(true);
            return streaming;
        }

        private void CreateOriginGeometry()
        {
            GameObject floor = NewRoot("Persistent floor", new Vector3(0f, -0.25f, -2f));
            floor.AddComponent<BoxCollider>().size = new Vector3(5f, 0.5f, 7f);

            GameObject transition = NewRoot("Native boundary into A", new Vector3(0f, 0.9f, 0f));
            BoxCollider trigger = transition.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(5f, 2f, 0.55f);
            Rigidbody anchor = transition.AddComponent<Rigidbody>();
            anchor.isKinematic = true;
            anchor.useGravity = false;
            AreaBoundaryTrigger3D boundary = transition.AddComponent<AreaBoundaryTrigger3D>();
            SetField(boundary, "sceneToLoad", k_AreaA);
            SetField(boundary, "expectedEntryDirection", Vector2.up);
        }

        private CharacterActor3D CreateActor(string name, CharacterFeature feature, Vector3 position)
        {
            GameObject owner = NewRoot(name, position);
            owner.SetActive(false);
            CharacterController body = owner.AddComponent<CharacterController>();
            body.radius = 0.32f;
            body.height = 1.65f;
            body.center = Vector3.up * 0.825f;
            CharacterActor3D actor = owner.AddComponent<CharacterActor3D>();
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Ally, feature);
            _characters.Add(info);
            actor.SetCharacterInfoForTest(info);
            owner.SetActive(true);
            return actor;
        }

        private GameObject NewRoot(string name, Vector3 position)
        {
            GameObject result = new GameObject(name);
            SceneManager.MoveGameObjectToScene(result, _origin);
            result.transform.position = position;
            return result;
        }

        private static IEnumerator DriveTo(CharacterActor3D actor, float targetZ)
        {
            float direction = Mathf.Sign(targetZ - actor.transform.position.z);
            int steps = 0;
            while (direction * (targetZ - actor.transform.position.z) > 0f && steps++ < 100)
            {
                actor.Motor.Simulate(Vector3.forward * direction, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(Mathf.Abs(actor.transform.position.z - targetZ), Is.LessThan(0.25f));
            yield return null;
        }

        private static IEnumerator WaitForSceneChange(List<string> changes, string path)
        {
            float stop = Time.realtimeSinceStartup + 5f;
            while (!changes.Contains(path) && Time.realtimeSinceStartup < stop)
            {
                yield return null;
            }
            Assert.That(changes, Does.Contain(path));
        }

        private static void SetField(object target, string field, object value)
        {
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        }
    }
}
