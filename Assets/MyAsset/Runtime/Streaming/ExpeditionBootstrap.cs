using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>Playerの起動シーンから遠征タイトルを開く。</summary>
    [DisallowMultipleComponent]
    public sealed class ExpeditionBootstrap : MonoBehaviour
    {
        private void Start()
        {
#if CAVE_LONG_EXPEDITION
            const string title = ExpeditionSceneLoading.LongTitlePath;
#else
            const string title = ExpeditionSceneLoading.TitlePath;
#endif
            AsyncOperationHandle<SceneInstance> load = Addressables.LoadSceneAsync(title, LoadSceneMode.Single);
            load.Completed += OnTitleLoaded;
        }

        private static void OnTitleLoaded(AsyncOperationHandle<SceneInstance> load)
        {
            if (load.Status == AsyncOperationStatus.Succeeded) { return; }
            Debug.LogError($"遠征タイトルを開けません: {load.OperationException?.Message}");
            Addressables.Release(load);
        }
    }
}
