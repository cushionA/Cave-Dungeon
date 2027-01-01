using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    /// <summary>確認した参照を保存し、読み直してから共有の一覧を確定する。</summary>
    public static partial class PlaceholderBinding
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
            foreach (JObject row in rows.OfType<JObject>())
            {
                if (row.Properties().Any(p => p.Name is not ("id" or "feature" or "type" or "description" or "priority"
                    or "format" or "path" or "placeholder" or "target" or "status" or "binding"))
                    || (row["target"] is JObject target && target.Properties().Any(p => p.Name is not ("file" or "object" or "component" or "property"))))
                    throw new InvalidOperationException($"一覧に未対応の項目があります。{row["id"]}");
                if (row["binding"] == null) continue;
                if (row["binding"] is not JObject saved || saved.Count != 4 || (string)row["status"] != "placed"
                    || !Regex.IsMatch((string)saved["guid"] ?? "", "^[0-9a-f]{32}$")
                    || saved["localId"]?.Type != JTokenType.Integer || !long.TryParse(saved["localId"].ToString(), out long localId) || localId == 0
                    || !Regex.IsMatch((string)saved["assetHash"] ?? "", "^[0-9a-f]{64}$")
                    || !Regex.IsMatch((string)saved["targetHash"] ?? "", "^[0-9a-f]{64}$"))
                    throw new InvalidOperationException($"一覧の binding が不正です。{row["id"]}");
            }
            return rows;
        }

        internal sealed class Reference
        {
            internal readonly Object Value;
            internal readonly string Path;
            internal readonly string Guid;
            internal readonly long LocalId;
            internal readonly string Name;
            internal readonly string Hash;
            private readonly Hash128 _import;

            internal Reference(Object value)
            {
                Value = value;
                Path = AssetPath(AssetDatabase.GetAssetPath(value));
                if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out Guid, out LocalId)
                    || LocalId == 0 || AssetDatabase.GUIDToAssetPath(Guid) != Path || EditorUtility.IsDirty(value))
                    throw new InvalidOperationException($"素材の保存・再インポートを確認してください。{Path}");
                Name = value.name;
                Hash = Fingerprint(Path);
                _import = AssetDatabase.GetAssetDependencyHash(Path);
            }

            internal bool Matches(Object value) => value != null && AssetDatabase.GetAssetPath(value) == Path
                && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out string guid, out long localId)
                && guid == Guid && localId == LocalId;

            internal Object Resolve()
            {
                AssetPath(Path);
                if (Fingerprint(Path) != Hash || AssetDatabase.GetAssetDependencyHash(Path) != _import)
                    throw Changed(Path);
                Object[] objects = AssetDatabase.LoadAllAssetsAtPath(Path);
                Object value = objects.SingleOrDefault(Matches);
                if (value == null || objects.Any(item => item != null && EditorUtility.IsDirty(item))) throw Changed(Path);
                return value;
            }

            public override string ToString() => $"{Path} / {Name} ({Guid}, {LocalId})";
        }

        public sealed class Plan
        {
            internal Plan() { }
            internal string ManifestPath, Original, File, Hierarchy, CleanHierarchy, Component, Property, Retired, Before;
            internal Hash128 Import;
            internal Reference Previous, Next;
            internal SharedUse Additional;
            internal SharedUse[] Uses;
            internal List<Plan> Group;
            internal JArray Entries;
            internal JObject Row;
            internal readonly List<string> UpdatedIds = new List<string>();
            public string Description { get; internal set; }
        }

        // The old API may bind only pending rows. Replacing a placed reference requires an explicit preview.
        public static void Apply(string manifestPath, string id, string selectedPath = null, JObject expected = null)
        {
            Plan plan = CreatePlan(manifestPath, id, null, expected, selectedPath);
            Apply(plan);
        }

        public static Plan Preview(string manifestPath, string id, Object replacement = null, JObject expected = null)
            => CreatePlan(manifestPath, id, replacement, expected, null);

        private static Plan CreatePlan(string manifestPath, string id, Object replacement, JObject expected, string selectedPath, SharedUse extra = null, bool group = false)
        {
            CheckEditor();
            string original = File.ReadAllText(manifestPath);
            JArray entries = Read(original);
            JObject row = entries.OfType<JObject>().SingleOrDefault(item => (string)item["id"] == id);
            if (row == null || (expected != null && !JToken.DeepEquals(expected, row))) throw Changed(manifestPath);
            bool placed = (string)row["status"] == "placed";
            if (placed && replacement == null) throw new InvalidOperationException("再差し替え先の本番素材を選択してください。");
            if (!placed && (string)row["status"] != "pending") throw Changed(manifestPath);

            if (extra != null)
            {
                CheckAdditional(extra, row, entries, original);
                row = (JObject)row.DeepClone();
                int number = 1;
                while (entries.Any(item => (string)item["id"] == $"{id}-ref-{number}")) number++;
                row["id"] = id = $"{id}-ref-{number}";
                row["target"] = extra.Target;
                row["description"] = $"共有参照 {extra} （{(string)row["placeholder"]}）";
                entries.Add(row);
            }
            JObject target = row["target"] as JObject;
            string hierarchy = (string)target?["object"];
            string component = (string)target?["component"];
            string property = (string)target?["property"];
            if (string.IsNullOrWhiteSpace(hierarchy) || string.IsNullOrWhiteSpace(component)
                || string.IsNullOrWhiteSpace(property) || string.IsNullOrWhiteSpace((string)target?["file"]))
                throw new InvalidOperationException($"差し替え先が不足しています（{row["type"]}）。ファイル・階層・型・欄を指定してください。モデルや UI 全体は手動で交換します。");

            string file = AssetPath((string)target["file"]);
            string old = (string)row[placed ? "path" : "placeholder"];
            if (placed && old == null) throw new InvalidOperationException("現在の本番素材の path がありません。");
            if (old != null && AssetPath(old) == file) throw new InvalidOperationException("対象ファイル内部の素材は手動で交換してください。");
            var plan = new Plan
            {
                Original = original, ManifestPath = manifestPath, Entries = entries, Row = row, Additional = extra,
                File = file, Hierarchy = hierarchy, CleanHierarchy = hierarchy, Component = component,
                Before = Fingerprint(file), Import = AssetDatabase.GetAssetDependencyHash(file)
            };
            plan.UpdatedIds.Add(id);
            if (!placed && extra == null && !group) PlanRetirement(plan, old);

            // Resolve the exact slot and both identities while the temporary scene/Prefab is open.
            Visit(file, hierarchy, component, (owner, contents) =>
            {
                plan.Property = FindReference(owner, property, old);
                using SerializedObject serialized = new SerializedObject(owner);
                SerializedProperty slot = serialized.FindProperty(plan.Property);
                if (old == null && owner is not Component)
                    throw new InvalidOperationException("空欄への設定にはシーンか Prefab の仮オブジェクトを指定してください。");
                if (old == null)
                {
                    Transform current = ((Component)owner).transform;
                    string cleanName = plan.CleanHierarchy.Split('/').Last();
                    if (contents.OfType<Transform>().Any(other => other != current && other.parent == current.parent
                        && other.name == cleanName))
                        throw new InvalidOperationException($"改名後の階層 {plan.CleanHierarchy} を一つに特定できません。先に同名の対象を確認してください。");
                }
                if (old != null)
                {
                    plan.Previous = new Reference(slot.objectReferenceValue);
                    if (extra != null && (!extra.Matches(plan.Previous, plan.Before) || Inherited(owner, slot)))
                        throw Changed(file);
                    if (plan.Retired != null) CheckOtherSlots(contents, owner, plan.Property, old);
                    if (placed && row["binding"] is JObject saved
                        && ((string)saved["guid"] != plan.Previous.Guid || (long)saved["localId"] != plan.Previous.LocalId))
                        throw Changed("現在の本番参照");
                }
                Object selected = SelectReplacement(slot, replacement, selectedPath ?? (string)row["path"]);
                plan.Next = new Reference(selected);
                if (file == plan.Next.Path || plan.Previous?.Matches(selected) == true
                    || Path.GetFileName(plan.Next.Path).StartsWith(k_FileMarker, StringComparison.Ordinal)
                    || selected.name.StartsWith(k_FileMarker, StringComparison.Ordinal)
                    || selected.name.StartsWith(k_ObjectMarker, StringComparison.Ordinal))
                    throw new InvalidOperationException("別の本番素材を選択してください。仮素材の目印も確認してください。");
            }, save: false);

            string scope = extra != null ? $"追加の一欄だけを {id} に記録。元の行は未完了、仮素材は退避しません。"
                : plan.Retired != null ? $"退避 {old} → {plan.Retired}（.meta を含む）"
                : placed ? "この欄だけを変更。以前の本番素材は残します。"
                : plan.CleanHierarchy == hierarchy ? "ほかの欄が未処理のため目印を残します。" : $"改名後 {plan.CleanHierarchy}（一覧 {string.Join(", ", plan.UpdatedIds)} を更新）";
            if (row["binding"] is JObject binding && ((string)binding["assetHash"] != plan.Previous.Hash
                || (string)binding["targetHash"] != plan.Before))
                scope += "\n前回から素材または対象の内容が変わっています。再検品してください。";
            plan.Description = $"{file} / {hierarchy} / {component}.{plan.Property}\n"
                + $"{plan.Previous?.ToString() ?? "空欄"} → {plan.Next}\n{scope}\n"
                + $"差し戻し時は {file} と {manifestPath}、変更した素材と .meta を一緒に確認してください。";
            return plan;
        }

        private static void PlanRetirement(Plan plan, string old)
        {
            if (old != null)
            {
                string name = Path.GetFileName(old);
                if (!name.StartsWith(k_FileMarker, StringComparison.Ordinal))
                    throw new InvalidOperationException("退避対象に仮素材の目印がありません。ファイルを確認してください。");
                var dependents = plan.Entries.Where(other => other != plan.Row
                    && plan.Group?.Any(item => item.Row == other) != true
                    && ((string)other["target"]?["file"] == old || (string)other["path"] == old
                        || ((string)other["status"] == "pending" && (string)other["placeholder"] == old)))
                    .Select(other => (string)other["id"]).ToArray();
                if (dependents.Length != 0)
                    throw new InvalidOperationException($"共有する素材のため退避できません。{string.Join(", ", dependents)} の参照先を手動で移行してください。");
                CheckExclusiveUse(old, plan.Group?.Select(p => p.File).Distinct().ToArray() ?? new[] { plan.File });
                plan.Retired = AssetDatabase.GenerateUniqueAssetPath(old.Substring(0, old.Length - name.Length)
                    + "Retired_" + name.Substring(k_FileMarker.Length));
                return;
            }

            string leaf = plan.Hierarchy.Split('/').Last();
            if (!leaf.StartsWith(k_ObjectMarker, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(leaf.Substring(k_ObjectMarker.Length)))
                throw new InvalidOperationException("階層末尾の目印を確認してください。");
            if (plan.Entries.Any(other => other != plan.Row && (string)other["status"] == "pending"
                && (string)other["target"]?["file"] == plan.File && (string)other["target"]?["object"] == plan.Hierarchy
                && ((string)other["target"]["component"] != plan.Component || (string)other["target"]["property"] != (string)plan.Row["target"]["property"])))
                return;
            plan.CleanHierarchy = plan.Hierarchy.Substring(0, plan.Hierarchy.Length - leaf.Length) + leaf.Substring(k_ObjectMarker.Length).TrimStart();
            foreach (JToken entry in plan.Entries)
            {
                if (entry["target"] is not JObject destination || (string)destination["file"] != plan.File) continue;
                string current = (string)destination["object"];
                if (current != plan.Hierarchy && current?.StartsWith(plan.Hierarchy + "/", StringComparison.Ordinal) != true) continue;
                if (entry != plan.Row && (string)entry["status"] == "pending")
                    throw new InvalidOperationException("この階層には他の差し替え先が残っています。");
                if (entry != plan.Row) plan.UpdatedIds.Add((string)entry["id"]);
                destination["object"] = plan.CleanHierarchy + current.Substring(plan.Hierarchy.Length);
            }
        }

        private static Object SelectReplacement(SerializedProperty slot, Object replacement, string path)
        {
            Type originalType = slot.objectReferenceValue?.GetType();
            string fieldType = slot.type.Replace("PPtr<", "").TrimStart('$').TrimEnd('>');
            bool Compatible(Object item) => item != null && item is not MonoScript
                && (originalType != null ? item.GetType() == originalType : item.GetType().Name == fieldType);
            if (replacement != null)
            {
                if (!Compatible(replacement)) throw new InvalidOperationException($"型が一致しません。{originalType?.Name ?? fieldType} を選択してください。");
                return replacement;
            }
            Object[] options = AssetDatabase.LoadAllAssetsAtPath(AssetPath(path)).Where(Compatible).ToArray();
            if (options.Length != 1) throw new InvalidOperationException($"適合する素材が {options.Length} 件あります。対象を1つ選択してください。");
            return options[0];
        }

        private static void CheckOtherSlots(IEnumerable<Object> contents, Object owner, string property, string old)
        {
            foreach (Object item in contents)
            {
                if (item == null) continue;
                using SerializedObject serialized = new SerializedObject(item);
                SerializedProperty slot = serialized.GetIterator();
                while (slot.Next(true))
                {
                    if (slot.propertyType != SerializedPropertyType.ObjectReference || (item == owner && slot.propertyPath == property)) continue;
                    if (slot.objectReferenceValue != null && AssetDatabase.GetAssetPath(slot.objectReferenceValue) == old)
                        throw new InvalidOperationException($"同じファイルの {item.name}.{slot.propertyPath} でも共有しています。共有先を調べて追加の欄から差し替えてください。");
                }
            }
        }

        private static void CheckEditor()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("再生を停止してください。");
        }

        private static InvalidOperationException Changed(string item) =>
            new InvalidOperationException($"{item} が変更されています。再読込して変更予定を確認してください。");

        internal static string Fingerprint(string path)
        {
            using var hash = System.Security.Cryptography.SHA256.Create();
            using var file = File.OpenRead(path);
            using var meta = File.OpenRead(path + ".meta");
            byte[] pair = hash.ComputeHash(file).Concat(hash.ComputeHash(meta)).ToArray();
            return BitConverter.ToString(hash.ComputeHash(pair)).Replace("-", "").ToLowerInvariant();
        }

        private sealed class Backup
        {
            public readonly byte[] FileBytes, MetaBytes;
            public string Current;

            public Backup(Plan item)
            {
                FileBytes = File.ReadAllBytes(item.File);
                MetaBytes = File.ReadAllBytes(item.File + ".meta");
                Current = item.Before;
            }

            public void Restore(string file)
            {
                if (!File.Exists(file) || !File.Exists(file + ".meta") || Fingerprint(file) != Current)
                    throw Changed(file);
                if (!File.ReadAllBytes(file).SequenceEqual(FileBytes)) File.WriteAllBytes(file, FileBytes);
                if (!File.ReadAllBytes(file + ".meta").SequenceEqual(MetaBytes)) File.WriteAllBytes(file + ".meta", MetaBytes);
                Reimport(file);
            }
        }

        public static void Apply(Plan plan)
        {
            CheckEditor();
            string manifestPath = plan.ManifestPath;
            if (File.ReadAllText(manifestPath) != plan.Original) throw Changed(manifestPath);
            if (plan.Group != null)
            {
                var current = Uses(manifestPath, (string)plan.Row["id"]);
                if (!current.Select(u => u.Key).OrderBy(k => k).SequenceEqual(plan.Uses.Select(u => u.Key).OrderBy(k => k)))
                    throw Changed("共有先");
                CheckAddress(plan.Previous.Path);
            }
            else if (plan.Additional != null)
            {
                JArray original = Read(plan.Original);
                var primary = original.OfType<JObject>().Single(row => (string)row["id"] == plan.Additional.Id);
                CheckAdditional(plan.Additional, primary, original, plan.Original);
            }
            var slots = plan.Group ?? new List<Plan> { plan };
            var backups = new Dictionary<string, Backup>();
            foreach (var item in slots)
            {
                string file = AssetPath(item.File);
                if (Fingerprint(file) != item.Before || AssetDatabase.GetAssetDependencyHash(file) != item.Import)
                    throw Changed(file);
                if (!backups.ContainsKey(file)) backups.Add(file, new Backup(item));
            }
            Object old = plan.Previous?.Resolve();
            Object next = plan.Next.Resolve();
            if (plan.Retired != null)
            {
                CheckExclusiveUse(plan.Previous.Path, backups.Keys.ToArray());
                if (File.Exists(plan.Retired) || File.Exists(plan.Retired + ".meta")) throw Changed(plan.Retired);
            }

            string temp = manifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool moved = false;
            var edited = new HashSet<string>();
            try
            {
                foreach (var item in slots)
                {
                    string file = item.File;
                    var backup = backups[file];
                    if (File.ReadAllText(manifestPath) != plan.Original) throw Changed(manifestPath);
                    backup.Current = Visit(file, item.Hierarchy, item.Component, (owner, _) =>
                    {
                        string field = FindReference(owner, item.Property, item.Previous?.Path);
                        using SerializedObject serialized = new SerializedObject(owner);
                        SerializedProperty slot = serialized.FindProperty(field);
                        if (slot.objectReferenceValue != old || Fingerprint(file) != backup.Current) throw Changed(field);
                        slot.objectReferenceValue = next;
                        edited.Add(file);
                        if (!serialized.ApplyModifiedPropertiesWithoutUndo())
                            throw new InvalidOperationException("指定された欄を変更できません。");
                        if (item.Previous == null && item.CleanHierarchy != item.Hierarchy)
                            ((Component)owner).gameObject.name = item.CleanHierarchy.Split('/').Last();
                    }, save: true, expectedHash: backup.Current);
                    Reimport(file);
                }
                foreach (var item in slots)
                {
                    Visit(item.File, item.CleanHierarchy, item.Component, (owner, _) =>
                    {
                        using SerializedObject serialized = new SerializedObject(owner);
                        SerializedProperty slot = serialized.FindProperty(item.Property);
                        if (slot == null || !item.Next.Matches(slot.objectReferenceValue))
                            throw new InvalidOperationException($"再読込後の参照が一致しません。{item.Property}");
                    }, save: false);
                    item.Row["path"] = item.Next.Path;
                    item.Row["target"]["property"] = item.Property;
                    item.Row["status"] = "placed";
                    item.Row["binding"] = new JObject
                    {
                        ["guid"] = item.Next.Guid, ["localId"] = item.Next.LocalId,
                        ["assetHash"] = item.Next.Hash, ["targetHash"] = backups[item.File].Current
                    };
                }

                if (File.ReadAllText(manifestPath) != plan.Original) throw Changed(manifestPath);
                if (plan.Retired != null)
                {
                    plan.Previous.Resolve();
                    CheckExclusiveUse(plan.Previous.Path);
                    if (File.Exists(plan.Retired) || File.Exists(plan.Retired + ".meta")) throw Changed(plan.Retired);
                    Move(plan.Previous.Path, plan.Retired);
                    moved = true;
                }
                File.WriteAllText(temp, plan.Entries.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
                if (File.ReadAllText(manifestPath) != plan.Original) throw Changed(manifestPath);
                foreach (var pair in backups)
                    if (Fingerprint(pair.Key) != pair.Value.Current) throw Changed(pair.Key);
                if (Fingerprint(plan.Next.Path) != plan.Next.Hash) throw Changed(plan.Next.Path);
                File.Replace(temp, manifestPath, null);
            }
            catch (Exception failure)
            {
                var errors = new List<string>();
                if (moved)
                {
                    try { Move(plan.Retired, plan.Previous.Path); }
                    catch (Exception error) { errors.Add($"{plan.Retired} → {plan.Previous.Path} {error.Message}"); }
                }
                foreach (string file in edited)
                {
                    try { backups[file].Restore(file); }
                    catch (Exception error) { errors.Add($"{file} {error.Message}"); }
                }
                if (errors.Count > 0)
                    throw new InvalidOperationException($"復元未完了。後続の変更を保護し、次のファイルと .meta をバックアップと照合してから {manifestPath} を再読込してください。\n"
                        + string.Join("\n", errors), failure);
                throw;
            }
            finally { File.Delete(temp); }
        }

        private static void Reimport(string file) =>
            AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);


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

        private static void CheckExclusiveUse(string old, params string[] files)
        {
            CheckAddress(old);
            string[] others = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/", StringComparison.Ordinal)
                && p != old && !files.Contains(p) && !AssetDatabase.IsValidFolder(p)).ToArray();
            if (AssetDatabase.GetDependencies(others, false).Contains(old))
                throw new InvalidOperationException("別のファイルにも参照が残っています。共有先を調べて追加の欄から差し替えてください。");
        }

        private static void Move(string from, string to)
        {
            string error = AssetDatabase.MoveAsset(from, to);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        }

        private static string Visit(string file, string hierarchy, string component, Action<Object, IEnumerable<Object>> visit,
            bool save, string expectedHash = null, Action<IEnumerable<Object>> scan = null)
        {
            Scene scene = default;
            GameObject prefab = null;
            try
            {
                Object[] owners;
                IEnumerable<Object> contents;
                if (file.EndsWith(".unity") || file.EndsWith(".prefab"))
                {
                    if (SceneManager.GetSceneByPath(file).isLoaded || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == file)
                        throw new InvalidOperationException("対象を保存して閉じてからやり直してください。");
                    GameObject[] roots;
                    if (file.EndsWith(".unity"))
                    {
                        scene = save ? EditorSceneManager.OpenScene(file, OpenSceneMode.Additive)
                            : EditorSceneManager.OpenPreviewScene(file);
                        roots = scene.GetRootGameObjects();
                    }
                    else
                    {
                        prefab = PrefabUtility.LoadPrefabContents(file);
                        roots = new[] { prefab };
                    }
                    contents = roots.SelectMany(root => root.GetComponentsInChildren<Component>(true));
                    if (scan != null) { scan(contents); return null; }
                    string[] parts = hierarchy.Split('/');
                    IEnumerable<GameObject> level = roots.Where(root => root.name == parts[0]);
                    foreach (string part in parts.Skip(1))
                    {
                        level = level.SelectMany(parent => parent.transform.Cast<Transform>())
                            .Where(child => child.name == part).Select(child => child.gameObject);
                    }
                    GameObject[] matches = level.Take(2).ToArray();
                    if (matches.Length != 1) throw new InvalidOperationException($"階層 {hierarchy} を一つに特定できません。名前と親を確認してください。");
                    owners = matches[0].GetComponents<Component>();
                }
                else
                {
                    if (!file.EndsWith(".asset") && !file.EndsWith(".controller"))
                        throw new InvalidOperationException("対象はシーン、Prefab、アセット、Animator Controller に限ります。");
                    Object[] objects = AssetDatabase.LoadAllAssetsAtPath(file);
                    if (objects.Any(item => item != null && EditorUtility.IsDirty(item)))
                        throw new InvalidOperationException("対象の編集中の変更を保存してください。");
                    contents = objects;
                    if (scan != null) { scan(contents); return null; }
                    owners = objects.Where(item => item != null && item.name == hierarchy).ToArray();
                }

                Object[] candidates = owners.Where(item => item != null && item.GetType().Name == component).ToArray();
                if (candidates.Length != 1)
                    throw new InvalidOperationException($"{hierarchy} の {component} は {candidates.Length} 件です。一つに特定してください。");
                Object owner = candidates[0];
                visit(owner, contents);
                if (!save) return null;
                if (scene.IsValid())
                {
                    // sceneSaved callbacks can change the original while Unity saves. Write a copy
                    // first so those changes cannot become part of the snapshot we would roll back.
                    string copy = $"Assets/BindingCopy_{Guid.NewGuid():N}.unity";
                    try
                    {
                        if (!EditorSceneManager.SaveScene(scene, copy, saveAsCopy: true))
                            throw new IOException("シーンの保存に失敗しました。");
                        if (Fingerprint(file) != expectedHash) throw Changed(file);
                        File.Copy(copy, file, overwrite: true);
                        return Fingerprint(file);
                    }
                    finally { if (File.Exists(copy)) AssetDatabase.DeleteAsset(copy); }
                }
                else if (prefab != null)
                {
                    PrefabUtility.SaveAsPrefabAsset(prefab, file, out bool saved);
                    if (!saved) throw new IOException("Prefab の保存に失敗しました。");
                }
                else AssetDatabase.SaveAssetIfDirty(owner);
                return Fingerprint(file);
            }
            finally
            {
                if (prefab != null) PrefabUtility.UnloadPrefabContents(prefab);
                if (scene.IsValid())
                {
                    if (save) EditorSceneManager.CloseScene(scene, true);
                    else EditorSceneManager.ClosePreviewScene(scene);
                }
            }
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
