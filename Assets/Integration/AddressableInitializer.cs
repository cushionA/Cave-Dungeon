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

        /// <summary>区画の素材が利用可能になるまで待つ。同じ区画を複数箇所から待っても、その区画の所有者は1つ。</summary>
        public UniTask PreloadStageAsync(string stageId) => _stages.Load(stageId,
            () => Addressables.LoadAssetsAsync<UnityEngine.Object>($"stage-{stageId}", false));

        /// <summary>区画の寿命を管理する呼び出し元が、全利用終了時に1回呼ぶ。取得中なら全待機者にキャンセルが届く。</summary>
        public void ReleaseStage(string stageId) => _stages.Release(stageId);

        private void OnDestroy()
        {
            _startup.Dispose();
            _stages.Dispose();
        }
    }
}
