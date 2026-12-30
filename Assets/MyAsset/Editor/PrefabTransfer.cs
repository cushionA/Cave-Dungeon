using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Game.Editor
{
    internal static class PrefabTransfer
    {
        internal static GameObject Load(string path, bool allowModel)
        {
            CheckPath(path, allowModel);
            if (!File.Exists(path) || AssetDatabase.LoadMainAssetAtPath(path) is not GameObject root
                || AssetDatabase.GetAssetPath(root) != path || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == path
                || EditorUtility.IsDirty(root) || root.GetComponentsInChildren<Component>(true).Any(c => c == null || EditorUtility.IsDirty(c)))
                throw new InvalidOperationException($"保存して閉じた取り込み済み素材を指定し、Missing Script も確認してください。{path}");
            return root;
        }

        private static void CheckPath(string path, bool allowModel)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || string.IsNullOrWhiteSpace(path)
                || !path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains('\\') || path.Contains(':')
                || path.StartsWith("Assets/StreamingAssets/", StringComparison.OrdinalIgnoreCase)
                || path.Split('/').Any(part => part.Length == 0 || part.StartsWith(".", StringComparison.Ordinal))
                || !(path.EndsWith(".prefab", StringComparison.Ordinal) || allowModel && path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                || !AssetDatabase.IsValidFolder(path.Substring(0, path.LastIndexOf('/'))))
                throw new InvalidOperationException($"再生を停止し、Assets 内の Prefab（source は FBX も可）を指定してください。{path}");
            for (string current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException($"リンク先には対応していません。{current}");
        }

        internal static void CheckOutput(string output)
        {
            CheckPath(output, false);
            if (File.Exists(output) || Directory.Exists(output) || File.Exists(output + ".meta") || AssetDatabase.GenerateUniqueAssetPath(output) != output)
                throw new InvalidOperationException($"未使用の .prefab を指定してください。{output}");
        }
    }
}
