using System;
using UnityEngine;
using UnityEngine.AddressableAssets;
using Cysharp.Threading.Tasks;

namespace Game.Runtime
{
    /// <summary>起動時と区画別のAddressablesロードを所有する。</summary>
    public class AddressableInitializer : MonoBehaviour
    {
        [Header("Preload Settings")]
        [Tooltip("起動時にプリロードするラベル")]
        [SerializeField] private string[] _preloadLabels = { "preload" };

        private readonly AddressablePreloadScope _startup = new();
        private readonly AddressablePreloadScope _stages = new();

        private async void Start()
        {
            try
            {
                const string init = "initialize";
                try { await _startup.Load(init, () => Addressables.InitializeAsync(false)); }
                finally { _startup.Release(init); }
                if (_startup.IsDisposed) { return; }
                var tasks = new UniTask[_preloadLabels.Length];
                for (int i = 0; i < _preloadLabels.Length; i++)
                {
                    string label = _preloadLabels[i];
                    tasks[i] = _startup.Load("label:" + label, () => Addressables.LoadAssetsAsync<UnityEngine.Object>(label, false));
                }
                await UniTask.WhenAll(tasks);
            }
            catch (OperationCanceledException) when (_startup.IsDisposed) { }
            catch (Exception error) { Debug.LogException(error, this); }
        }

        public UniTask PreloadStageAsync(string stageId) => _stages.Load(stageId,
            () => Addressables.LoadAssetsAsync<UnityEngine.Object>($"stage-{stageId}", false));

        public void ReleaseStage(string stageId) => _stages.Release(stageId);

        private void OnDestroy()
        {
            _startup.Dispose();
            _stages.Dispose();
        }
    }
}
