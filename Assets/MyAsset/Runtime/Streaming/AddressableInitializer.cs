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

        private void Start() => PreloadAsync().Forget();

        private async UniTask PreloadAsync()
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

        public UniTask<VisualTreeAsset> LoadMapTemplateAsync() => LoadStartupAssetAsync<VisualTreeAsset>(k_MapAddress);

        /// <summary>起動時に利用する素材を所有者の寿命まで保持する。</summary>
        public async UniTask<T> LoadStartupAssetAsync<T>(string address) where T : UnityEngine.Object
        {
            await InitializeAsync();
            await _startup.Load(address, () => Addressables.LoadAssetAsync<T>(address));
            if (TryGetStartupAsset(address, out T asset)) { return asset; }
            throw new InvalidOperationException($"Startup asset '{address}' is unavailable as {typeof(T).Name}.");
        }

        public bool TryGetStartupAsset<T>(string address, out T asset) where T : UnityEngine.Object
            => _startup.TryGetAsset(address, out asset);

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
