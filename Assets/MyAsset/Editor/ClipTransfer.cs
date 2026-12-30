using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    /// <summary>Animator からの相対パスを照合し、元のクリップとモデルを変更せずに新規 .anim を作る。</summary>
    public sealed class ClipTransfer
    {
        private readonly AnimationClip _source;
        private readonly GameObject _root;
        private readonly EditorCurveBinding[] _bindings;
        private readonly Dictionary<string, string> _paths = new Dictionary<string, string>();
        private readonly JArray _errors = new JArray();
        private readonly JObject _report;

        public static JObject Preview(string plan) => new ClipTransfer(plan)._report;

        public static JObject Verify(string plan, string path)
        {
            CheckPath(path, ".anim");
            ClipTransfer transfer = new ClipTransfer(plan);
            transfer.RequireValid();
            transfer.CheckSaved(path);
            transfer._report["verified"] = path;
            return transfer._report;
        }

        public static JObject Create(string plan, string path)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("再生を停止してから作成してください。");
            CheckNew(path);
            ClipTransfer transfer = new ClipTransfer(plan);
            transfer.RequireValid();
            transfer.Save(path);
            transfer._report["verified"] = path;
            return transfer._report;
        }

        private ClipTransfer(string json)
        {
            JObject plan = JObject.Parse(json, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            foreach (var item in plan.Properties())
                if (item.Name == "paths" ? item.Value is not JObject
                    : item.Name is not ("clip" or "target" or "localId" or "root") || item.Value.Type != JTokenType.String)
                    throw new InvalidOperationException($"不明な項目または型が不正です。{item.Name}");
            string path = (string)plan["clip"];
            string target = (string)plan["target"];
            string localId = (string)plan["localId"];
            CheckPath(path, ".anim", ".fbx");
            _source = (localId != null ? CaveAgent.Resolve(path, localId) : AssetDatabase.LoadMainAssetAtPath(path)) as AnimationClip;
            if (_source == null)
                throw new InvalidOperationException($"{path}: .anim または cave inspect で得た AnimationClip の localId を指定してください。");
            if (AssetDatabase.GetAssetPath(_source) != path || EditorUtility.IsDirty(_source))
                throw new InvalidOperationException($"クリップを保存し、元のパスで指定してください。{path}");
            GameObject model = PrefabTransfer.Load(target, true);
            string root = (string)plan["root"];
            if (root == null)
            {
                Animator[] animators = model.GetComponentsInChildren<Animator>(true);
                if (animators.Length > 1) { throw new InvalidOperationException("Animator が複数あります。root を指定してください。"); }
                root = animators.Length == 0 ? "" : AnimationUtility.CalculateTransformPath(animators[0].transform, model.transform);
            }
            _root = Resolve(model.transform, root)?.gameObject;
            if (_root == null) { throw new InvalidOperationException($"{target}: root が一意に解決できません。{root}"); }
            _bindings = Bindings(_source);
            if (_source.humanMotion) { CheckHumanoid(_root, _bindings, _errors); }
            if (_bindings.Length == 0) { _errors.Add("カーブがありません。"); }
            string[] nodes = _root.GetComponentsInChildren<Transform>(true)
                .Select(t => AnimationUtility.CalculateTransformPath(t, _root.transform)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            JArray mappings = Map(plan["paths"] as JObject ?? new JObject(), nodes);
            _report = new JObject
            {
                ["clip"] = path, ["localId"] = localId, ["target"] = target, ["root"] = root,
                ["humanMotion"] = _source.humanMotion, ["seconds"] = _source.length, ["frameRate"] = _source.frameRate,
                ["floatCurves"] = _bindings.Count(b => !b.isPPtrCurve), ["objectCurves"] = _bindings.Count(b => b.isPPtrCurve),
                ["events"] = AnimationUtility.GetAnimationEvents(_source).Length, ["mappings"] = mappings,
                ["valid"] = _errors.Count == 0, ["errors"] = _errors
            };
            if (_errors.Count != 0) { _report["targetPaths"] = new JArray(nodes); }
        }

        private static EditorCurveBinding[] Bindings(AnimationClip clip) => AnimationUtility.GetCurveBindings(clip)
            .Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)).ToArray();

        // Find は同名の兄弟がいると先頭を返す。途中の階層も含めて一意であることを求める。
        private static Transform Resolve(Transform current, string path)
        {
            if (path.Length == 0) { return current; }
            foreach (string part in path.Split('/'))
            {
                Transform found = null;
                foreach (Transform child in current)
                {
                    if (child.name != part) { continue; }
                    if (found != null) { return null; }
                    found = child;
                }
                if (found == null || part.Length == 0) { return null; }
                current = found;
            }
            return current;
        }

        private JArray Map(JObject specified, string[] nodes)
        {
            JArray result = new JArray();
            foreach (var entry in specified.Properties())
                if (entry.Value.Type != JTokenType.String || !_bindings.Any(b => b.path == entry.Name))
                    _errors.Add($"paths の元パスまたは移行先が不正です。{entry.Name}");
            foreach (var group in _bindings.GroupBy(b => b.path).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                string from = group.Key;
                string to = from;
                string mode = "exact";
                string[] candidates = Array.Empty<string>();
                if (specified[from]?.Type == JTokenType.String)
                {
                    to = (string)specified[from];
                    mode = "explicit";
                }
                else if (!nodes.Contains(from))
                {
                    string leaf = from.Substring(from.LastIndexOf('/') + 1);
                    candidates = nodes.Where(n => n == leaf || n.EndsWith("/" + leaf, StringComparison.Ordinal)).ToArray();
                    to = candidates.Length == 1 ? candidates[0] : null;
                    mode = to != null ? "uniqueName" : candidates.Length == 0 ? "missing" : "ambiguous";
                }
                Transform node = to == null ? null : Resolve(_root.transform, to);
                result.Add(new JObject
                {
                    ["from"] = from, ["to"] = to, ["mode"] = mode, ["curves"] = group.Count(),
                    ["candidates"] = new JArray(candidates)
                });
                if (node == null)
                {
                    _errors.Add($"{from}: 対応先が存在しないか、複数あります。paths と対象の階層を確認してください。");
                    continue;
                }
                _paths.Add(from, to);
                foreach (EditorCurveBinding binding in group) { CheckBinding(node, Moved(binding)); }
            }
            foreach (var group in _paths.GroupBy(pair => pair.Value).Where(g => g.Count() > 1))
                _errors.Add($"{group.Key}: 複数の元パスが衝突します。{string.Join(", ", group.Select(p => p.Key))}");
            return result;
        }

        private EditorCurveBinding Moved(EditorCurveBinding binding)
        {
            binding.path = _paths[binding.path];
            return binding;
        }

        private void CheckBinding(Transform node, EditorCurveBinding binding)
        {
            Type type = binding.type;
            string location = $"{binding.path} {type?.Name ?? "Missing Script"}.{binding.propertyName}";
            if (type == null || type != typeof(GameObject) &&
                (!typeof(Component).IsAssignableFrom(type) || node.GetComponents(type).Length != 1))
            {
                _errors.Add($"{location}: 必要なコンポーネントを一つに特定できません。");
                return;
            }
            if (type == typeof(Animator) && _source.humanMotion)
            {
                if (node.gameObject != _root)
                    _errors.Add($"{location}: Humanoid のカーブは Animator 直下に置いてください。");
                return;
            }
            // Euler の編集用チャンネルはシリアライズ欄ではないため、Transform に対する回転として扱う。
            if (type == typeof(Transform) && !binding.isPPtrCurve &&
                System.Text.RegularExpressions.Regex.IsMatch(binding.propertyName, @"^(?:localEulerAngles(?:Raw|Baked)?|m_LocalEulerAngles)\.[xyz]$"))
                return;
            bool found = binding.isPPtrCurve ? AnimationUtility.GetObjectReferenceValue(_root, binding, out _)
                : binding.isDiscreteCurve ? AnimationUtility.GetDiscreteIntValue(_root, binding, out _)
                : AnimationUtility.GetFloatValue(_root, binding, out _);
            if (!found) { _errors.Add($"{location}: アニメーション対象のプロパティがありません。"); }
        }

        internal static void CheckHumanoid(GameObject root, EditorCurveBinding[] bindings, JArray errors)
        {
            Animator animator = root.GetComponent<Animator>();
            Avatar avatar = animator != null ? animator.avatar : null;
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                errors.Add("Humanoid クリップには root に有効な Humanoid Avatar を持つ Animator が必要です。");
                return;
            }
            var human = RigTransfer.HumanMapping(root, errors).ToArray();
            string[] muscles = HumanTrait.MuscleName;
            string[] bones = HumanTrait.BoneName;
            foreach (var channel in bindings.Where(b => b.type == typeof(Animator)))
            {
                // 指だけは AnimationClip 上で LeftHand.Index.1 Stretched などの形になる。
                string name = channel.propertyName.Replace("Hand.", " ").Replace('.', ' ');
                int muscle = Array.IndexOf(muscles, name);
                if (muscle < 0) { continue; } // RootT、RootQ、IK などは個別の筋肉ではない。
                string bone = bones[HumanTrait.BoneFromMuscle(muscle)];
                if (!human.Any(entry => entry.humanName == bone))
                    errors.Add($"{channel.propertyName}: Avatar に {bone} の対応がありません。");
            }
        }

        private void RequireValid()
        {
            if (_errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", _errors.Values<string>())); }
        }

        private static void CheckPath(string path, params string[] extensions)
        {
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Assets/", StringComparison.Ordinal)
                || path.Contains('\\') || path.Contains(':') || path.Split('/').Any(p => p is "" or "." or "..")
                || !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Assets 内の {string.Join(" / ", extensions)} を指定してください。{path}");
        }

        private static void CheckNew(string path)
        {
            CheckPath(path, ".anim");
            if (path.StartsWith("Assets/StreamingAssets/", StringComparison.OrdinalIgnoreCase)
                || path.Split('/').Any(p => p.StartsWith(".", StringComparison.Ordinal))
                || File.Exists(path) || File.Exists(path + ".meta") || Directory.Exists(path)
                || !AssetDatabase.IsValidFolder(path.Substring(0, path.LastIndexOf('/')))
                || AssetDatabase.GenerateUniqueAssetPath(path) != path)
                throw new InvalidOperationException($"既存のフォルダーに新しい .anim 名を指定してください。{path}");
            for (string folder = Path.GetDirectoryName(path); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException($"リンク先には作成できません。{folder}");
        }

        private void Save(string path)
        {
            string temporary = path.Substring(0, path.LastIndexOf('/') + 1) + Guid.NewGuid().ToString("N") + ".anim";
            CheckNew(temporary);
            AnimationClip copy = Object.Instantiate(_source);
            try
            {
                copy.hideFlags = HideFlags.None;
                // A ↔ B の交換もできるよう、移動対象をすべて削除してから元クリップの値を入れる。
                var moved = _bindings.Where(b => b.path != _paths[b.path]).ToArray();
                var floats = moved.Where(b => !b.isPPtrCurve).ToArray();
                var references = moved.Where(b => b.isPPtrCurve).ToArray();
                if (floats.Length > 0)
                {
                    AnimationUtility.SetEditorCurves(copy, floats, new AnimationCurve[floats.Length]);
                    AnimationUtility.SetEditorCurves(copy, floats.Select(Moved).ToArray(),
                        floats.Select(b => AnimationUtility.GetEditorCurve(_source, b)).ToArray());
                }
                foreach (var binding in references) { AnimationUtility.SetObjectReferenceCurve(copy, binding, null); }
                foreach (var binding in references)
                    AnimationUtility.SetObjectReferenceCurve(copy, Moved(binding), AnimationUtility.GetObjectReferenceCurve(_source, binding));
                AssetDatabase.CreateAsset(copy, temporary);
                if (!AssetDatabase.Contains(copy)) { throw new InvalidOperationException($"作成できません。{temporary}"); }
                AssetDatabase.SaveAssetIfDirty(copy);
                AssetDatabase.ImportAsset(temporary, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                CheckSaved(temporary);
                CheckNew(path);
                string error = AssetDatabase.MoveAsset(temporary, path);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }
            finally
            {
                if (File.Exists(temporary)) { AssetDatabase.DeleteAsset(temporary); }
                if (copy != null && !AssetDatabase.Contains(copy)) { Object.DestroyImmediate(copy); }
            }
        }

        private void CheckSaved(string path)
        {
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null || AssetDatabase.GetAssetPath(clip) != path || EditorUtility.IsDirty(clip))
                throw new InvalidOperationException($"{path}: 保存した出力クリップを正しいパスで指定してください。");
            if (clip.isLooping != _source.isLooping || clip.frameRate != _source.frameRate
                || clip.humanMotion != _source.humanMotion || clip.legacy != _source.legacy || clip.wrapMode != _source.wrapMode
                || !Mathf.Approximately(clip.length, _source.length) || Bindings(clip).Length != _bindings.Length
                || !Events(clip).SequenceEqual(Events(_source)))
                throw new InvalidOperationException($"{path}: 長さ・フレームレート・再生設定・カーブ数またはイベントが一致しません。");
            foreach (var binding in _bindings)
            {
                EditorCurveBinding target = Moved(binding);
                bool same = binding.isPPtrCurve
                    ? AnimationUtility.GetObjectReferenceCurve(clip, target)?.SequenceEqual(
                        AnimationUtility.GetObjectReferenceCurve(_source, binding)) == true
                    : SameCurve(AnimationUtility.GetEditorCurve(clip, target), AnimationUtility.GetEditorCurve(_source, binding));
                if (!same) { throw new InvalidOperationException($"{path}: {target.path} {target.propertyName} のカーブが一致しません。"); }
            }
        }

        private static bool SameCurve(AnimationCurve left, AnimationCurve right) =>
            left != null && right != null && left.preWrapMode == right.preWrapMode && left.postWrapMode == right.postWrapMode
            && left.keys.SequenceEqual(right.keys);

        private static IEnumerable<(float, string, int, float, string, Object, SendMessageOptions)> Events(AnimationClip clip)
            => AnimationUtility.GetAnimationEvents(clip).Select(e =>
                (e.time, e.functionName, e.intParameter, e.floatParameter, e.stringParameter, e.objectReferenceParameter, e.messageOptions));
    }
}
