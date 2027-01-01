using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class CavePlayerBuilder
{
    [Serializable]
    private sealed class Request
    {
        public string target = "";
        public string[] scenes = Array.Empty<string>();
        public string output = "";
        public bool development = false;
        public bool longExpedition = false;
        public bool il2cpp = false;
        public string[] forbidden = Array.Empty<string>();
        public string report = "";
    }

    [Serializable]
    private sealed class Summary
    {
        public string target;
        public string[] scenes;
        public bool development;
        public bool longExpedition;
        public string scriptingBackend;
        public string managedStrippingLevel;
        public ulong bytes;
        public string[] audioClips;
        public string[] resources;
    }

    public static void Build()
    {
        string path = Environment.GetEnvironmentVariable("CAVE_PLAYER_BUILD_REQUEST");
        if (string.IsNullOrEmpty(path)) { throw new BuildFailedException("Run tools/build_player.py to prepare the build inputs."); }
        Request request = JsonUtility.FromJson<Request>(File.ReadAllText(path));
        BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
        if (target.ToString() != request.target) { throw new BuildFailedException($"Requested {request.target}, active target is {target}."); }
        string[] scenes = request.scenes.Length == 0
            ? EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray()
            : request.scenes;
        if (scenes.Length == 0 || scenes.Any(scene => AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) == null))
        {
            throw new BuildFailedException("The Player needs at least one scene and each selected scene must exist.");
        }
        var forbidden = new HashSet<string>(request.forbidden, StringComparer.Ordinal);
        string[] sceneDependencies = AssetDatabase.GetDependencies(scenes, true);
        RejectDemoReferences(sceneDependencies, forbidden, "Selected scenes reference demo audio");
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        if (settings == null || !AddressableAssetSettingsDefaultObject.SettingsExists)
        {
            if (sceneDependencies.Any(IsAddressableInitializerScript))
            {
                throw new BuildFailedException("A selected scene uses AddressableInitializer. Register a valid AddressableAssetSettings before building the Player.");
            }
        }
        else if (forbidden.Count > 0)
        {
            var entries = new List<AddressableAssetEntry>();
            settings.GetAllAssets(entries, false,
                group => group.GetSchema<BundledAssetGroupSchema>()?.IncludeInBuild == true);
            string[] paths = entries.Select(entry => entry.AssetPath).ToArray();
            RejectDemoReferences(AssetDatabase.GetDependencies(paths, true), forbidden, "Addressable bundles reference demo audio");
        }
        if (target == BuildTarget.Android)
        {
            EditorUserBuildSettings.buildAppBundle = string.Equals(Path.GetExtension(request.output), ".aab", StringComparison.OrdinalIgnoreCase);
        }
        var platform = NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
        if (request.il2cpp)
        {
            if (target != BuildTarget.StandaloneLinux64 && target != BuildTarget.StandaloneWindows64)
                throw new BuildFailedException("IL2CPP override requires a desktop target.");
            PlayerSettings.SetScriptingBackend(platform, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(platform, ManagedStrippingLevel.Minimal);
            if (PlayerSettings.GetScriptingBackend(platform) != ScriptingImplementation.IL2CPP)
                throw new BuildFailedException("The requested IL2CPP backend is unavailable.");
        }
        BuildReport build = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            target = target, scenes = scenes, locationPathName = request.output,
            extraScriptingDefines = request.longExpedition ? new[] { "CAVE_LONG_EXPEDITION" } : Array.Empty<string>(),
            options = BuildOptions.DetailedBuildReport | (request.development ? BuildOptions.Development : BuildOptions.None)
        });
        if (build.summary.result != BuildResult.Succeeded)
        {
            throw new BuildFailedException($"Player build {build.summary.result} with {build.summary.totalErrors} errors.");
        }

        PackedAssetInfo[] packed = build.packedAssets.SelectMany(container => container.contents).ToArray();
        RejectDemoReferences(packed.Select(asset => asset.sourceAssetPath), forbidden, "Player contains demo audio");
        if (!string.IsNullOrEmpty(request.report))
        {
            var summary = new Summary
            {
                target = target.ToString(), scenes = scenes, development = request.development, bytes = build.summary.totalSize,
                longExpedition = request.longExpedition,
                scriptingBackend = PlayerSettings.GetScriptingBackend(platform).ToString(),
                managedStrippingLevel = PlayerSettings.GetManagedStrippingLevel(platform).ToString(),
                audioClips = packed.Where(asset => asset.type == typeof(AudioClip)).Select(asset => asset.sourceAssetPath)
                    .Distinct().OrderBy(asset => asset, StringComparer.Ordinal).ToArray(),
                resources = packed.Select(asset => asset.sourceAssetPath).Where(asset => asset != null && asset.Contains("/Resources/"))
                    .Distinct().OrderBy(asset => asset, StringComparer.Ordinal).ToArray()
            };
            Directory.CreateDirectory(Path.GetDirectoryName(request.report));
            File.WriteAllText(request.report, JsonUtility.ToJson(summary, true));
        }
        Debug.Log($"Built {target} Player at {request.output} ({build.summary.totalSize} bytes, {scenes.Length} scenes).");
    }

    private static bool IsAddressableInitializerScript(string assetPath)
        => assetPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            && AssetDatabase.LoadAssetAtPath<MonoScript>(assetPath) is MonoScript script
            && typeof(Game.Runtime.AddressableInitializer).IsAssignableFrom(script.GetClass());

    private static void RejectDemoReferences(IEnumerable<string> sources, HashSet<string> forbidden, string message)
    {
        string[] included = sources.Where(forbidden.Contains).Distinct().ToArray();
        if (included.Length > 0) { throw new BuildFailedException(message + ": " + string.Join(", ", included)); }
    }
}
