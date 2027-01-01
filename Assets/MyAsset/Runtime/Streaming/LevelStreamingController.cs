using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using Game.Core;

namespace Game.Runtime
{
    /// <summary>
    /// LevelStreamingOrchestratorのMonoBehaviourラッパー。
    /// 加算シーンのロードとアンロードを行う。素材付きの区画は Addressables に所有させる。
    /// GameScene（永続シーン）に配置する。
    /// IGameSubManager を実装し、GameManager から Priority 順に初期化される。
    /// </summary>
    public partial class LevelStreamingController : MonoBehaviour, IGameSubManager
    {
        /// <summary>InitOrder: Streaming は他のマネージャーより先に初期化する（シーン土台）。</summary>
        private const int k_InitOrder = 100;

        [SerializeField]
        [Header("Streaming Settings")]
        [Tooltip("永続シーン名（このコントローラーが属するシーン）")]
        private string persistentSceneName = "GameScene";

        [SerializeField]
        [Tooltip("シーンロード失敗時のフォールバックシーン名。空ならフォールバック処理をスキップして LogError のみ出す。指定する場合は Build Settings に登録必須。")]
        private string fallbackSceneName = "";

        private LevelStreamingOrchestrator _orchestrator;
        private AsyncOperation _loadOperation;
        private string _loadOperationScene;
        private Scene _loadingArea;
        private AsyncOperation _unloadOperation;
        private string _unloadOperationScene;
        private readonly Dictionary<string, string> _sceneKeys = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _reportedAmbiguousNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Scene, string> _streamedScenes = new Dictionary<Scene, string>();
        private SaveManager _saves;
        private ExpeditionEntryTiming _entryTiming;
        private readonly List<int> _expeditionActorHashes = new List<int>();

        // テスト時は、取得したシーンのロード完了判定を差し替えられる。
        private Func<string, bool> _sceneValidityChecker;
#if UNITY_INCLUDE_TESTS
        private Func<string, AsyncOperation> _editorTestSceneLoader;
        private HashSet<string> _editorTestScenePaths;
#endif

        // テスト時は、通常の区画ロード要求を経由するフォールバックを差し替えられる。
        private Action<string> _fallbackLoader;

        public LevelStreamingOrchestrator Orchestrator => _orchestrator;
        internal ExpeditionEntryTiming.Trace EntryTrace => _entryTiming != null ? _entryTiming.Current : null;

        internal void EnableEntryTiming()
        {
            if (_entryTiming == null) { _entryTiming = gameObject.AddComponent<ExpeditionEntryTiming>(); }
        }

        /// <summary>騎士の所属シーンと同じか、同じ遠征で利用可能になった区画かを調べる。</summary>
        public static bool CanUseExpeditionScene(Scene knightScene, Scene targetScene)
        {
            if (!targetScene.isLoaded) { return false; }
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (knightScene == targetScene)
            {
                return streaming == null || !streaming._streamedScenes.TryGetValue(targetScene, out string key)
                    || streaming.IsAvailableArea(key);
            }
            return streaming != null && streaming.IsAvailableAreaOf(knightScene, targetScene);
        }

        /// <summary>シーン間参照を持たない区画から、永続シーンの現在の騎士を特定する。</summary>
        public CharacterActor3D FindPersistentKnight(Scene area)
        {
            if (!isActiveAndEnabled || _orchestrator == null || GameManager.Data == null) { return null; }
            Scene persistent = ResolveScene(_orchestrator.PersistentScene);
            if (persistent != area && !IsAvailableAreaOf(persistent, area)) { return null; }

            SoACharaDataDic data = GameManager.Data;
            CharacterActor3D result = null;
            _expeditionActorHashes.Clear();
            data.GetAllHashes(_expeditionActorHashes);
            foreach (int hash in _expeditionActorHashes)
            {
                if ((data.GetFlags(hash).Feature & CharacterFeature.Player) == 0
                    || data.GetManaged(hash) is not CharacterActor3D candidate || !candidate.isActiveAndEnabled
                    || candidate.gameObject.scene != persistent || !candidate.IsAlive) { continue; }
                if (result != null) { return null; }
                result = candidate;
            }
            return result;
        }

