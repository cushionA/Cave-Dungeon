using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal static class ExpeditionSceneLoading
    {
        internal const string TitlePath = "Assets/Scenes/ExpeditionTitle.unity";
        internal const string TrainingPath = "Assets/Scenes/LongExpeditionTutorial.unity";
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
