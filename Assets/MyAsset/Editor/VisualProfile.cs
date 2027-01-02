using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    /// <summary>表示を調整済みの工兵 Prefab 自体を正本とする。Variant の個別設定は上書きしない。</summary>
    public static class VisualProfile
    {
        private static readonly string[] s_Poses =
            { "motionCatalog", "flinchPose", "guardBreakPose", "knockbackPose", "wakeUpPose", "deathPose" };

        public static JObject Inspect(GameObject root)
        {
            JArray issues = new();
            void Report(string rule, string property, string expected, object actual, string severity = "runtime-invalid")
                => issues.Add(new JObject { ["rule"] = rule, ["severity"] = severity, ["property"] = property,
                    ["expected"] = expected, ["actual"] = actual?.ToString() ?? "未設定" });

            var actor = root.GetComponent<CharacterActor3D>();
            var visual = actor == null ? root.transform : actor.VisualRoot;
            Animator[] animators = root.GetComponentsInChildren<Animator>(true);
            Animator animator = animators.Length == 1 ? animators[0] : null;
            if (animator == null || !animator.enabled || animator.transform != visual)
                Report("ANIMATOR", "Visual", "表示ルートに有効な Animator 1個", animators.Length);
            if (animator != null && animator.applyRootMotion) Report("ROOT", "applyRootMotion", "false", true);
            var parameters = animator == null ? null : ModelComparison.Parameters(animator);
            foreach (string key in new[] { "Speed", "Grounded", "Guarding", "Dodging" })
            {
                string expected = key == "Speed" ? "Float" : "Bool";
                if ((string)parameters?[key] != expected) Report("PARAM", key, expected, parameters?[key]);
            }
            if (visual == null || !visual.IsChildOf(root.transform) || visual.GetComponentInChildren<Collider>(true) != null)
                Report("BODY", "Visual", "表示専用の階層。Collider は本体へ", visual);
            if (animator != null && animator.avatar != null && !animator.avatar.isValid)
                Report("AVATAR", "avatar", "有効な Avatar", animator.avatar);
            foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (skin.sharedMesh == null || skin.bones.Any(b => b == null || visual == null || !b.IsChildOf(visual)))
                    Report("RIG", skin.name, "同じ Visual 内の骨格と Mesh", skin.sharedMesh);
            }
            Transform anchor = visual == null ? null : visual.Find("ShotAnchor");
            if (anchor == null || !anchor.gameObject.activeSelf || anchor.localPosition.z <= 0)
                Report("SHOT", "ShotAnchor", "工兵の Visual 直下・前方", anchor?.localPosition);
            if (actor != null)
            {
                using var data = new SerializedObject(actor);
                var playback = data.FindProperty("animationController").objectReferenceValue as CharacterAnimationController;
                if (playback == null || playback.transform != visual || !playback.enabled)
                    Report("PLAYBACK", "animationController", "Visual の CharacterAnimationController", playback);
                var bindings = data.FindProperty("attackMotions");
                var attacks = new HashSet<Object>();
                for (int i = 0; i < bindings.arraySize; ++i)
                {
                    var entry = bindings.GetArrayElementAtIndex(i);
                    var attack = entry.FindPropertyRelative("attack").objectReferenceValue;
                    var motion = entry.FindPropertyRelative("motion").objectReferenceValue as MotionDefinition;
                    if (attack == null || !attacks.Add(attack) || motion == null || motion.info.activeClip == null)
                        Report("MOTION", entry.propertyPath, "重複しない技と有効相 Clip 付き Motion", motion);
                    if (motion == null) continue;
                    using var def = new SerializedObject(motion);
                    var mask = def.FindProperty("mask");
                    if (mask.objectReferenceValue == null && mask.objectReferenceEntityIdValue != EntityId.None)
                        Report("MASK", motion.name, "参照切れの Mask を再指定", "Missing");
                }
                if (bindings.arraySize == 0) Report("DEFAULT", "attackMotions", "技側の動作を確認", 0, "warning");
                foreach (string field in s_Poses)
                {
                    var prop = data.FindProperty(field);
                    if (prop.objectReferenceValue == null)
                        Report("OPTION", field, "必要な役割だけ指定", null, prop.objectReferenceEntityIdValue == EntityId.None ? "warning" : "runtime-invalid");
                }
                var problems = new List<string>();
                actor.MotionCatalog?.CollectProblems(problems);
                foreach (string problem in problems) Report("CATALOG", "motionCatalog", "一覧の参照・重複を修正", problem);
            }
            Report("POSE", "Visual", "足元・発射点・武器と判定を実動作で確認", "未判定", "manual");
            return new JObject { ["asset"] = root.name, ["parameters"] = parameters, ["issues"] = issues,
                ["valid"] = !issues.Any(i => (string)i["severity"] == "runtime-invalid") };
        }

        private static JToken Value(SerializedProperty prop)
        {
            if (prop.propertyType == SerializedPropertyType.Vector3)
            {
                Vector3 value = prop.vector3Value;
                return new JArray(value.x, value.y, value.z);
            }
            if (!prop.isArray)
            {
                var obj = prop.objectReferenceValue;
                return obj == null ? JValue.CreateNull() : new JValue($"{AssetDatabase.GetAssetPath(obj)}#{GlobalObjectId.GetGlobalObjectIdSlow(obj)}");
            }
            var result = new JArray();
            for (int i = 0; i < prop.arraySize; ++i)
            {
                var row = prop.GetArrayElementAtIndex(i);
                result.Add(new JObject { ["attack"] = Value(row.FindPropertyRelative("attack")),
                    ["motion"] = Value(row.FindPropertyRelative("motion")) });
            }
            return result;
        }

        private static bool SameBody(CharacterActor3D from, CharacterActor3D to)
        {
            using var source = new SerializedObject(from);
            using var target = new SerializedObject(to);
            var definition = source.FindProperty("characterInfo").objectReferenceValue;
            if (definition == null || definition != target.FindProperty("characterInfo").objectReferenceValue) return false;
            var a = source.FindProperty("attackMotions");
            var b = target.FindProperty("attackMotions");
            // 異なる技の個別設定を配列ごと消さない。空の欄にのみ一式の追加を許す。
            if (a.arraySize == 0 || b.arraySize == 0) return true;
            if (a.arraySize != b.arraySize) return false;
            for (int i = 0; i < a.arraySize; ++i)
            {
                if (a.GetArrayElementAtIndex(i).FindPropertyRelative("attack").objectReferenceValue
                    != b.GetArrayElementAtIndex(i).FindPropertyRelative("attack").objectReferenceValue) return false;
            }
            return true;
        }

        private static string[] Bones(GameObject root) =>
            root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .SelectMany(s => s.bones.Prepend(s.transform))
                .Select(b => b == null ? null : AnimationUtility.CalculateTransformPath(b, root.transform)).ToArray();

        public static JObject Plan(string source, string target) => Transfer(source, target, null);

        public static JObject Apply(string source, string target, string revision)
        {
            if (string.IsNullOrWhiteSpace(revision)) throw new InvalidOperationException("確認した revision が必要です。");
            return Transfer(source, target, revision);
        }

        private static JObject Transfer(string source, string target, string revision)
        {
            GameObject profile = PrefabTransfer.Load(source, false);
            GameObject asset = PrefabTransfer.Load(target, false);
            if (source == target || PrefabUtility.GetPrefabAssetType(asset) != PrefabAssetType.Variant
                || AssetDatabase.GetDependencies(source).Contains(target))
                throw new InvalidOperationException("正本と別の工兵 Variant を指定してください。親への反映はできません。");
            string Version() => Hash128.Compute(string.Join("|", new[] { source, target }.Select(path =>
                $"{path}:{AssetDatabase.GetAssetDependencyHash(path)}:{Hash128.Compute(File.ReadAllBytes(path))}"))).ToString();
            string version = Version();
            if (revision != null && revision != version) throw new InvalidOperationException("素材の版が変わりました。再確認してください。");
            JObject report = Inspect(profile);
            if (!(bool)report["valid"] || !profile.TryGetComponent(out CharacterActor3D from))
                throw new InvalidOperationException(report.ToString());

            GameObject root = PrefabUtility.LoadPrefabContents(target);
            JArray fields = new();
            byte[] original = null;
            try
            {
                var to = root.GetComponent<CharacterActor3D>();
                if (to == null || to.VisualRoot == null || !to.VisualRoot.TryGetComponent(out Animator animator)
                    || to.VisualRoot.Find("ShotAnchor") == null || root.GetComponentsInChildren<Animator>(true).Length != 1
                    || !SameBody(from, to) || from.VisualRoot.parent != from.transform || to.VisualRoot.parent != to.transform
                    || !Bones(profile).SequenceEqual(Bones(root)) || from.VisualRoot.name != to.VisualRoot.name)
                    throw new InvalidOperationException("同じキャラクター・技・骨格、Visual、Animator 1個、直下の ShotAnchor が必要です。");
                void Copy(Component src, Component dst, params string[] names)
                {
                    var parent = PrefabUtility.GetCorrespondingObjectFromSource(dst);
                    if (parent == null) throw new InvalidOperationException($"{dst.name} に継承元がありません。");
                    using var a = new SerializedObject(src);
                    using var b = new SerializedObject(dst);
                    using var basis = new SerializedObject(parent);
                    foreach (string name in names)
                    {
                        var next = a.FindProperty(name);
                        var current = b.FindProperty(name);
                        var inherited = Value(basis.FindProperty(name));
                        var present = Value(current);
                        var value = Value(next);
                        bool local = current.prefabOverride || !JToken.DeepEquals(present, inherited);
                        bool change = !local && value.Type != JTokenType.Null && !(value is JArray rows && rows.Count == 0)
                            && !JToken.DeepEquals(present, value);
                        fields.Add(new JObject { ["property"] = name, ["inherited"] = inherited, ["current"] = present,
                            ["source"] = value, ["override"] = local, ["change"] = change });
                        if (change) b.CopyFromSerializedProperty(next);
                    }
                    b.ApplyModifiedPropertiesWithoutUndo();
                }
                Copy(from.VisualRoot.GetComponent<Animator>(), animator, "m_Avatar", "m_Controller");
                Copy(from.VisualRoot.Find("ShotAnchor"), to.VisualRoot.Find("ShotAnchor"), "m_LocalPosition");
                Copy(from, to, s_Poses.Concat(new[] { "attackMotions" }).ToArray());
                var candidate = Inspect(root);
                var result = new JObject { ["source"] = source, ["target"] = target, ["revision"] = version,
                    ["fields"] = fields, ["diagnostics"] = candidate, ["saved"] = false };
                if (revision == null) return result;
                if (!(bool)candidate["valid"] || Version() != version) throw new InvalidOperationException(candidate.ToString());
                if (!fields.Any(f => (bool)f["change"])) return result;
                original = File.ReadAllBytes(target);
                PrefabUtility.SaveAsPrefabAsset(root, target, out bool saved);
                if (!saved) throw new IOException("Variant を保存できませんでした。");
                AssetDatabase.ImportAsset(target, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var actual = PrefabTransfer.Load(target, false);
                if (!(bool)Inspect(actual)["valid"]) throw new IOException("再読込後の検査に失敗しました。");
                foreach (var field in fields)
                {
                    string name = (string)field["property"];
                    Component component = name switch
                    {
                        "m_LocalPosition" => actual.GetComponent<CharacterActor3D>().VisualRoot.Find("ShotAnchor"),
                        "m_Avatar" or "m_Controller" => actual.GetComponentInChildren<Animator>(true),
                        _ => actual.GetComponent<CharacterActor3D>()
                    };
                    using var check = new SerializedObject(component);
                    if (!JToken.DeepEquals(Value(check.FindProperty(name)), field[(bool)field["change"] ? "source" : "current"]))
                        throw new IOException($"{name} が予定と一致しません。");
                }
                result["saved"] = true;
                return result;
            }
            catch
            {
                if (original != null)
                {
                    File.WriteAllBytes(target, original);
                    AssetDatabase.ImportAsset(target, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                }
                throw;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