        internal bool IsPersistentScene(Scene scene) => isActiveAndEnabled && _orchestrator != null && scene.isLoaded
            && ResolveScene(_orchestrator.PersistentScene) == scene;

        internal bool IsLoadedAreaOf(Scene persistent, Scene area, bool requireActive = false)
            => IsPersistentScene(persistent) && area.isLoaded
                && _streamedScenes.TryGetValue(area, out string key) && key != _unloadOperationScene
                && _orchestrator.IsLoaded(key)
                && (!requireActive || string.Equals(_orchestrator.ActiveScene, key, StringComparison.Ordinal))
                && persistent.GetPhysicsScene() == area.GetPhysicsScene();

        internal Scene GetLoadedAreaByPath(Scene persistent, string path)
        {
            foreach (var owned in _streamedScenes)
            {
                if (GetSceneKey(owned.Value) == path && IsLoadedAreaOf(persistent, owned.Key)) { return owned.Key; }
            }
            return default;
        }

        private bool IsAvailableAreaOf(Scene persistent, Scene area)
            => IsLoadedAreaOf(persistent, area) && IsAvailableArea(_streamedScenes[area]);

        private bool IsAvailableArea(string key)
            => isActiveAndEnabled && key != _unloadOperationScene && _orchestrator?.IsAvailableArea(key) == true;

        /// <summary>IGameSubManager 初期化順。数値が小さいほど先。</summary>
        public int InitOrder => k_InitOrder;

        /// <summary>
        /// IGameSubManager 実装。パラメータは GameManager.Events 経由で取得済のため未使用。
        /// 既存の no-arg Initialize() に委譲する。
        /// </summary>
        void IGameSubManager.Initialize(SoACharaDataDic data, GameEvents events)
        {
            Initialize();
        }

        /// <summary>
        /// IGameSubManager 実装。MonoBehaviour の OnDestroy 側で購読解除するため No-op。
        /// </summary>
        void IGameSubManager.Dispose()
        {
            // OnDestroy 側で購読解除するため、ここでは何もしない
        }

        public void Initialize()
        {
            GameEvents events = GameManager.Events;
            if (events == null)
            {
                return;
            }

#if UNITY_EDITOR || UNITY_STANDALONE
            if (Environment.GetEnvironmentVariable("CAVE_ENTRY_TIMING") == "1") { EnableEntryTiming(); }
#endif
            if (_addressables != null) { _addressables.StagesRetiring -= RetireStageAreas; }
            _addressables = GetComponent<AddressableInitializer>();
            if (_addressables != null) { _addressables.StagesRetiring += RetireStageAreas; }
            ResolveStageAssetsFromCatalog();
            _stageOrigin = stageAssets.Length > 0 ? GameManager.Instance.OriginScene : default;
            _waitingForStageOrigin = false;
            IndexBuildScenes();
            SetOrchestrator(new LevelStreamingOrchestrator(
                persistentSceneName, events, OnLoadSceneRequested, GetSceneKey, CanStartAreaLoad, TryBeginAreaUnload));

            BindFlagsToActiveArea();
            SceneManager.sceneUnloaded -= HandleExternalUnload;
            SceneManager.sceneUnloaded += HandleExternalUnload;
        }

        // 次周の永続シーンが有効になった後に、区画の通知元が入れ替わる。
        internal event Action<LevelStreamingOrchestrator> OrchestratorChanged;

        private void SetOrchestrator(LevelStreamingOrchestrator orchestrator)
        {
            if (_orchestrator == orchestrator) { return; }
            _orchestrator = orchestrator;
            OrchestratorChanged?.Invoke(orchestrator);
        }

