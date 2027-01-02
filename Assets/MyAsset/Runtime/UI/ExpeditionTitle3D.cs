using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Game.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>空きスロットで探索を始め、保存済みのスロットを対応するシーンから再開する。</summary>
    // 再挑戦の加算ロードでは、uGUI の EventSystem (-1000) が OnEnable で登録される前に止める。
    [DefaultExecutionOrder(-1001)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class ExpeditionTitle3D : MonoBehaviour
    {
        [SerializeField] private string newGameScenePath;
        [SerializeField] private string[] supportedScenePaths = Array.Empty<string>();
        [SerializeField, Tooltip("設定するとタイトル起動時に本番ステージのカタログを登録し、Addressables 経由で開始できる。")]
        private ExpeditionWorldCatalog worldCatalog;
        [SerializeField] private string saveFolder = "ExpeditionMock3D";
        [SerializeField, Tooltip("スロット一覧で最終位置として出す、保存地点の ID と表示名。登録のない保存地点は名前を出さない。")]
        private LocationLabel[] locationLabels = Array.Empty<LocationLabel>();
        [SerializeField, Tooltip("騎士が生成される前にタイトルから編集するゲームプレイの入力アセット。")]
        private InputActionAsset gameplayActions;
        [SerializeField] private VisualTreeAsset configTemplate;
        [SerializeField] private StyleSheet configStyles;
        [SerializeField, Tooltip("遠征のロード中に停止する、タイトル側の入力と音声のコンポーネント。")]
        private Behaviour[] transitionPresentation = Array.Empty<Behaviour>();

        [Serializable]
        private struct LocationLabel
        {
            public string savePointId;
            public string label;
        }

        private const string k_OpenFailed = "このスロットを開けませんでした。";
        private const string k_SlotChanged = "セーブが変更されました。スロットを選び直してください。";
        private enum Retirement { None, FailedLaunch, DefeatedExpedition }

        private readonly List<Behaviour> _suspendedPresentation = new();
        private readonly ExpeditionConfigPanel _config = new();
        private AddressableInitializer _templateOwner;
        private VisualTreeAsset _loadedConfig;
        private Button _settings;
        private SaveDataStore _store;
        private Label _status;
        private Button[] _buttons;
        private VisualElement _slotRows;
        private readonly List<Texture2D> _screenshots = new();
        private CancellationTokenSource _listCancellation;
        private Task<ExpeditionSlotSummary[]> _slotListing;
        private string _statusAfterListing;
        private bool _busy;
        private bool _cancelled;
        private Retirement _retirement;
        private GameManager _retiringManager;
        private string _failure;
        private Scene _sourceScene;
        private Scene _catalogScene;
        private bool _loadingCatalogScene;
        private int _requestedSlot;
        private string _requestedScene;
        private ExpeditionSlot _requestedSave;
        private ExpeditionRetry _retry;
        private bool _catalogRegistered;

        private SaveDataStore Store => _store ??= new SaveDataStore(string.IsNullOrWhiteSpace(saveFolder)
            ? Application.persistentDataPath : Path.Combine(Application.persistentDataPath, saveFolder));

        private VisualTreeAsset ConfigTemplate => configTemplate != null ? configTemplate : _templateOwner != null ? _loadedConfig : null;

        private void Awake()
        {
            if (worldCatalog != null && !_catalogRegistered)
            {
                ExpeditionSceneLoading.RegisterCatalog(worldCatalog);
                _catalogRegistered = true;
            }
            _templateOwner = GetComponent<AddressableInitializer>();
            EventSystem current = EventSystem.current;
            if (current != null && GameManager.Instance != null && current.gameObject.scene == GameManager.Instance.OriginScene
                && current.gameObject.scene != gameObject.scene)
            {
                // 引き継ぎを断った場合にも、敗北画面の入力をそのまま使えるようにする。
                _sourceScene = gameObject.scene;
                SuspendPresentation();
            }
        }

        private void Start() => LoadSettingsAsync().Forget();

        private async UniTask LoadSettingsAsync()
        {
            try
            {
                BuildPanel();
                if (configTemplate != null || _templateOwner == null) { return; }
                VisualTreeAsset template = await _templateOwner.LoadStartupAssetAsync<VisualTreeAsset>(ExpeditionConfigPanel.TemplateAddress);
                if (this == null || _templateOwner == null) { return; }
                _loadedConfig = template;
                UpdateSettingsButton();
                if (isActiveAndEnabled && _slotListing != null && _settings.enabledInHierarchy
                    && _settings.focusController?.focusedElement == null) { _settings.Focus(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (this != null) { Debug.LogException(error, this); }
            }
        }

        private void OnEnable()
        {
            if (_buttons != null && !_busy) { BuildPanel(); }
        }

        private void OnDisable()
        {
            CancelSlotListing();
            _config.Close(restoreFocus: false);
            // 加算ロードは止められない。完了通知で読み込んだシーンを破棄する。
            if (_busy) { _cancelled = true; }
        }

        private void OnDestroy()
        {
            if (_catalogRegistered)
            {
                _catalogRegistered = false;
                ExpeditionSceneLoading.UnregisterCatalog(worldCatalog);
            }
        }

        private void Update()
        {
            if (_slotListing != null && _slotListing.IsCompleted) { ShowSlotListing(); }
            if (_retirement == Retirement.None || _retiringManager != null) { return; }
            Retirement completed = _retirement;
            _retirement = Retirement.None;
            _retiringManager = null;
            if (completed == Retirement.FailedLaunch)
            {
                FinishLaunchFailure();
                return;
            }

            RestorePresentation();
            _busy = false;
            BuildPanel();
            if (!_cancelled && _retry != null) { Launch(_retry.Slot, newGame: false); }
        }

        private void BuildPanel(string statusAfterListing = null)
        {
            _statusAfterListing = statusAfterListing;
            CancelSlotListing();
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null) { return; }
            _config.Close(restoreFocus: false);
            root.Clear();
            root.style.flexGrow = 1f;
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;
            root.style.color = new Color(0.92f, 0.94f, 0.97f);

            var panel = new VisualElement();
            panel.AddToClassList("expedition-menu-panel");
            panel.style.width = new Length(90f, LengthUnit.Percent);
            panel.style.maxWidth = 720;
            panel.style.paddingLeft = 28;
            panel.style.paddingRight = 28;
            panel.style.paddingTop = 24;
            panel.style.paddingBottom = 20;
            panel.style.backgroundColor = new Color(0.065f, 0.09f, 0.135f, 0.97f);
            root.Add(panel);

            var heading = new Label("Cave Dungeon");
            heading.style.fontSize = 32;
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            heading.style.marginBottom = 20;
            panel.Add(heading);

            _slotRows = new VisualElement();
            _slotRows.Add(new Label("スロットを確認中…") { name = "expedition-slots-loading" });
            panel.Add(_slotRows);
            _buttons = Array.Empty<Button>();

            _settings = new Button(() =>
            {
                if (!_busy && isActiveAndEnabled && gameObject.scene == SceneManager.GetActiveScene())
                {
                    _config.Open(root, panel, _settings, gameplayActions != null ? gameplayActions : InputSystem.actions,
                        ConfigTemplate, configStyles);
                }
            }) { name = "title-config-open", text = "設定", tooltip = "操作の割り当て、音量、画面・描画を変更します。" };
            _settings.AddToClassList("expedition-menu-button");
            UpdateSettingsButton();
            panel.Add(_settings);
            _status = new Label { name = "expedition-title-status" };
            _status.style.minHeight = 20;
            panel.Add(_status);
            _listCancellation = new CancellationTokenSource();
            _slotListing = ExpeditionLaunch.ReadSlotSummariesAsync(Store, _retry?.Slot ?? 0,
                _retry == null ? SaveManager.k_MaxSlots : 1, _listCancellation.Token);
            _settings.Focus();
        }

        private void UpdateSettingsButton() => _settings?.SetEnabled(!_busy && ConfigTemplate != null);

        private void BeginTransition()
        {
            _busy = true;
            CancelSlotListing();
            // 再挑戦は Start 前にも、以前の保存先の一覧が表示された後にも受理される。
            if (_buttons != null)
            {
                foreach (Button button in _buttons) { button.SetEnabled(false); }
            }
            _settings?.SetEnabled(false);
        }

        private void CancelSlotListing()
        {
            foreach (Texture2D texture in _screenshots) { Destroy(texture); }
            _screenshots.Clear();
            _listCancellation?.Cancel();
            _listCancellation?.Dispose();
            _listCancellation = null;
            _slotListing = null;
        }

        private void ShowSlotListing()
        {
            Task<ExpeditionSlotSummary[]> completed = _slotListing;
            _slotListing = null;
            _listCancellation.Dispose();
            _listCancellation = null;
            if (completed.IsFaulted)
            {
                Debug.LogError($"[ExpeditionTitle3D] スロット一覧を読み込めませんでした: {completed.Exception.GetBaseException().Message}", this);
                _slotRows.Clear();
                _slotRows.Add(new Label(k_OpenFailed));
                return;
            }

            ExpeditionSlotSummary[] summaries = completed.Result;
            if (_retry != null && summaries[0].Status != ExpeditionSlotStatus.Ready && !_retry.IsCheckpointCurrent())
            {
                _retry = null;
                BuildPanel(k_SlotChanged);
                return;
            }
            _slotRows.Clear();
            _buttons = new Button[summaries.Length];
            Button first = null;
            for (int slot = 0; slot < _buttons.Length; slot++)
            {
                int index = _retry?.Slot ?? slot;
                ExpeditionSlotSummary saved = summaries[slot];
                if (saved.Status == ExpeditionSlotStatus.Ready && !SupportsScene(saved.ScenePath))
                {
                    saved = new ExpeditionSlotSummary(ExpeditionSlotStatus.Unavailable);
                }
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.justifyContent = Justify.SpaceBetween;
                row.style.marginBottom = 10;
                if (saved.Screenshot != null) AddScreenshot(row, index, saved.Screenshot);
                Label label = new Label(SlotText(index, saved));
                label.style.flexGrow = 1;
                label.style.flexShrink = 1;
                label.style.minWidth = 0;
                label.style.whiteSpace = WhiteSpace.Normal;
                row.Add(label);

                bool empty = saved.Status == ExpeditionSlotStatus.Empty;
                var button = new Button(() => Launch(index, empty))
                {
                    name = $"expedition-slot-{index}",
                    text = _retry != null ? "再挑戦" : empty ? "はじめから" : "つづきから",
                };
                button.AddToClassList("expedition-menu-button");
                button.style.minWidth = 120;
                button.style.minHeight = 38;
                button.SetEnabled(!_busy && (_retry != null ? saved.Status == ExpeditionSlotStatus.Ready
                    : empty ? SupportsScene(newGameScenePath) : saved.Status == ExpeditionSlotStatus.Ready));
                row.Add(button);
                _slotRows.Add(row);
                _buttons[slot] = button;
                if (first == null && button.enabledSelf) { first = button; }
            }

            _status.text = _statusAfterListing ?? string.Empty;
            first ??= _settings;
            first.schedule.Execute(() => { if (!_config.IsOpen) { first.Focus(); } });
        }

        private void AddScreenshot(VisualElement row, int index, byte[] pixels)
        {
            Texture2D texture = new Texture2D(SaveDataStore.k_ScreenshotWidth, SaveDataStore.k_ScreenshotHeight,
                TextureFormat.RGB24, false);
            _screenshots.Add(texture);
            texture.LoadRawTextureData(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            Image image = new Image
            {
                name = $"expedition-preview-{index}",
                image = texture,
                scaleMode = ScaleMode.ScaleToFit,
                pickingMode = PickingMode.Ignore
            };
            image.style.width = 96;
            image.style.maxWidth = new Length(20, LengthUnit.Percent);
            image.style.height = 54;
            image.style.marginRight = 12;
            row.Add(image);
        }

        private string SlotText(int index, ExpeditionSlotSummary saved) => ExpeditionSlotText.Format(index, saved, LocationOf);

        private string LocationOf(string savePointId)
        {
            for (int i = 0; i < locationLabels.Length; i++)
            {
                if (string.Equals(locationLabels[i].savePointId, savePointId, StringComparison.Ordinal))
                {
                    return locationLabels[i].label;
                }
            }
            return null;
        }

        private void Launch(int slot, bool newGame)
        {
            if (_busy || _config.IsOpen || gameObject.scene != SceneManager.GetActiveScene()) { return; }
            if (_retry != null && (slot != _retry.Slot || newGame)) { return; }
            if (GameManager.Instance != null)
            {
                _status.text = "探索中のゲームを終了してから開いてください。";
                return;
            }
            if (_retry != null && !_retry.IsCheckpointCurrent())
            {
                _failure = k_SlotChanged;
                FinishLaunchFailure();
                return;
            }

            ExpeditionSlot saved = ExpeditionLaunch.ReadSlot(Store, slot, SupportsScene);
            ExpeditionSlotStatus expected = newGame ? ExpeditionSlotStatus.Empty : ExpeditionSlotStatus.Ready;
            string scenePath = newGame ? newGameScenePath : saved.ScenePath;
            if (saved.Status != expected || !SupportsScene(scenePath) || IsSceneLoaded(scenePath)
                || (_retry != null && (saved.ScenePath != _retry.ScenePath || saved.SavePointId != _retry.SavePointId)))
            {
                _failure = k_OpenFailed;
                FinishLaunchFailure();
                return;
            }

            BeginTransition();
            _cancelled = false;
            _failure = k_OpenFailed;
            _sourceScene = gameObject.scene;
            _requestedSlot = slot;
            _requestedScene = scenePath;
            _requestedSave = saved;
            _loadingCatalogScene = ExpeditionSceneLoading.IsCatalogScene(scenePath);
            _status.text = "読み込み中…";
            SuspendPresentation();
            SceneManager.sceneLoaded += EnterLoadedWorld;
            try
            {
                if (_loadingCatalogScene)
                {
                    LoadCatalogWorld(scenePath).Forget();
                    return;
                }
                if (SceneManager.LoadSceneAsync(scenePath, LoadSceneMode.Additive) != null) { return; }
            }
            catch (Exception exception) { FailSceneLoad(exception.Message); return; }
            FailSceneLoad();
        }

        private async UniTask LoadCatalogWorld(string path)
        {
            AddressableCombatPrefabs3D prepared = new();
            try { await prepared.PreloadAsync(); }
            catch (Exception error)
            {
                prepared.Dispose();
                prepared = null;
                if (this != null) { Debug.LogWarning($"Could not preload 3D combat presentation assets: {error.Message}", this); }
            }

            if (this == null || _cancelled)
            {
                prepared?.Dispose();
                FailSceneLoad();
                return;
            }

            try
            {
                // SceneInstanceを確定してから有効化し、そのシーンのGameManagerへ取得済み素材を渡す。
                AsyncOperationHandle<SceneInstance> load = Addressables.LoadSceneAsync(path, LoadSceneMode.Additive,
                    activateOnLoad: false);
                load.Completed += handle => ActivateCatalogWorld(handle, prepared);
            }
            catch (Exception error)
            {
                prepared?.Dispose();
                FailSceneLoad(error.Message);
            }
        }

        private void ActivateCatalogWorld(AsyncOperationHandle<SceneInstance> handle, AddressableCombatPrefabs3D prepared)
        {
            if (handle.Status != AsyncOperationStatus.Succeeded || !handle.Result.Scene.IsValid())
            {
                prepared?.Dispose();
                string error = handle.OperationException?.Message ?? "SceneInstance is unavailable.";
                Addressables.Release(handle);
                FailSceneLoad(error);
                return;
            }

            Scene world = handle.Result.Scene;
            _catalogScene = world;
            try
            {
                if (prepared != null) { AddressableCombatPrefabs3D.OfferToWorld(world, prepared); }
                handle.Result.ActivateAsync().completed += _ =>
                {
                    AddressableCombatPrefabs3D.ReleaseUnclaimed(world, prepared);
                    if (!_loadingCatalogScene || _catalogScene != world) { return; }
                    // 通知が来なければ遅れてセーブを適用せず、この試行のシーンだけを破棄する。
                    if (world.isLoaded)
                    {
                        ResetSceneLoad();
                        RejectLoadedWorld(world, FindWorldManager(world));
                    }
                    else
                    {
                        if (handle.IsValid()) { Addressables.Release(handle); }
                        FailSceneLoad("Scene activation did not finish.");
                    }
                };
            }
            catch (Exception error)
            {
                AddressableCombatPrefabs3D.ReleaseUnclaimed(world, prepared);
                Addressables.Release(handle);
                FailSceneLoad(error.Message);
            }
        }

        private void EnterLoadedWorld(Scene world, LoadSceneMode mode)
        {
            if (_requestedScene == null || mode != LoadSceneMode.Additive || (_loadingCatalogScene && world != _catalogScene)) { return; }
            bool matches = string.Equals(ExpeditionSceneLoading.CanonicalPath(world.path), _requestedScene, StringComparison.Ordinal);
            if (!matches && !_loadingCatalogScene) { return; }
            ResetSceneLoad();

            GameManager manager = FindWorldManager(world);
            try
            {
                if (matches && this != null && !_cancelled && _sourceScene.isLoaded && manager != null && TryEnterWorld(world, manager))
                {
                    SceneManager.UnloadSceneAsync(_sourceScene);
                    return;
                }
            }
            catch (Exception exception) { Debug.LogError($"[ExpeditionTitle3D] 遠征を開始できませんでした: {exception.Message}", this); }

            RejectLoadedWorld(world, manager);
        }

        private static GameManager FindWorldManager(Scene world)
        {
            GameManager manager = GameManager.Instance;
            // DontDestroyOnLoad に移動した後も、今回ロードしたシーンが作った個体だけを所有する。
            return manager != null && manager.OriginScene == world ? manager : null;
        }

        private void ResetSceneLoad()
        {
            SceneManager.sceneLoaded -= EnterLoadedWorld;
            _requestedScene = null;
            _catalogScene = default;
            _loadingCatalogScene = false;
        }

        private void FailSceneLoad(string reason = null)
        {
            ResetSceneLoad();
            if (reason != null) { Debug.LogError($"[ExpeditionTitle3D] シーンの読み込みに失敗しました: {reason}", this); }
            if (this != null) { FinishLaunchFailure(); }
            else { RestorePresentation(); }
        }

        private void RejectLoadedWorld(Scene world, GameManager manager)
        {
            if (_sourceScene.isLoaded && SceneManager.GetActiveScene() == world) { SceneManager.SetActiveScene(_sourceScene); }
            AsyncOperation unload = SceneManager.UnloadSceneAsync(world);
            if (unload != null) { unload.completed += _ => RetireFailedWorld(manager); }
            else { RetireFailedWorld(manager); }
        }

        private bool TryEnterWorld(Scene world, GameManager manager)
        {
            SaveManager saves = GameManager.Saves;
            if (saves == null || saves.LoadRevision != 0 || !SceneManager.SetActiveScene(world)
                || _cancelled || GameManager.Instance != manager || GameManager.Saves != saves || saves.LoadRevision != 0) { return false; }
            if (!ExpeditionLaunch.TryReadUnchangedSlot(Store, _requestedSlot, SupportsScene, _requestedSave, out ExpeditionSlot current))
            {
                _failure = k_SlotChanged;
                return false;
            }

            // 遭遇の Start より前に、選ばれたスロットを新しいシーンへ適用する。
            return ApplyRequestedSlot(world, saves, current);
        }

        private bool ApplyRequestedSlot(Scene world, SaveManager saves, ExpeditionSlot current)
        {
            ExpeditionSavePoint3D matchingPoint = null;
            foreach (GameObject root in world.GetRootGameObjects())
            {
                foreach (ExpeditionSavePoint3D point in root.GetComponentsInChildren<ExpeditionSavePoint3D>(true))
                {
                    point.UseSaveStore(Store);
                    if (current.SavePointId == null
                        || !string.Equals(point.SavePointId, current.SavePointId, StringComparison.Ordinal)) { continue; }
                    if (matchingPoint != null) { return false; }
                    matchingPoint = point;
                }
                foreach (ExpeditionNextPlaythroughPanel panel in root.GetComponentsInChildren<ExpeditionNextPlaythroughPanel>(true))
                {
                    panel.UseSaveStore(Store);
                }
            }

            saves.SetActiveSlot(_requestedSlot);
            if (saves.ActiveSlotIndex != _requestedSlot) { return false; }
            if (current.Status == ExpeditionSlotStatus.Empty)
            {
                foreach (GameObject root in world.GetRootGameObjects())
                {
                    ExpeditionTutorial3D training = root.GetComponentInChildren<ExpeditionTutorial3D>();
                    if (training == null) { continue; }
                    training.BeginTraining();
                    break;
                }
                return true;
            }
            if (current.SavePointId == null)
            {
                return ExpeditionLaunch.TryRestoreStart(saves, current, ExpeditionSceneLoading.CanonicalPath(world.path));
            }
            return matchingPoint != null && matchingPoint.TryRestoreFromTitle(saves, current, _retry);
        }

        internal bool TryAcceptRetry(ExpeditionRetry retry, SaveDataStore store, GameManager defeatedWorld, Func<bool> canRetire)
        {
            Scene title = gameObject.scene;
            Scene origin = defeatedWorld != null ? defeatedWorld.OriginScene : default;
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (_busy || _retry != null || store == null || GameManager.Instance != defeatedWorld
                || !isActiveAndEnabled || !origin.isLoaded || origin == title || (retry != null && !SupportsScene(retry.ScenePath))
                || IsStreamingBusy(streaming))
            {
                return false;
            }

            var oldAreas = new List<Scene>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (streaming != null && streaming.IsLoadedAreaOf(origin, scene)) { oldAreas.Add(scene); }
            }
            Scene previous = SceneManager.GetActiveScene();
            if (!SceneManager.SetActiveScene(title)) { return false; }
            if (this == null || !isActiveAndEnabled || SceneManager.GetActiveScene() != title
                || IsStreamingBusy(streaming) || !canRetire() || (retry != null && !retry.IsCheckpointCurrent()))
            {
                if (previous.isLoaded && SceneManager.GetActiveScene() == title) { SceneManager.SetActiveScene(previous); }
                return false;
            }
            if (streaming != null) { streaming.enabled = false; }
            defeatedWorld.enabled = false;
            BeginTransition();
            _retry = retry;
            _store = store;
            oldAreas.Add(origin);
            RetireDefeatedExpedition(defeatedWorld, oldAreas);
            return true;
        }

        private static bool IsStreamingBusy(LevelStreamingController streaming) =>
            streaming?.Orchestrator?.State is StreamingState.Loading or StreamingState.Unloading;

        private void RetireDefeatedExpedition(GameManager world, List<Scene> scenes)
        {
            int index = 0;
            RetireNext(null);

            // 受理済みの遠征の終了は、タイトルの表示を無効にしても最後まで行う。
            void RetireNext(AsyncOperation _)
            {
                while (index < scenes.Count)
                {
                    Scene scene = scenes[index++];
                    AsyncOperation unload = scene.isLoaded ? SceneManager.UnloadSceneAsync(scene) : null;
                    if (unload == null) { continue; }
                    unload.completed += RetireNext;
                    return;
                }

                if (world != null) { Destroy(world.gameObject); }
                if (this != null)
                {
                    _retirement = Retirement.DefeatedExpedition;
                    _retiringManager = world;
                }
            }
        }

        private void RetireFailedWorld(GameManager manager)
        {
            if (manager != null) { Destroy(manager.gameObject); }
            if (this == null) { RestorePresentation(); }
            else
            {
                _retirement = Retirement.FailedLaunch;
                _retiringManager = manager;
            }
        }

        private void FinishLaunchFailure()
        {
            RestorePresentation();
            _busy = false;
            _requestedSave = default;
            if (_retry != null && !_retry.IsCheckpointCurrent())
            {
                _retry = null;
                _failure = k_SlotChanged;
            }
            BuildPanel(_cancelled ? null : _failure);
        }

        private void SuspendPresentation()
        {
            foreach (Behaviour behaviour in transitionPresentation)
            {
                if (behaviour == null || behaviour == this || !behaviour.enabled || !behaviour.gameObject.activeInHierarchy
                    || behaviour.gameObject.scene != _sourceScene) { continue; }
                _suspendedPresentation.Add(behaviour);
                behaviour.enabled = false;
            }
        }

        private void RestorePresentation()
        {
            for (int i = _suspendedPresentation.Count - 1; i >= 0; i--)
            {
                Behaviour behaviour = _suspendedPresentation[i];
                if (behaviour != null && behaviour.gameObject.scene == _sourceScene && _sourceScene.isLoaded)
                {
                    behaviour.enabled = true;
                }
            }
            _suspendedPresentation.Clear();
        }

        internal bool SupportsScene(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) { return false; }
            // 加算区画は単独で起動できないため、永続ハブだけを自動で許可する。
            if (worldCatalog != null && worldCatalog.TryFindStageByScenePath(path, out ExpeditionStageEntry stage)
                && stage.isPersistentHub)
            {
                return ExpeditionSceneLoading.IsCatalogScene(path);
            }
            if (supportedScenePaths == null
                || !Array.Exists(supportedScenePaths, candidate => string.Equals(candidate, path, StringComparison.Ordinal)))
            {
                return false;
            }
            if (ExpeditionSceneLoading.IsCatalogScene(path)) { return true; }
            int index = SceneUtility.GetBuildIndexByScenePath(path);
            return index >= 0 && Application.CanStreamedLevelBeLoaded(index);
        }

        private static bool IsSceneLoaded(string path)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && string.Equals(ExpeditionSceneLoading.CanonicalPath(scene.path), path, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

#if UNITY_INCLUDE_TESTS
        internal void SetStoreForTest(SaveDataStore store) => _store = store;
#endif
    }
}
