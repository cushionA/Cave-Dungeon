using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Game.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public partial class LevelStreamingController
    {
        [Serializable]
        private struct StageAssets
        {
            public string scenePath;
            public string stageId;
        }

        [SerializeField, Tooltip("設定するとシーン登録と区画素材IDをカタログから自動展開する（stageAssets が空のとき）。")]
        private ExpeditionWorldCatalog worldCatalog;
        [SerializeField] private StageAssets[] stageAssets = Array.Empty<StageAssets>();
        private readonly Dictionary<string, string> _heldStageIds = new();
        private AddressableInitializer _addressables;
        private Scene _stageOrigin;
        private bool _waitingForStageOrigin;
        private bool _retiringStageAssets;
        private bool _catalogRegistered;
        private UniTask _assetLoad;
        private string _preparingArea;
        private AsyncOperationHandle<SceneInstance> _stageSceneLoad;
        private AsyncOperationHandle<SceneInstance> _stageSceneUnload;
        private readonly Dictionary<Scene, AsyncOperationHandle<SceneInstance>> _stageSceneHandles = new();
        private int _retiringStageSceneCount;

#if UNITY_INCLUDE_TESTS
        internal Func<string, AsyncOperationHandle<SceneInstance>> LoadAddressableStageSceneForTest { private get; set; }
        internal void RetirePendingStageSceneForTest() => RetireStageSceneLoad();
        internal void SetWorldCatalogForTest(ExpeditionWorldCatalog catalog)
        {
            UnregisterWorldCatalog();
            worldCatalog = catalog;
            stageAssets = Array.Empty<StageAssets>();
        }
        internal int StageAssetCountForTest => stageAssets != null ? stageAssets.Length : 0;
#endif

        internal void ResolveStageAssetsFromCatalog()
        {
            if (worldCatalog == null) { return; }
            if (!_catalogRegistered)
            {
                ExpeditionSceneLoading.RegisterCatalog(worldCatalog);
                _catalogRegistered = true;
            }
            if (stageAssets != null && stageAssets.Length > 0) { return; }
            IReadOnlyList<ExpeditionStageEntry> entries = worldCatalog.Stages;
            List<StageAssets> resolved = new List<StageAssets>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                ExpeditionStageEntry entry = entries[i];
                if (entry.isPersistentHub || string.IsNullOrWhiteSpace(entry.scenePath)
                    || string.IsNullOrWhiteSpace(entry.stageId)) { continue; }
                resolved.Add(new StageAssets
                {
                    scenePath = entry.scenePath.Trim(),
                    stageId = entry.stageId.Trim(),
                });
            }
            stageAssets = resolved.ToArray();
        }

        // 保存地点から読み込める区画は、起動した遠征に登録されたものに限る。
        internal bool IsRegisteredStage(string path)
        {
            foreach (StageAssets stage in stageAssets)
            {
                if (stage.scenePath == path) { return true; }
            }
            return false;
        }

        private void UnregisterWorldCatalog()
        {
            if (!_catalogRegistered) { return; }
            _catalogRegistered = false;
            ExpeditionSceneLoading.UnregisterCatalog(worldCatalog);
        }

        private bool BeginStagePreparation(string sceneName)
        {
            string path = GetSceneKey(sceneName);
            foreach (StageAssets stage in stageAssets)
            {
                if (stage.scenePath != path) { continue; }
                if (_addressables == null || string.IsNullOrWhiteSpace(stage.stageId))
                {
                    HandleLoadFailure(sceneName, "Missing Addressables owner or stage ID.");
                    return true;
                }
                _heldStageIds.Add(sceneName, stage.stageId);
                _preparingArea = sceneName;
                _assetLoad = _addressables.PreloadPassageAsync(stage.stageId);
                return true;
            }
            return false;
        }

        private void AdvanceStagePreparation()
        {
            if (_preparingArea == null || _assetLoad.Status == UniTaskStatus.Pending) { return; }
            string sceneName = _preparingArea;
            _preparingArea = null;
            UniTask completed = _assetLoad;
            _assetLoad = default;
            try { completed.GetAwaiter().GetResult(); }
            catch (Exception error)
            {
                HandleLoadFailure(sceneName, error.Message);
                return;
            }
            EntryTrace?.Mark("material-ready");
            StartSceneLoad(sceneName);
        }

        private void StartStageSceneLoad(string sceneName, string path)
        {
            try
            {
                _stageSceneLoad = LoadAddressableStageScene(path);
                _loadOperationScene = sceneName;
            }
            catch (Exception error)
            {
                HandleLoadFailure(sceneName, error.Message);
            }
        }

        private AsyncOperationHandle<SceneInstance> LoadAddressableStageScene(string path)
        {
#if UNITY_INCLUDE_TESTS
            if (LoadAddressableStageSceneForTest != null) { return LoadAddressableStageSceneForTest(path); }
#endif
            return Addressables.LoadSceneAsync(path, new LoadSceneParameters(LoadSceneMode.Additive),
                SceneReleaseMode.OnlyReleaseSceneOnHandleRelease);
        }

        private void AdvanceStageSceneOperations()
        {
            if (_stageSceneLoad.IsValid() && _stageSceneLoad.IsDone)
            {
                AsyncOperationHandle<SceneInstance> handle = _stageSceneLoad;
                string sceneName = _loadOperationScene;
                _stageSceneLoad = default;
                _loadOperationScene = null;
                Scene scene = handle.Result.Scene;
                if (handle.Status == AsyncOperationStatus.Succeeded && scene.isLoaded
                    && string.Equals(scene.path, GetSceneKey(sceneName), StringComparison.OrdinalIgnoreCase))
                {
                    _stageSceneHandles.Add(scene, handle);
                    _loadingArea = scene;
                    HandleLoadComplete(sceneName);
                }
                else
                {
                    string reason = handle.OperationException?.Message;
                    BeginRetiredStageLoadRelease(handle);
                    HandleLoadFailure(sceneName, reason);
                }
            }

            if (_stageSceneUnload.IsValid() && _stageSceneUnload.IsDone)
            {
                string sceneName = _unloadOperationScene;
                _unloadOperationScene = null;
                ReleasePendingStageUnload();
                _orchestrator.NotifyUnloadComplete(sceneName);
            }
        }

        private bool StartStageSceneUnload(Scene scene, string sceneName)
        {
            if (!_stageSceneHandles.Remove(scene, out var handle)) { return false; }
            _unloadOperationScene = sceneName;
            _stageSceneUnload = Addressables.UnloadSceneAsync(handle, autoReleaseHandle: false);
            return true;
        }

        private void ReleasePendingStageUnload()
        {
            if (!_stageSceneUnload.IsValid()) { return; }
            AsyncOperationHandle<SceneInstance> handle = _stageSceneUnload;
            _stageSceneUnload = default;
            if (handle.IsDone) { Addressables.Release(handle); }
            else { handle.Completed += AddressablesReleaseScene; }
        }

        private static void AddressablesReleaseScene(AsyncOperationHandle<SceneInstance> handle) => Addressables.Release(handle);

        private void RetireStageSceneLoad()
        {
            if (!_stageSceneLoad.IsValid()) { return; }
            AsyncOperationHandle<SceneInstance> handle = _stageSceneLoad;
            string sceneName = _loadOperationScene;
            _stageSceneLoad = default;
            _loadOperationScene = null;
            ReleaseStageAssets(sceneName);
            _orchestrator.NotifyLoadFailed(sceneName);
            // 進行中のロードは止めず、完了したシーンだけを利用可能にせずに解放する。
            BeginRetiredStageLoadRelease(handle);
        }

        private void BeginRetiredStageLoadRelease(AsyncOperationHandle<SceneInstance> handle)
        {
            if (!handle.IsValid()) { return; }
            _retiringStageSceneCount++;
            if (handle.IsDone) { ReleaseRetiredStageLoad(handle); }
            else { handle.Completed += ReleaseRetiredStageLoad; }
        }

        private void ReleaseRetiredStageLoad(AsyncOperationHandle<SceneInstance> handle)
        {
            if (handle.IsValid() && handle.Status == AsyncOperationStatus.Succeeded && handle.Result.Scene.isLoaded)
            {
                try
                {
                    Addressables.UnloadSceneAsync(handle, autoReleaseHandle: false).Completed += FinishRetiredStageOperation;
                    return;
                }
                catch (Exception error) { Debug.LogException(error, this); }
            }
            FinishRetiredStageOperation(handle);
        }

        private void FinishRetiredStageOperation(AsyncOperationHandle<SceneInstance> operation)
        {
            try
            {
                if (operation.IsValid()) { Addressables.Release(operation); }
            }
            finally { _retiringStageSceneCount--; }
        }

        private void UnloadRetiredStageArea(Scene scene)
        {
            if (!_stageSceneHandles.Remove(scene, out var handle)) { return; }
            BeginRetiredStageLoadRelease(handle);
        }

        private bool ApplyStageMaterial(string sceneName, Scene scene)
        {
            if (!_heldStageIds.TryGetValue(sceneName, out string stageId)) { return true; }
            if (_addressables == null || !_addressables.TryGetStageMaterial(stageId, out Material material)) { return false; }
            return UpdateStageFloors(scene, material, stageId);
        }

        private static bool UpdateStageFloors(Scene scene, Material material, string stageId = null)
        {
            ExpeditionStageFloor3D.Wind wind = LongExpeditionRoute.TryGetIndex(stageId, out int index)
                ? new ExpeditionStageFloor3D.Wind(index) : null;
            bool found = false;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (!root.TryGetComponent(out ExpeditionStageFloor3D floor)) { continue; }
                if (material != null) { floor.Apply(material, wind); }
                else { floor.Retire(); }
                found = true;
            }
            return found;
        }

        private void ReleaseStageAssets(string sceneName)
        {
            if (_heldStageIds.Remove(sceneName, out string stageId) && !_heldStageIds.ContainsValue(stageId) && _addressables != null)
            {
                _addressables.ReleaseStage(stageId);
            }
        }

        private void RetireStageAreas()
        {
            if (_heldStageIds.Count == 0 || _retiringStageAssets) { return; }
            _retiringStageAssets = true;
            if (_preparingArea != null)
            {
                string preparing = _preparingArea;
                _preparingArea = null;
                ReleaseStageAssets(preparing);
                // 退場直前に完了した取得結果もここで回収する。
                _assetLoad.Forget();
                _assetLoad = default;
                _orchestrator.NotifyLoadFailed(preparing);
            }
            RetireStageSceneLoad();
            foreach (KeyValuePair<Scene, string> area in new List<KeyValuePair<Scene, string>>(_streamedScenes))
            {
                if (!_heldStageIds.ContainsKey(area.Value)) { continue; }
                // 退役後の床には移動できない。Unity の非同期アンロード完了通知より先に利用権を外す。
                _streamedScenes.Remove(area.Key);
                _orchestrator.ForgetUnloadedArea(area.Value);
                if (area.Key.isLoaded) { UpdateStageFloors(area.Key, null); }
                ReleaseStageAssets(area.Value);
                if (area.Value != _unloadOperationScene) { UnloadRetiredStageArea(area.Key); }
            }
            _retiringStageAssets = false;
        }

        private static void UnloadRetiredArea(Scene scene)
        {
            if (scene.IsValid() && scene.isLoaded) { SceneManager.UnloadSceneAsync(scene); }
        }
    }
}
