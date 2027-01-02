using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>既存グループとラベルを使った新規登録だけを扱う。移動・改名は行わない。</summary>
    public static class ImportAddress
    {
        public static JObject Plan(AddressableAssetSettings settings, string project, string path, string group,
            string address, string labels, string owner)
        {
            ImportProfiles.Check(path, project);
            if (AssetDatabase.LoadMainAssetAtPath(path) is not (GameObject or Texture or Sprite or Material or AudioClip or AnimationClip))
                throw new InvalidOperationException("モデル・Prefab・画像・Material・音声・クリップのいずれかを指定してください。");
            if (settings == null || string.IsNullOrWhiteSpace(group) || string.IsNullOrWhiteSpace(owner)
                || string.IsNullOrWhiteSpace(address) || address.Trim() != address || address.IndexOfAny(new[] { '[', ']', '\r', '\n' }) >= 0)
                throw new InvalidOperationException("グループ・アドレス・ロードと解放の担当を確認してください。");
            AddressableAssetGroup target = settings.FindGroup(group);
            if (target == null || target.ReadOnly || EditorUtility.IsDirty(target) || EditorUtility.IsDirty(settings)
                || target.GetSchema<BundledAssetGroupSchema>() is not BundledAssetGroupSchema schema || !schema.IncludeInBuild)
                throw new InvalidOperationException("保存済みでビルド対象のグループを指定してください。");
            string guid = AssetDatabase.AssetPathToGUID(path);
            string[] tags = labels.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToArray();
            if (tags.Except(settings.GetLabels()).Any()) throw new InvalidOperationException("既存ラベルだけを指定してください。");
            AddressableAssetEntry entry = settings.FindAssetEntry(guid, true);
            if (entry != null && (entry.IsSubAsset || entry.parentGroup != target || entry.address != address || !entry.labels.SetEquals(tags)))
                throw new InvalidOperationException("既存の登録・フォルダからの継承を変更できません。");
            if (settings.groups.Where(g => g != null).SelectMany(g => g.entries)
                .Any(e => e.guid != guid && e.address == address))
                throw new InvalidOperationException("別の素材に登録済みのアドレスです。");
            JObject plan = new()
            {
                ["project"] = project, ["path"] = path, ["guid"] = guid, ["group"] = group, ["address"] = address,
                ["owner"] = owner, ["labels"] = new JArray(tags), ["packing"] = schema.BundleMode.ToString(),
                ["profile"] = settings.profileSettings.GetProfileName(settings.activeProfileId),
                ["action"] = entry == null ? "add" : "keep", ["content"] = PlaceholderBinding.Fingerprint(path),
                ["groupHash"] = PlaceholderBinding.Fingerprint(AssetDatabase.GetAssetPath(target)),
                ["settings"] = settings.currentHash.ToString()
            };
            plan["revision"] = Hash128.Compute(plan.ToString(Formatting.None)).ToString();
            return plan;
        }

        public static JObject Apply(AddressableAssetSettings settings, string project, string path, string group,
            string address, string labels, string owner, string revision)
        {
            JObject plan = Plan(settings, project, path, group, address, labels, owner);
            if ((string)plan["revision"] != revision) throw new InvalidOperationException("登録予定を再確認してください。");
            if ((string)plan["action"] == "keep") return plan;
            AddressableAssetGroup target = settings.FindGroup(group);
            string file = AssetDatabase.GetAssetPath(target);
            string guid = (string)plan["guid"];
            byte[] original = File.ReadAllBytes(file);
            string backup = "Library/CaveImports/" + Guid.NewGuid().ToString("N") + ".asset";
            Directory.CreateDirectory("Library/CaveImports");
            File.WriteAllBytes(backup, original);
            try
            {
                AddressableAssetEntry entry = settings.CreateOrMoveEntry(guid, target);
                entry.SetAddress(address);
                foreach (string label in plan["labels"].Values<string>()) entry.SetLabel(label, true);
                AssetDatabase.SaveAssetIfDirty(target);
                AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                JObject result = Plan(settings, project, path, group, address, labels, owner);
                if ((string)result["action"] != "keep" || (string)result["guid"] != guid
                    || (string)result["content"] != (string)plan["content"])
                    throw new InvalidOperationException("登録後のグループまたは参照を確認できません。");
                return result;
            }
            catch (Exception cause)
            {
                try
                {
                    if (settings.FindAssetEntry(guid)?.parentGroup == target) settings.RemoveAssetEntry(guid);
                    File.WriteAllBytes(file, original);
                    AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                    if (settings.FindAssetEntry(guid) != null || !original.SequenceEqual(File.ReadAllBytes(file)))
                        throw new IOException("グループの復元を確認できません。");
                }
                catch (Exception restore)
                {
                    throw new AggregateException($"{backup} を {file} に戻して再読込してください。", cause, restore);
                }
                throw;
            }
        }
    }
}
