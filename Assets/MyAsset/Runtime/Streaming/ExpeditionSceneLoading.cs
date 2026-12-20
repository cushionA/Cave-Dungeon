using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal static class ExpeditionSceneLoading
    {
        internal const string TitlePath = "Assets/Scenes/ExpeditionTitle.unity";

        // 保存データとシーン上の遷移先が使うパスをそのままカタログのキーにする。
        private static readonly string[] s_CatalogPaths =
        {
            "Assets/Scenes/ExpeditionMock3DScene.unity",
            "Assets/Scenes/ExpeditionEvent3DScene.unity",
            "Assets/Scenes/BossArena3DTestScene.unity",
            "Assets/Scenes/StreamingAreaA3DTestScene.unity",
            "Assets/Scenes/StreamingAreaB3DTestScene.unity",
            "Assets/Scenes/ExpeditionEchoGrotto3D.unity",
            TitlePath,
        };

        internal static string CanonicalPath(string path) => FindCatalogPath(path) ?? path;

        internal static bool IsCatalogScene(string path) => FindCatalogPath(path) != null;

        private static string FindCatalogPath(string path)
        {
            foreach (string candidate in s_CatalogPaths)
            {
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
