// Unity Pipeline の script run で明示実行する。アセットの移動や Analyze の自動修正は行わない。
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build.AnalyzeRules;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ImportBuildCheck
{
    private static AddressableAssetSettings Settings()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling
            || Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty))
            throw new InvalidOperationException("実行・コンパイルを終了し、シーンを保存してください。");
        return AddressableAssetSettingsDefaultObject.Settings
            ?? throw new InvalidOperationException("Addressables 設定がありません。");
    }

    public static object Build()
    {
        AddressableAssetSettings settings = Settings();
        bool reports = ProjectConfigData.GenerateBuildLayout;
        try
        {
            ProjectConfigData.GenerateBuildLayout = true;
            AddressableAssetSettings.BuildPlayerContent(out var result);
            if (result == null || !string.IsNullOrEmpty(result.Error))
                throw new InvalidOperationException(result?.Error ?? "ビルド結果なし");
            return new { target = EditorUserBuildSettings.activeBuildTarget.ToString(),
                profile = settings.profileSettings.GetProfileName(settings.activeProfileId),
                builder = settings.ActivePlayerDataBuilder.Name, result.OutputPath, result.Duration };
        }
        finally { ProjectConfigData.GenerateBuildLayout = reports; }
    }

    public static object Analyze()
    {
        CheckBundleDupeDependencies rule = new CheckBundleDupeDependencies();
        try
        {
            var results = rule.RefreshAnalysis(Settings());
            const string path = "Library/CaveImportDuplicates.txt";
            File.WriteAllLines(path, results.Select(r => $"{r.severity} {r.resultName}"));
            if (results.Any(r => r.severity == MessageType.Error))
                throw new InvalidOperationException("Analyze の失敗を確認してください " + path);
            return new { path, warnings = results.Count(r => r.severity == MessageType.Warning) };
        }
        finally { rule.ClearAnalysis(); }
    }
}
