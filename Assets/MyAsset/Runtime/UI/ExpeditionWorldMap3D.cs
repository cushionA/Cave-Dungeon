using System;
using Cysharp.Threading.Tasks;
using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(UIDocument))]
    public sealed partial class ExpeditionWorldMap3D : MonoBehaviour
    {
        [Serializable]
        private struct Area
        {
            public string scenePath;
            public AreaDefinition shape;
        }

        private const string k_Visited = "expedition.map.visited.";
        private const int k_CompactAreaLimit = 10;
        private const float k_ScrollRowHeight = 48f;
        private const float k_LabelPitch = 36f;
        [SerializeField] private CharacterActor3D knight;
        [SerializeField] private CompanionController3D sister;
        [SerializeField, Tooltip("設定すると地図エリア一覧と任意ミニマップ通路をカタログから展開する（areas が空のとき）。")]
        private ExpeditionWorldCatalog worldCatalog;
        [SerializeField] private Area[] areas = Array.Empty<Area>();

        private UIDocument _document;
        private PlayerInput _input;
        private InputActionAsset _boundActions;
        private InputAction _shortcut, _cancel;
        private InputActionMap _menu, _gameplay;
        private SaveManager _saves;
        private ulong _slotRevision, _loadRevision;
        private ActorRef _owner;
        private LevelStreamingOrchestrator _streaming;
        private LevelStreamingController _controller;
        private AddressableInitializer _assetOwner;
        private VisualElement _overlay;
        private bool _closeRequested;
        private int _currentArea = -1;
        private Collider _lastFloor;
        private Vector2 _shownPosition;
        private Rect _world;
        private string[] _visitKeys;
        private float[] _labelCenters;
        private Rect[][] _areaCorridors;
        private VisualElement _marker;
        private Action _closedToPause;

#if UNITY_INCLUDE_TESTS
        internal void SetWorldCatalogForTest(ExpeditionWorldCatalog catalog)
        {
            worldCatalog = catalog;
            areas = Array.Empty<Area>();
            ResolveAreasFromCatalog();
        }

        internal int AreaCountForTest => areas != null ? areas.Length : 0;
        internal int AreaCorridorCountForTest(int index) =>
            _areaCorridors != null && index >= 0 && index < _areaCorridors.Length && _areaCorridors[index] != null
                ? _areaCorridors[index].Length : 0;
#endif

        private void Awake()
        {
            _document = GetComponent<UIDocument>();
            _input = knight != null ? knight.GetComponent<PlayerInput>() : null;
            ResolveAreasFromCatalog();
        }

        internal void ResolveAreasFromCatalog()
        {
            Rect[][] catalogCorridors = null;
            if (worldCatalog != null && (areas == null || areas.Length == 0))
            {
                System.Collections.Generic.IReadOnlyList<ExpeditionStageEntry> entries = worldCatalog.Stages;
                System.Collections.Generic.List<Area> resolved = new System.Collections.Generic.List<Area>(entries.Count);
                System.Collections.Generic.List<Rect[]> corridors = new System.Collections.Generic.List<Rect[]>(entries.Count);
                for (int i = 0; i < entries.Count; i++)
                {
                    ExpeditionStageEntry entry = entries[i];
                    if (!entry.includeInMap || string.IsNullOrWhiteSpace(entry.area.areaId)) { continue; }
                    resolved.Add(new Area
                    {
                        scenePath = entry.scenePath != null ? entry.scenePath.Trim() : string.Empty,
                        shape = entry.area,
                    });
                    corridors.Add(entry.minimapCorridors != null && entry.minimapCorridors.Length > 0
                        ? entry.minimapCorridors : null);
                }
                areas = resolved.ToArray();
                catalogCorridors = corridors.ToArray();
            }

            _visitKeys = new string[areas.Length];
            _labelCenters = new float[areas.Length];
            _areaCorridors = new Rect[areas.Length][];
            for (int i = 0; i < areas.Length; i++)
            {
                AreaDefinition shape = areas[i].shape;
                _visitKeys[i] = k_Visited + shape.areaId;
                Rect b = shape.bounds;
                _world = i == 0 ? b : Rect.MinMaxRect(Mathf.Min(_world.xMin, b.xMin), Mathf.Min(_world.yMin, b.yMin),
                    Mathf.Max(_world.xMax, b.xMax), Mathf.Max(_world.yMax, b.yMax));
                if (catalogCorridors != null)
                {
                    _areaCorridors[i] = catalogCorridors[i];
                }
                else if (worldCatalog != null
                    && (worldCatalog.TryFindStageByScenePath(areas[i].scenePath, out ExpeditionStageEntry matched)
                        || worldCatalog.TryFindStageByAreaId(shape.areaId, out matched))
                    && matched.minimapCorridors != null && matched.minimapCorridors.Length > 0)
                {
                    _areaCorridors[i] = matched.minimapCorridors;
                }
            }
        }

        private void OnDisable()
        {
            Close();
            RemoveMinimap();
            BindShortcut(null);
            BindWorld(null, null);
        }

        // Each physical landing counts, including two successive fixed steps in a single rendered frame.
        private void FixedUpdate() => TrackKnightLocation();

        private void LateUpdate()
        {
            if (_overlay != null && (_closeRequested || !CanKeepOpen())) { Close(); }
            BindShortcut(_input != null && _input.isActiveAndEnabled ? _input.actions : null);
            BindWorld(GameManager.LevelStreaming, GameManager.Saves);
            if (_marker != null) { PositionMarker(); }
            UpdateMinimap();
        }

        private void BindWorld(LevelStreamingController controller, SaveManager saves)
        {
            if (ReferenceEquals(controller, _controller) && ReferenceEquals(saves, _saves)
                && (_streaming != null || controller == null || controller.Orchestrator == null)) { return; }
            LevelStreamingOrchestrator streaming = controller != null && controller.IsPersistentScene(gameObject.scene)
                ? controller.Orchestrator : null;
            if (_saves != null) { _saves.Loaded -= OnLoad; }
            _streaming = streaming;
            _controller = controller;
            // 周回で遠征シーンを再読み込みしても、素材を所有するのは引き継いだ GameManager。
            _assetOwner = streaming != null ? controller.GetComponent<AddressableInitializer>() : null;
            _saves = saves;
            if (_saves != null) { _saves.Loaded += OnLoad; }
            _currentArea = -1;
            _lastFloor = null;
            _isMinimapDirty = true;
        }

        private void OnLoad(int _)
        {
            if (_overlay != null) { Close(); }
            _currentArea = -1;
            _lastFloor = null;
            _isMinimapDirty = true;
        }

        private void TrackKnightLocation()
        {
            if (_streaming == null || knight == null || !knight.isActiveAndEnabled
                || knight.Motor == null || GameManager.Flags == null) { return; }
            Collider surface = knight.Motor.Ground.Surface;
            if (surface == null) { return; }
            Vector3 position = knight.Motor.FeetPosition;
            Vector2 mapPosition = new Vector2(position.x, position.z);
            if (_lastFloor == surface && _currentArea >= 0 && areas[_currentArea].shape.bounds.Contains(mapPosition)) { return; }
            Scene floorScene = surface.gameObject.scene;
            if (floorScene != gameObject.scene && !_controller.IsLoadedAreaOf(gameObject.scene, floorScene)) { return; }
            string path = floorScene.path;
            if (floorScene != gameObject.scene && !_streaming.IsAvailableArea(path)) { return; }
            for (int i = 0; i < areas.Length; i++)
            {
                if (areas[i].scenePath != path || !areas[i].shape.bounds.Contains(mapPosition)) { continue; }
                _lastFloor = surface;
                _currentArea = i;
                GameManager.Flags.SetLocalFlag(areas[i].scenePath, _visitKeys[i], true);
                _isMinimapDirty = true;
                if (_marker != null) { Render(); }
                return;
            }
        }

        private void BindShortcut(InputActionAsset actions)
        {
            if (ReferenceEquals(_boundActions, actions)) { return; }
            if (_shortcut != null) { _shortcut.performed -= Open; }
            _boundActions = actions;
            _shortcut = actions != null ? actions.FindAction("Player/Map") : null;
            if (_shortcut != null) { _shortcut.performed += Open; }
        }

        private void Open(InputAction.CallbackContext context)
        {
            if (!CanOpenView() || !ReferenceEquals(_input.currentActionMap, context.action.actionMap)
                || Time.timeScale <= 0f || ConversationState.IsActive) { return; }
            InputActionMap menu = _input.actions.FindActionMap("UI");
            if (menu == null) { return; }
            _gameplay = context.action.actionMap;
            ShowViewAsync(menu, true).Forget();
        }

        /// <summary>
        /// ポーズ画面から開く。時間は止めたまま、入力も UI の操作表のまま使う。
        /// 閉じると騎士の操作には戻さず、<paramref name="closed"/> を呼ぶ。
        /// </summary>
        internal bool TryOpenFromPause(Action closed)
        {
            if (closed == null || !CanOpenView()) { return false; }
            InputActionMap menu = _input.currentActionMap;
            if (menu == null || menu.name != "UI") { return false; }
            _gameplay = null;
            _closedToPause = closed;
            ShowViewAsync(menu, false).Forget();
            return true;
        }

        /// <summary>ポーズ画面から開いた全体マップを閉じる。ポーズが別の理由で終わるときに使う。</summary>
        internal void CloseOpenedFromPause()
        {
            if (_overlay != null && _closedToPause != null) { Close(); }
        }

        private bool CanOpenView()
            => _overlay == null && _input != null && _input.inputIsActive
                && knight != null && knight.IsAlive && !GameManager.Data.GetFlags(knight.Actor.Hash).IsVanished && _saves != null
                && !_saves.IsApplyingLoad && _streaming != null && _assetOwner != null && _document.isActiveAndEnabled
                && _document.rootVisualElement?.panel != null;

        /// <param name="isSwitchingToMenu">騎士の操作から開くとき true。画面を付けてから入力を UI の操作表へ切り替える。</param>
        private async UniTask ShowViewAsync(InputActionMap menu, bool isSwitchingToMenu)
        {
            VisualElement view = null;
            try
            {
                TrackKnightLocation();
                _menu = menu;
                _owner = knight.Actor;
                _loadRevision = _saves.LoadRevision;
                _slotRevision = _saves.ActiveSlotRevision;
                view = new Label("地図を読み込み中…") { name = "map-loading" };
                AttachOverlay(view);
                _cancel = menu.FindAction("Cancel");
                if (_cancel != null) { _cancel.performed += QueueClose; }
                if (isSwitchingToMenu) { _input.SwitchCurrentActionMap(menu.name); }
                VisualTreeAsset map = await _assetOwner.LoadMapTemplateAsync();
                if (!ReferenceEquals(view, _overlay)) { return; }
                if (_closeRequested || !CanKeepOpen()) { Close(); return; }
                view.RemoveFromHierarchy();
                view = map.Instantiate();
                view.name = "expedition-map";
                AttachOverlay(view);
                Button close = view.Q<Button>("map-close");
                close.clicked += Close;
                BindPinControls(view);
                Render();
                // 十字キーでピンの位置を選べるよう、平面図に入力を向ける。閉じるボタンへは Tab かキャンセルで抜ける。
                view.Q("map-chart").Focus();
            }
            catch (OperationCanceledException)
            {
                if (ReferenceEquals(view, _overlay)) { Close(); }
            }
            catch (Exception error)
            {
                if (ReferenceEquals(view, _overlay)) { Close(); }
                Debug.LogException(error, this);
            }
        }

        private void AttachOverlay(VisualElement view)
        {
            _overlay = view;
            view.AddToClassList("expedition-map-overlay");
            view.AddToClassList("expedition-menu-backdrop");
            _document.rootVisualElement.Add(view);
            view.RegisterCallback<NavigationCancelEvent>(evt => { _closeRequested = true; evt.StopPropagation(); });
        }

        private bool CanKeepOpen() => _input != null && _input.isActiveAndEnabled && _input.inputIsActive
            && ReferenceEquals(_input.currentActionMap, _menu) && knight != null && knight.IsAlive && knight.Actor == _owner
            && ReferenceEquals(GameManager.Saves, _saves) && _saves.LoadRevision == _loadRevision
            && _saves.ActiveSlotRevision == _slotRevision && _overlay.panel != null;

        private void QueueClose(InputAction.CallbackContext _) => _closeRequested = true;

        private void Render()
        {
            VisualElement chart = _overlay.Q("map-chart");
            VisualElement labels = _overlay.Q("map-areas");
            // 縦に連なる遠征では既存の ScrollView 内に各地名の行を確保する。
            if (areas.Length > k_CompactAreaLimit)
            {
                chart.style.height = labels.style.height = areas.Length * k_ScrollRowHeight;
                labels.style.width = 300f;
            }
            chart.Clear();
            labels.Clear();
            int visited = 0;
            for (int i = 0; i < areas.Length; i++)
            {
                Area area = areas[i];
                Rect bounds = area.shape.bounds;
                bool current = i == _currentArea;
                bool known = current || GameManager.Flags.GetLocalFlag(area.scenePath, _visitKeys[i]);
                if (known) { visited++; }
                string state = current ? "current" : known ? "visited" : "unknown";
                VisualElement room = new VisualElement { name = $"map-floor-{i}", pickingMode = PickingMode.Ignore };
                room.AddToClassList("map-floor");
                room.AddToClassList("map-floor--" + state);
                room.style.left = PercentX(bounds.xMin);
                room.style.top = PercentFromNorth(bounds.yMax);
                room.style.width = Length.Percent(100 * bounds.width / _world.width);
                room.style.height = Length.Percent(100 * bounds.height / _world.height);
                chart.Add(room);

                string text = current ? $"{area.shape.displayName}　現在地"
                    : known ? $"{area.shape.displayName}　訪問済み" : "未探索";
                Label label = new Label(text) { name = $"map-area-{i}", pickingMode = PickingMode.Ignore };
                label.AddToClassList("map-area-label");
                label.AddToClassList("map-area-label--" + state);
                label.style.top = PercentFromNorth(bounds.center.y);
                labels.Add(label);
            }
            SpaceAreaLabels(labels);
            RenderPins(chart);
            _marker = new VisualElement { name = "map-knight", pickingMode = PickingMode.Ignore };
            _marker.AddToClassList("map-knight");
            chart.Add(_marker);
            _shownPosition = new Vector2(float.NaN, float.NaN);
            PositionMarker();
            _overlay.Q<Label>("map-progress").text = $"探索した区画 {visited}/{areas.Length}";
        }

        private void SpaceAreaLabels(VisualElement labels)
        {
            // 南北の中心が近い区画では地名だけを動かす。北からと南からの配置を平均し、片側へのずれを抑える。
            int count = labels.childCount;
            labels.Sort((a, b) => a.style.top.value.value.CompareTo(b.style.top.value.value));
            float pitch = count > k_CompactAreaLimit
                ? 100f * k_LabelPitch / (count * k_ScrollRowHeight)
                : 100f / k_CompactAreaLimit;
            float next = 0f;
            for (int i = 0; i < count; i++)
            {
                float last = 100f - (count - i - 1) * pitch;
                _labelCenters[i] = Mathf.Clamp(labels[i].style.top.value.value, next, last);
                next = _labelCenters[i] + pitch;
            }

            next = 100f;
            for (int i = count - 1; i >= 0; i--)
            {
                VisualElement label = labels[i];
                float center = Mathf.Clamp(label.style.top.value.value, i * pitch, next);
                label.style.top = Length.Percent((_labelCenters[i] + center) * 0.5f);
                next = center - pitch;
            }
        }

        private Length PercentX(float x) => Length.Percent(100f * Mathf.InverseLerp(_world.xMin, _world.xMax, x));
        private Length PercentFromNorth(float z) => Length.Percent(100f * Mathf.InverseLerp(_world.yMax, _world.yMin, z));

        private void PositionMarker()
        {
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null || knight == null
                || !spatial.TryGetSampled(knight.Actor, out ActorPose3D pose, out _, out _))
            {
                _marker.visible = false;
                return;
            }

            _marker.visible = true;
            Vector2 point = new Vector2(pose.feet.x, pose.feet.z);
            if (_shownPosition == point) { return; }
            _shownPosition = point;
            _marker.style.left = PercentX(point.x);
            _marker.style.top = PercentFromNorth(point.y);
        }

        private void Close()
        {
            _closeRequested = false;
            if (_cancel != null) { _cancel.performed -= QueueClose; _cancel = null; }
            _overlay?.RemoveFromHierarchy();
            _overlay = null;
            _marker = null;
            _cursor = null;
            _pinLayer = null;
            _pinStatus = null;
            Action closedToPause = _closedToPause;
            _closedToPause = null;
            if (_gameplay != null && _input != null && _input.isActiveAndEnabled && _menu != null
                && ReferenceEquals(_input.currentActionMap, _menu))
            {
                if (_input.inputIsActive) { _input.SwitchCurrentActionMap(_gameplay.name); }
                else { _input.currentActionMap = null; }
            }
            _menu = _gameplay = null;
            // ポーズ画面から開いたときは、入力を UI のままにしてポーズ画面へ戻す。
            closedToPause?.Invoke();
        }
    }
}
