using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.InputSystem;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>探索側の騎士を残したまま、加算ロードするイベントとの入退場を管理する。</summary>
    [DisallowMultipleComponent]
    public sealed class ExpeditionEventEntry3D : MonoBehaviour
    {
        private static ExpeditionEventEntry3D s_Active;

        [SerializeField] private CharacterActor3D knight;
        [SerializeField, Tooltip("イベントの sister 役に割り当てる探索中のシスター。空・消滅中ならその役のトラックは何もしない。")]
        private CharacterActor3D sister;
        [SerializeField] private Camera gameplayCamera;
        [SerializeField] private string eventScenePath;
        [SerializeField, Tooltip("周回内で再生済みかを保存するキー。空なら現在のシーン内だけ保持する。")]
        private string completionFlag;

        private readonly List<InputAction> _enabledActions = new List<InputAction>();
        private PlayerInput _input;
        private InputActionAsset _inputAsset;
        private InputActionMap _priorMap;
        private ActorRef _owner;
        private SaveManager _saves;
        private AsyncOperationHandle<SceneInstance> _addressableScene;
        private bool _loading;
        private Scene _eventScene;
        private ExpeditionEventPlayback3D _playback;
        private NpcInteraction3D _hiddenInteraction;
        private bool _completedInScene;
        private bool _cameraWasEnabled;
        private bool _cameraSuspended;
        private bool _closing;
        private string _loadingPath;

#if UNITY_INCLUDE_TESTS
        internal Func<IResourceLocation, AsyncOperationHandle<SceneInstance>> LoadAddressableSceneForTest { private get; set; }
#endif

        public bool IsPlaying => ReferenceEquals(s_Active, this);
        /// <summary>いずれかの入口のイベントが再生中（読み込み・終了処理を含む）か。</summary>
        public static bool IsAnyPlaying => !ReferenceEquals(s_Active, null);
        public bool HasCompleted => !string.IsNullOrWhiteSpace(completionFlag) && GameManager.Flags != null
            ? GameManager.Flags.GetGlobalFlag(completionFlag) : _completedInScene;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetActive() => s_Active = null;

        private void OnEnable() => BindSaveState();

        private void Start() => BindSaveState();

        public void Play() => TryPlay();

        public bool TryPlay()
        {
            if (!isActiveAndEnabled || !ReferenceEquals(s_Active, null) || HasCompleted || knight == null || !knight.IsAlive
                || knight.gameObject.scene != gameObject.scene || gameplayCamera == null
                || gameplayCamera.gameObject.scene != gameObject.scene || !knight.TryGetComponent(out PlayerInput input)
                || !input.isActiveAndEnabled || !input.inputIsActive || input.actions == null
                || input.currentActionMap == null || input.currentActionMap.name != "Player" || !input.currentActionMap.enabled
                || string.IsNullOrWhiteSpace(eventScenePath)
                // 同じ部屋で遭遇戦が続いている間はイベントを始めない。
                || EncounterSession3D.IsRunningIn(gameObject.scene))
            {
                return false;
            }

            string path = ExpeditionSceneLoading.CanonicalPath(eventScenePath);
            bool useCatalog = ExpeditionSceneLoading.IsCatalogScene(path);
            int index = useCatalog ? -1 : SceneUtility.GetBuildIndexByScenePath(path);
            if (!useCatalog && (index < 0 || !Application.CanStreamedLevelBeLoaded(index)))
            {
                return false;
            }
            if (!useCatalog) { path = SceneUtility.GetScenePathByBuildIndex(index); }
            if (HasSceneInstance(path)) { return false; }

            s_Active = this;
            _loading = true;
            _loadingPath = path;
            _owner = knight.Actor;
            _input = input;
            _inputAsset = input.actions;
            _priorMap = input.currentActionMap;
            _cameraWasEnabled = gameplayCamera.enabled;
            foreach (InputAction action in _priorMap.actions)
            {
                if (action.enabled) { _enabledActions.Add(action); }
            }
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            BindSaveState();
            input.DeactivateInput();

            if (_closing)
            {
                FinishSceneLoad(default);
                return false;
            }
            try
            {
                if (useCatalog)
                {
                    Addressables.LoadResourceLocationsAsync(path, typeof(SceneInstance)).Completed += OnEventLocation;
                    return true;
                }
                int previousCount = SceneManager.sceneCount;
                AsyncOperation operation = SceneManager.LoadSceneAsync(index, LoadSceneMode.Additive);
                if (operation != null)
                {
                    _eventScene = LevelStreamingController.FindNewlyAddedArea(previousCount, path);
                    operation.completed += OnNativeLoaded;
                    return true;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            FinishSceneLoad(default);
            return false;
        }

        private static bool HasSceneInstance(string path)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (string.Equals(SceneManager.GetSceneAt(i).path, path, StringComparison.OrdinalIgnoreCase)) { return true; }
            }
            return false;
        }

        public void Skip()
        {
            if (_playback != null && !_closing) { _playback.Finish(); }
        }

        private void Update()
        {
            if (IsPlaying && !_closing && (knight == null || !knight.IsAlive || knight.Actor != _owner))
            {
                RequestReturn(false);
            }
        }

        private void OnDisable()
        {
            if (IsPlaying) { RequestReturn(false); }
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
            _saves = null;
        }

        private void BindSaveState()
        {
            SaveManager saves = GameManager.Saves;
            if (_saves != saves)
            {
                if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
                _saves = saves;
                if (_saves != null) { _saves.Loaded += OnSaveLoaded; }
            }
            UpdateInteraction();
        }

        private void OnSaveLoaded(int _)
        {
            RequestReturn(false);
            UpdateInteraction();
        }

        private void UpdateInteraction()
        {
            if (HasCompleted)
            {
                if (TryGetComponent(out NpcInteraction3D interaction) && interaction.enabled)
                {
                    _hiddenInteraction = interaction;
                    interaction.enabled = false;
                }
            }
            else if (_hiddenInteraction != null)
            {
                _hiddenInteraction.enabled = true;
                _hiddenInteraction = null;
            }
        }

        private void OnEventLocation(AsyncOperationHandle<IList<IResourceLocation>> operation)
        {
            try
            {
                if (!_closing && operation.Status == AsyncOperationStatus.Succeeded && operation.Result.Count == 1
                    && !HasSceneInstance(_loadingPath))
                {
                    _addressableScene = LoadAddressableScene(operation.Result[0]);
                    _addressableScene.Completed += OnAddressableLoaded;
                    return;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            finally { Addressables.Release(operation); }
            FinishSceneLoad(default);
        }

        private AsyncOperationHandle<SceneInstance> LoadAddressableScene(IResourceLocation location)
        {
#if UNITY_INCLUDE_TESTS
            if (LoadAddressableSceneForTest != null) { return LoadAddressableSceneForTest(location); }
#endif
            return Addressables.LoadSceneAsync(location, new LoadSceneParameters(LoadSceneMode.Additive),
                SceneReleaseMode.OnlyReleaseSceneOnHandleRelease);
        }

        private void OnNativeLoaded(AsyncOperation operation)
        {
            operation.completed -= OnNativeLoaded;
            FinishSceneLoad(_eventScene);
        }

        private void OnAddressableLoaded(AsyncOperationHandle<SceneInstance> operation)
        {
            if (operation.Status == AsyncOperationStatus.Succeeded)
            {
                FinishSceneLoad(operation.Result.Scene);
                return;
            }

            _addressableScene = default;
            _loading = false;
            try { Addressables.Release(operation); }
            finally { ReturnToExploration(); }
        }

        private void FinishSceneLoad(Scene scene)
        {
            _loading = false;
            _eventScene = scene;
            if (_closing) { BeginUnload(); return; }
            if (this == null || !isActiveAndEnabled || !_eventScene.isLoaded
                || !string.Equals(_eventScene.path, _loadingPath, StringComparison.OrdinalIgnoreCase)
                || knight == null || !knight.IsAlive || knight.Actor != _owner || gameplayCamera == null)
            {
                RequestReturn(false);
                return;
            }

            foreach (GameObject root in _eventScene.GetRootGameObjects())
            {
                if (!root.TryGetComponent(out ExpeditionEventPlayback3D candidate)) { continue; }
                if (_playback != null)
                {
                    RequestReturn(false);
                    return;
                }
                _playback = candidate;
            }
            if (_playback == null)
            {
                RequestReturn(false);
                return;
            }

            _cameraSuspended = true;
            gameplayCamera.enabled = false;
            _playback.AssignCast(ExpeditionEventPlayback3D.k_KnightRole, knight);
            _playback.AssignCast(ExpeditionEventPlayback3D.k_SisterRole, sister != null && sister.IsAlive ? sister : null);
            _playback.Finished += OnPlaybackFinished;
            if (!_playback.TryBegin()) { RequestReturn(false); }
        }

        private void OnPlaybackFinished() => RequestReturn(true);

        private void RequestReturn(bool completed)
        {
            if (!IsPlaying || _closing) { return; }
            _closing = true;
            if (completed)
            {
                _completedInScene = true;
                if (!string.IsNullOrWhiteSpace(completionFlag)) { GameManager.Flags?.SetGlobalFlag(completionFlag, true); }
                UpdateInteraction();
            }
            EndPresentation();
            if (!_loading) { BeginUnload(); }
        }

        private void EndPresentation()
        {
            if (_playback != null)
            {
                _playback.Finished -= OnPlaybackFinished;
                _playback.EndPresentation();
                _playback = null;
            }
            if (_cameraSuspended && gameplayCamera != null) { gameplayCamera.enabled = _cameraWasEnabled; }
            _cameraSuspended = false;
        }

        private void BeginUnload()
        {
            if (!IsPlaying) { return; }
            if (_addressableScene.IsValid())
            {
                AsyncOperationHandle<SceneInstance> handle = _addressableScene;
                _addressableScene = default;
                if (_eventScene.isLoaded && SceneManager.sceneCount > 1)
                {
                    Addressables.UnloadSceneAsync(handle, autoReleaseHandle: false).Completed += OnAddressableUnloaded;
                    return;
                }
                Addressables.Release(handle);
                ReturnToExploration();
                return;
            }
            if (_eventScene.isLoaded && SceneManager.sceneCount > 1)
            {
                try
                {
                    AsyncOperation unload = SceneManager.UnloadSceneAsync(_eventScene);
                    if (unload != null)
                    {
                        unload.completed += OnUnloaded;
                        return;
                    }
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            ReturnToExploration();
        }

        private void OnSceneUnloaded(Scene scene)
        {
            if (scene == _eventScene && !_closing)
            {
                RequestReturn(false);
            }
        }

        private void OnUnloaded(AsyncOperation operation)
        {
            operation.completed -= OnUnloaded;
            ReturnToExploration();
        }

        private void OnAddressableUnloaded(AsyncOperationHandle<SceneInstance> operation)
        {
            Addressables.Release(operation);
            ReturnToExploration();
        }

        private void ReturnToExploration()
        {
            if (!IsPlaying) { return; }
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            EndPresentation();
            RestoreInput();
            _enabledActions.Clear();
            _input = null;
            _inputAsset = null;
            _priorMap = null;
            _owner = default;
            _eventScene = default;
            _loadingPath = null;
            _closing = false;
            s_Active = null;
        }

        private void RestoreInput()
        {
            if (_input == null || !_input.isActiveAndEnabled || _input.actions != _inputAsset
                || knight == null || knight.Actor != _owner) { return; }

            if (_input.currentActionMap != _priorMap) { _input.currentActionMap = _priorMap; }
            _input.ActivateInput();
            foreach (InputAction action in _priorMap.actions)
            {
                bool enabled = _enabledActions.Contains(action);
                if (enabled && !action.enabled) { action.Enable(); }
                if (!enabled && action.enabled) { action.Disable(); }
            }
        }
    }
}
