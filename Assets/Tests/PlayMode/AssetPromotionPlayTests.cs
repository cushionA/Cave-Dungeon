#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class AssetPromotionPlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredAddressables_PromotedVisualMaterialAndAnimationResolveTheirOriginalGuids()
        {
            yield return CheckAsset<GameObject>("8d72baa093d74419a1b915c6daecb831", "combat/summon/cave-sentinel-body");
            yield return CheckAsset<Material>("a7f77e43ece7bb2c0a8f2ab244e94c6c");
            yield return CheckAsset<AnimationClip>("fd16ad04022e1a1518927215f9e0b503");
        }

        private static IEnumerator CheckAsset<T>(string guid, string address = null) where T : Object
        {
            var handle = Addressables.LoadAssetAsync<T>(guid);
            try
            {
                yield return handle;
                Assert.AreEqual(AsyncOperationStatus.Succeeded, handle.Status, guid);
                Assert.IsNotNull(handle.Result, guid);
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Assert.IsNotEmpty(path, guid);
                // ビルド済みバンドルと Editor の直接ロードは同じインスタンスとは限らない。
                T expected = AssetDatabase.LoadAssetAtPath<T>(path);
                Assert.IsNotNull(expected, path);
                Assert.AreEqual(expected.name, handle.Result.name, guid);
                if (address != null)
                {
                    var byAddress = Addressables.LoadAssetAsync<T>(address);
                    try
                    {
                        yield return byAddress;
                        Assert.AreEqual(AsyncOperationStatus.Succeeded, byAddress.Status, address);
                        Assert.AreSame(handle.Result, byAddress.Result, address);
                    }
                    finally { Addressables.Release(byAddress); }
                }
            }
            finally { Addressables.Release(handle); }
        }
    }
}
#endif
