using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>持ち運べる技の表示素材を、個々の区画をまたいで世界の寿命まで保持する。</summary>
    internal sealed class AddressableCombatPrefabs3D : IDisposable
    {
        private const string k_PrefabLabel = "combat-presentation";
        private const string k_LocationsKey = "locations:combat-presentation";
        private const string k_ProjectileVisualLabel = "projectile-visual";
        private const string k_ProjectileLocationsKey = "locations:projectile-visual";
        // ResetPendingActivation で各ハンドルを解放してから一覧を消す。
        [NoAutoStaticsCleanup]
        private static readonly Dictionary<Scene, AddressableCombatPrefabs3D> s_PendingActivation = new();

        private readonly AddressablePreloadScope _scope = new();
        private readonly Dictionary<string, GameObject> _byGuid = new();
        private IReadOnlyList<GameObject> _projectileVisuals = Array.Empty<GameObject>();
        private bool _ready;

        internal bool IsDisposed => _scope.IsDisposed;
        internal bool IsReady => _ready;
        internal IReadOnlyList<GameObject> ProjectileVisuals => _projectileVisuals;

        internal static void OfferToWorld(Scene scene, AddressableCombatPrefabs3D ready)
        {
            s_PendingActivation.TryGetValue(scene, out AddressableCombatPrefabs3D previous);
            s_PendingActivation[scene] = ready;
            if (!ReferenceEquals(previous, ready)) { previous?.Dispose(); }
        }

        internal static AddressableCombatPrefabs3D ClaimForWorld(Scene scene)
            => s_PendingActivation.Remove(scene, out AddressableCombatPrefabs3D ready) ? ready : null;

        internal static void ReleaseUnclaimed(Scene scene, AddressableCombatPrefabs3D offered)
        {
            // 古い有効化処理が完了しても、同じシーンへの新しい引き渡しには触れない。
            if (!s_PendingActivation.TryGetValue(scene, out AddressableCombatPrefabs3D pending)
                || !ReferenceEquals(pending, offered)) { return; }
            s_PendingActivation.Remove(scene);
            pending.Dispose();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPendingActivation()
        {
            foreach (AddressableCombatPrefabs3D ready in s_PendingActivation.Values) { ready.Dispose(); }
            s_PendingActivation.Clear();
        }

        internal async UniTask PreloadAsync()
        {
            if (_ready) { return; }
            await UniTask.WhenAll(
                _scope.Load(k_LocationsKey, () => Addressables.LoadResourceLocationsAsync(k_PrefabLabel, typeof(GameObject))),
                _scope.Load(k_ProjectileLocationsKey, () => Addressables.LoadResourceLocationsAsync(k_ProjectileVisualLabel, typeof(GameObject))));
            if (!_scope.TryGetResult(k_LocationsKey, out IList<IResourceLocation> locations)) { return; }

            UniTask[] loads = new UniTask[locations.Count];
            for (int i = 0; i < locations.Count; i++)
            {
                IResourceLocation location = locations[i];
                loads[i] = _scope.Load(location.InternalId, () => Addressables.LoadAssetAsync<GameObject>(location));
            }
            await UniTask.WhenAll(loads);
            if (_scope.TryGetResult(k_ProjectileLocationsKey, out IList<IResourceLocation> projectileLocations))
            {
                List<GameObject> visuals = new(projectileLocations.Count);
                foreach (IResourceLocation location in projectileLocations)
                {
                    if (_scope.TryGetAsset(location.InternalId, out GameObject prefab) && !visuals.Contains(prefab))
                    {
                        visuals.Add(prefab);
                    }
                }
                _projectileVisuals = visuals;
            }
            _ready = true;
        }

        internal GameObject Resolve(string guid, GameObject directPrefab)
        {
            if (string.IsNullOrEmpty(guid)) { return directPrefab; }
            if (!_ready) { return null; }
            if (_byGuid.TryGetValue(guid, out GameObject prefab)) { return prefab; }

            // AssetReference のGUIDとラベルは同じロケーションを指す。アドレス名やPrefab名は変更できる。
            foreach (IResourceLocator locator in Addressables.ResourceLocators)
            {
                if (!locator.Locate(guid, typeof(GameObject), out IList<IResourceLocation> locations)) { continue; }
                for (int i = 0; i < locations.Count; i++)
                {
                    if (!_scope.TryGetAsset(locations[i].InternalId, out prefab)) { continue; }
                    _byGuid.Add(guid, prefab);
                    return prefab;
                }
            }

            _byGuid.Add(guid, null);
            return null;
        }

        internal async UniTask ReleaseAfterDestroyAsync()
        {
            // Object.Destroy が区画内インスタンスを処理するまで取得ハンドルを保持する。
            if (Application.isPlaying) { await UniTask.NextFrame(); }
            Dispose();
        }

        public void Dispose()
        {
            _ready = false;
            _byGuid.Clear();
            _projectileVisuals = Array.Empty<GameObject>();
            _scope.Dispose();
        }
    }
}
