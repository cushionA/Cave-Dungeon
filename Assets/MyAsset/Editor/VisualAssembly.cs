using System;
using System.IO;
using System.Linq;
using Game.Runtime;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    /// <summary>召喚モデルの Body を動かす既存の演出と ShotAnchor を残し、子の描画だけを交換する。</summary>
    public static class VisualAssembly
    {
        public static JObject Preview(string template, string source, string pose = "") => Assemble(template, source, null, pose);
        public static JObject Create(string template, string source, string output, string pose = "")
        {
            PrefabTransfer.CheckOutput(output);
            return Assemble(template, source, output, pose);
        }

        private static Transform Validate(GameObject root)
        {
            var animator = root.GetComponent<Animator>();
            Transform body = root.transform.Find("Body");
            Transform anchor = root.transform.Find("ShotAnchor");
            if (body == null || anchor == null || !root.activeSelf || !body.gameObject.activeSelf || !anchor.gameObject.activeSelf
                || root.transform.childCount != 2 || anchor.childCount != 0 || animator == null || animator.avatar != null
                || animator.applyRootMotion || !animator.enabled || animator.runtimeAnimatorController == null
                || !root.TryGetComponent(out CharacterAnimationController playback) || !playback.enabled
                || root.GetComponentsInChildren<Component>(true).Any(c => c == null || !(c is Transform
                    || c.gameObject == root && c is Animator or CharacterAnimationController
                    || c.transform.IsChildOf(body) && c is MeshRenderer or SkinnedMeshRenderer or MeshFilter)))
                throw new InvalidOperationException("本体と分離した召喚用の外見を指定してください。ルートの Animator と制御、直下の Body と ShotAnchor が必要です。");
            return body;
        }

        // 召喚のプールは Animator を一つだけ初期化する。二重の制御を残さず、関節の待機姿勢を複製に写す。
        private static AnimationClip Idle(GameObject model, string pose)
        {
            if (pose == "bind") return null;
            var animator = model.GetComponent<Animator>();
            bool human = animator != null && animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman;
            if (!human && string.IsNullOrEmpty(pose)) return null;
            if (!human) throw new InvalidOperationException("待機姿勢には有効な Humanoid Avatar が必要です。");
            var clips = animator.runtimeAnimatorController?.animationClips
                .Where(c => c != null && string.Equals(c.name, "Idle", StringComparison.OrdinalIgnoreCase))
                .Distinct().ToArray();
            var clip = string.IsNullOrEmpty(pose)
                ? (clips?.Length == 1 ? clips[0] : null)
                : AssetDatabase.LoadAssetAtPath<AnimationClip>(pose);
            string path = clip != null ? AssetDatabase.GetAssetPath(clip) : "";
            if (clip == null || !clip.humanMotion || clip.empty || EditorUtility.IsDirty(clip)
                || !path.StartsWith("Assets/", StringComparison.Ordinal) || !path.EndsWith(".anim", StringComparison.Ordinal)
                || !string.IsNullOrEmpty(pose) && path != pose
                || AnimationUtility.GetObjectReferenceCurveBindings(clip).Length != 0
                || AnimationUtility.GetCurveBindings(clip).Any(b => b.type != typeof(Animator) || !string.IsNullOrEmpty(b.path)))
                throw new InvalidOperationException("Humanoid の待機姿勢に使う単体 .anim を --pose で指定してください。元の姿勢で進める場合は --pose bind を明示します。");
            var errors = new JArray();
            ClipTransfer.CheckHumanoid(model, AnimationUtility.GetCurveBindings(clip), errors);
            if (errors.Count > 0) throw new InvalidOperationException(errors.ToString());
            return clip;
        }

        private static JObject Assemble(string template, string source, string output, string pose)
        {
            GameObject original = PrefabTransfer.Load(template, false);
            Validate(original);
            GameObject model = PrefabTransfer.Load(source, true);
            if (!model.activeSelf || Path.GetFileName(source).StartsWith("PLACEHOLDER_", StringComparison.Ordinal)
                || model.GetComponentsInChildren<Component>(true).Any(c => c == null ||
                    c is not (Transform or MeshRenderer or SkinnedMeshRenderer or MeshFilter)
                    && !(c is Animator && c.gameObject == model)))
                throw new InvalidOperationException("モデルは描画・骨格とルートの Animator のみにしてください。物理・戦闘・スクリプトは移植しません。");
            AnimationClip idle = Idle(model, pose);
            var inputs = idle == null ? new[] { template, source } : new[] { template, source, AssetDatabase.GetAssetPath(idle) };
            var hashes = inputs.Select(p => AssetDatabase.GetAssetDependencyHash(p)).ToArray();
            GameObject root = PrefabUtility.LoadPrefabContents(template);
            string temporary = null;
            try
            {
                Transform body = Validate(root);
                Bounds before = Measure(body);
                // Body の原点・回転を保つ。仮形状を作った非等方スケールは子に継承させない。
                for (int i = body.childCount - 1; i >= 0; --i) Object.DestroyImmediate(body.GetChild(i).gameObject);
                foreach (var component in body.GetComponents<Component>())
                    if (component is Renderer) Object.DestroyImmediate(component);
                if (body.TryGetComponent(out MeshFilter filter)) Object.DestroyImmediate(filter);
                body.localScale = Vector3.one;
                var shape = Object.Instantiate(model, body, false);
                shape.name = model.name;
                if (idle != null)
                {
                    var local = shape.transform;
                    Vector3 position = local.localPosition;
                    Quaternion rotation = local.localRotation;
                    idle.SampleAnimation(shape, 0f);
                    local.SetLocalPositionAndRotation(position, rotation);
                }
                if (shape.TryGetComponent(out Animator incoming)) Object.DestroyImmediate(incoming);
                Bounds incomingBounds = Measure(body);
                float ratio = before.size.y / incomingBounds.size.y;
                shape.transform.localScale *= ratio;
                Bounds scaled = Measure(body);
                Vector3 shift = before.center - scaled.center;
                shape.transform.localPosition += Quaternion.Inverse(body.localRotation) * shift;
                Bounds after = Measure(body);
                CheckSize(before, after);
                var report = new JObject
                {
                    ["template"] = template, ["source"] = source, ["before"] = Describe(before), ["after"] = Describe(after),
                    ["scaleFactor"] = ratio, ["skins"] = shape.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length,
                    ["pose"] = idle == null ? "bind" : AssetDatabase.GetAssetPath(idle),
                    ["animation"] = "元の Animator で Body 全体を動かします。候補の Animator・個別の関節モーションは移しません。"
                };
                if (output == null) return report;

                temporary = output.Substring(0, output.LastIndexOf('/') + 1) + Guid.NewGuid().ToString("N") + ".prefab";
                PrefabTransfer.CheckOutput(temporary);
                PrefabUtility.SaveAsPrefabAsset(root, temporary, out bool saved);
                if (!saved) throw new IOException("外見の保存に失敗しました。");
                AssetDatabase.ImportAsset(temporary, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var check = PrefabTransfer.Load(temporary, false);
                var verified = Measure(Validate(check));
                CheckSize(before, verified);
                Transform previousAnchor = original.transform.Find("ShotAnchor");
                Transform currentAnchor = check.transform.Find("ShotAnchor");
                if (previousAnchor.localPosition != currentAnchor.localPosition || previousAnchor.localRotation != currentAnchor.localRotation
                    || original.GetComponent<Animator>().runtimeAnimatorController != check.GetComponent<Animator>().runtimeAnimatorController
                    || !hashes.SequenceEqual(inputs.Select(p => AssetDatabase.GetAssetDependencyHash(p))))
                    throw new InvalidOperationException("保存後の発射点・制御または入力が変わりました。");
                PrefabTransfer.CheckOutput(output);
                string error = AssetDatabase.MoveAsset(temporary, output);
                if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                report["output"] = output;
                report["after"] = Describe(verified);
                // 旧 GUID のまま入れ替えるのは、この組み合わせを再検証した候補だけ。
                try
                {
                    var files = new JObject();
                    foreach (string path in AssetDatabase.GetDependencies(output, true)
                        .Concat(inputs).Append(output).Distinct().Where(p => p.StartsWith("Assets/", StringComparison.Ordinal)))
                        files[path] = PlaceholderBinding.Fingerprint(path);
                    string folder = "Library/CaveVisuals";
                    Directory.CreateDirectory(folder);
                    string receipt = folder + "/" + AssetDatabase.AssetPathToGUID(output) + ".json";
                    var record = new JObject { ["template"] = template, ["path"] = output, ["files"] = files };
                    using var stream = new StreamWriter(new FileStream(receipt, FileMode.CreateNew, FileAccess.Write));
                    stream.Write(record.ToString());
                }
                catch
                {
                    AssetDatabase.DeleteAsset(output);
                    throw;
                }
                return report;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
                if (temporary != null && File.Exists(temporary)) AssetDatabase.DeleteAsset(temporary);
            }
        }

        /// <summary>同じカメラと倍率で、保存した外見の足元・向き・待機姿勢を確認する。</summary>
        public static JObject Render(string template, string candidate)
        {
            GameObject left = PrefabTransfer.Load(template, false);
            GameObject right = PrefabTransfer.Load(candidate, false);
            Bounds a = Measure(Validate(left));
            Bounds b = Measure(Validate(right));
            CheckSize(a, b);
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("描画を有効にした Editor で実行してください。");
            var preview = new PreviewRenderUtility();
            Texture2D image = null;
            try
            {
                float radius = Mathf.Max(a.extents.magnitude, b.extents.magnitude);
                float span = Mathf.Max(a.size.y * .56f, radius * .9f);
                preview.BeginStaticPreview(new Rect(0, 0, 1120, 620));
                for (int i = 0; i < 2; ++i)
                {
                    var instance = preview.InstantiatePrefabInScene(i == 0 ? left : right);
                    instance.transform.SetPositionAndRotation(Vector3.right * (i == 0 ? span : -span),
                        Quaternion.Euler(0, -23, 0));
                }
                var camera = preview.camera;
                var center = Vector3.up * a.center.y;
                camera.transform.position = center + new Vector3(0, .25f, 5) * span;
                camera.transform.LookAt(center);
                camera.orthographic = true;
                camera.orthographicSize = span * 1.18f;
                camera.nearClipPlane = .01f;
                camera.farClipPlane = span * 12f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.17f, .2f, .25f);
                preview.ambientColor = new Color(.5f, .54f, .59f);
                preview.lights[0].intensity = 1.7f;
                preview.lights[0].transform.rotation = Quaternion.Euler(32, 150, 0);
                preview.lights[1].intensity = 1.1f;
                preview.lights[1].transform.rotation = Quaternion.Euler(18, -40, 0);
                preview.Render(true);
                image = preview.EndStaticPreview();
                const string folder = "Library/CaveVisuals";
                Directory.CreateDirectory(folder);
                string png = folder + "/" + Guid.NewGuid().ToString("N") + ".png";
                File.WriteAllBytes(png, image.EncodeToPNG());
                return new JObject { ["image"] = png, ["left"] = template, ["right"] = candidate };
            }
            finally
            {
                if (image != null) Object.DestroyImmediate(image);
                preview.Cleanup();
            }
        }

        private static JObject Describe(Bounds box) => new JObject
        {
            ["height"] = box.size.y, ["footY"] = box.min.y, ["width"] = box.size.x, ["depth"] = box.size.z
        };

        private static void CheckSize(Bounds before, Bounds after)
        {
            if (!(Vector3.Distance(before.center, after.center) <= .002f && Mathf.Abs(before.size.y - after.size.y) <= .002f))
                throw new InvalidOperationException($"初期姿勢の接地位置と高さが一致しません。{before} → {after}");
        }

        // BakeMesh はスケールを変更した直後のプレビューで姿勢更新を待つ場合がある。
        // 保存前後とも初期姿勢のボーン行列から頂点を外見ルートの座標に変換する。
        private static Bounds SkinBounds(SkinnedMeshRenderer skin, Transform body)
        {
            Mesh mesh = skin.sharedMesh;
            var bones = skin.bones;
            if (mesh == null || skin.rootBone == null || !skin.rootBone.IsChildOf(body)
                || bones.Length == 0 || bones.Length != mesh.bindposeCount
                || bones.Any(b => b == null || !b.IsChildOf(body)) || mesh.vertexCount == 0
                || Enumerable.Range(0, mesh.blendShapeCount).Any(i => skin.GetBlendShapeWeight(i) != 0))
                throw new InvalidOperationException($"{skin.name} のボーン・ルート・バインド姿勢と表情の初期値を確認してください。");
            var matrices = mesh.bindposes;
            Matrix4x4 frame = body.parent.worldToLocalMatrix;
            for (int i = 0; i < matrices.Length; i++) matrices[i] = frame * bones[i].localToWorldMatrix * matrices[i];
            var vertices = mesh.vertices;
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            if (vertices.Length != mesh.vertexCount || counts.Length != vertices.Length)
                throw new InvalidOperationException($"{skin.name} の頂点またはウェイトを取得できません。");
            Bounds box = default;
            int index = 0;
            for (int i = 0; i < vertices.Length; ++i)
            {
                Vector3 position = Vector3.zero;
                float total = 0;
                for (int j = 0; j < counts[i]; ++j)
                {
                    BoneWeight1 influence = weights[index++];
                    position += matrices[influence.boneIndex].MultiplyPoint3x4(vertices[i]) * influence.weight;
                    total += influence.weight;
                }
                if (!(Mathf.Abs(total - 1) <= .002f))
                    throw new InvalidOperationException($"{skin.name} の頂点 {i} のウェイトを確認してください。");
                if (i == 0) box = new Bounds(position, Vector3.zero);
                else box.Encapsulate(position);
            }
            return box;
        }

        private static Bounds Measure(Transform body)
        {
            Bounds? box = null;
            foreach (Renderer renderer in body.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.enabled || !renderer.gameObject.activeSelf || renderer.forceRenderingOff)
                    throw new InvalidOperationException($"{renderer.name} の描画を有効にしてから比較してください。");
                for (Transform t = renderer.transform; t != body; t = t.parent)
                    if (!t.gameObject.activeSelf) throw new InvalidOperationException("無効な親を持つ描画を有効にしてから比較してください。");
                var skin = renderer as SkinnedMeshRenderer;
                Mesh mesh = skin != null ? skin.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null || mesh.vertexCount == 0 || mesh.subMeshCount == 0 || renderer.sharedMaterials.Length < mesh.subMeshCount
                    || renderer.sharedMaterials.Any(m => m == null || m.shader == null))
                    throw new InvalidOperationException($"{renderer.name} のメッシュか材質が不足しています。");
                Bounds part = skin != null ? SkinBounds(skin, body) : ModelComparison.Include(null, mesh.bounds,
                    body.parent.worldToLocalMatrix * renderer.transform.localToWorldMatrix);
                var combined = box ?? part;
                combined.Encapsulate(part);
                box = combined;
            }
            if (!box.HasValue || !(box.Value.size.y > .0001f) || float.IsInfinity(box.Value.size.y))
                throw new InvalidOperationException("有効なメッシュの高さを取得できません。");
            return box.Value;
        }
    }
}