        private void IndexBuildScenes()
        {
            _sceneKeys.Clear();
            _reportedAmbiguousNames.Clear();
            for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
            {
                RegisterBuildScene(SceneUtility.GetScenePathByBuildIndex(i));
            }
            string originPath = GameManager.Instance.OriginScene.path;
            if (ExpeditionSceneLoading.IsCatalogScene(originPath))
            {
                RegisterBuildScene(ExpeditionSceneLoading.CanonicalPath(originPath));
            }
            foreach (StageAssets stage in stageAssets)
            {
                if (!string.IsNullOrWhiteSpace(stage.scenePath)) { RegisterBuildScene(stage.scenePath); }
            }
#if UNITY_INCLUDE_TESTS
            if (_editorTestScenePaths != null)
            {
                foreach (string path in _editorTestScenePaths) { RegisterBuildScene(path); }
            }
#endif
        }

        internal void RegisterBuildScene(string path)
        {
            _sceneKeys[path] = path;
            _sceneKeys[Path.ChangeExtension(path, null)] = path;
            string name = Path.GetFileNameWithoutExtension(path);
            // 同名の区画は短名で選べない。完全パスなら個別に指定できる。
            _sceneKeys[name] = _sceneKeys.TryGetValue(name, out string existing) && existing != path ? null : path;
        }

        internal string GetSceneKey(string sceneName)
        {
            if (sceneName == null || !_sceneKeys.TryGetValue(sceneName, out string key)) { return sceneName; }
            if (key == null && _reportedAmbiguousNames.Add(sceneName))
            {
                Debug.LogError($"[LevelStreamingController] Multiple build scenes are named '{sceneName}'. Specify the full scene path.", this);
            }
            return key;
        }

        private void OnDestroy()
        {
            UnregisterWorldCatalog();
            if (_addressables != null) { _addressables.StagesRetiring -= RetireStageAreas; }
            RetireExpeditionLoads();
            ReleasePendingStageUnload();
            SetOrchestrator(null);
            SceneManager.sceneUnloaded -= HandleExternalUnload;
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
        }

        private void BindFlagsToActiveArea()
        {
            _orchestrator.AttachFlagManager(GameManager.Flags, sceneName => GetFlagMapId(ResolveScene(sceneName)));
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
            _saves = GameManager.Saves;
            if (_saves != null) { _saves.Loaded += OnSaveLoaded; }
        }

        private void OnSaveLoaded(int _) => _orchestrator.RestoreActiveMapFlags();

        internal static string GetFlagMapId(Scene scene)
        {
            if (!scene.IsValid()) { return null; }
            string path = ExpeditionSceneLoading.CanonicalPath(scene.path);
            return string.IsNullOrEmpty(path) ? scene.name : path;
        }

        private void Update()
        {
            if (_waitingForStageOrigin)
            {
                // 次周に持ち越される GameManager が、新しい遠征シーンを引き受けた。
                Scene origin = GameManager.Instance != null ? GameManager.Instance.OriginScene : default;
                if (!origin.isLoaded || origin == _stageOrigin
                    || ExpeditionSceneLoading.CanonicalPath(origin.path) != GetSceneKey(persistentSceneName)) { return; }
                _streamedScenes.Clear();
                _unloadOperation = null;
                _unloadOperationScene = null;
                ReleasePendingStageUnload();
                Initialize();
            }
            if (_orchestrator == null) { return; }

            AdvanceStagePreparation();
            AdvanceStageSceneOperations();
            if (_loadOperation != null && _loadOperation.isDone)
            {
                string sceneName = _loadOperationScene;
                _loadOperation = null;
                _loadOperationScene = null;
                HandleLoadComplete(sceneName);
            }

            if (_unloadOperation != null && _unloadOperation.isDone)
            {
                string sceneName = _unloadOperationScene;
                _unloadOperation = null;
                _unloadOperationScene = null;
                _orchestrator.NotifyUnloadComplete(sceneName);
            }

            if (_loadOperationScene == null && _unloadOperationScene == null && _retiringStageSceneCount == 0)
            {
                _orchestrator.ProcessQueue();
            }
        }

