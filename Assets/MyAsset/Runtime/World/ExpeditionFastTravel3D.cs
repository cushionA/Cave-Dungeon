using System;
using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>遠征中の騎士を、訪問済みの地点へ同じ物理ワールド内で移動する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D), typeof(PlayerInput))]
    public sealed partial class ExpeditionFastTravel3D : MonoBehaviour
    {
        [Serializable]
        private struct Destination
        {
            [Tooltip("保存に使う、ゲーム全体で一意の地点ID。シーンのパス変更後も維持する。")]
            public string pointId;
            public string displayName;
            [Tooltip("永続シーンの地点は空欄。加算区画は Build Settings の完全なパスを指定する。")]
            public string areaScenePath;
        }

        private const string k_VisitPrefix = "expedition.fast-travel.visited.";
        private const float k_FloorSearchHeight = 0.22f;

        [SerializeField] private UIDocument document;
        [SerializeField, Tooltip("設定すると転移先一覧をカタログから自動展開する（destinations が空のとき）。")]
        private ExpeditionWorldCatalog worldCatalog;
        [SerializeField] private Destination[] destinations = Array.Empty<Destination>();
        [SerializeField, Tooltip("別区画への転移に成功したら、出発地点がある加算区画を解放する。")]
        private bool unloadDepartureOnTravel;
        [SerializeField] private LayerMask groundLayers = Physics.DefaultRaycastLayers;
        [SerializeField] private LayerMask obstructionLayers = Physics.DefaultRaycastLayers;

        private readonly Collider[] _arrivalOverlaps = new Collider[16];
        private CharacterActor3D _knight;
        private PlayerInput _input;
        private ExpeditionFastTravelPoint3D _source;
        private SaveManager _saves;
        private ActorRef _owner;
        private int _slot;
        private ulong _loadRevision;
        private ulong _selectionRevision;
        private ulong _slotRevision;
        private Destination? _pending;
        private LevelStreamingOrchestrator.AreaPreload _preload;
        private LevelStreamingOrchestrator _streaming;
        private string _originArea;
        private InputActionMap _gameplayMap;
        private InputActionMap _menuMap;

        public bool IsOpen => _overlay != null;
        public bool IsTraveling => _pending.HasValue;

#if UNITY_INCLUDE_TESTS
        internal void SetWorldCatalogForTest(ExpeditionWorldCatalog catalog)
        {
            worldCatalog = catalog;
            destinations = Array.Empty<Destination>();
            ResolveDestinationsFromCatalog();
        }

        internal int DestinationCountForTest => destinations != null ? destinations.Length : 0;
        internal (string pointId, string displayName, string areaScenePath) GetDestinationForTest(int index)
        {
            Destination d = destinations[index];
            return (d.pointId, d.displayName, d.areaScenePath);
        }
#endif

        private void Awake()
        {
            _knight = GetComponent<CharacterActor3D>();
            _input = GetComponent<PlayerInput>();
            ResolveDestinationsFromCatalog();
        }

        internal void ResolveDestinationsFromCatalog()
        {
            if (worldCatalog == null || (destinations != null && destinations.Length > 0)) { return; }
            System.Collections.Generic.IReadOnlyList<ExpeditionStageEntry> entries = worldCatalog.Stages;
            System.Collections.Generic.List<Destination> resolved = new System.Collections.Generic.List<Destination>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                ExpeditionStageEntry entry = entries[i];
                if (string.IsNullOrWhiteSpace(entry.fastTravelPointId)) { continue; }
                string displayName = !string.IsNullOrWhiteSpace(entry.fastTravelDisplayName)
                    ? entry.fastTravelDisplayName.Trim()
                    : entry.area.displayName;
                resolved.Add(new Destination
                {
                    pointId = entry.fastTravelPointId.Trim(),
                    displayName = displayName ?? string.Empty,
                    areaScenePath = entry.isPersistentHub ? string.Empty : (entry.scenePath != null ? entry.scenePath.Trim() : string.Empty),
                });
            }
            destinations = resolved.ToArray();
        }

        private void OnDisable() => Close();

        private void Update()
        {
            if (!IsOpen) { return; }
            if (!HasOpenSession()) { Close(); return; }
            if (_pending.HasValue) { ContinueTravel(_pending.Value); }
        }

        public bool TryOpen(ExpeditionFastTravelPoint3D source)
        {
            if (!isActiveAndEnabled || IsOpen || !CanUseKnight() || document == null || !document.isActiveAndEnabled
                || document.gameObject.scene != gameObject.scene || document.rootVisualElement?.panel == null
                || !TryReadSource(source) || ExpeditionFastTravelPoint3D.FindUnique(source.gameObject.scene, source.PointId) != source
                || GameManager.Saves == null) { return false; }

            InputActionMap gameplayMap = _input.actions?.FindActionMap("Player");
            InputActionMap menuMap = _input.actions?.FindActionMap("UI");
            if (gameplayMap == null || menuMap == null || !ReferenceEquals(_input.currentActionMap, gameplayMap)) { return false; }

            RecordVisit(source);
            _source = source;
            _saves = GameManager.Saves;
            _owner = _knight.Actor;
            _slot = _saves.ActiveSlotIndex;
            _loadRevision = _saves.LoadRevision;
            _selectionRevision = _saves.ActiveSlotRevision;
            _gameplayMap = gameplayMap;
            _menuMap = menuMap;
            _input.SwitchCurrentActionMap(menuMap.name);
            OpenMenu(document.rootVisualElement);
            return true;
        }

        public bool TryTravel(string pointId)
        {
            if (!IsOpen || IsTraveling || !HasOpenSession() || pointId == _source.PointId
                || !TryFindDestination(pointId, out Destination destination) || !IsVisited(destination)) { return false; }

            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (streaming?.Orchestrator != null && !streaming.IsPersistentScene(gameObject.scene))
            {
                FailTravel();
                return false;
            }
            _streaming = streaming?.Orchestrator;
            _originArea = _streaming?.ActiveScene;
            _slotRevision = _saves.ActiveSlotContentRevision;
            _pending = destination;
            if (_streaming?.State == StreamingState.Unloading || _streaming?.HasPendingAreaActivation == true)
            {
                FailTravel();
                return false;
            }
            bool loaded = GetDestinationScene(destination).isLoaded;
            string path = destination.areaScenePath;
            if (!loaded)
            {
                if (_streaming == null || !streaming.CanLoadArea(path)
                    || (_preload = _streaming.RequestAreaPreload(path)) == null)
                {
                    FailTravel();
                    return false;
                }
            }
            else if (!string.IsNullOrWhiteSpace(path))
            {
                _preload = _streaming?.RequestAreaPreload(path, allowNewLoad: false);
            }
            RenderMenu("移動先を確認しています…");
            return true;
        }

        public void Close()
        {
            _overlay?.RemoveFromHierarchy();
            _overlay = null;
            _contents = null;
            _discoveryProgress = null;
            _status = null;
            _source = null;
            _saves = null;
            ClearPendingTravel();
            if (_gameplayMap != null && _input != null && _input.isActiveAndEnabled
                && ReferenceEquals(_input.currentActionMap, _menuMap))
            {
                if (_input.inputIsActive) { _input.SwitchCurrentActionMap(_gameplayMap.name); }
                else { _input.currentActionMap = null; }
            }
            _gameplayMap = _menuMap = null;
        }

        internal bool OwnsPoint(ExpeditionFastTravelPoint3D point) => point != null && point.isActiveAndEnabled
            && TryFindDestination(point.PointId, out Destination destination) && GetDestinationScene(destination) == point.gameObject.scene
            && LevelStreamingController.CanUseExpeditionScene(gameObject.scene, point.gameObject.scene);

        internal bool TryFindInteraction(float maxDistance, out NpcInteraction3D nearest)
        {
            nearest = null;
            if (!isActiveAndEnabled || !CanUseKnight()) { return false; }
            foreach (Destination destination in destinations)
            {
                ExpeditionFastTravelPoint3D point = ExpeditionFastTravelPoint3D.FindUnique(GetDestinationScene(destination), destination.pointId);
                if (point == null || !OwnsPoint(point) || !point.TryGetComponent(out NpcInteraction3D interaction)
                    || interaction.InteractionType != InteractionType.SavePoint
                    || !interaction.TryGetDistanceSquared(_knight, out float distance) || distance >= maxDistance) { continue; }
                nearest = interaction;
                maxDistance = distance;
            }
            return nearest != null;
        }

        internal bool DiscoverArrival(string path, ActorRef actor)
        {
            // イベントなどによる入力停止は、到着済みの区画を記録する妨げにならない。
            if (!isActiveAndEnabled || !HasLivingKnight() || _knight.Actor != actor || GameManager.Saves?.IsApplyingLoad != false) { return false; }
            bool discovered = false;
            foreach (Destination destination in destinations)
            {
                if (!string.IsNullOrEmpty(destination.areaScenePath) && destination.areaScenePath != path) { continue; }
                ExpeditionFastTravelPoint3D point = ExpeditionFastTravelPoint3D.FindUnique(GetDestinationScene(destination), destination.pointId);
                if (point != null && RecordVisit(point) && destination.areaScenePath == path) { discovered = true; }
            }
            return discovered;
        }

        private bool RecordVisit(ExpeditionFastTravelPoint3D point)
        {
            if (!TryGetVisitKey(point, out string key) || GameManager.Flags == null) { return false; }
            GameManager.Flags.SetGlobalFlag(key, true);
            return true;
        }

        internal bool TryGetVisitKey(ExpeditionFastTravelPoint3D point, out string key)
        {
            key = null;
            if (!OwnsPoint(point) || ExpeditionFastTravelPoint3D.FindUnique(point.gameObject.scene, point.PointId) != point
                || !TryFindDestination(point.PointId, out Destination destination)) { return false; }
            key = VisitKey(destination);
            return true;
        }

        private void ContinueTravel(Destination destination)
        {
            if (_saves.ActiveSlotContentRevision != _slotRevision || !IsVisited(destination)
                || _streaming != GameManager.LevelStreaming?.Orchestrator || _originArea != _streaming?.ActiveScene
                || _streaming?.HasPendingAreaActivation == true)
            {
                FailTravel();
                return;
            }

            Scene room = GetDestinationScene(destination);
            bool additive = !string.IsNullOrWhiteSpace(destination.areaScenePath);
            string area = additive ? destination.areaScenePath : _streaming?.PersistentScene;
            if (_streaming?.State == StreamingState.Unloading || (additive && _streaming?.IsAreaLoadPending(area) == true)) { return; }
            if (!room.isLoaded || (area != null && _streaming?.IsLoaded(area) != true)) { FailTravel(); return; }

            ExpeditionFastTravelPoint3D point = ExpeditionFastTravelPoint3D.FindUnique(room, destination.pointId);
            // 到着前の先読み区画にはまだ操作できない。所有する区画と着地点を確かめてから活動区画にする。
            if (point == null || !TryValidateArrival(point, out Pose arrival)) { FailTravel(); return; }

            Pose departure = new Pose(_knight.transform.position, _knight.transform.rotation);
            ExpeditionSavePoint3D.PlaceKnight(_knight, arrival.position, arrival.rotation);
            if (area != null && !_streaming.TryActivateLoadedArea(area))
            {
                ExpeditionSavePoint3D.PlaceKnight(_knight, departure.position, departure.rotation);
                FailTravel();
                return;
            }
            _preload = null;
            // 境界の重複区間では、活動区画と出発地点の区画が一致するとは限らない。
            if (unloadDepartureOnTravel && _source != null && _source.gameObject.scene != room
                && TryFindDestination(_source.PointId, out Destination source) && !string.IsNullOrWhiteSpace(source.areaScenePath))
            {
                _streaming?.RequestAreaUnload(source.areaScenePath);
            }
            Close();
        }

        private bool TryValidateArrival(ExpeditionFastTravelPoint3D point, out Pose arrival)
        {
            arrival = default;
            Transform anchor = point.ArrivalAnchor;
            Scene scene = point.gameObject.scene;
            if (anchor == null || !anchor.gameObject.activeInHierarchy || anchor.gameObject.scene != scene
                || !float.IsFinite(anchor.position.sqrMagnitude) || Vector3.Dot(anchor.up, Vector3.up) < 0.995f) { return false; }

            // 区画ロード完了から直接呼べるため、到着地点の床をその場で同期する。
            Physics.SyncTransforms();
            Vector3 offset = Quaternion.Inverse(_knight.transform.rotation) * (_knight.Motor.FeetPosition - _knight.transform.position);
            Vector3 feet = anchor.position + anchor.rotation * offset;
            PhysicsScene physics = scene.GetPhysicsScene();
            if (!physics.Raycast(feet + Vector3.up * k_FloorSearchHeight, Vector3.down, out RaycastHit support,
                k_FloorSearchHeight * 2f, groundLayers, QueryTriggerInteraction.Ignore)
                || support.collider == _knight.Body || support.collider.gameObject.scene != scene) { return false; }
            return CharacterStandingPose3D.TryPlace(_knight, support, anchor.rotation, obstructionLayers, _arrivalOverlaps, out arrival);
        }

        private void FailTravel()
        {
            ClearPendingTravel();
            RenderMenu("移動先を利用できません。");
        }

        private void ClearPendingTravel()
        {
            _preload?.Discard();
            _preload = null;
            _pending = null;
            _streaming = null;
        }

        private bool HasOpenSession() => CanUseKnight() && _owner == _knight.Actor && _saves != null
            && _saves == GameManager.Saves && _saves.ActiveSlotIndex == _slot && _saves.LoadRevision == _loadRevision
            && _saves.ActiveSlotRevision == _selectionRevision && !_saves.IsApplyingLoad
            && ReferenceEquals(_input.currentActionMap, _menuMap) && _overlay.panel != null && TryReadSource(_source);

        private bool HasLivingKnight() => _knight != null && _knight.isActiveAndEnabled && _knight.IsAlive
            && _knight.Body != null && _knight.Body.enabled && _knight.Motor != null && _knight.Motor.isActiveAndEnabled;

        private bool CanUseKnight() => HasLivingKnight() && _input != null && _input.isActiveAndEnabled && _input.inputIsActive
            && !GameManager.Data.GetStatusEffects(_knight.Actor.Hash).BlocksActions;

        private bool TryReadSource(ExpeditionFastTravelPoint3D source) => OwnsPoint(source)
            && source.TryGetComponent(out NpcInteraction3D interaction) && interaction.InteractionType == InteractionType.SavePoint
            && interaction.TryGetDistanceSquared(_knight, out _);

        private bool TryFindDestination(string pointId, out Destination result)
        {
            result = default;
            if (string.IsNullOrWhiteSpace(pointId)) { return false; }
            bool found = false;
            foreach (Destination destination in destinations)
            {
                if (!string.Equals(destination.pointId, pointId, StringComparison.Ordinal)) { continue; }
                if (found) { return false; }
                found = true;
                result = destination;
            }
            return found;
        }

        private Scene GetDestinationScene(Destination destination) => string.IsNullOrWhiteSpace(destination.areaScenePath)
            ? gameObject.scene : GameManager.LevelStreaming?.GetLoadedAreaByPath(gameObject.scene, destination.areaScenePath) ?? default;

        private bool IsVisited(Destination destination) => GameManager.Flags is FlagManager flags
            && (flags.GetGlobalFlag(VisitKey(destination))
                || flags.GetGlobalFlag(k_VisitPrefix + ExpeditionSceneLoading.CanonicalPath(gameObject.scene.path)
                    + "#" + destination.pointId));

        private static string VisitKey(Destination destination) => k_VisitPrefix + destination.pointId;
    }
}
