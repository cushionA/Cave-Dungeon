using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    public static partial class PlaceholderBinding
    {
        public sealed class SharedUse
        {
            internal readonly string Original, Id, File, Before;
            internal readonly Reference Source;
            private readonly JObject _target;

            internal SharedUse(string original, string id, string file, string before,
                string hierarchy, string component, SerializedProperty property)
            {
                (Original, Id, File, Before) = (original, id, file, before);
                Source = new Reference(property.objectReferenceValue);
                _target = new JObject
                {
                    ["file"] = file, ["object"] = hierarchy, ["component"] = component, ["property"] = property.propertyPath
                };
            }

            public string Key => Hash128.Compute($"{Id}|{Before}|{Source.Guid}|{Source.LocalId}|{Source.Hash}|{Hash128.Compute(Original)}|{_target}").ToString();
            public JObject Target => (JObject)_target.DeepClone();
            internal bool Matches(Reference value, string before) => before == Before && value.Guid == Source.Guid
                && value.LocalId == Source.LocalId && value.Hash == Source.Hash;

            public override string ToString() =>
                $"{File} / {_target["object"]} / {_target["component"]}.{_target["property"]} ({Source.LocalId})";
        }

        private static bool Inherited(Object owner, SerializedProperty slot) =>
            PrefabUtility.IsPartOfPrefabInstance(owner) && PrefabUtility.GetCorrespondingObjectFromSource(owner) != null
                && !slot.prefabOverride;

        private static string Hierarchy(Object item)
        {
            if (item is not Component component) return item.name;
            var path = new Stack<string>();
            for (Transform current = component.transform; current != null; current = current.parent)
            {
                if (current.name.Contains('/')) return null;
                path.Push(current.name);
            }
            return string.Join("/", path);
        }

        internal static JObject CompareModel(string id, Func<GameObject, JObject> compare)
        {
            CheckEditor();
            var row = Read(File.ReadAllText(Manifest)).OfType<JObject>().SingleOrDefault(item => (string)item["id"] == id);
            if ((string)row?["type"] != "Model" || row["target"] is not JObject target
                || string.IsNullOrWhiteSpace((string)target["object"]))
                throw new InvalidOperationException($"配置されたモデルの台帳 ID を指定してください。{id}");
            string file = AssetPath((string)target["file"]);
            if (!file.EndsWith(".unity") && !file.EndsWith(".prefab")) throw Changed(file);
            JObject report = null;
            Visit(file, (string)target["object"], nameof(Transform), (owner, _) =>
            {
                report = compare(((Transform)owner).gameObject);
                report["before"]["path"] = file;
                report["before"]["object"] = (string)target["object"];
                report["before"]["id"] = id;
            }, false);
            return report;
        }

        // Only directly editable properties are candidates. An inherited instance belongs to the source Prefab.
        public static SharedUse[] Uses(string manifestPath, string id, JObject expected = null)
        {
            CheckEditor();
            string original = File.ReadAllText(manifestPath);
            JObject row = Read(original).OfType<JObject>().Single(item => (string)item["id"] == id);
            if (expected != null && !JToken.DeepEquals(row, expected)) throw Changed(manifestPath);
            string old = AssetPath((string)row[(string)row["status"] == "placed" ? "path" : "placeholder"]);
            if (AssetDatabase.GetMainAssetTypeAtPath(old) == typeof(UnityEngine.Timeline.TimelineAsset))
                throw new InvalidOperationException("Timeline は Director・トラック・シグナルの割当を一緒に確認して手動で交換してください。");
            var results = new List<SharedUse>();
            foreach (string file in AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/", StringComparison.Ordinal)
                && p != old && Path.GetExtension(p) is ".unity" or ".prefab" or ".asset" or ".controller").OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!AssetDatabase.GetDependencies(file, false).Contains(old)) continue;
                AssetPath(file);
                string before = Fingerprint(file);
                Visit(file, null, null, null, false, scan: contents =>
                {
                    foreach (Object item in contents)
                    {
                        if (item == null) continue;
                        using SerializedObject serialized = new SerializedObject(item);
                        SerializedProperty slot = serialized.GetIterator();
                        while (slot.Next(true))
                        {
                            if (!slot.editable || slot.propertyType != SerializedPropertyType.ObjectReference
                                || slot.objectReferenceValue == null || AssetDatabase.GetAssetPath(slot.objectReferenceValue) != old
                                || Inherited(item, slot)) continue;
                            string hierarchy = Hierarchy(item);
                            if (!string.IsNullOrEmpty(hierarchy))
                                results.Add(new SharedUse(original, id, file, before, hierarchy, item.GetType().Name, slot));
                        }
                    }
                });
            }
            return results.ToArray();
        }

        public static Plan PreviewGroup(string manifestPath, string id, SharedUse[] selection, Object replacement)
        {
            if (selection == null || selection.Length == 0 || selection.Select(u => u.Key).Distinct().Count() != selection.Length)
                throw new InvalidOperationException("異なる参照欄を選んでください。");
            var uses = Uses(manifestPath, id);
            if (selection.Any(use => uses.Count(u => u.Key == use.Key) != 1))
                throw Changed("共有先");
            string original = selection[0].Original;
            var entries = Read(original);
            var row = entries.OfType<JObject>().Single(item => (string)item["id"] == id);
            if ((string)row["status"] != "pending") throw Changed(id);
            CheckAddress((string)row["placeholder"]);
            var primary = CreatePlan(manifestPath, id, replacement, row, null, group: true);
            var representative = uses.SingleOrDefault(u => u.File == primary.File
                && (string)u.Target["object"] == primary.Hierarchy && (string)u.Target["component"] == primary.Component
                && (string)u.Target["property"] == primary.Property);
            if (representative == null || !representative.Matches(primary.Previous, primary.Before)) throw Changed(primary.File);
            var selected = selection.Select(u => u.Key).ToHashSet();
            bool complete = uses.Length == selection.Length;
            if (!complete && selected.Contains(representative.Key))
                throw new InvalidOperationException("一部の交換では未処理の代表欄を残してください。全欄を選ぶとまとめて退避できます。");

            var group = new Plan
            {
                ManifestPath = manifestPath, Original = original, Entries = entries, Row = row, Previous = primary.Previous,
                Next = primary.Next, Group = new List<Plan>(), Uses = uses, File = primary.File
            };
            int number = 1;
            foreach (var use in uses.Where(u => selected.Contains(u.Key)))
            {
                if (use.Source.Guid != primary.Previous.Guid || use.Source.LocalId != primary.Previous.LocalId)
                    throw new InvalidOperationException("代表欄と異なるサブアセットです。別の欄として交換してください。");
                Plan item = use == representative ? primary : PreviewAdditional(manifestPath, id, use, replacement);
                if (item.Original != original || !use.Matches(item.Previous, item.Before)
                    || !group.Next.Matches(item.Next.Value)) throw Changed(use.File);
                if (item == primary) item.Row = row;
                else
                {
                    while (entries.Any(r => (string)r["id"] == $"{id}-ref-{number}")) number++;
                    item.Row = (JObject)item.Row.DeepClone();
                    item.Row["id"] = $"{id}-ref-{number++}";
                    entries.Add(item.Row);
                }
                group.UpdatedIds.Add((string)item.Row["id"]);
                group.Group.Add(item);
            }
            if (complete) PlanRetirement(group, primary.Previous.Path);
            group.Description = $"{group.Previous} → {group.Next}\n" +
                string.Join("\n", uses.Select(u => (selected.Contains(u.Key) ? "交換 " : "未処理 ") + u)) +
                (complete ? $"\n全欄を照合後に退避 {group.Retired}" : "\n代表欄は未完了。仮素材を残します。");
            return group;
        }

        public static Plan PreviewAdditional(string manifestPath, string id, SharedUse use, Object replacement)
            => CreatePlan(manifestPath, id, replacement, null, null, use ?? throw new ArgumentNullException(nameof(use)));

        private static void CheckAdditional(SharedUse use, JObject row, JArray entries, string original)
        {
            string old = (string)row["placeholder"];
            if (use.Original != original || use.Id != (string)row["id"] || (string)row["status"] != "pending"
                || old != use.Source.Path || !Path.GetFileName(old).StartsWith(k_FileMarker, StringComparison.Ordinal))
                throw Changed(use.File);
            CheckAddress(old);
            var selected = use.Target;
            foreach (var entry in entries)
            {
                var target = entry["target"];
                if ((string)target?["file"] == use.File && (string)target["object"] == (string)selected["object"]
                    && (string)target["component"] == (string)selected["component"]
                    && ((string)target["property"] == (string)selected["property"]
                        || (string)target["property"] == Regex.Replace((string)selected["property"], @"\.Array\.data\[\d+\]", "")))
                    throw new InvalidOperationException($"一覧の {entry["id"]} と重なる欄です。代表の欄は最後に通常の手順で交換してください。");
            }
            // Never detach the last real use when the manifest's primary target is missing or stale.
            var primary = row["target"];
            if (primary == null || string.IsNullOrWhiteSpace((string)primary["property"]))
                throw new InvalidOperationException("先に代表の差し替え先を一覧に設定してください。");
            Visit(AssetPath((string)primary["file"]), (string)primary["object"], (string)primary["component"],
                (owner, _) =>
                {
                    string field = FindReference(owner, (string)primary["property"], old);
                    using SerializedObject serialized = new SerializedObject(owner);
                    SerializedProperty slot = serialized.FindProperty(field);
                    if (slot.objectReferenceValue.GetType() != use.Source.Value.GetType())
                        throw new InvalidOperationException("代表欄と種類の異なるサブアセットです。対応する設定を手動で確認してください。");
                    if (Inherited(owner, slot))
                        throw new InvalidOperationException("代表の欄は継承元の Prefab で指定してください。");
                }, false);
        }

        public static string Verify(string manifestPath, string id)
        {
            CheckEditor();
            JObject row = Read(File.ReadAllText(manifestPath)).OfType<JObject>().Single(entry => (string)entry["id"] == id);
            if (row["binding"] is not JObject saved) throw new InvalidOperationException("保存時の binding がありません。");
            JToken target = row["target"];
            string file = AssetPath((string)target["file"]);
            string path = AssetPath((string)row["path"]);
            string summary = null;
            Visit(file, (string)target["object"], (string)target["component"], (owner, _) =>
            {
                using SerializedObject serialized = new SerializedObject(owner);
                SerializedProperty slot = serialized.FindProperty((string)target["property"]);
                if (slot == null || slot.propertyType != SerializedPropertyType.ObjectReference || slot.objectReferenceValue == null)
                    throw Changed(file);
                var value = new Reference(slot.objectReferenceValue);
                if (value.Path != path || value.Guid != (string)saved["guid"] || value.LocalId != (long)saved["localId"])
                    throw Changed(file);
                summary = $"{id} 参照一致 {value}";
                if (value.Hash != (string)saved["assetHash"] || Fingerprint(file) != (string)saved["targetHash"])
                    summary += "\n内容が変更されています。外観と設定を再確認してください。";
            }, false);
            return summary;
        }

        private static void CheckAddress(string old)
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var entry = settings == null ? null : settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(old), true);
            if (entry != null)
                throw new InvalidOperationException($"Addressables 登録済み {entry.parentGroup?.Name} / {entry.address} "
                    + $"({entry.guid})。グループ・アドレス・ラベルを引き継ぐため手動で交換してください。");
        }
    }
}