        /// <summary>
        /// AsyncOperation 完了後のシーン有効性チェック。
        /// 無効なら必ず LogError を出し、<see cref="fallbackSceneName"/> が設定されていれば
        /// そのシーンをフォールバックロードする。未設定時はエラー通知のみ。
        /// </summary>
        private void HandleLoadComplete(string sceneName)
        {
            Scene scene = _loadingArea;
            _loadingArea = default;
            if (_sceneValidityChecker?.Invoke(sceneName) ?? (scene.IsValid() && scene.isLoaded))
            {
                if (scene.isLoaded)
                {
                    if (!ApplyStageMaterial(sceneName, scene))
                    {
                        UnloadRetiredStageArea(scene);
                        HandleLoadFailure(sceneName, "The passage floor or its Addressable material is missing.");
                        return;
                    }
                    EntryTrace?.Mark("floor-ready");
                    _streamedScenes[scene] = sceneName;
                    GameManager.Instance?.PrewarmProjectileVisuals(scene);
                }
                EntryTrace?.Mark("notify");
                _orchestrator.NotifyLoadComplete(sceneName);
                if (_entryTiming != null) { _entryTiming.Ready(_orchestrator.IsAvailableArea(sceneName)); }
                return;
            }

            UnloadRetiredStageArea(scene);
            HandleLoadFailure(sceneName);
        }

        private void HandleExternalUnload(Scene scene)
        {
            if (scene == _stageOrigin)
            {
                _waitingForStageOrigin = true;
                RetireExpeditionLoads();
            }
            if (_streamedScenes.Remove(scene, out string sceneName))
            {
                ReleaseStageAssets(sceneName);
                if (sceneName != _unloadOperationScene) { _orchestrator.ForgetUnloadedArea(sceneName); }
            }
            if (_stageSceneHandles.Remove(scene, out var handle) && handle.IsValid())
            {
                // Single ロードなどで Unity が区画を解放した場合も、取得したハンドルだけを返す。
                AddressablesReleaseScene(handle);
            }
        }

        private void RetireExpeditionLoads()
        {
            RetireStageAreas();
            // 起動元の遠征が終了した場合、素材設定のない通常の加算ロードも前の遠征に属する。
            if (_loadOperation != null) { RetireNativeLoad(); }
        }

        private void RetireNativeLoad()
        {
            AsyncOperation operation = _loadOperation;
            Scene loading = _loadingArea;
            string sceneName = _loadOperationScene;
            _loadOperation = null;
            _loadOperationScene = null;
            _loadingArea = default;
            ReleaseStageAssets(sceneName);
            _orchestrator.NotifyLoadFailed(sceneName);
            // Unity の加算ロードは取り消せない。取得したインスタンスだけを完了後に解放する。
            if (operation.isDone) { UnloadRetiredArea(loading); }
            else { operation.completed += _ => UnloadRetiredArea(loading); }
        }

        private void HandleLoadFailure(string sceneName, string reason = null)
        {
            ReleaseStageAssets(sceneName);
            _orchestrator.NotifyLoadFailed(sceneName);
            string detail = string.IsNullOrEmpty(reason) ? "" : $" {reason}";
            if (string.IsNullOrWhiteSpace(fallbackSceneName))
            {
                Debug.LogError($"[LevelStreamingController] Scene load failed for '{sceneName}'. No fallback scene configured.{detail}");
                return;
            }

            string fallback = GetSceneKey(fallbackSceneName);
            if (fallback == null || fallback == GetSceneKey(sceneName))
            {
                Debug.LogError($"[LevelStreamingController] Fallback scene '{fallbackSceneName}' is unavailable.");
                return;
            }

            Debug.LogError($"[LevelStreamingController] Scene load failed for '{sceneName}'. Falling back to '{fallbackSceneName}'.{detail}");
            InvokeFallbackLoad(fallbackSceneName);
        }

