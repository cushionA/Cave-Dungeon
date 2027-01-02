#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>Editor の試遊用。通常の遠征を読み込み、今回の Play 専用の保存先を接続する。</summary>
    [DisallowMultipleComponent]
    public sealed partial class ExpeditionDebug3D : MonoBehaviour
    {
        public enum Zone { Camp, Passage, DeepMine, Grotto, Bridge, Boss }

        [Serializable]
        public struct Station
        {
            public string id;
            public string label;
            public string hint;
            public Zone zone;
            public Vector3 feet;

            public string AreaPath => zone switch
            {
                Zone.Passage => "Assets/Scenes/StreamingAreaA3DTestScene.unity",
                Zone.DeepMine => "Assets/Scenes/StreamingAreaB3DTestScene.unity",
                Zone.Grotto => "Assets/Scenes/ExpeditionEchoGrotto3D.unity",
                _ => null
            };
        }

        private const string k_World = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private const float k_LoadTimeout = 15f;
        [SerializeField] private Station[] stations = Array.Empty<Station>();
        [SerializeField] private LayerMask groundLayers;
        [SerializeField] private Elevator3D elevatorPrefab;
        [SerializeField] private Vector3 elevatorPosition;

        private Elevator3D[] _elevators = Array.Empty<Elevator3D>();
        private readonly Collider[] _overlaps = new Collider[16];
        private readonly List<ExpeditionSummonDeployment3D.DeployedSummon> _summons = new();
        private DockMechanismSample3D _dock;
        private Scene _world;
        private CharacterActor3D _knight;
        private CharacterActor3D _sister;
        private ExpeditionSummonDeployment3D _deployment;
        private ExpeditionSavePoint3D _camp;
        private PlayerProgression3D _growth;
        private PlayerItemUse3D _items;
        private Transform _troops;
        private PlayerInput _input;
        private BossEncounter3D _boss;
        private EncounterGoal3D _bridge;
        private ExpeditionReinforcementDrill3D _drill;
        private ExpeditionNextPlaythroughPanel _cycle;
        private bool _starting;
        private bool _returning;
        private LevelStreamingOrchestrator.AreaPreload _preload;

        [AutoStaticsCleanup]
        public static ExpeditionDebug3D Instance { get; private set; }

        public IReadOnlyList<Station> Stations => stations;
        public bool IsMoving { get; private set; }
        public string LastLanding { get; private set; }
        public string Status { get; private set; } = "遠征を準備中…";
        internal SaveDataStore Store { get; private set; }

        private bool InField => _world.isLoaded && SceneManager.GetActiveScene() == _world
            && _knight != null && _knight.IsAlive && _knight.Body.enabled && _knight.Motor.isActiveAndEnabled
            && _input != null && _input.inputIsActive && _input.currentActionMap is { name: "Player", enabled: true }
            && !ConversationState.IsActive && Time.timeScale > 0f && GameManager.Saves?.IsApplyingLoad == false;

        public bool IsReady => isActiveAndEnabled && !IsMoving && !_returning && InField
            && GameManager.LevelStreaming?.Orchestrator is { HasPendingAreaActivation: false } areas
            && areas.State != StreamingState.Unloading;

        private void Start()
        {
            if (Instance != null || GameManager.Instance != null || SceneManager.GetSceneByPath(k_World).isLoaded)
            {
                Debug.LogError("遠征デバッグは単独で開いて Play してください。", this);
                enabled = false;
                return;
            }

            // 次周の Single ロードでも、保存地点の Start より前に同じ保存先を渡す。
            Instance = this;
            Array.Resize(ref stations, stations.Length + 1);
            stations[^1] = new Station
            {
                id = "dock", label = "船着場", feet = new Vector3(130f, 5f, -80f),
                hint = "正面の桟橋は射線に注意。西の渡り板か、東の水門も調べよう。"
            };
            DontDestroyOnLoad(gameObject);
            Store = NewStore();
            SceneManager.sceneLoaded += OnSceneLoaded;
            _starting = true;
            EditorSceneManager.LoadSceneAsyncInPlayMode(k_World, new LoadSceneParameters(LoadSceneMode.Additive));
        }

        private static SaveDataStore NewStore() => new SaveDataStore(Path.GetFullPath(
            Path.Combine("Temp", "ExpeditionDebug3D", Guid.NewGuid().ToString("N"))));

        private void OnDestroy()
        {
            if (Instance == this) { Instance = null; }
            SceneManager.sceneLoaded -= OnSceneLoaded;
            _preload?.Discard();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            string path = ExpeditionSceneLoading.CanonicalPath(scene.path);
            if (path == ExpeditionSceneLoading.TitlePath && _returning)
            {
                _returning = false;
                ExpeditionTitle3D title = FindIn<ExpeditionTitle3D>(scene);
                SaveDataStore next = NewStore();
                if (title != null && title.TryAcceptRetry(null, next, GameManager.Instance, () => _world.isLoaded))
                {
                    Store = next;
                }
                else
                {
                    SceneManager.UnloadSceneAsync(scene);
                    Status = "区画の切替が終わってから、もう一度お試しください。";
                }
                return;
            }
            if (path != k_World || GameManager.Instance == null || GameManager.Instance.OriginScene != scene) { return; }

            _world = scene;
            Elevator3D lift = Instantiate(elevatorPrefab, elevatorPosition, Quaternion.identity,
                new InstantiateParameters { scene = scene });
            _elevators = lift.GetComponentsInChildren<Elevator3D>(true);
            LastLanding = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (ExpeditionSavePoint3D point in root.GetComponentsInChildren<ExpeditionSavePoint3D>(true))
                {
                    point.UseSaveStore(Store);
                    _camp = point;
                }
                foreach (ExpeditionNextPlaythroughPanel panel in root.GetComponentsInChildren<ExpeditionNextPlaythroughPanel>(true))
                {
                    panel.UseSaveStore(Store);
                    _cycle = panel;
                }
            }
            if (_starting)
            {
                _starting = false;
                SceneManager.SetActiveScene(scene);
            }

            _input = FindIn<PlayerCharacterInput3D>(scene).GetComponent<PlayerInput>();
            _knight = _input.GetComponent<CharacterActor3D>();
            _growth = _knight.GetComponent<PlayerProgression3D>();
            _items = _knight.GetComponent<PlayerItemUse3D>();
            _troops = FindIn<Transform>(scene, "3D combatants");
            _deployment = FindIn<ExpeditionSummonDeployment3D>(scene);
            _sister = _deployment.GetComponent<CharacterActor3D>();
            _boss = FindIn<BossEncounter3D>(scene);
            _bridge = FindIn<EncounterGoal3D>(scene, "East bridge battle");
            _drill = FindIn<ExpeditionReinforcementDrill3D>(scene);
            Status = "E 長押しで調べる　Tab 長押しで準備　M で地図";
        }

        private static T FindIn<T>(Scene scene, string objectName = null) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (T component in root.GetComponentsInChildren<T>(true))
                {
                    if (objectName == null || component.name == objectName) { return component; }
                }
            }
            return null;
        }

        private bool TryJump(string id)
        {
            foreach (Station station in stations)
            {
                if (station.id != id) { continue; }
                if (id == "dock" && _dock == null) { BuildDock(station.feet); }
                if (id == "dock") { _dock.gameObject.SetActive(true); }
                StartCoroutine(Jump(station));
                return true;
            }
            return false;
        }

        [MenuItem("Cave-Dungeon/遠征デバッグ/船着場へ")]
        private static void VisitDock()
        {
            if (Instance != null) { Instance.TryRun("dock"); }
        }

        [MenuItem("Cave-Dungeon/遠征デバッグ/船着場へ", true)]
        private static bool CanVisitDock() => Instance != null && Instance.IsReady;

        private void BuildDock(Vector3 origin)
        {
            GameObject dock = new("Dock rehearsal");
            dock.SetActive(false);
            dock.transform.position = origin;
            _dock = dock.AddComponent<DockMechanismSample3D>();
            AudioClip cue = null;
            foreach (GameObject root in _world.GetRootGameObjects())
            {
                foreach (EncounterCues3D cues in root.GetComponentsInChildren<EncounterCues3D>(true))
                {
                    using SerializedObject settings = new(cues);
                    SerializedProperty item = settings.GetIterator();
                    while (item.Next(true))
                    {
                        if (item.name == "sound" && item.objectReferenceValue is AudioClip clip) { cue = clip; break; }
                    }
                    if (cue != null) { break; }
                }
                if (cue != null) { break; }
            }
            _dock.Build(FindIn<CharacterActor3D>(_world, "Enemy marksman 1"), cue);
        }

        private IEnumerator Jump(Station station)
        {
            IsMoving = true;
            LastLanding = null;
            Status = station.label + " へ移動中…";
            LevelStreamingOrchestrator areas = GameManager.LevelStreaming.Orchestrator;
            ActorRef owner = _knight.Actor;
            ulong revision = GameManager.Saves.LoadRevision;
            string path = station.AreaPath;
            string destination = path ?? areas.PersistentScene;
            string departure = areas.ActiveScene;
            bool Current(string area) => InField && _knight.Actor == owner && GameManager.Saves.LoadRevision == revision
                && GameManager.LevelStreaming?.Orchestrator == areas && areas.ActiveScene == area
                && !areas.HasPendingAreaActivation;

            try
            {
                yield return null;
                if (path != null && Current(departure))
                {
                    _preload = areas.RequestAreaPreload(path, allowNewLoad: !areas.IsLoaded(path));
                    float deadline = Time.realtimeSinceStartup + k_LoadTimeout;
                    while (Current(departure) && areas.IsAreaLoadPending(path) && Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                    }
                }
                if (!Current(departure))
                {
                    Status = "遠征の状態が変わったため移動を中断しました。";
                    yield break;
                }
                Scene floor = path == null ? _world : GameManager.LevelStreaming.GetLoadedAreaByPath(_world, path);
                if (!floor.isLoaded || !TryPose(_knight, floor, station.feet, out Pose arrival))
                {
                    Status = "移動中断。区画の状態と着地点の空きを確認してください。";
                    yield break;
                }

                Pose origin = new Pose(_knight.transform.position, _knight.transform.rotation);
                ExpeditionSavePoint3D.PlaceKnight(_knight, arrival.position, arrival.rotation);
                if (!areas.TryActivateLoadedArea(destination))
                {
                    ExpeditionSavePoint3D.PlaceKnight(_knight, origin.position, origin.rotation);
                    Status = "区画を切り替えられませんでした。";
                    yield break;
                }
                _preload = null;
                if (_drill.IsTraining) { _drill.Withdraw(); }
                if (_boss.IsRunning && station.zone != Zone.Boss) { _boss.WithdrawToStart(); }
                if (_bridge.IsRunning && station.zone != Zone.Bridge) { _bridge.WithdrawToStart(); }
                GatherParty(floor, station.feet);
                if (station.zone == Zone.Boss && !_boss.IsRunning) { _boss.BeginEncounter(); }
                if (station.zone == Zone.Bridge && !_bridge.IsRunning && _bridge.Result.state != ChallengeState.Completed)
                {
                    _bridge.TryStartEncounter();
                }
                if (departure != destination && departure != areas.PersistentScene) { areas.RequestAreaUnload(departure); }
                // PlaceKnight は接地情報もリセットする。次の操作を受ける前に移動先の床を確認する。
                float landingDeadline = Time.realtimeSinceStartup + 2f;
                while (Current(destination) && !_knight.Motor.IsGrounded && Time.realtimeSinceStartup < landingDeadline)
                {
                    yield return null;
                }
                if (!Current(destination) || !_knight.Motor.IsGrounded || _knight.Motor.Ground.Surface.gameObject.scene != floor)
                {
                    Status = "移動先の接地を確認できませんでした。";
                    yield break;
                }
                if (station.id != "dock" && _dock != null) { _dock.gameObject.SetActive(false); }
                LastLanding = station.id;
                Status = station.hint;
            }
            finally
            {
                _preload?.Discard();
                _preload = null;
                IsMoving = false;
            }
        }

        private bool TryPose(CharacterActor3D actor, Scene floor, Vector3 feet, out Pose pose)
        {
            pose = default;
            const float search = .35f;
            Physics.SyncTransforms();
            return floor.GetPhysicsScene().Raycast(feet + Vector3.up * search, Vector3.down, out RaycastHit support,
                search * 2f, groundLayers, QueryTriggerInteraction.Ignore) && support.collider.gameObject.scene == floor
                && CharacterStandingPose3D.TryPlace(actor, support, Quaternion.identity, Physics.DefaultRaycastLayers, _overlaps, out pose);
        }

        private void GatherParty(Scene floor, Vector3 feet)
        {
            Gather(_sister);
            _deployment.CopyActiveSummons(_summons);
            foreach (ExpeditionSummonDeployment3D.DeployedSummon summon in _summons)
            {
                if (MultiLockTargeting3D.TryGetActor(summon.Actor, out CharacterActor3D unit)) { Gather(unit); }
            }

            void Gather(CharacterActor3D unit)
            {
                if (unit == null || !unit.IsAlive || !unit.Body.enabled || !unit.Motor.isActiveAndEnabled) { return; }
                for (int i = 0; i < 8; i++)
                {
                    Vector3 offset = Quaternion.Euler(0f, 45f * i, 0f) * Vector3.back * 1.4f;
                    if (!TryPose(unit, floor, feet + offset, out Pose pose)) { continue; }
                    ExpeditionSavePoint3D.PlaceKnight(unit, pose.position, pose.rotation);
                    return;
                }
            }
        }
    }
}
#endif
