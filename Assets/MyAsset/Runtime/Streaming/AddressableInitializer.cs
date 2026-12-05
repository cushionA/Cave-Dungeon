using System;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UIElements;
using Cysharp.Threading.Tasks;

namespace Game.Runtime
{
    /// <summary>起動時と区画別のAddressablesロードを所有する。</summary>
    public class AddressableInitializer : MonoBehaviour
    {
        private const string k_MapAddress = "ui/map/expedition-world-map";

        [Header("Preload Settings")]
        [Tooltip("起動時にプリロードするラベル")]
        [SerializeField] private string[] _preloadLabels = { "preload" };

        private readonly AddressablePreloadScope _startup = new();
        private readonly AddressablePreloadScope _stages = new();

        internal event Action StagesRetiring;
        private bool _initialized;

        private async void Start()
        {
            try
            {
                await InitializeAsync();
                UniTask[] tasks = new UniTask[_preloadLabels.Length];
                for (int i = 0; i < _preloadLabels.Length; i++)
                {
                    tasks[i] = LoadStartupLabelAsync(_preloadLabels[i]);
                }
                await UniTask.WhenAll(tasks);
            }
            catch (OperationCanceledException) when (_startup.IsDisposed) { }
            catch (Exception error) { Debug.LogException(error, this); }
        }

        private async UniTask InitializeAsync()
        {
            if (_initialized) { return; }
            const string key = "initialize";
            await _startup.Load(key, () => Addressables.InitializeAsync(false));
            _initialized = true;
            _startup.Release(key);
        }

        private UniTask LoadStartupLabelAsync(string label) => _startup.Load("label:" + label,
            () => Addressables.LoadAssetsAsync<UnityEngine.Object>(label, false));

        public async UniTask<VisualTreeAsset> LoadMapTemplateAsync()
        {
            await InitializeAsync();
            await _startup.Load(k_MapAddress, () => Addressables.LoadAssetAsync<VisualTreeAsset>(k_MapAddress));
            if (_startup.TryGetAsset(k_MapAddress, out VisualTreeAsset map)) { return map; }
            throw new InvalidOperationException($"Expedition map template '{k_MapAddress}' is unavailable.");
        }

        /// <summary>区画の素材が利用可能になるまで待つ。同じ区画を複数箇所から待っても、その区画の所有者は1つ。</summary>
        public UniTask PreloadStageAsync(string stageId)
        {
            string label = "stage-" + stageId;
            return _stages.Load(label, () => Addressables.LoadAssetsAsync<UnityEngine.Object>(label, false));
        }

        internal UniTask PreloadPassageAsync(string stageId)
        {
            string address = FloorAddress(stageId);
            return UniTask.WhenAll(PreloadStageAsync(stageId),
                _stages.Load(address, () => Addressables.LoadAssetAsync<Material>(address)));
        }

        private static string FloorAddress(string stageId) => $"material/stage/{stageId}-floor";

        public bool TryGetStageMaterial(string stageId, out Material material) => _stages.TryGetAsset(FloorAddress(stageId), out material);

        /// <summary>区画の寿命を管理する呼び出し元が、全利用終了時に1回呼ぶ。取得中なら全待機者にキャンセルが届く。</summary>
        public void ReleaseStage(string stageId)
        {
            _stages.Release(FloorAddress(stageId));
            _stages.Release("stage-" + stageId);
        }

        private void OnDestroy()
        {
            try { StagesRetiring?.Invoke(); }
            finally
            {
                _stages.Dispose();
                _startup.Dispose();
            }
        }
    }
}
