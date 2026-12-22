using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    /// <summary>指定された一つの参照を保存し、読み直してから共有の一覧を確定する。</summary>
    public static class PlaceholderBinding
    {
        internal const string Manifest = "designs/asset-manifest.json";
        private const string k_FileMarker = "PLACEHOLDER_";
        private const string k_ObjectMarker = "[PLACEHOLDER]";

        internal static JArray Read(string json)
        {
            using JsonTextReader reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            JArray rows = JArray.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read() || rows.Any(row => string.IsNullOrWhiteSpace((string)row["id"]))
                || rows.GroupBy(row => (string)row["id"]).Any(group => group.Count() != 1))
            {
                throw new InvalidOperationException("一覧に不正な行または重複した ID があります。");
            }
            return rows;
        }

        public static void Apply(string manifestPath, string id, string selectedPath = null, JObject expected = null)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("再生を停止してください。");
            string original = File.ReadAllText(manifestPath);
            JArray entries = Read(original);
            JObject row = entries.OfType<JObject>().SingleOrDefault(item => (string)item["id"] == id);
            if (row == null || (string)row["status"] != "pending" || (expected != null && !JToken.DeepEquals(expected, row)))
            {
                throw new InvalidOperationException("一覧が更新されています。再読込してください。");
            }

            JObject target = row["target"] as JObject;
            string file = AssetPath((string)target?["file"]);
            string path = AssetPath(selectedPath ?? (string)row["path"]);
            string old = (string)row["placeholder"];
            string hierarchy = (string)target["object"];
            string component = (string)target["component"];
            string property = (string)target["property"];
            if (string.IsNullOrEmpty(hierarchy) || string.IsNullOrEmpty(component) || string.IsNullOrEmpty(property)
                || file == path || file == old || Path.GetFileName(path).StartsWith(k_FileMarker, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("本番素材と差し替え先のファイル、階層、型、欄を指定してください。");
            }

            string cleanHierarchy = hierarchy;
            string retired = null;
            if (old != null)
            {
                AssetPath(old);
                string name = Path.GetFileName(old);
                if (!name.StartsWith(k_FileMarker, StringComparison.Ordinal)
                    || entries.Any(other => other != row && (string)other["status"] == "pending"
                        && ((string)other["placeholder"] == old || (string)other["target"]?["file"] == old)))
                {
                    throw new InvalidOperationException("指定した仮素材が別の差し替え先になっているか、目印がありません。");
                }
                CheckExclusiveUse(old, file);
                retired = AssetDatabase.GenerateUniqueAssetPath(old.Substring(0, old.Length - name.Length)
                    + "Retired_" + name.Substring(k_FileMarker.Length));
            }
            else
            {
                string leaf = hierarchy.Split('/').Last();
                if (!leaf.StartsWith(k_ObjectMarker, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(leaf.Substring(k_ObjectMarker.Length)))
                {
                    throw new InvalidOperationException("階層末尾の目印を確認してください。");
                }
                cleanHierarchy = hierarchy.Substring(0, hierarchy.Length - leaf.Length) + leaf.Substring(k_ObjectMarker.Length).TrimStart();
                // 先に配置済みの子や同じオブジェクトの別の欄も、親を改名すると参照先の階層が変わる。
                foreach (JToken entry in entries)
                {
                    if (entry["target"] is not JObject destination || (string)destination["file"] != file) continue;
                    string current = (string)destination["object"];
                    if (current != hierarchy && current?.StartsWith(hierarchy + "/", StringComparison.Ordinal) != true) continue;
                    if (entry != row && (string)entry["status"] == "pending")
                    {
                        throw new InvalidOperationException("この階層には他の差し替え先が残っています。");
                    }
                    destination["object"] = cleanHierarchy + current.Substring(hierarchy.Length);
                }
            }

            byte[] before = File.ReadAllBytes(file);
            string temp = manifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool moved = false;
            try
            {
                row["path"] = path;
                row["status"] = "placed";
                File.WriteAllText(temp, entries.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
                Visit(file, hierarchy, component, owner =>
                {
                    Replace(owner, property, old, path);
                    if (old == null) ((Component)owner).gameObject.name = cleanHierarchy.Split('/').Last();
                }, save: true);
                AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                Visit(file, cleanHierarchy, component, owner => FindReference(owner, property, path), save: false);

                if (old != null)
                {
                    if (AssetDatabase.GetDependencies(file, false).Contains(old))
                    {
                        throw new InvalidOperationException("同じファイルに別の参照が残っています。参照をすべて確認してください。");
                    }
                    Move(old, retired);
                    moved = true;
                }
                if (File.ReadAllText(manifestPath) != original)
                {
                    throw new InvalidOperationException("処理中に一覧が更新されました。再読込してください。");
                }
                File.Replace(temp, manifestPath, null);
            }
            catch
            {
                if (moved) Move(retired, old);
                if (!File.ReadAllBytes(file).SequenceEqual(before))
                {
                    File.WriteAllBytes(file, before);
                    AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                }
                throw;
            }
            finally { File.Delete(temp); }
        }

        private static string AssetPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Assets/", StringComparison.Ordinal)
                || path.Contains('\\') || path.Contains(':') || path.Split('/').Any(part => part is "" or "." or "..")
                || !File.Exists(path) || AssetDatabase.GetMainAssetTypeAtPath(path) == null)
            {
                throw new InvalidOperationException($"Assets 内の取り込み済みファイルを指定してください。{path}");
            }
            for (string item = path; !string.IsNullOrEmpty(item); item = Path.GetDirectoryName(item))
            {
                if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("リンク先は自動で変更できません。");
            }
            return path;
        }

        private static void CheckExclusiveUse(string old, string file)
        {
            string guid = AssetDatabase.AssetPathToGUID(old);
            if (AddressableAssetSettingsDefaultObject.Settings != null
                && AddressableAssetSettingsDefaultObject.Settings.FindAssetEntry(guid, true) != null)
            {
                throw new InvalidOperationException("Addressables のアドレスを引き継ぐ必要があります。手動で差し替えてください。");
            }
            string[] others = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/", StringComparison.Ordinal)
                && p != old && p != file && !AssetDatabase.IsValidFolder(p)).ToArray();
            if (AssetDatabase.GetDependencies(others, false).Contains(old))
                throw new InvalidOperationException("別のファイルにも参照が残っています。共有素材は手動で差し替えてください。");
        }

        private static void Move(string from, string to)
        {
            string error = AssetDatabase.MoveAsset(from, to);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        }

        private static void Visit(string file, string hierarchy, string component, Action<Object> visit, bool save)
        {
            Scene scene = default;
            GameObject prefab = null;
            try
            {
                Object[] owners;
                if (file.EndsWith(".unity") || file.EndsWith(".prefab"))
                {
                    if (SceneManager.GetSceneByPath(file).isLoaded || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == file)
                        throw new InvalidOperationException("対象を保存して閉じてからやり直してください。");
                    GameObject[] roots;
                    if (file.EndsWith(".unity"))
                    {
                        scene = EditorSceneManager.OpenScene(file, OpenSceneMode.Additive);
                        roots = scene.GetRootGameObjects();
                    }
                    else
                    {
                        prefab = PrefabUtility.LoadPrefabContents(file);
                        roots = new[] { prefab };
                    }
                    string[] parts = hierarchy.Split('/');
                    IEnumerable<GameObject> level = roots.Where(root => root.name == parts[0]);
                    foreach (string part in parts.Skip(1))
                    {
                        level = level.SelectMany(parent => parent.transform.Cast<Transform>())
                            .Where(child => child.name == part).Select(child => child.gameObject);
                    }
                    owners = level.Single().GetComponents<Component>();
                }
                else
                {
                    if (!file.EndsWith(".asset") && !file.EndsWith(".controller"))
                        throw new InvalidOperationException("対象はシーン、Prefab、アセット、Animator Controller に限ります。");
                    Object[] objects = AssetDatabase.LoadAllAssetsAtPath(file);
                    if (objects.Any(item => item != null && EditorUtility.IsDirty(item)))
                        throw new InvalidOperationException("対象の編集中の変更を保存してください。");
                    owners = objects.Where(item => item != null && item.name == hierarchy).ToArray();
                }

                Object owner = owners.Single(item => item != null && item.GetType().Name == component);
                visit(owner);
                if (!save) return;
                if (scene.IsValid())
                {
                    if (!EditorSceneManager.SaveScene(scene, file)) throw new IOException("シーンの保存に失敗しました。");
                }
                else if (prefab != null)
                {
                    PrefabUtility.SaveAsPrefabAsset(prefab, file, out bool saved);
                    if (!saved) throw new IOException("Prefab の保存に失敗しました。");
                }
                else AssetDatabase.SaveAssetIfDirty(owner);
            }
            finally
            {
                if (prefab != null) PrefabUtility.UnloadPrefabContents(prefab);
                if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void Replace(Object owner, string property, string old, string path)
        {
            string field = FindReference(owner, property, old);
            using SerializedObject serialized = new SerializedObject(owner);
            SerializedProperty slot = serialized.FindProperty(field);
            Type originalType = old != null ? slot.objectReferenceValue.GetType() : null;
            string fieldType = slot.type.Replace("PPtr<", "").TrimStart('$').TrimEnd('>');
            Object asset = AssetDatabase.LoadAllAssetsAtPath(path).Single(item => item != null && item is not MonoScript
                && (originalType != null ? item.GetType() == originalType : item.GetType().Name == fieldType));
            if (asset.name.StartsWith(k_FileMarker, StringComparison.Ordinal) || asset.name.StartsWith(k_ObjectMarker, StringComparison.Ordinal))
                throw new InvalidOperationException("本番素材に仮素材の目印が残っています。");
            slot.objectReferenceValue = asset;
            if (!serialized.ApplyModifiedPropertiesWithoutUndo()) throw new InvalidOperationException("指定された欄を変更できません。");
        }

        private static string FindReference(Object owner, string property, string path)
        {
            using SerializedObject serialized = new SerializedObject(owner);
            SerializedProperty field = serialized.GetIterator();
            string found = null;
            while (field.Next(true))
            {
                if (!field.editable || field.propertyType != SerializedPropertyType.ObjectReference
                    || (field.propertyPath != property && Regex.Replace(field.propertyPath, @"\.Array\.data\[\d+\]", "") != property)) continue;
                if (path == null ? field.objectReferenceValue != null || field.objectReferenceEntityIdValue != EntityId.None
                    : AssetDatabase.GetAssetPath(field.objectReferenceValue) != path) continue;
                if (found != null) throw new InvalidOperationException("一致する欄が複数あります。配列の添字を指定してください。");
                found = field.propertyPath;
            }
            return found ?? throw new InvalidOperationException($"差し替え先の型、欄または現在の参照が一致しません。{property}");
        }
    }
}