        private Scene ResolveScene(string sceneName)
        {
            sceneName = GetSceneKey(sceneName);
            if (string.IsNullOrEmpty(sceneName)) { return default; }
            if (_stageOrigin.isLoaded && ExpeditionSceneLoading.CanonicalPath(_stageOrigin.path) == sceneName)
            {
                return _stageOrigin;
            }
            Scene scene = SceneManager.GetSceneByPath(sceneName);
            return scene.IsValid() ? scene : SceneManager.GetSceneByName(sceneName);
        }

        /// <summary>
        /// フォールバックシーンをロードする。注入フックがあれば優先。
        /// 呼び出し元 (<see cref="HandleLoadComplete"/>) が事前に fallbackSceneName の空判定を行っている前提。
        /// </summary>
        private void InvokeFallbackLoad(string fallback)
        {
            if (_fallbackLoader != null)
            {
                _fallbackLoader(fallback);
                return;
            }

            _orchestrator.RequestAreaLoad(fallback);
        }

        /// <summary><see cref="AreaBoundaryTrigger3D"/> などからエリアロードを要求する。</summary>
        public bool RequestAreaLoad(string sceneName)
        {
            if (_orchestrator == null || string.IsNullOrWhiteSpace(sceneName))
            {
                return false;
            }

            return _orchestrator.RequestAreaLoad(sceneName);
        }

        /// <summary>外部からエリアアンロードを要求する。</summary>
        public bool RequestAreaUnload(string sceneName)
        {
            if (_orchestrator == null || _unloadOperationScene != null || string.IsNullOrWhiteSpace(sceneName))
            {
                return false;
            }

            return _orchestrator.RequestAreaUnload(sceneName);
        }

        private bool CanStartAreaLoad(string sceneName)
        {
            if (_waitingForStageOrigin || _retiringStageAssets) { return false; }
            string key = GetSceneKey(sceneName);
            // GetSceneAt はロード／解放中のシーンも含む。他の所有者による読み込みも待機列から除く。
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (MatchesSceneKey(SceneManager.GetSceneAt(i), key)) { return false; }
            }
            return true;
        }

        private void OnLoadSceneRequested(string sceneName)
        {
            if (_entryTiming != null) { _entryTiming.Begin(GetSceneKey(sceneName)); }
            if (!BeginStagePreparation(sceneName)) { StartSceneLoad(sceneName); }
        }

        private void StartSceneLoad(string sceneName)
        {
            // 素材の待機中や SceneLoadStarted 通知中に別の所有者が同じ区画を取得した場合は引き継がない。
            if (!CanStartAreaLoad(sceneName))
            {
                ReleaseStageAssets(sceneName);
                _orchestrator.NotifyLoadFailed(sceneName);
                return;
            }
            string key = GetSceneKey(sceneName);
            if (_heldStageIds.ContainsKey(sceneName))
            {
                StartStageSceneLoad(sceneName, key);
                return;
            }
            int previousSceneCount = SceneManager.sceneCount;
            _loadOperation = LoadAdditiveIfAvailable(key);
            if (_loadOperation == null)
            {
                HandleLoadFailure(sceneName);
                return;
            }
            _loadOperationScene = sceneName;
            _loadingArea = FindNewlyAddedArea(previousSceneCount, key);
        }

        private static bool MatchesSceneKey(Scene scene, string key)
            => ExpeditionSceneLoading.CanonicalPath(scene.path) == key || scene.name == key;

        internal static Scene FindNewlyAddedArea(int previousSceneCount, string key)
        {
            // 自身の加算要求で増えた範囲だけを調べ、対象を一意に特定できた場合に所有する。
            Scene added = default;
            int currentSceneCount = SceneManager.sceneCount;
            for (int i = previousSceneCount; i < currentSceneCount; i++)
            {
                Scene candidate = SceneManager.GetSceneAt(i);
                if (!MatchesSceneKey(candidate, key)) { continue; }
                if (added.IsValid()) { return default; }
                added = candidate;
            }
            return added;
        }

