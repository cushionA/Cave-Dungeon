using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal static class ExpeditionSceneLoading
    {
        internal const string TitlePath = "Assets/Scenes/ExpeditionTitle.unity";
        internal const string LongTitlePath = "Assets/Scenes/LongExpeditionTitle.unity";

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
            LongTitlePath,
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
