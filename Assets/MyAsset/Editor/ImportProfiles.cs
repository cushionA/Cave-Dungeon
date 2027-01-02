using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    /// <summary>取り込み済みの1素材を照合する。予定を作った時点では Importer を変更しない。</summary>
    public static class ImportProfiles
    {
        private const string k_Signal = "a618517cc5a24724ea47e3955fdad447";

        internal static void Check(string path, string project)
        {
            if (project != Path.GetDirectoryName(Application.dataPath)
                || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling
                || PrefabStageUtility.GetCurrentPrefabStage() != null
                || Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty))
                throw new InvalidOperationException("対象プロジェクトを確認し、再生・編集中の Prefab を閉じてシーンを保存してください。");
            if (string.IsNullOrEmpty(path) || !(path.StartsWith("Assets/MyAsset/Data/", StringComparison.Ordinal)
                    || path.StartsWith("Assets/MyAsset/UI/", StringComparison.Ordinal))
                || path.IndexOfAny(new[] { '\\', ':', '"', '\r', '\n' }) >= 0
                || path.Split('/').Any(s => s.Length == 0 || s.StartsWith(".", StringComparison.Ordinal))
                || !File.Exists(path) || !File.Exists(path + ".meta")
                || AssetDatabase.GUIDToAssetPath(AssetDatabase.AssetPathToGUID(path)) != path)
                throw new InvalidOperationException("MyAsset/Data または UI の取り込み済み素材を指定してください。");
            for (string current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("リンクを経由した変更はできません。");
            if ((File.GetAttributes(path + ".meta") & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("リンク先の .meta は変更できません。");
        }

        private static void CheckIntent(string path, string intent, string project)
        {
            // .meta だけ追跡済みの場合も既存 GUID の再利用になる。
            System.Diagnostics.ProcessStartInfo info = new("git", $"--literal-pathspecs ls-files --error-unmatch -- \"{path}\" \"{path}.meta\"")
            {
                WorkingDirectory = project, UseShellExecute = false, RedirectStandardOutput = true,
                RedirectStandardError = true, CreateNoWindow = true
            };
            using System.Diagnostics.Process process = System.Diagnostics.Process.Start(info);
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode > 1) throw new InvalidOperationException(error);
            if (intent != (output.Length == 0 ? "new" : "existing"))
                throw new InvalidOperationException("Git の追跡状態と new / existing が一致しません。");
        }

        internal static JObject Address(string guid)
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
            AddressableAssetEntry entry = settings == null ? null : settings.FindAssetEntry(guid, true);
            if (entry == null) return null;
            AddressableAssetGroup group = entry.parentGroup;
            BundledAssetGroupSchema schema = group.GetSchema<BundledAssetGroupSchema>();
            return new JObject
            {
                ["group"] = group.Name, ["address"] = entry.address, ["implicit"] = entry.IsSubAsset,
                ["labels"] = new JArray(entry.labels.OrderBy(x => x, StringComparer.Ordinal)),
                ["packing"] = schema == null ? null : schema.BundleMode.ToString(),
                ["profile"] = settings.profileSettings.GetProfileName(settings.activeProfileId)
            };
        }

        private static JObject Read(string path, string usage, string intent, string project, List<Action> writes)
        {
            Check(path, project);
            CheckIntent(path, intent, project);
            AssetImporter importer = AssetImporter.GetAtPath(path);
            if (importer == null || EditorUtility.IsDirty(importer) || AssetDatabase.LoadAllAssetsAtPath(path)
                .Any(item => item != null && EditorUtility.IsDirty(item)))
                throw new InvalidOperationException("未保存の設定や素材を確認してください。");
            string guid = AssetDatabase.AssetPathToGUID(path);
            string expected = guid switch
            {
                "f8f9ea8cc2efd56468b8329e7ab51281" or "98032638a72c98f4c9fc0f1544570e0f" => "character",
                "14bdcbbd50826ac4cafca44ae9929609" or "ae554f50f861ba4419ac450af21680fc" or "2a2fd030ac16ffe4586696f2baa09775" => "color",
                "08c845a20cb4e5142828e088ecd8dceb" => "equipment",
                "3e2ba329abf5f5e4287ddf7f97a07494" => "data",
                "5ed596318f7544179cf1fc1094ee9dd3" => "bgm",
                "7dde769a92e849eabecc81434be3de87" => "ambience",
                k_Signal => "se",
                _ => usage
            };
            if (usage != expected) throw new InvalidOperationException($"この GUID は {expected} 用です。");

            JArray changes = new();
            JObject fields = new();
            void Set<T>(string name, T before, T after, Action<T> setter)
            {
                fields[name] = before.ToString();
                if (EqualityComparer<T>.Default.Equals(before, after)) return;
                changes.Add(new JObject { ["field"] = name, ["before"] = before.ToString(), ["after"] = after.ToString() });
                writes.Add(() => setter(after));
            }

            switch (importer)
            {
                case TextureImporter t when usage is "color" or "normal" or "data" or "ui":
                    bool ui = usage == "ui";
                    if (t.textureType == TextureImporterType.Sprite && !ui
                        || t.textureType == TextureImporterType.NormalMap && usage != "normal"
                        || t.textureType is not (TextureImporterType.Default or TextureImporterType.Sprite or TextureImporterType.NormalMap))
                        throw new InvalidOperationException("既存のテクスチャ種別と用途が競合します。");
                    Set("textureType", t.textureType, ui ? TextureImporterType.Sprite :
                        usage == "normal" ? TextureImporterType.NormalMap : TextureImporterType.Default, v => t.textureType = v);
                    Set("sRGBTexture", t.sRGBTexture, usage is "color" or "ui", v => t.sRGBTexture = v);
                    Set("mipmapEnabled", t.mipmapEnabled, !ui, v => t.mipmapEnabled = v);
                    if (ui) Set("wrapMode", t.wrapMode, TextureWrapMode.Clamp, v => t.wrapMode = v);
                    TextureImporterPlatformSettings pc = t.GetPlatformTextureSettings("Standalone");
                    fields["standalone"] = pc.overridden ? $"{pc.maxTextureSize} {pc.format} {pc.textureCompression}" : "default";
                    fields["sampling"] = $"{t.filterMode} {t.wrapModeU}/{t.wrapModeV}";
                    fields["storage"] = $"{t.maxTextureSize} {t.textureCompression} readable={t.isReadable}";
                    break;
                case ModelImporter m when usage is "character" or "equipment" or "terrain" or "animation":
                    GameObject model = PrefabTransfer.Load(path, true);
                    if (usage is "equipment" or "terrain")
                    {
                        if (model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length != 0
                            || m.defaultClipAnimations.Length != 0 || AssetDatabase.LoadAllAssetsAtPath(path).Any(o => o is AnimationClip))
                            throw new InvalidOperationException("スキン・クリップを含むモデルを静的な装備や地形に変更できません。");
                        Set("importAnimation", m.importAnimation, false, v => m.importAnimation = v);
                        Set("isReadable", m.isReadable, false, v => m.isReadable = v);
                    }
                    if (usage == "animation")
                    {
                        if (m.defaultClipAnimations.Length == 0) throw new InvalidOperationException("元のクリップがありません。");
                        Set("importAnimation", m.importAnimation, true, v => m.importAnimation = v);
                    }
                    fields["mesh"] = $"{m.globalScale} fileScale={m.useFileScale} axis={m.bakeAxisConversion} {m.importNormals} {m.importTangents} {m.meshCompression} readable={m.isReadable}";
                    fields["rig"] = $"{m.animationType} {m.avatarSetup} optimize={m.optimizeGameObjects} animation={m.importAnimation} {m.animationCompression}";
                    fields["material"] = $"{m.materialImportMode} {m.materialLocation}";
                    fields["collider"] = m.addCollider;
                    fields["clips"] = new JArray(m.clipAnimations.Select(c => $"{c.name} loop={c.loopTime} events={c.events?.Length}"));
                    break;
                case AudioImporter audio when usage is "bgm" or "ambience" or "se":
                    AudioImporterSampleSettings sample = audio.defaultSampleSettings;
                    if (audio.ContainsSampleSettingsOverride("Standalone"))
                    {
                        AudioImporterSampleSettings pcAudio = audio.GetOverrideSampleSettings("Standalone");
                        fields["standalone"] = $"{pcAudio.loadType} {pcAudio.compressionFormat} {pcAudio.sampleRateSetting}";
                    }
                    else fields["standalone"] = "default";
                    fields["audio"] = $"{sample.compressionFormat} {sample.sampleRateSetting} mono={audio.forceToMono} preload={sample.preloadAudioData}";
                    Set("loadType", sample.loadType, guid == k_Signal ? AudioClipLoadType.DecompressOnLoad : AudioClipLoadType.CompressedInMemory,
                        v => { sample.loadType = v; audio.defaultSampleSettings = sample; });
                    break;
                case AssetImporter _ when usage == "material" && AssetDatabase.LoadMainAssetAtPath(path) is Material material:
                    fields["shader"] = material.shader.name;
                    fields["textures"] = new JArray(material.GetTexturePropertyNames().Where(k => material.GetTexture(k) != null));
                    break;
                case AssetImporter _ when usage == "prefab" && path.EndsWith(".prefab", StringComparison.Ordinal):
                    GameObject prefab = PrefabTransfer.Load(path, false);
                    fields["prefab"] = PrefabUtility.GetPrefabAssetType(prefab).ToString();
                    fields["colliders"] = prefab.GetComponentsInChildren<Collider>(true).Length;
                    fields["lod"] = prefab.GetComponentsInChildren<LODGroup>(true).Length;
                    fields["rootMotion"] = prefab.GetComponentsInChildren<Animator>(true).Any(a => a.applyRootMotion);
                    break;
                default: throw new InvalidOperationException("素材の種類と用途を確認してください。");
            }

            JArray objects = CaveAgent.Inspect(path);
            JObject report = new()
            {
                ["project"] = project, ["path"] = path, ["usage"] = usage, ["intent"] = intent, ["guid"] = guid,
                ["target"] = EditorUserBuildSettings.activeBuildTarget.ToString(), ["fields"] = fields,
                ["changes"] = changes, ["address"] = Address(guid),
                ["exception"] = guid == k_Signal ? "短い単発の合図。既存の DecompressOnLoad と preloadAudioData=false を維持。" : null,
                ["identities"] = new JArray(objects.Select(o => $"{o["type"]}:{o["localId"]}").OrderBy(id => id, StringComparer.Ordinal)),
                ["dependencies"] = new JArray(AssetDatabase.GetDependencies(path, false).OrderBy(p => p, StringComparer.Ordinal)),
                ["fingerprint"] = PlaceholderBinding.Fingerprint(path),
                ["dependencyHash"] = AssetDatabase.GetAssetDependencyHash(path).ToString()
            };
            report["revision"] = Hash128.Compute(report.ToString(Formatting.None)).ToString();
            return report;
        }

        public static JObject Plan(string path, string usage, string intent, string project) =>
            Read(path, usage, intent, project, new List<Action>());

        public static JObject Apply(string path, string usage, string intent, string project, string revision, Action afterImport = null)
        {
            List<Action> writes = new();
            JObject before = Read(path, usage, intent, project, writes);
            if ((string)before["revision"] != revision)
                throw new InvalidOperationException("予定が変わりました。再確認してください。");
            if (writes.Count == 0) return before;
            string meta = path + ".meta";
            byte[] original = File.ReadAllBytes(meta);
            string backup = "Library/CaveImports/" + Guid.NewGuid().ToString("N") + ".meta";
            Directory.CreateDirectory("Library/CaveImports");
            File.WriteAllBytes(backup, original);
            try
            {
                AssetImporter importer = AssetImporter.GetAtPath(path);
                foreach (Action write in writes) write();
                importer.SaveAndReimport();
                afterImport?.Invoke();
                JObject result = Plan(path, usage, intent, project);
                // 新規 UI の Sprite 追加は許すが、既存の参照を消さない。
                bool sameObjects = JToken.DeepEquals(before["identities"], result["identities"])
                    || intent == "new" && !before["identities"].Values<string>().Except(result["identities"].Values<string>()).Any();
                if (!sameObjects || ((JArray)result["changes"]).Count != 0 || new[] { "guid", "address", "dependencies" }
                    .Any(field => !JToken.DeepEquals(before[field], result[field])))
                    throw new InvalidOperationException("再読込後の設定・識別子または参照が一致しません。");
                return result;
            }
            catch (Exception cause)
            {
                try
                {
                    File.WriteAllBytes(meta, original);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                    if (!original.SequenceEqual(File.ReadAllBytes(meta))) throw new IOException("復元後の .meta に差分があります。");
                }
                catch (Exception restore)
                {
                    throw new AggregateException($"{backup} を {meta} に戻して再インポートしてください。", cause, restore);
                }
                throw;
            }
        }
    }
}
