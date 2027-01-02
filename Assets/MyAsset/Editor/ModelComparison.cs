using System;
using System.Linq;
using Game.Runtime;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>Prefab と FBX を読み取り、取り付け時の親座標で静的な外接箱と接続点を比べる。</summary>
    public static class ModelComparison
    {
        public static JObject Compare(string beforePath, string afterPath)
        {
            GameObject after = Load(afterPath);
            if (!string.IsNullOrWhiteSpace(beforePath) && !beforePath.Contains('/'))
                return PlaceholderBinding.CompareModel(beforePath, before => Compare(before, after, true));
            return Compare(Load(beforePath), after, false);
        }

        private static JObject Compare(GameObject before, GameObject after, bool placed)
        {
            CharacterActor3D actor = before.GetComponent<CharacterActor3D>();
            Transform oldVisual = actor != null ? actor.VisualRoot : null;
            bool fullActor = after.GetComponent<CharacterActor3D>() != null;
            // MountVisual は Animator がないモデルだけを、ひな形の Visual の子にする。
            bool nest = !fullActor && oldVisual != null && after.GetComponentInChildren<Animator>(true) == null;
            Matrix4x4 parent = nest ? before.transform.worldToLocalMatrix * oldVisual.localToWorldMatrix : Matrix4x4.identity;
            JArray warnings = new JArray();
            // 配置位置と向きを除き、物体自体のローカルスケールは残す。
            Matrix4x4 frame = placed ? Matrix4x4.Scale(before.transform.localScale) * before.transform.worldToLocalMatrix
                : Matrix4x4.identity;
            JObject left = Inspect(before, frame, "before", warnings, out Bounds? oldBox);
            JObject right = Inspect(after, parent, "after", warnings, out Bounds? newBox);
            if (actor != null && !nest) { CompareParameters(left, right, warnings); }
            bool inherit = nest && after.transform.Find("ShotAnchor") == null;
            JToken anchor = (inherit ? left : right)["shotAnchor"];
            if (anchor.Type == JTokenType.Null && left["shotAnchor"].Type != JTokenType.Null)
                warnings.Add("after: ShotAnchor が引き継がれません。飛翔体は技の発射位置にフォールバックします。");
            if (nest && after.name != "Body" && oldVisual.Find("Body") == null)
                warnings.Add("after: Visual/Body がありません。既存の静止モデル用クリップの相対パスを確認してください。");

            return new JObject
            {
                ["before"] = left, ["after"] = right, ["warnings"] = warnings,
                ["mount"] = fullActor ? "actor" : nest ? "visual-child" : actor != null ? "actor-child" : "standalone",
                ["shotAnchor"] = anchor,
                ["shotAnchorSource"] = anchor.Type == JTokenType.Null ? null : inherit ? "before" : "after",
                ["delta"] = oldBox.HasValue && newBox.HasValue ? new JObject
                {
                    ["size"] = Vector(newBox.Value.size - oldBox.Value.size),
                    ["footY"] = newBox.Value.min.y - oldBox.Value.min.y
                } : null
            };
        }

        internal static JObject Parameters(Animator animator)
        {
            RuntimeAnimatorController source = animator.runtimeAnimatorController;
            if (source is AnimatorOverrideController overrides) { source = overrides.runtimeAnimatorController; }
            if (source is not UnityEditor.Animations.AnimatorController controller) { return null; }
            JObject result = new JObject();
            foreach (var parameter in controller.parameters) { result[parameter.name] = parameter.type.ToString(); }
            return result;
        }

        // CharacterActor3D.UpdateMotionParameters が書く欄のうち、交換で失う設定だけを知らせる。
        private static void CompareParameters(JObject before, JObject after, JArray warnings)
        {
            var original = (JArray)before["animators"];
            var replacement = (JArray)after["animators"];
            if (original.Count != 1 || replacement.Count != 1
                || original[0]["parameters"] is not JObject old || replacement[0]["parameters"] is not JObject next) { return; }
            foreach (string name in new[] { "Speed", "Grounded", "Guarding", "Dodging" })
            {
                string type = name == "Speed" ? "Float" : "Bool";
                if ((string)old[name] != type || (string)next[name] == type) { continue; }
                string actual = (string)next[name] ?? "未定義";
                string available = string.Join(", ", next.Properties().Select(p => $"{p.Name} ({p.Value})"));
                warnings.Add($"after: {after["path"]} の {replacement[0]["path"]} で {name} ({type}) が使えません。" +
                    $"実際は {actual}。Controller の名前と型を確認してください。候補のパラメーター [{available}]");
            }
        }

        private static GameObject Load(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Assets/", StringComparison.Ordinal)
                || path.Contains('\\') || path.Contains(':') || path.Split('/').Any(part => part is "" or "." or "..")
                || !(path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                || AssetDatabase.LoadMainAssetAtPath(path) is not GameObject root)
                throw new InvalidOperationException($"Assets 内の取り込み済み .prefab または .fbx を指定してください。{path}");
            return root;
        }

        private static JObject Inspect(GameObject root, Matrix4x4 parent, string side, JArray warnings, out Bounds? box)
        {
            CharacterActor3D actor = root.GetComponent<CharacterActor3D>();
            Transform visual = actor != null && actor.VisualRoot != null ? actor.VisualRoot : root.transform;
            // 単体モデルは Instantiate(source, parent, false) で残るローカル位置・回転・スケールも含める。
            Matrix4x4 frame = actor != null ? root.transform.worldToLocalMatrix : parent;
            string Relative(Transform node) => node == root.transform ? "." : AnimationUtility.CalculateTransformPath(node, root.transform);
            void Warn(string text) => warnings.Add($"{side}: {text}");
            CharacterController capsule = root.GetComponent<CharacterController>();
            if (actor != null && capsule == null) { Warn("本体の CharacterController がありません。"); }
            if (actor != null && actor.VisualRoot == null) { Warn("VisualRoot が未指定です。本体全体を集計します。"); }
            foreach (Collider collider in visual.GetComponentsInChildren<Collider>(true))
                if (actor == null || collider.transform != root.transform) { Warn($"{Relative(collider.transform)} に Collider があります。"); }

            JArray animators = new JArray();
            foreach (Animator animator in visual.GetComponentsInChildren<Animator>(true))
            {
                string path = Relative(animator.transform);
                if (animator.runtimeAnimatorController == null) { Warn($"{path} の Animator に Controller がありません。"); }
                if (animator.avatar != null && !animator.avatar.isValid) { Warn($"{path} の Avatar が無効です。"); }
                if (animator.applyRootMotion) { Warn($"{path} の Apply Root Motion を確認してください。"); }
                animators.Add(new JObject
                {
                    ["path"] = path, ["controller"] = animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.name : null,
                    ["parameters"] = Parameters(animator),
                    ["avatar"] = animator.avatar != null ? animator.avatar.name : null, ["enabled"] = animator.enabled
                });
            }
            if (animators.Count > 1) { Warn("Animator が複数あります。召喚モデルには1つまでです。"); }
            if (actor != null && (visual.GetComponent<Animator>() == null || actor.AnimationController == null
                || actor.AnimationController.transform != visual)) { Warn("VisualRoot の Animator と CharacterAnimationController を確認してください。"); }

            JArray anchors = new JArray();
            Transform direct = visual.Find("ShotAnchor");
            foreach (Transform node in visual.GetComponentsInChildren<Transform>(true))
            {
                if (node.name != "ShotAnchor" && !node.name.EndsWith("Grip", StringComparison.Ordinal)) { continue; }
                if (node.name == "ShotAnchor" && node != direct) { Warn($"{Relative(node)} は VisualRoot 直下の発射点として選択されません。"); }
                anchors.Add(new JObject { ["name"] = node.name, ["path"] = Relative(node), ["position"] = Vector(frame.MultiplyPoint3x4(node.position)) });
            }

            JArray renderers = new JArray();
            box = null;
            foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is not (MeshRenderer or SkinnedMeshRenderer)) { continue; }
                string path = Relative(renderer.transform);
                SkinnedMeshRenderer skin = renderer as SkinnedMeshRenderer;
                Mesh mesh = skin != null ? skin.sharedMesh : renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
                Material[] materials = renderer.sharedMaterials;
                Transform[] bones = skin != null ? skin.bones : Array.Empty<Transform>();
                if (mesh == null) { Warn($"{path} の Mesh がありません。"); }
                if (materials.Length == 0 || materials.Any(m => m == null || m.shader == null)
                    || (mesh != null && materials.Length < mesh.subMeshCount)) { Warn($"{path} の Material に欠落があります。"); }
                if (skin != null && (bones.Any(b => b == null || !b.IsChildOf(visual))
                    || (mesh != null && mesh.bindposeCount != bones.Length))) { Warn($"{path} のボーン数・参照とリグの最適化設定を確認してください。"); }
                bool visible = renderer.enabled && Active(renderer.transform, root.transform);
                renderers.Add(new JObject
                {
                    ["path"] = path, ["mesh"] = mesh != null ? mesh.name : null, ["materials"] = materials.Length,
                    ["bones"] = bones.Length, ["visible"] = visible
                });
                if (!visible || mesh == null) { continue; }
                // スキンの外接箱はルートボーン基準。アニメーション分を含む場合があり、接地の概算にのみ使う。
                Transform origin = skin != null && skin.rootBone != null ? skin.rootBone : renderer.transform;
                Bounds local = renderer.localBounds;
                if (local.size == Vector3.zero) { local = mesh.bounds; origin = renderer.transform; }
                box = Include(box, local, frame * origin.localToWorldMatrix);
            }
            if (!box.HasValue) { Warn("有効なメッシュがありません。外付けモデルの有無を確認してください。"); }
            return new JObject
            {
                ["path"] = AssetDatabase.GetAssetPath(root), ["visualRoot"] = Relative(visual),
                ["renderers"] = renderers, ["animators"] = animators, ["anchors"] = anchors,
                ["shotAnchor"] = direct != null && Active(direct, root.transform) ? Vector(frame.MultiplyPoint3x4(direct.position)) : null,
                ["bounds"] = box.HasValue ? new JObject
                {
                    ["min"] = Vector(box.Value.min), ["max"] = Vector(box.Value.max),
                    ["size"] = Vector(box.Value.size), ["footY"] = box.Value.min.y
                } : null,
                ["controller"] = capsule != null ? new JObject
                {
                    ["center"] = Vector(capsule.center), ["height"] = capsule.height, ["radius"] = capsule.radius,
                    ["footY"] = capsule.center.y - capsule.height * .5f
                } : null
            };
        }

        private static bool Active(Transform node, Transform root)
        {
            for (; node != null && node != root; node = node.parent)
                if (!node.gameObject.activeSelf) { return false; }
            return true;
        }

        private static JArray Vector(Vector3 value) => new JArray(value.x, value.y, value.z);

        internal static Bounds Include(Bounds? current, Bounds local, Matrix4x4 transform)
        {
            Bounds result = current ?? new Bounds(transform.MultiplyPoint3x4(local.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x,
                    (i & 2) == 0 ? local.min.y : local.max.y, (i & 4) == 0 ? local.min.z : local.max.z);
                result.Encapsulate(transform.MultiplyPoint3x4(corner));
            }
            return result;
        }
    }
}
