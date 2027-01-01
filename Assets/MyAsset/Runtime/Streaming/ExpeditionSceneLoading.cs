using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    [NoAutoStaticsCleanup]
    internal static class ExpeditionSceneLoading
    {
        internal const string TitlePath = "Assets/Scenes/ExpeditionTitle.unity";
        internal const string TrainingPath = "Assets/Scenes/LongExpeditionTutorial.unity";
        internal const string LongTitlePath = "Assets/Scenes/LongExpeditionTitle.unity";

        private struct CatalogRegistration
        {
            public ExpeditionWorldCatalog catalog;
            public int refCount;
        }

        private static readonly List<CatalogRegistration> s_RegisteredCatalogs = new List<CatalogRegistration>();
        private static readonly List<string> s_DynamicCatalogPaths = new List<string>();

        // 既存の通常遠征・暁鐘 72 区画の互換用既定リスト。本番の新規ステージは ExpeditionWorldCatalog から動的登録する。
        private static readonly string[] s_CatalogPaths =
        {
            "Assets/Scenes/ExpeditionMock3DScene.unity",
            "Assets/Scenes/ExpeditionEvent3DScene.unity",
            "Assets/Scenes/BossArena3DTestScene.unity",
            "Assets/Scenes/StreamingAreaA3DTestScene.unity",
            "Assets/Scenes/StreamingAreaB3DTestScene.unity",
            "Assets/Scenes/ExpeditionEchoGrotto3D.unity",
            TitlePath,
            LongTitlePath,
            TrainingPath,
            "Assets/Scenes/LongExpedition3D.unity",
            "Assets/Scenes/LongExpedition/Reach01.unity",
            "Assets/Scenes/LongExpedition/Reach02.unity",
            "Assets/Scenes/LongExpedition/Reach03.unity",
            "Assets/Scenes/LongExpedition/Reach04.unity",
            "Assets/Scenes/LongExpedition/Reach05.unity",
            "Assets/Scenes/LongExpedition/Reach06.unity",
            "Assets/Scenes/LongExpedition/Reach07.unity",
            "Assets/Scenes/LongExpedition/Reach08.unity",
            "Assets/Scenes/LongExpedition/Reach09.unity",
            "Assets/Scenes/LongExpedition/Reach10.unity",
            "Assets/Scenes/LongExpedition/Reach11.unity",
            "Assets/Scenes/LongExpedition/Reach12.unity",
            "Assets/Scenes/LongExpedition/Reach13.unity",
            "Assets/Scenes/LongExpedition/Reach14.unity",
            "Assets/Scenes/LongExpedition/Reach15.unity",
            "Assets/Scenes/LongExpedition/Reach16.unity",
            "Assets/Scenes/LongExpedition/Reach17.unity",
            "Assets/Scenes/LongExpedition/Reach18.unity",
            "Assets/Scenes/LongExpedition/Reach19.unity",
            "Assets/Scenes/LongExpedition/Reach20.unity",
            "Assets/Scenes/LongExpedition/Reach21.unity",
            "Assets/Scenes/LongExpedition/Reach22.unity",
            "Assets/Scenes/LongExpedition/Reach23.unity",
            "Assets/Scenes/LongExpedition/Reach24.unity",
            "Assets/Scenes/LongExpedition/Reach25.unity",
            "Assets/Scenes/LongExpedition/Reach26.unity",
            "Assets/Scenes/LongExpedition/Reach27.unity",
            "Assets/Scenes/LongExpedition/Reach28.unity",
            "Assets/Scenes/LongExpedition/Reach29.unity",
            "Assets/Scenes/LongExpedition/Reach30.unity",
            "Assets/Scenes/LongExpedition/Reach31.unity",
            "Assets/Scenes/LongExpedition/Reach32.unity",
            "Assets/Scenes/LongExpedition/Reach33.unity",
            "Assets/Scenes/LongExpedition/Reach34.unity",
            "Assets/Scenes/LongExpedition/Reach35.unity",
            "Assets/Scenes/LongExpedition/Reach36.unity",
            "Assets/Scenes/LongExpedition/Reach37.unity",
            "Assets/Scenes/LongExpedition/Reach38.unity",
            "Assets/Scenes/LongExpedition/Reach39.unity",
            "Assets/Scenes/LongExpedition/Reach40.unity",
            "Assets/Scenes/LongExpedition/Reach41.unity",
            "Assets/Scenes/LongExpedition/Reach42.unity",
            "Assets/Scenes/LongExpedition/Reach43.unity",
            "Assets/Scenes/LongExpedition/Reach44.unity",
            "Assets/Scenes/LongExpedition/Reach45.unity",
            "Assets/Scenes/LongExpedition/Reach46.unity",
            "Assets/Scenes/LongExpedition/Reach47.unity",
            "Assets/Scenes/LongExpedition/Reach48.unity",
            "Assets/Scenes/LongExpedition/Reach49.unity",
            "Assets/Scenes/LongExpedition/Reach50.unity",
            "Assets/Scenes/LongExpedition/Reach51.unity",
            "Assets/Scenes/LongExpedition/Reach52.unity",
            "Assets/Scenes/LongExpedition/Reach53.unity",
            "Assets/Scenes/LongExpedition/Reach54.unity",
            "Assets/Scenes/LongExpedition/Reach55.unity",
            "Assets/Scenes/LongExpedition/Reach56.unity",
            "Assets/Scenes/LongExpedition/Reach57.unity",
            "Assets/Scenes/LongExpedition/Reach58.unity",
            "Assets/Scenes/LongExpedition/Reach59.unity",
            "Assets/Scenes/LongExpedition/Reach60.unity",
            "Assets/Scenes/LongExpedition/Reach61.unity",
            "Assets/Scenes/LongExpedition/Reach62.unity",
            "Assets/Scenes/LongExpedition/Reach63.unity",
            "Assets/Scenes/LongExpedition/Reach64.unity",
            "Assets/Scenes/LongExpedition/Reach65.unity",
            "Assets/Scenes/LongExpedition/Reach66.unity",
            "Assets/Scenes/LongExpedition/Reach67.unity",
            "Assets/Scenes/LongExpedition/Reach68.unity",
            "Assets/Scenes/LongExpedition/Reach69.unity",
            "Assets/Scenes/LongExpedition/Reach70.unity",
            "Assets/Scenes/LongExpedition/Reach71.unity",
            "Assets/Scenes/LongExpedition/Reach72.unity",
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRegisteredCatalogs()
        {
            s_RegisteredCatalogs.Clear();
            s_DynamicCatalogPaths.Clear();
        }

        internal static void RegisterCatalog(ExpeditionWorldCatalog catalog)
        {
            if (catalog == null) { return; }
            for (int i = 0; i < s_RegisteredCatalogs.Count; i++)
            {
                if (ReferenceEquals(s_RegisteredCatalogs[i].catalog, catalog))
                {
                    CatalogRegistration existing = s_RegisteredCatalogs[i];
                    existing.refCount++;
                    s_RegisteredCatalogs[i] = existing;
                    RebuildDynamicPaths();
                    return;
                }
            }
            s_RegisteredCatalogs.Add(new CatalogRegistration { catalog = catalog, refCount = 1 });
            RebuildDynamicPaths();
        }

        internal static void UnregisterCatalog(ExpeditionWorldCatalog catalog)
        {
            if (catalog == null) { return; }
            for (int i = s_RegisteredCatalogs.Count - 1; i >= 0; i--)
            {
                if (s_RegisteredCatalogs[i].catalog == null)
                {
                    s_RegisteredCatalogs.RemoveAt(i);
                    continue;
                }
                if (ReferenceEquals(s_RegisteredCatalogs[i].catalog, catalog))
                {
                    CatalogRegistration existing = s_RegisteredCatalogs[i];
                    existing.refCount--;
                    if (existing.refCount <= 0) { s_RegisteredCatalogs.RemoveAt(i); }
                    else { s_RegisteredCatalogs[i] = existing; }
                }
            }
            RebuildDynamicPaths();
        }

#if UNITY_INCLUDE_TESTS
        internal static void ClearRegisteredCatalogsForTest() => ResetRegisteredCatalogs();
#endif

        private static void RebuildDynamicPaths()
        {
            s_DynamicCatalogPaths.Clear();
            for (int i = s_RegisteredCatalogs.Count - 1; i >= 0; i--)
            {
                if (s_RegisteredCatalogs[i].catalog == null || s_RegisteredCatalogs[i].refCount <= 0)
                {
                    s_RegisteredCatalogs.RemoveAt(i);
                }
            }
            for (int i = 0; i < s_RegisteredCatalogs.Count; i++)
            {
                s_RegisteredCatalogs[i].catalog.CollectCatalogScenePaths(s_DynamicCatalogPaths);
            }
        }

        internal static string CanonicalPath(string path) => FindCatalogPath(path) ?? path;

        internal static bool IsCatalogScene(string path) => FindCatalogPath(path) != null;

        private static string FindCatalogPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) { return null; }
            for (int i = 0; i < s_DynamicCatalogPaths.Count; i++)
            {
                string candidate = s_DynamicCatalogPaths[i];
                if (string.Equals(candidate, path, StringComparison.OrdinalIgnoreCase)) { return candidate; }
            }
            for (int i = 0; i < s_CatalogPaths.Length; i++)
            {
                string candidate = s_CatalogPaths[i];
                if (string.Equals(candidate, path, StringComparison.OrdinalIgnoreCase)) { return candidate; }
            }
            return null;
        }

        internal static bool CanLoadScene(string path)
        {
            if (IsCatalogScene(path)) { return true; }
            if (string.IsNullOrWhiteSpace(path)) { return false; }
            int index = SceneUtility.GetBuildIndexByScenePath(path);
            return index >= 0 && Application.CanStreamedLevelBeLoaded(index);
        }
    }
}
