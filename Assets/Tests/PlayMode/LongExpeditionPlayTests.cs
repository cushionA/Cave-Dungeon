#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        private const string k_Entrance = "Assets/Scenes/LongExpedition3D.unity";
        private const int k_Count = 24;
        private const int k_Total = 72;
        private const float k_Length = 448f;
        private readonly HashSet<GameObject> _vendorSaves = new();
        private string _saveDirectory;
        private Scene _entrance;
        private CharacterActor3D _knight;
        private LevelStreamingController _streaming;
        private AddressableInitializer _assets;

        private static string Reach(int number) => $"Assets/Scenes/LongExpedition/Reach{number:00}.unity";

        private static IEnumerable<T> All<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true));

        [UnitySetUp]
        public IEnumerator OpenExpedition()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _vendorSaves.UnionWith(ExpeditionEvent3DScenePlayTests.VendorSaveRoots());
            _saveDirectory = Path.Combine(Application.temporaryCachePath, nameof(LongExpeditionPlayTests),
                System.Guid.NewGuid().ToString("N"));
            SaveDataStore store = new(_saveDirectory);
            void IsolateSave(Scene scene, LoadSceneMode mode)
            {
                if (scene.path != k_Entrance) { return; }
                _entrance = scene;
                ExpeditionEvent3DScenePlayTests.UseSaveStore(scene, store);
            }

            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(k_Entrance), k_Entrance);
            SceneManager.sceneLoaded += IsolateSave;
            try { yield return TestSceneHelper.LoadEditorScene(k_Entrance); }
            finally { SceneManager.sceneLoaded -= IsolateSave; }
            yield return new WaitForFixedUpdate();
            _knight = All<PlayerCharacterInput3D>(_entrance).Single().GetComponent<CharacterActor3D>();
            _knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            Assert.IsTrue(_knight.IsAlive);
            _streaming = GameManager.LevelStreaming;
            _assets = _streaming.GetComponent<AddressableInitializer>();
            Assert.AreEqual(k_Entrance, GameManager.Flags.CurrentMapId);
        }

        [UnityTearDown]
        public IEnumerator CloseExpedition()
        {
            if (_entrance.isLoaded)
            {
                foreach (ExpeditionAutosave3D save in All<ExpeditionAutosave3D>(_entrance))
                {
                    yield return save.WaitForPendingSave();
                }
                for (int i = 1; i <= k_Total; i++)
                {
                    Scene scene = SceneManager.GetSceneByPath(Reach(i));
                    if (scene.isLoaded && _streaming != null && _streaming.Orchestrator.IsLoaded(Reach(i)))
                    {
                        yield return SceneManager.UnloadSceneAsync(scene);
                    }
                }
                yield return SceneManager.UnloadSceneAsync(_entrance);
            }
            foreach (GameObject root in ExpeditionEvent3DScenePlayTests.VendorSaveRoots())
            {
                if (!_vendorSaves.Contains(root)) { Object.Destroy(root); }
            }
            _vendorSaves.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
            if (Directory.Exists(_saveDirectory)) { Directory.Delete(_saveDirectory, recursive: true); }
        }

        [UnityTest]
        public IEnumerator Streaming_TravelsThroughAllReachesAndBack_ReleasesEveryFloorAndKeepsProgress()
        {
            const string flag = "long-expedition.test.visited";
            LevelStreamingOrchestrator areas = _streaming.Orchestrator;
            ActorRef knight = _knight.Actor;
            int actorCount = GameManager.Data.Count;
            int previous = 0;
            bool measure = System.Environment.GetEnvironmentVariable("CAVE_STREAM_REPORT") == "1";
            var samples = measure ? new System.Text.StringBuilder(8192) : null;
            samples?.AppendLine("[ReachStream] pass,reach,loadMs,loadAndReleaseMs,allocatedMiB,reservedMiB,actors");
            for (int i = 1; i < 2 * k_Total; i++)
            {
                int number = i <= k_Total ? i : 2 * k_Total - i;
                string path = Reach(number);
                double start = Time.realtimeSinceStartupAsDouble;
                yield return LoadReach(number);
                double loaded = Time.realtimeSinceStartupAsDouble;
                Assert.AreEqual(i > k_Total, GameManager.Flags.GetLocalFlag(path, flag), path);
                GameManager.Flags.SetLocalFlag(path, flag, true);
                Assert.AreEqual(knight, _knight.Actor);
                Assert.AreEqual(_entrance, _knight.gameObject.scene);
                if (previous != 0)
                {
                    Assert.IsTrue(areas.IsAvailableArea(Reach(previous)), Reach(previous));
                    yield return UnloadReach(previous);
                }
                if (measure)
                {
                    double released = Time.realtimeSinceStartupAsDouble;
                    double allocated = Profiler.GetTotalAllocatedMemoryLong() / 1048576d;
                    double reserved = Profiler.GetTotalReservedMemoryLong() / 1048576d;
                    samples.AppendLine(System.FormattableString.Invariant(
                        $"{i},{number},{(loaded - start) * 1000:F1},{(released - start) * 1000:F1},{allocated:F1},{reserved:F1},{GameManager.Data.Count}"));
                }
                previous = number;
            }
            if (measure) { Debug.Log(samples.ToString()); }
            Assert.IsTrue(_streaming.RequestAreaLoad(areas.PersistentScene));
            yield return UnloadReach(previous);
            Assert.AreEqual(actorCount, GameManager.Data.Count);
            Assert.AreEqual(k_Entrance, GameManager.Flags.CurrentMapId);
            for (int i = 1; i <= k_Total; i++)
            {
                Assert.IsFalse(SceneManager.GetSceneByPath(Reach(i)).isLoaded, Reach(i));
            }
        }

        [UnityTest]
        public IEnumerator Streaming_LeavingOrdinaryAndBossReaches_PreservesSharedEnemyModels()
        {
            Dictionary<string, Mesh> models = new();
            int previous = 0;
            foreach (int number in new[] { 3, 4, 3 })
            {
                yield return LoadReach(number);
                if (previous != 0) { yield return UnloadReach(previous); }
                Scene scene = SceneManager.GetSceneByPath(Reach(number));
                using SerializedObject spawner = new SerializedObject(All<OrdinaryEnemySpawner3D>(scene).Single());
                SerializedProperty points = spawner.FindProperty("spawnPoints");
                for (int i = 0; i < points.arraySize; i++)
                {
                    CharacterActor3D prefab = (CharacterActor3D)points.GetArrayElementAtIndex(i)
                        .FindPropertyRelative("prefab").objectReferenceValue;
                    Inspect(prefab);
                }
                if (number == 4)
                {
                    BossEncounter3D boss = All<BossEncounter3D>(scene).Single();
                    foreach (CharacterActor3D actor in boss.GetComponentsInChildren<CharacterActor3D>(true)) { Inspect(actor); }
                }
                previous = number;
            }
            CollectionAssert.AreEquivalent(new[] { "Invoker", "Seer", "Captain", "Colossus", "Warden" }, models.Keys);

            void Inspect(CharacterActor3D actor)
            {
                MeshFilter body = actor.GetComponentInChildren<MeshFilter>(true);
                Assert.IsTrue(body != null && body.sharedMesh != null && body.GetComponent<Renderer>().sharedMaterial != null,
                    actor.name);
                Mesh mesh = body.sharedMesh;
                if (models.TryGetValue(mesh.name, out Mesh original)) { Assert.AreSame(original, mesh, mesh.name); }
                else { models.Add(mesh.name, mesh); }
            }
        }

        [UnityTest]
        public IEnumerator EntryTiming_FirstReachAndReentry_ReportActivationFramesAndSuccessfulAutosaves()
        {
            _streaming.EnableEntryTiming();
            for (int visit = 0; visit < 2; visit++)
            {
                LogAssert.Expect(LogType.Log, new System.Text.RegularExpressions.Regex(
                    @"(?s)\[EntryTiming\].*Reach01.*request.*material-ready.*scene-loaded.*floor-ready.*active"
                    + @".*save-begin.*save-writing.*save-ok.*frames=6"));
                yield return LoadReach(1);
                yield return All<ExpeditionAutosave3D>(_entrance).Single().WaitForPendingSave();
                for (int i = 0; i < 7; i++) { yield return null; }
                Assert.IsNotNull(new SaveDataStore(_saveDirectory).ReadFromDisk(GameManager.Saves.ActiveSlotIndex));
                Assert.IsTrue(_streaming.RequestAreaLoad(_streaming.Orchestrator.PersistentScene));
                yield return UnloadReach(1);
            }
        }

        [UnityTest]
        public IEnumerator Entrance_WalkingAcrossDelayedLoadAndReturning_KeepsKnightOnTheFloor()
        {
            // 帰り道でシスターが騎士の進路に立たないようにする。
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            _streaming.enabled = false;
            try
            {
                for (int i = 0; i < 180; i++)
                {
                    _knight.Motor.Simulate(Vector3.forward, false, Time.fixedDeltaTime);
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsTrue(_streaming.Orchestrator.IsAreaLoadPending(Reach(1)));
                Assert.AreEqual(_entrance, _knight.Motor.Ground.Surface.gameObject.scene);
                Assert.LessOrEqual(_knight.Motor.FeetPosition.z, 0f);
            }
            finally { _streaming.enabled = true; }
            yield return WalkTo(3f, Reach(1));
            yield return WalkTo(-12f, k_Entrance);
            yield return WaitForRelease(1);
        }

        [UnityTest]
        public IEnumerator Entrance_LeavingTheReturnTriggerDuringSlowLoad_StaysInCampAndCanRetry()
        {
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            _streaming.enabled = false;
            try
            {
                yield return WalkTo(-4f, k_Entrance);
                Assert.IsTrue(_streaming.Orchestrator.IsAreaLoadPending(Reach(1)));
                yield return WalkTo(-15f, k_Entrance);
            }
            finally { _streaming.enabled = true; }
            yield return new WaitUntil(() => !_streaming.Orchestrator.IsAreaLoadPending(Reach(1)),
                System.TimeSpan.FromSeconds(10), () => Assert.Fail("引き返し後の読込処理が終わりませんでした。"));
            Assert.AreEqual(k_Entrance, GameManager.Flags.CurrentMapId);
            yield return WaitForRelease(1);
            yield return WalkTo(3f, Reach(1));
        }

        [UnityTest]
        public IEnumerator WorldMap_DistantPin_UsesTheVisibleMarkAndKeepsTheCursorInView()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return ExpeditionMock3DScenePlayTests.CheckDistantMapPin(All<ExpeditionWorldMap3D>(_entrance).Single(),
                    _knight.GetComponent<PlayerInput>(), mouse, k_Total);
            }
            finally { InputSystem.RemoveDevice(mouse); }
        }

        [UnityTest]
        public IEnumerator WorldMap_OpeningAtSouthernCamp_ShowsCurrentLocationInTheViewport()
        {
            ExpeditionWorldMap3D map = All<ExpeditionWorldMap3D>(_entrance).Single();
            PlayerInput input = _knight.GetComponent<PlayerInput>();
            input.SwitchCurrentActionMap("UI");
            try
            {
                Assert.IsTrue(map.TryOpenFromPause(() => { }));
                VisualElement root = map.GetComponent<UIDocument>().rootVisualElement;
                yield return new WaitUntil(() => root.Q<Label>("map-area-0")?.worldBound.height > 0f,
                    System.TimeSpan.FromSeconds(8), () => Assert.Fail("野営地の地名が表示されませんでした。"));
                yield return null;
                yield return null;
                Label camp = root.Q<Label>("map-area-0");
                Assert.That(camp.text, Does.Contain("現在地"));
                Assert.That(root.Q<Label>("map-progress").text, Does.Contain("1/73"));
                Assert.IsNotNull(root.Q<Label>("map-area-72"));
                ExpeditionMock3DScenePlayTests.AssertMapLabelsAreSeparate(root, k_Total + 1);
                Rect visible = camp.GetFirstAncestorOfType<ScrollView>().contentViewport.worldBound;
                Assert.IsTrue(visible.Contains(camp.worldBound.center), $"表示領域 {visible}、野営地 {camp.worldBound}");
            }
            finally
            {
                map.CloseOpenedFromPause();
                input.SwitchCurrentActionMap("Player");
            }
        }

        [UnityTest]
        public IEnumerator SupplyChest_OpeningAndReloading_OnlyDepletesTheVisitedReach()
        {
            yield return LoadReach(2);
            WorldItemPickup3D chest = All<WorldItemPickup3D>(SceneManager.GetSceneByPath(Reach(2))).Single();
            Assert.IsTrue(chest.HasItems);
            PlaceAt(chest.transform.position.z - 1f, chest.transform.position.x);
            Assert.IsTrue(chest.GetComponent<NpcInteraction3D>().TryInteract(_knight));
            Assert.IsFalse(chest.HasItems);

            PlaceAt(-12f);
            yield return LoadReach(1);
            yield return UnloadReach(2);
            Assert.IsTrue(All<WorldItemPickup3D>(SceneManager.GetSceneByPath(Reach(1))).Single().HasItems);
            yield return LoadReach(2);
            Assert.IsFalse(All<WorldItemPickup3D>(SceneManager.GetSceneByPath(Reach(2))).Single().HasItems);
        }

        [UnityTest]
        public IEnumerator Camp_DeploysTwoEngineers_WhoCatchUpOnTheNewFloor()
        {
            ExpeditionSummonLifecycleProfile.PrepareTwoEngineers();
            ExpeditionSummonDeployment3D party = All<ExpeditionSummonDeployment3D>(_entrance).Single();
            Assert.IsTrue(party.TryDeployConfirmed());
            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            party.CopyActiveSummons(summons);
            Assert.AreEqual(2, summons.Count);
            yield return LoadReach(2);
            PlaceAt(k_Length + 30f);
            yield return SettleParty();
            foreach (var member in summons)
            {
                var actor = GameManager.Data.GetManaged(member.Actor.Hash) as CharacterActor3D;
                Assert.IsNotNull(actor);
                Assert.AreEqual(member.Actor, actor.Actor);
                Assert.AreEqual(Reach(2), actor.Motor.Ground.Surface?.gameObject.scene.path);
            }
        }

        private IEnumerator SettleParty()
        {
            for (int i = 0; i < 15; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator FastTravel_FromFinalReachToFirst_ReleasesDepartureOnlyAfterArrival()
        {
            ExpeditionFastTravel3D travel = _knight.GetComponent<ExpeditionFastTravel3D>();
            yield return LoadReach(1);
            ExpeditionFastTravelPoint3D first = All<ExpeditionFastTravelPoint3D>(SceneManager.GetSceneByPath(Reach(1))).Single();
            PlaceAt(first.transform.position.z, first.transform.position.x + 0.8f);
            Assert.IsTrue(travel.TryOpen(first));
            Assert.IsFalse(travel.TryTravel("reach-72"));
            travel.Close();

            yield return LoadReach(k_Total);
            ExpeditionFastTravelPoint3D last = All<ExpeditionFastTravelPoint3D>(SceneManager.GetSceneByPath(Reach(k_Total))).Single();
            PlaceAt(last.transform.position.z, last.transform.position.x + 0.8f);
            yield return UnloadReach(1);
            yield return All<ExpeditionAutosave3D>(_entrance).Single().WaitForPendingSave();

            var sister = All<CompanionController3D>(_entrance).Single().GetComponent<CharacterActor3D>();
            ExpeditionSavePoint3D.PlaceKnight(sister, _knight.transform.position + Vector3.right * 2, Quaternion.identity);
            Assert.IsTrue(travel.TryOpen(last));
            Assert.IsTrue(travel.TryTravel("reach-01"));
            Assert.IsTrue(_streaming.Orchestrator.IsAvailableArea(Reach(k_Total)));
            yield return new WaitUntil(() => !travel.IsTraveling, System.TimeSpan.FromSeconds(10),
                () => Assert.Fail("第一区画への転移が完了しませんでした。"));
            Assert.IsFalse(travel.IsOpen);
            Assert.AreEqual(Reach(1), GameManager.Flags.CurrentMapId);
            Assert.That(_knight.Motor.FeetPosition.z, Is.EqualTo(30f).Within(.2f));
            yield return WaitForRelease(k_Total);
            Assert.IsTrue(_streaming.Orchestrator.IsAvailableArea(Reach(1)));
            yield return SettleParty();
            Assert.AreEqual(Reach(1), sister.Motor.Ground.Surface?.gameObject.scene.path);
            Assert.Less(Vector3.Distance(_knight.Motor.FeetPosition, sister.Motor.FeetPosition), 4f);
        }

        [UnityTest]
        public IEnumerator SisterBlessing_ThirdReachCaptainIsTheFirstMarkedPlacement()
        {
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            yield return LoadReach(3);
            Scene scene = SceneManager.GetSceneByPath(Reach(3));
            OrdinaryEnemySpawner3D enemies = All<OrdinaryEnemySpawner3D>(scene).Single();
            PlaceAt(2 * k_Length + 396f);
            yield return new WaitUntil(() => enemies.TryGetActiveActor("captain", out _),
                System.TimeSpan.FromSeconds(5), () => Assert.Fail("第3区画の隊長が出現しませんでした。"));
            Assert.IsTrue(enemies.TryGetActiveActor("captain", out CharacterActor3D captain));
            Assert.IsFalse(All<ExpeditionSavePoint3D>(_entrance).Single().CanSaveAtCurrentPosition);
            Defeat(captain);
            Assert.AreEqual(1, GameManager.SisterProgression.DefeatCount);
            Assert.AreEqual(1, GameManager.SisterProgression.Level);
            Assert.AreEqual(2, GameManager.SisterProgression.PendingLevel);
            yield return null;
            Label notice = Root<ExpeditionHud3D>().Q<Label>("hud-blessing-shard");
            Assert.NotNull(notice, "初回撃破時に欠片を自動回収して通知する");
            Assert.AreEqual("加護の欠片 ×1　計1個", notice.text);
            Assert.AreEqual(DisplayStyle.Flex, notice.style.display.value);
            Assert.AreEqual(1, GameManager.Instance.RecentShardDrops.Count);
            Label drop = Root<ExpeditionHud3D>().Q<Label>("hud-shard-drop-0");
            Assert.AreEqual(DisplayStyle.Flex, drop.style.display.value);
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.AreEqual(16, squad.MaxCost);
            Assert.IsFalse(GameManager.SisterProgression.CanPray);
            ExpeditionFastTravelPoint3D altar = All<ExpeditionFastTravelPoint3D>(scene).Single();
            PlaceAt(altar.transform.position.z, altar.transform.position.x + 0.8f);
            ExpeditionFastTravel3D travel = _knight.GetComponent<ExpeditionFastTravel3D>();
            Assert.IsTrue(travel.TryOpen(altar));
            Button pray = All<UIDocument>(_entrance).Select(doc => doc.rootVisualElement?.Q<Button>("altar-forgiveness"))
                .Single(button => button != null);
            Assert.That(pray.text, Does.Contain("許しを得る → Lv.2"));
            using (NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled())
            {
                submit.target = pray;
                pray.SendEvent(submit);
            }
            Assert.AreEqual(2, GameManager.SisterProgression.Level);
            Assert.AreEqual(1, GameManager.SisterProgression.ShardCount);
            Assert.IsTrue(GameManager.SisterProgression.CanPray);
            Assert.AreEqual(20, squad.MaxCost);
            travel.Close();
            GameManager.Saves.SetActiveSlot(GameManager.Saves.ActiveSlotIndex == 0 ? 1 : 0);
            yield return null;
            Assert.AreEqual(DisplayStyle.None, notice.style.display.value);
            Assert.AreEqual(DisplayStyle.None, drop.style.display.value);
        }

        [UnityTest]
        public IEnumerator FirstReach_CaptainDefeated_WalksToSecondReachAndBackThroughOpenSeal()
        {
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            yield return LoadReach(1);
            Scene first = SceneManager.GetSceneByPath(Reach(1));
            OrdinaryEnemySpawner3D enemies = All<OrdinaryEnemySpawner3D>(first).Single();
            Assert.IsTrue(IsClosed(first, "Warden seal"));
            PlaceAt(396f);
            yield return new WaitUntil(() => enemies.TryGetActiveActor("captain", out _),
                System.TimeSpan.FromSeconds(5), () => Assert.Fail("出口の守衛が出現しませんでした。"));
            Assert.IsTrue(enemies.TryGetActiveActor("captain", out CharacterActor3D captain));
            Defeat(captain);
            yield return null;
            Assert.AreEqual(0, GameManager.SisterProgression.DefeatCount);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(Reach(1), "expedition.enemy.defeated.captain"));
            Assert.IsFalse(IsClosed(first, "Warden seal"));

            PlaceAt(417f);
            yield return WalkTo(k_Length + 24f, Reach(2));
            yield return WaitForRelease(1);
            yield return WalkTo(k_Length - 24f, Reach(1));
            yield return WaitForRelease(2);
            Assert.IsFalse(IsClosed(SceneManager.GetSceneByPath(Reach(1)), "Warden seal"));
        }

        [UnityTest]
        public IEnumerator SecondReach_TwoInteractions_OpenRelayGateAndKeepItOpenOnReentry()
        {
            yield return LoadReach(2);
            Scene second = SceneManager.GetSceneByPath(Reach(2));
            Assert.IsTrue(IsClosed(second, "Relay gate"));
            Lever3D[] levers = All<Lever3D>(second)
                .Where(l => l.name == "Handle").OrderBy(lever => lever.transform.position.z).ToArray();
            Assert.AreEqual(2, levers.Length);
            Pull(levers[0]);
            yield return null;
            Assert.IsTrue(IsClosed(second, "Relay gate"));
            Pull(levers[1]);
            yield return null;
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag("long-expedition.02.first"));
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag("long-expedition.02.second"));
            Assert.IsFalse(IsClosed(second, "Relay gate"));

            PlaceAt(-12f);
            Assert.IsTrue(_streaming.RequestAreaLoad(_streaming.Orchestrator.PersistentScene));
            yield return UnloadReach(2);
            yield return LoadReach(2);
            Assert.IsFalse(IsClosed(SceneManager.GetSceneByPath(Reach(2)), "Relay gate"));
        }

        [UnityTest]
        public IEnumerator AuthoredMockMerchant_LongExpeditionUsesFirstWardenForHeavyCrossbow()
        {
            Assert.AreEqual(1, GameManager.Inventory.GetCount(4202, ItemCategory.Weapon));
            Assert.AreEqual(0, GameManager.Inventory.GetCount(4203, ItemCategory.Weapon));
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            try
            {
                _knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Gamepad", pad);
                ExpeditionShop3D merchant = All<ExpeditionShop3D>(_entrance).Single();
                PlaceAt(merchant.transform.position.z - 0.65f, merchant.transform.position.x);
                Assert.IsTrue(merchant.GetComponent<NpcInteraction3D>().TryInteract(_knight));
                VisualElement panel = Root<ExpeditionShopPanel3D>().Q("expedition-shop");
                Button buy = panel.Q<Button>("shop-buy-1");
                Assert.AreEqual(DisplayStyle.None, buy.style.display.value);
                GameManager.Flags.SetLocalFlag(Reach(4), "long-expedition.boss.defeated", true);
                GameManager.Currency.Add(35);
                yield return null;
                Assert.AreEqual(DisplayStyle.Flex, buy.style.display.value);
                int funds = GameManager.Currency.Balance;
                for (int count = 0; count < 2; count++)
                {
                    using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
                    submit.target = buy;
                    buy.SendEvent(submit);
                    Assert.AreEqual(1, GameManager.Inventory.GetCount(4203, ItemCategory.Weapon));
                    Assert.AreEqual(funds - 35, GameManager.Currency.Balance);
                }
            }
            finally { InputSystem.RemoveDevice(pad); }
        }

        [UnityTest]
        public IEnumerator FinalReach_DefeatingBossAndRingingBell_CompletesExpedition()
        {
            const string flag = "long-expedition.boss.defeated";
            yield return LoadReach(k_Count);
            Scene last = SceneManager.GetSceneByPath(Reach(k_Count));
            BossEncounter3D encounter = All<BossEncounter3D>(last).Single();
            Assert.IsFalse(encounter.IsRunning);
            Assert.IsTrue(IsClosed(last, "Warden seal"));
            Lever3D[] levers = All<Lever3D>(last).OrderBy(lever => lever.transform.position.z).ToArray();
            Assert.AreEqual(3, levers.Length);
            Pull(levers[0]);
            Pull(levers[1]);
            yield return null;
            Assert.IsFalse(IsClosed(last, "Relay gate"));
            PlaceAt((k_Count - 1) * k_Length + 390f);
            for (int i = 0; i < 120 && !encounter.IsRunning; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(encounter.IsRunning);
            Assert.AreSame(_knight, encounter.ActiveKnight);
            Assert.IsTrue(EncounterSession3D.TryGetStreamedBoss(_knight, out BossEncounter3D boss, out Collider floor));
            Assert.AreSame(encounter, boss);
            Assert.AreSame(_knight.Motor.Ground.Surface, floor);
            Defeat(encounter.ActiveBoss);
            yield return null;
            Assert.AreEqual(ChallengeState.Completed, encounter.Result.state);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(Reach(k_Count), flag));
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(Reach(4), flag));
            Assert.IsFalse(IsClosed(last, "Warden seal"));
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag("long-expedition.complete"));
            Pull(levers[2]);
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag("long-expedition.complete"));
            yield return All<ExpeditionAutosave3D>(_entrance).Single().WaitForPendingSave();
            SaveSlotData slot = new SaveDataStore(_saveDirectory).ReadFromDisk(GameManager.Saves.ActiveSlotIndex);
            var saved = new FlagManager();
            ((ISaveable)saved).Deserialize(slot.entries[saved.SaveId]);
            Assert.IsTrue(saved.GetGlobalFlag("long-expedition.complete"));
            Assert.IsTrue(saved.GetLocalFlag(Reach(k_Count), flag));
            Assert.IsTrue(GameManager.NextPlaythrough.CanBeginNext);
            SaveManager saves = GameManager.Saves;
            Assert.IsTrue(GameManager.NextPlaythrough.TryBeginNextPlaythrough(saves.ActiveSlotIndex,
                saves.LoadRevision, 1, k_Entrance, CompletionPoint.Store));
            Assert.AreEqual(2, GameManager.Playthrough.CycleNumber);
            Assert.IsFalse(GameManager.NextPlaythrough.CanBeginNext);
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(k_CompletionFlag));
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(Reach(k_Count), flag));
        }

        private void PlaceAt(float z, float x = 0f)
            => ExpeditionSavePoint3D.PlaceKnight(_knight, new Vector3(x, 0.04f, z), Quaternion.identity);

        private void Pull(Lever3D lever)
        {
            Vector3 position = lever.transform.position;
            PlaceAt(position.z - 0.75f, position.x);
            Assert.IsTrue(lever.GetComponent<NpcInteraction3D>().TryInteract(_knight), lever.name);
        }

        private static bool IsClosed(Scene scene, string name)
        {
            Transform gate = All<Transform>(scene).Single(item => item.name.EndsWith(name, System.StringComparison.Ordinal));
            Collider barrier = gate.GetComponentInChildren<Collider>(true);
            return barrier.gameObject.activeInHierarchy && barrier.enabled;
        }

        private void Defeat(CharacterActor3D enemy)
        {
            AttackMotionData motion = new() { motionValue = 1000f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(_knight.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext attack));
            DamageData hit = CombatDataHelper.BuildDamageData(_knight.ObjectHash, enemy.ObjectHash, motion, attack.AttackStats);
            attack.ApplyTo(ref hit, enemy.Actor);
            Assert.IsTrue(enemy.Damageable.ReceiveDamage3D(hit, _knight.transform.position).isKill);
        }

        private IEnumerator WalkTo(float destination, string path)
        {
            float direction = Mathf.Sign(destination - _knight.Motor.FeetPosition.z);
            for (int i = 0; i < 900 && direction * (destination - _knight.Motor.FeetPosition.z) > 0f; i++)
            {
                _knight.Motor.Simulate(direction * Vector3.forward, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
                Assert.Greater(_knight.Motor.FeetPosition.y, -0.1f);
            }
            Assert.That(_knight.Motor.FeetPosition.z, Is.EqualTo(destination).Within(0.2f), path);
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.AreEqual(path, _knight.Motor.Ground.Surface.gameObject.scene.path);
            Assert.AreEqual(path, GameManager.Flags.CurrentMapId);
        }

        private IEnumerator LoadReach(int number)
        {
            string path = Reach(number);
            Assert.IsTrue(_streaming.RequestAreaLoad(path), path);
            yield return new WaitUntil(() => _streaming.Orchestrator.IsAvailableArea(path),
                System.TimeSpan.FromSeconds(10), () => Assert.Fail($"区画の読み込みが完了しませんでした。{path}"));
            Assert.AreEqual(path, _streaming.Orchestrator.ActiveScene);
            Assert.AreEqual(path, GameManager.Flags.CurrentMapId);
            Scene scene = SceneManager.GetSceneByPath(path);
            Assert.IsTrue(scene.isLoaded, path);
            Assert.IsTrue(_assets.TryGetStageMaterial($"reach-{number:00}", out Material material), path);
            ExpeditionStageFloor3D floor = All<ExpeditionStageFloor3D>(scene).First();
            Assert.AreSame(material, floor.GetComponent<MeshRenderer>().sharedMaterial, path);
        }

        private IEnumerator UnloadReach(int number)
        {
            string path = Reach(number);
            Assert.IsTrue(_streaming.RequestAreaUnload(path), path);
            Assert.IsFalse(_streaming.Orchestrator.IsAvailableArea(path), path);
            yield return WaitForRelease(number);
        }

        private IEnumerator WaitForRelease(int number)
        {
            string path = Reach(number);
            yield return new WaitUntil(() => !_streaming.Orchestrator.IsLoaded(path),
                System.TimeSpan.FromSeconds(10), () => Assert.Fail($"区画の解放が完了しませんでした。{path}"));
            Assert.IsFalse(SceneManager.GetSceneByPath(path).isLoaded, path);
            Assert.IsFalse(_assets.TryGetStageMaterial($"reach-{number:00}", out _), path);
        }
    }
}
#endif
