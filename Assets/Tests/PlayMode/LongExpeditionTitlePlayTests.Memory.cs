#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        private const string k_MemoryReason = "野営地の常駐メモリの任意計測。CAVE_MEMORY_SECONDS を指定し、CampMemory_ で絞り込む。";
        private const string k_CampSavePoint = "[PLACEHOLDER] Expedition save point";
        private const string k_CampKnight = "[PLACEHOLDER] Knight";
        private enum CampAction { Idle, Revisit, Retry, WorldMap }

        [UnityTest, Explicit(k_MemoryReason), Timeout(900000)]
        public IEnumerator CampMemory_Idle_RecordsBaselineDrift() => MeasureCamp(CampAction.Idle);

        [UnityTest, Explicit(k_MemoryReason), Timeout(900000)]
        public IEnumerator CampMemory_Revisit_RecordsAfterReturn() => MeasureCamp(CampAction.Revisit);

        [UnityTest, Explicit(k_MemoryReason), Timeout(900000)]
        public IEnumerator CampMemory_Retry_RecordsAfterDefeat() => MeasureCamp(CampAction.Retry);

        [UnityTest, Explicit(k_MemoryReason), Timeout(900000)]
        public IEnumerator CampMemory_WorldMap_RecordsAfterClose() => MeasureCamp(CampAction.WorldMap);

        private IEnumerator MeasureCamp(CampAction action)
        {
            string setting = Environment.GetEnvironmentVariable("CAVE_MEMORY_SECONDS");
            if (string.IsNullOrEmpty(setting)) { Assert.Ignore("計測する場合は CAVE_MEMORY_SECONDS=30 を指定してください。"); }
            Assert.IsTrue(int.TryParse(setting, out int seconds), "CAVE_MEMORY_SECONDS は1～30の整数で指定します。");
            Assert.That(seconds, Is.InRange(1, 30));
            using var routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            var report = new StringBuilder(2048);
            var samples = new CampSamples();
            SceneManager.sceneLoaded += TrackTitle;
            try
            {
                yield return LaunchJourney();
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
                report.AppendLine($"[CampMemory] {action} seconds={seconds} unity={Application.unityVersion} "
                    + $"graphics={SystemInfo.graphicsDeviceName} screen={Screen.width}x{Screen.height}");
                report.AppendLine("pass,rssMiB,deltaMiB,allocatedMiB,reservedMiB,monoUsedMiB,monoHeapMiB,driverMiB,"
                    + "scenes,actors,bundles,stageHandles,cachedOps,cachedRefs,visorCount,dbCount,initialId,masterId,oldInitial,oldMaster");
                CampView baseline = default;
                (EntityId initial, EntityId master) previous = default;
                bool stale = false;
                int initialVisors = 0;
                for (int pass = 0; pass <= 5; pass++)
                {
                    if (pass > 0)
                    {
                        if (action == CampAction.WorldMap) { yield return ToggleCampMap(keyboard); }
                        if (action == CampAction.Revisit || action == CampAction.Retry)
                        {
                            yield return VisitAndReturn(action == CampAction.Retry);
                        }
                    }

                    Scene camp = SceneManager.GetActiveScene();
                    Assert.AreEqual(k_Journey, camp.path);
                    CharacterActor3D knight = Find<CharacterActor3D>(camp, k_CampKnight);
                    knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                    Transform anchor = Find<ExpeditionFastTravelPoint3D>(camp, k_CampSavePoint).ArrivalAnchor;
                    ExpeditionSavePoint3D.PlaceKnight(knight, anchor.position, anchor.rotation);
                    yield return Find<ExpeditionAutosave3D>(camp, k_CampSavePoint).WaitForPendingSave();
                    yield return samples.Measure(seconds);
                    var current = new CampView(Find<Camera>(camp, "Main Camera"));
                    if (pass == 0) { baseline = current; }
                    else { baseline.Check(current); }
                    Assert.AreEqual(k_Journey, GameManager.Flags.CurrentMapId);
                    Assert.IsTrue(knight.IsAlive);
                    Assert.AreEqual("Player", knight.GetComponent<PlayerInput>().currentActionMap.name);
                    Assert.IsFalse(SceneManager.GetSceneByPath(k_FirstReach).isLoaded);
                    Assert.IsFalse(GameManager.LevelStreaming.GetComponent<AddressableInitializer>().TryGetStageMaterial("reach-01", out _));
                    samples.Append(report, pass);
                    (EntityId initial, EntityId master) currentIds = DialogueIds(camp);
                    EntityId[] databases = Resources.FindObjectsOfTypeAll<ScriptableObject>()
                        .Where(db => db.GetType().Name == "DialogueDatabase").Select(db => db.GetEntityId()).ToArray();
                    int visors = Resources.FindObjectsOfTypeAll<Material>().Count(m => m.name == "Knight visor");
                    bool oldInitial = databases.Contains(previous.initial);
                    bool oldMaster = databases.Contains(previous.master);
                    report.AppendLine($",{visors},{databases.Length},{currentIds.initial},{currentIds.master},{oldInitial},{oldMaster}");
                    if (pass == 0) { initialVisors = visors; }
                    else { Assert.LessOrEqual(visors, initialVisors, "非表示のバイザーのマテリアルが増えています。"); }
                    if (pass > 0 && action == CampAction.Retry) { stale |= oldInitial || oldMaster; }
                    if (pass > 0 && action == CampAction.Revisit) { Assert.AreEqual(previous, currentIds); }
                    previous = currentIds;
                }
                Assert.IsFalse(stale, "再挑戦前の会話データベースが残っています。");
            }
            finally
            {
                SceneManager.sceneLoaded -= TrackTitle;
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keyboard);
                Debug.Log(report.ToString());
            }

            void TrackTitle(Scene scene, LoadSceneMode mode)
            {
                if (ExpeditionSceneLoading.CanonicalPath(scene.path) == k_JourneyTitle) { _title = scene; }
            }
        }

        // テストアセンブリから直接参照できない Dialogue System の実行時コピーだけを識別する。
        private static (EntityId initial, EntityId master) DialogueIds(Scene camp)
        {
            MonoBehaviour controller = camp.GetRootGameObjects().Single(root => root.name == "Dialogue Manager")
                .GetComponents<MonoBehaviour>().Single(c => c.GetType().Name == "DialogueSystemController");
            Type type = controller.GetType();
            ScriptableObject initial = (ScriptableObject)type.GetField("initialDatabase").GetValue(controller);
            ScriptableObject master = (ScriptableObject)type.GetProperty("masterDatabase").GetValue(controller);
            Assert.IsTrue(initial != null && master != null && initial != master);
            Assert.IsFalse(UnityEditor.EditorUtility.IsPersistent(initial));
            Assert.IsFalse(UnityEditor.EditorUtility.IsPersistent(master));
            return (initial.GetEntityId(), master.GetEntityId());
        }

        // 計測間に古いシーンやコンポーネントを保持しない。
        private readonly struct CampView
        {
            private readonly (int, int, int, int) _loadout;
            private readonly (int, int, float) _lens;
            private readonly Quaternion _rotation;
            private readonly Vector3 _position;

            public CampView(Camera camera)
            {
                var gear = GameManager.CombatLoadout;
                _loadout = (gear.WeaponId, gear.ShieldId, gear.CoreId, gear.CooperationId);
                _lens = (Screen.width, Screen.height, camera.fieldOfView);
                _rotation = camera.transform.rotation;
                _position = camera.transform.position;
            }

            public void Check(CampView current)
            {
                Assert.AreEqual(_loadout, current._loadout);
                Assert.AreEqual(_lens, current._lens);
                Assert.That(Quaternion.Angle(_rotation, current._rotation), Is.LessThan(.2f));
                Assert.That(Vector3.Distance(_position, current._position), Is.LessThan(.1f));
            }
        }

        private IEnumerator VisitAndReturn(bool retry)
        {
            Scene camp = SceneManager.GetActiveScene();
            Assert.IsTrue(GameManager.LevelStreaming.RequestAreaLoad(k_FirstReach));
            yield return WaitFor(() => GameManager.LevelStreaming.Orchestrator.IsAvailableArea(k_FirstReach), "第一区画の開通", 30f);
            yield return Find<ExpeditionAutosave3D>(camp, k_CampSavePoint).WaitForPendingSave();
            Assert.IsTrue(File.Exists(SlotFile(0)));
            Scene reach = SceneManager.GetSceneByPath(k_FirstReach);
            var knight = Find<CharacterActor3D>(camp, k_CampKnight);
            if (retry)
            {
                OrdinaryEnemySpawner3D enemies = reach.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<OrdinaryEnemySpawner3D>()).Single();
                ExpeditionSavePoint3D.PlaceKnight(knight, new Vector3(0f, .04f, 396f), Quaternion.identity);
                yield return WaitFor(() => enemies.TryGetActiveActor("captain", out _), "第一区画の隊長の出現");
                Assert.IsTrue(enemies.TryGetActiveActor("captain", out CharacterActor3D captain));
                DefeatKnight(camp, captain);
                Button button = Find<UIDocument>(camp, "Expedition next playthrough")
                    .rootVisualElement.Q<Button>("expedition-defeat-retry");
                yield return WaitFor(() => button.focusController?.focusedElement == button, "再挑戦の初期選択");
                ConfigPanelTestInput.Submit(button);
                yield return WaitFor(() => !camp.isLoaded && !_title.isLoaded && SceneManager.GetActiveScene().path == k_Journey,
                    "敗北後の再挑戦", 30f);
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            }
            else
            {
                ExpeditionFastTravelPoint3D point = reach.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ExpeditionFastTravelPoint3D>()).Single();
                // 到着先は転移碑から離れているため、調べられる範囲まで移す。
                Vector3 stone = point.transform.position;
                ExpeditionSavePoint3D.PlaceKnight(knight, new Vector3(stone.x + 0.8f, 0.04f, stone.z), Quaternion.identity);
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(k_FirstReach, GameManager.Flags.CurrentMapId);
                var travel = knight.GetComponent<ExpeditionFastTravel3D>();
                Assert.IsTrue(travel.TryOpen(point));
                Assert.IsTrue(travel.TryTravel(k_Point));
                yield return WaitFor(() => !travel.IsTraveling && !travel.IsOpen
                    && !GameManager.LevelStreaming.Orchestrator.IsLoaded(k_FirstReach), "野営地への転移と区画の解放", 30f);
            }
            Assert.IsFalse(reach.isLoaded);
        }

        private IEnumerator ToggleCampMap(Keyboard keyboard)
        {
            var root = Find<UIDocument>(SceneManager.GetActiveScene(), "Expedition fast travel panel").rootVisualElement;
            yield return Tap(Key.M);
            yield return WaitFor(() => root.Q("map-floor-0")?.worldBound.width > 0f, "全体マップの描画");
            Assert.IsNotNull(root.Q("map-area-24"));
            yield return Tap(Key.Escape);
            yield return WaitFor(() => root.Q("map-floor-0") == null, "全体マップを閉じる");

            IEnumerator Tap(Key key)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
            }
        }

        private sealed class CampSamples
        {
            private const int k_Samples = 31;
            private readonly long[] _rss = new long[k_Samples], _allocated = new long[k_Samples], _reserved = new long[k_Samples],
                _used = new long[k_Samples], _heap = new long[k_Samples], _graphics = new long[k_Samples];
            private long _previous;

            public IEnumerator Measure(int seconds)
            {
#if UNITY_EDITOR_LINUX
                using var statm = File.OpenText("/proc/self/statm");
#else
                using var process = System.Diagnostics.Process.GetCurrentProcess();
#endif
                double start = Time.realtimeSinceStartupAsDouble + seconds;
                for (int i = 0; i < k_Samples; i++)
                {
                    double at = start + (double)i * seconds / (k_Samples - 1);
                    while (Time.realtimeSinceStartupAsDouble < at) { yield return null; }
                    _allocated[i] = Profiler.GetTotalAllocatedMemoryLong();
                    _reserved[i] = Profiler.GetTotalReservedMemoryLong();
                    _used[i] = Profiler.GetMonoUsedSizeLong();
                    _heap[i] = Profiler.GetMonoHeapSizeLong();
                    _graphics[i] = Profiler.GetAllocatedMemoryForGraphicsDriver();
#if UNITY_EDITOR_LINUX
                    statm.BaseStream.Seek(0, SeekOrigin.Begin);
                    statm.DiscardBufferedData();
                    _rss[i] = long.Parse(statm.ReadLine().Split(' ')[1]) * Environment.SystemPageSize;
#else
                    process.Refresh();
                    _rss[i] = process.WorkingSet64;
#endif
                }
            }

            public void Append(StringBuilder report, int pass)
            {
                long rss = Median(_rss);
                Assert.That(rss, Is.Positive);
                long allocated = Median(_allocated);
                Assert.That(allocated, Is.Positive);
                // Addressables の内部統計を読み取るだけにして、計測自身による取得・解放を避ける。
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var manager = Addressables.ResourceManager;
                var cache = (IDictionary)manager.GetType().GetField("m_AssetOperationCache", flags)?.GetValue(manager);
                Assert.IsNotNull(cache, "Addressables のキャッシュ統計を確認してください。");
                var count = cache.GetType().GetGenericArguments()[1].GetProperty("ReferenceCount");
                Assert.IsNotNull(count, "Addressables の参照数を確認してください。");
                int references = cache.Values.Cast<object>().Sum(op => (int)count.GetValue(op));
                var handles = (IDictionary)typeof(LevelStreamingController).GetField("_stageSceneHandles", flags)
                    ?.GetValue(GameManager.LevelStreaming);
                Assert.IsNotNull(handles, "区画のシーンハンドルを確認してください。");
                report.Append(FormattableString.Invariant($"{pass},{MiB(rss):F2},{MiB(pass == 0 ? 0 : rss - _previous):F2},"));
                report.Append(FormattableString.Invariant($"{MiB(allocated):F2},{MiB(Median(_reserved)):F2},"));
                report.Append(FormattableString.Invariant($"{MiB(Median(_used)):F2},{MiB(Median(_heap)):F2},{MiB(Median(_graphics)):F2},"));
                report.Append($"{SceneManager.loadedSceneCount},{GameManager.Data.Count},{AssetBundle.GetAllLoadedAssetBundles().Count()},");
                report.Append($"{handles.Count},{cache.Count},{references}");
                _previous = rss;
            }

            private static double MiB(long bytes) => bytes / 1048576d;

            private static long Median(long[] values)
            {
                Array.Sort(values);
                return values[values.Length / 2];
            }
        }
    }
}
#endif
