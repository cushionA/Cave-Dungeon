using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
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

        [SerializeField] private StageAssets[] stageAssets = Array.Empty<StageAssets>();
        private readonly Dictionary<string, string> _heldStageIds = new();
        private AddressableInitializer _addressables;
        private Scene _stageOrigin;
        private bool _waitingForStageOrigin;
        private bool _retiringStageAssets;
        private UniTask _assetLoad;
        private string _preparingArea;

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
            StartSceneLoad(sceneName);
        }

        private bool ApplyStageMaterial(string sceneName, Scene scene)
        {
            if (!_heldStageIds.TryGetValue(sceneName, out string stageId)) { return true; }
            if (_addressables == null || !_addressables.TryGetStageMaterial(stageId, out Material material)) { return false; }
            return UpdateStageFloors(scene, material);
        }

        private static bool UpdateStageFloors(Scene scene, Material material)
        {
            bool found = false;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (!root.TryGetComponent(out ExpeditionStageFloor3D floor)) { continue; }
                if (material != null) { floor.Apply(material); }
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
            // Unity の加算ロードは取り消せない。元の遠征が消えたら自身が取得したインスタンスだけを片付ける。
            if (_loadOperation != null && _heldStageIds.ContainsKey(_loadOperationScene))
            {
                Scene loading = _loadingArea;
                _loadOperation.completed += _ => UnloadRetiredArea(loading);
                ReleaseStageAssets(_loadOperationScene);
                _orchestrator.NotifyLoadFailed(_loadOperationScene);
                _loadOperation = null;
                _loadOperationScene = null;
                _loadingArea = default;
            }
            foreach (KeyValuePair<Scene, string> area in new List<KeyValuePair<Scene, string>>(_streamedScenes))
            {
                if (!_heldStageIds.ContainsKey(area.Value)) { continue; }
                // 退役後の床には移動できない。Unity の非同期アンロード完了通知より先に利用権を外す。
                _streamedScenes.Remove(area.Key);
                _orchestrator.ForgetUnloadedArea(area.Value);
                if (area.Key.isLoaded) { UpdateStageFloors(area.Key, null); }
                ReleaseStageAssets(area.Value);
                if (area.Value != _unloadOperationScene) { UnloadRetiredArea(area.Key); }
            }
            _retiringStageAssets = false;
        }

        private static void UnloadRetiredArea(Scene scene)
        {
            if (scene.IsValid() && scene.isLoaded) { SceneManager.UnloadSceneAsync(scene); }
        }
    }
}