        internal bool CanLoadArea(string sceneName)
        {
            string key = GetSceneKey(sceneName);
            if (string.IsNullOrWhiteSpace(key)) { return false; }
            foreach (StageAssets stage in stageAssets)
            {
                if (stage.scenePath == key) { return _addressables != null && !string.IsNullOrWhiteSpace(stage.stageId); }
            }
#if UNITY_INCLUDE_TESTS
            if (_editorTestScenePaths?.Contains(key) == true) { return true; }
#endif
            int index = SceneUtility.GetBuildIndexByScenePath(key);
            return index >= 0 ? Application.CanStreamedLevelBeLoaded(index) : Application.CanStreamedLevelBeLoaded(key);
        }

        private AsyncOperation LoadAdditiveIfAvailable(string sceneName)
        {
#if UNITY_INCLUDE_TESTS
            if (_editorTestScenePaths?.Contains(sceneName) == true) { return _editorTestSceneLoader(sceneName); }
#endif
            int index = SceneUtility.GetBuildIndexByScenePath(sceneName);
            if (index >= 0)
            {
                return Application.CanStreamedLevelBeLoaded(index) ? SceneManager.LoadSceneAsync(index, LoadSceneMode.Additive) : null;
            }

            return Application.CanStreamedLevelBeLoaded(sceneName) ? SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive) : null;
        }

        private bool TryBeginAreaUnload(string sceneName)
        {
            Scene scene = default;
            foreach (var owned in _streamedScenes)
            {
                if (owned.Value == sceneName) { scene = owned.Key; break; }
            }
            if (!scene.IsValid() || !scene.isLoaded || _unloadOperationScene != null) { return false; }

            if (StartStageSceneUnload(scene, sceneName)) { return true; }
            _unloadOperation = SceneManager.UnloadSceneAsync(scene);
            if (_unloadOperation == null) { return false; }
            _unloadOperationScene = sceneName;
            return true;
        }

#if UNITY_INCLUDE_TESTS
        internal void SetEditorTestSceneLoader(Func<string, AsyncOperation> loader, params string[] scenePaths)
        {
            _editorTestSceneLoader = loader;
            _editorTestScenePaths = new HashSet<string>(scenePaths, StringComparer.OrdinalIgnoreCase);
            foreach (string path in _editorTestScenePaths) { RegisterBuildScene(path); }
        }

        /// <summary>テスト専用: シーン有効性チェックとフォールバックロードを差し替える。</summary>
        public void SetTestHooks(Func<string, bool> sceneValidityChecker, Action<string> fallbackLoader)
        {
            _sceneValidityChecker = sceneValidityChecker;
            _fallbackLoader = fallbackLoader;
        }

        /// <summary>テスト専用: 外部から Orchestrator を注入する（PlayMode 不要にする）。</summary>
        public void InjectOrchestratorForTest(LevelStreamingOrchestrator orchestrator)
        {
            SetOrchestrator(orchestrator);
        }

        /// <summary>テスト専用: HandleLoadComplete を直接呼び出し、失敗シミュレーションを実行する。</summary>
        public void InvokeHandleLoadCompleteForTest(string sceneName)
        {
            HandleLoadComplete(sceneName);
        }

        /// <summary>テスト専用: 現在の fallbackSceneName を取得。</summary>
        public string FallbackSceneNameForTest => fallbackSceneName;

        /// <summary>テスト専用: fallbackSceneName を差し替える。</summary>
        public void SetFallbackSceneNameForTest(string sceneName)
        {
            fallbackSceneName = sceneName;
        }

        /// <summary>
        /// テスト専用: シーン IO コールバックを差し替えて Orchestrator を再構築する。
        /// SceneManager を叩かないダミーコールバックでイベントフローのみ検証する目的。
        /// 既存 Orchestrator の OnAreaUnloadCompleted 購読を外し、新 Orchestrator に再購読する。
        /// </summary>
        public void SetSceneIOCallbacksForTest(
            System.Action<string> loadCallback, System.Action<string> unloadCallback)
        {

            SetOrchestrator(new LevelStreamingOrchestrator(
                persistentSceneName,
                GameManager.Events,
                loadCallback,
                unloadCallback));
            BindFlagsToActiveArea();
        }
#endif
    }
}
