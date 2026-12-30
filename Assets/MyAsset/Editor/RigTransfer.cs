using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using static Game.Editor.PrefabTransfer;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>同じ骨格で再出力されたスキンを、既存の装備・制御を持つ Prefab の複製に移す。</summary>
    public static class RigTransfer
    {
        // FBX と Prefab の float 丸めを許容。位置成分は 0.1 mm。
        private const float k_Tolerance = 1e-4f;

        public static JObject Preview(string source, string target) =>
            Inspect(Load(source, true), Load(target, false), out _);

        public static JObject Create(string source, string target, string output)
        {
            CheckOutput(output);
            GameObject model = Load(source, true);
            GameObject template = Load(target, false);
            Hash128 meshHash = AssetDatabase.GetAssetDependencyHash(source);
            Hash128 rigHash = AssetDatabase.GetAssetDependencyHash(target);
            string temporary = output.Substring(0, output.LastIndexOf('/') + 1) + Guid.NewGuid().ToString("N") + ".prefab";
            CheckOutput(temporary);
            GameObject copy = PrefabUtility.LoadPrefabContents(target);
            try
            {
                JObject report = Inspect(model, copy, out var transfers);
                report["target"] = target;
                if (!(bool)report["compatible"]) throw new InvalidOperationException(report["errors"].ToString());
                foreach (var transfer in transfers) transfer();
                PrefabUtility.SaveAsPrefabAsset(copy, temporary, out bool success);
                if (!success) throw new IOException($"Prefab の保存に失敗しました。{temporary}");
                AssetDatabase.ImportAsset(temporary, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var saved = Load(temporary, false);
                var check = Inspect(model, saved, out _, verify: true);
                if (!(bool)check["compatible"] || !KeptSettings(template, saved))
                    throw new InvalidOperationException($"保存後のメッシュ・骨格・描画設定を確認してください。{check["errors"]}");
                if (AssetDatabase.GetAssetDependencyHash(source) != meshHash || AssetDatabase.GetAssetDependencyHash(target) != rigHash)
                    throw new InvalidOperationException("処理中に入力が変わりました。骨格を再確認してください。");
                CheckOutput(output);
                string error = AssetDatabase.MoveAsset(temporary, output);
                if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
                report["output"] = output;
                return report;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(copy);
                if (File.Exists(temporary)) AssetDatabase.DeleteAsset(temporary);
            }
        }

        private static string Relative(Transform node) => node == node.root ? "." : AnimationUtility.CalculateTransformPath(node, node.root);

        private static Dictionary<string, SkinnedMeshRenderer> Skins(GameObject root, string side, JArray errors)
        {
            var paths = new HashSet<string>();
            var skins = new Dictionary<string, SkinnedMeshRenderer>();
            foreach (Transform node in root.GetComponentsInChildren<Transform>(true))
            {
                string path = Relative(node);
                if (node != root.transform && (string.IsNullOrEmpty(node.name) || node.name.Contains('/')))
                    errors.Add($"{side} 階層名が不正です。{path}");
                if (!paths.Add(path)) errors.Add($"{side} 階層が重複しています。{path}");
                foreach (var skin in node.GetComponents<SkinnedMeshRenderer>())
                    if (!skins.TryAdd(path, skin)) errors.Add($"{side} SkinnedMeshRenderer が重複しています。{path}");
            }
            if (skins.Count == 0) errors.Add($"{side} SkinnedMeshRenderer がありません。");
            return skins;
        }

        private static JObject Inspect(GameObject source, GameObject target, out List<Action> transfers, bool verify = false)
        {
            var errors = new JArray();
            var renderers = new JArray();
            transfers = new List<Action>();
            string sourceRig = AvatarKind(source, errors);
            string targetRig = AvatarKind(target, errors);
            if (sourceRig != targetRig) errors.Add($"Animator の種類が異なります。{sourceRig} → {targetRig}");
            else if (sourceRig == "Humanoid" && !HumanMapping(source, errors).SequenceEqual(HumanMapping(target, errors)))
                errors.Add("Avatar の人体ボーンと階層パスの対応が異なります。");
            var from = Skins(source, "source", errors);
            var to = Skins(target, "target", errors);
            foreach (string path in from.Keys.Union(to.Keys).OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!from.TryGetValue(path, out var input) || !to.TryGetValue(path, out var output))
                {
                    errors.Add($"{path} の SkinnedMeshRenderer が {(input == null ? "source" : "target")} にありません。");
                    continue;
                }
                CheckSkin(path, input, output, errors, renderers, transfers, verify);
            }
            return new JObject
            {
                ["source"] = AssetDatabase.GetAssetPath(source), ["target"] = AssetDatabase.GetAssetPath(target),
                ["sourceRig"] = sourceRig, ["targetRig"] = targetRig, ["renderers"] = renderers,
                ["compatible"] = errors.Count == 0, ["errors"] = errors
            };
        }

        private static string AvatarKind(GameObject root, JArray errors)
        {
            Animator[] animators = root.GetComponentsInChildren<Animator>(true);
            if (animators.Length == 0) return "none";
            if (animators.Length != 1 || animators[0].gameObject != root)
            {
                errors.Add($"{root.name} の Animator はルートに一つだけ配置してください。");
                return "invalid";
            }
            Avatar avatar = animators[0].avatar;
            if (avatar == null) return "no-avatar";
            if (!avatar.isValid)
            {
                errors.Add($"{root.name} の Avatar が無効です。");
                return "invalid";
            }
            return avatar.isHuman ? "Humanoid" : "Generic";
        }

        internal static IEnumerable<(string humanName, string path)> HumanMapping(GameObject root, JArray errors)
        {
            var human = root.GetComponent<Animator>().avatar.humanDescription.human;
            if (human == null || human.Length == 0)
            {
                errors.Add($"{root.name} の Avatar を再インポートして人体ボーンを確認してください。");
                yield break;
            }
            var transforms = root.GetComponentsInChildren<Transform>(true).ToLookup(t => t.name);
            foreach (var bone in human.OrderBy(item => item.humanName, StringComparer.Ordinal))
            {
                var candidates = transforms[bone.boneName];
                if (candidates.Count() != 1) errors.Add($"{root.name} Avatar の {bone.boneName} を一つに特定できません。");
                else yield return (bone.humanName, Relative(candidates.Single()));
            }
        }

        private static bool CheckBones(SkinnedMeshRenderer skin, string label, JArray errors)
        {
            int before = errors.Count;
            var mesh = skin.sharedMesh;
            var bones = skin.bones;
            if (mesh == null || EditorUtility.IsDirty(mesh) || bones.Length == 0 || mesh.bindposeCount != bones.Length)
                errors.Add($"{label} 保存済み Mesh と bones、bindpose の数を確認してください。");
            if (skin.rootBone == null || skin.rootBone.root != skin.transform.root)
                errors.Add($"{label} rootBone が未指定または外部参照です。");
            var seen = new HashSet<Transform>();
            for (int i = 0; i < bones.Length; ++i)
            {
                if (bones[i] == null || bones[i].root != skin.transform.root) errors.Add($"{label} bones[{i}] が未指定または外部参照です。");
                else if (!seen.Add(bones[i])) errors.Add($"{label} bones[{i}] が重複しています。{Relative(bones[i])}");
            }
            return errors.Count == before;
        }

        private static bool SameMatrix(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; ++i)
                if (!(Mathf.Abs(a[i] - b[i]) <= k_Tolerance)) return false;
            return a.determinant != 0 && b.determinant != 0;
        }

        private static Matrix4x4 InRig(Transform node) => node.root.worldToLocalMatrix * node.localToWorldMatrix;

        private static void CheckSkin(string path, SkinnedMeshRenderer input, SkinnedMeshRenderer output,
            JArray errors, JArray renderers, List<Action> transfers, bool verify)
        {
            bool valid = CheckBones(input, $"source {path}", errors);
            if (!CheckBones(output, $"target {path}", errors) || !valid) return;
            Mesh mesh = input.sharedMesh;
            Mesh old = output.sharedMesh;
            Transform[] bones = input.bones;
            Transform[] existing = output.bones;
            var sourcePaths = bones.Select(Relative).ToArray();
            var targetPaths = existing.Select(Relative).ToArray();
            var indices = sourcePaths.Select(p => Array.IndexOf(targetPaths, p)).ToArray();
            string root = Relative(input.rootBone);
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh, out string guid, out long localId) || localId == 0)
                errors.Add($"{path} メッシュの参照を識別できません。");
            renderers.Add(new JObject
            {
                ["path"] = path, ["mesh"] = mesh.name, ["asset"] = AssetDatabase.GetAssetPath(mesh),
                ["guid"] = guid, ["localId"] = localId.ToString(), ["targetIndices"] = new JArray(indices),
                ["rootBone"] = root, ["bones"] = new JArray(sourcePaths), ["materials"] = output.sharedMaterials.Length
            });
            if (bones.Length != existing.Length || root != Relative(output.rootBone))
                errors.Add($"{path} bones の数または rootBone が異なります。{root} → {Relative(output.rootBone)}");
            if (!SameMatrix(InRig(input.rootBone), InRig(output.rootBone)) || !SameMatrix(InRig(input.transform), InRig(output.transform)))
                errors.Add($"{path} または rootBone {root} の初期姿勢が異なります。");
            if (mesh.subMeshCount != old.subMeshCount || mesh.subMeshCount != output.sharedMaterials.Length
                || output.sharedMaterials.Any(m => m == null || m.shader == null))
                errors.Add($"{path} 移行先の Material とサブメッシュを確認してください。");
            if (mesh.blendShapeCount != old.blendShapeCount || Enumerable.Range(0, mesh.blendShapeCount)
                .Any(i => mesh.GetBlendShapeName(i) != old.GetBlendShapeName(i)))
                errors.Add($"{path} BlendShape の名前または順番が異なります。");
            if (!ValidWeights(mesh, bones.Length)) errors.Add($"{path} 頂点のボーン番号またはウェイトが不正です。");
            // bindpose はインデックスでなく、各 Mesh が同じ相対パスに割り当てた行列同士を比較する。
            Matrix4x4[] poses = mesh.bindposes;
            Matrix4x4[] oldPoses = old.bindposes;
            var mapped = new Transform[bones.Length];
            for (int i = 0; i < bones.Length; ++i)
            {
                int index = indices[i];
                if (index < 0)
                {
                    errors.Add($"{path} bones[{i}] {sourcePaths[i]} が移行先にありません。");
                    continue;
                }
                mapped[i] = existing[index];
                if (!SameMatrix(poses[i], oldPoses[index]))
                    errors.Add($"{path} bones[{i}] {sourcePaths[i]} の bindpose が異なるか無効です。");
                if (!SameMatrix(InRig(bones[i]), InRig(mapped[i])))
                    errors.Add($"{path} bones[{i}] {sourcePaths[i]} の初期姿勢が異なります。");
            }
            if (verify && (mesh != old || !existing.SequenceEqual(mapped)))
                errors.Add($"{path} 保存した Mesh または bones の順番が一致しません。");
            Transform rootBone = output.rootBone;
            Bounds bounds = output.localBounds;
            bounds.Encapsulate(input.localBounds);
            transfers.Add(() =>
            {
                output.sharedMesh = mesh;
                output.bones = mapped;
                output.rootBone = rootBone;
                output.localBounds = bounds;
            });
        }

        private static bool ValidWeights(Mesh mesh, int count)
        {
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            if (counts.Length != mesh.vertexCount || counts.Length == 0) return false;
            int index = 0;
            foreach (byte influences in counts)
            {
                float sum = 0;
                for (int j = 0; j < influences; ++j)
                {
                    if (index >= weights.Length) return false;
                    BoneWeight1 weight = weights[index++];
                    if (weight.boneIndex < 0 || weight.boneIndex >= count || !(weight.weight > 0)) return false;
                    sum += weight.weight;
                }
                if (!(Mathf.Abs(sum - 1) <= k_Tolerance)) return false;
            }
            return index == weights.Length;
        }

        private static bool KeptSettings(GameObject template, GameObject saved)
        {
            var animator = template.GetComponent<Animator>();
            var copy = saved.GetComponent<Animator>();
            if ((animator == null) != (copy == null) || animator != null && (animator.avatar != copy.avatar
                || animator.runtimeAnimatorController != copy.runtimeAnimatorController)) return false;
            var expected = Skins(template, "target", new JArray());
            return saved.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .All(s => expected[Relative(s.transform)].sharedMaterials.SequenceEqual(s.sharedMaterials));
        }
    }
}
