using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    /// <summary>全体再生成と共有する床の仕様だけをメモリで生成する。参照先やシーンを作り直さない。</summary>
    public sealed class ReachFloorPlan
    {
        internal readonly struct Slab
        {
            internal readonly string Name;
            internal readonly Vector3 Center;
            internal readonly int Width, Depth;

            internal Slab(string name, float z, int width, int depth)
            {
                Name = name;
                Center = new Vector3(0, 0, z);
                Width = width;
                Depth = depth;
            }

            internal Vector3 Position => Center - .5f * Vector3.up;
            internal Vector3 Scale => new(Width, 1, Depth);
        }

        internal static (Slab court, Slab crossing) Generate(int index)
        {
            float z = (index - 1) * LongExpeditionRoute.Length;
            return (new Slab("Court", z + 400, 24, 40), new Slab("Crossing", z + 434, 20, 28));
        }

        private readonly Scene _scene;
        private readonly string _path;
        private readonly byte[] _saved;
        private readonly Hash128 _dependencies;
        private readonly List<(Slab slab, Transform target, Vector3 position, Vector3 scale)> _changes = new();
        public int Count => _changes.Count;

        private ReachFloorPlan(Scene scene, int index)
        {
            _scene = scene;
            _path = scene.path;
            _saved = File.ReadAllBytes(_path);
            _dependencies = AssetDatabase.GetAssetDependencyHash(_path);
            var floors = Generate(index);
            foreach (Slab slab in new[] { floors.court, floors.crossing })
            {
                Transform target = Find(scene, slab);
                if (!target.localPosition.Equals(slab.Position) || !target.localScale.Equals(slab.Scale))
                    _changes.Add((slab, target, target.localPosition, target.localScale));
            }
        }

        private static Transform Find(Scene scene, Slab slab)
        {
            GameObject[] matches = scene.GetRootGameObjects().Where(g => g.name == slab.Name).ToArray();
            if (matches.Length != 1 || PrefabUtility.IsPartOfPrefabInstance(matches[0])
                || !matches[0].TryGetComponent<ExpeditionStageFloor3D>(out _)
                || !matches[0].TryGetComponent<BoxCollider>(out _)
                || matches[0].transform.childCount != 0 || matches[0].transform.localRotation != Quaternion.identity)
                throw new InvalidOperationException($"{slab.Name} が生成時の単独床と一致しません。手配置を確認してください。");
            return matches[0].transform;
        }

        public static ReachFloorPlan Preview(Scene scene)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !scene.isLoaded || scene.isDirty)
                throw new InvalidOperationException("編集モードで保存済みの区画を開いてください。");
            string file = Path.GetFileName(scene.path);
            int index = Enumerable.Range(1, LongExpeditionRoute.Count).SingleOrDefault(i => file == $"Reach{i:00}.unity");
            if (index == 0) throw new InvalidOperationException("対象は ReachNN.unity 1区画です。");
            return new ReachFloorPlan(scene, index);
        }

        public override string ToString()
        {
            var rows = _changes.Select(c => $"{c.slab.Name} 位置 {c.position:G9} → {c.slab.Position:G9}  寸法 {c.scale:G9} → {c.slab.Scale:G9}");
            return $"保存対象 {(_changes.Count == 0 ? "なし" : _path)}\n" + string.Join("\n", rows)
                + "\n追加・削除なし。敵・遭遇、イベント、接続、保存／配置ID、共有素材、野営地、登録・metaは変更しません。";
        }

        // 保存は利用者が差分を確認した後。途中で例外が起きても今回の Undo グループだけ戻す。
        public void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !_scene.isLoaded || _scene.path != _path || _scene.isDirty
                || !_saved.SequenceEqual(File.ReadAllBytes(_path)) || AssetDatabase.GetAssetDependencyHash(_path) != _dependencies)
                throw new InvalidOperationException("確認後に変更があります。再確認してください。");
            if (Count == 0) return;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                foreach (var c in _changes)
                {
                    if (Find(_scene, c.slab) != c.target || !c.target.localPosition.Equals(c.position)
                        || !c.target.localScale.Equals(c.scale))
                        throw new InvalidOperationException($"{c.slab.Name} を再確認してください。");
                    Undo.RegisterCompleteObjectUndo(c.target, "遠征の床を更新");
                    c.target.localPosition = c.slab.Position;
                    c.target.localScale = c.slab.Scale;
                }
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        [MenuItem("Tools/Long Expedition/Preview active reach floors…")]
        private static void Confirm()
        {
            try
            {
                var plan = Preview(SceneManager.GetActiveScene());
                if (plan.Count == 0) EditorUtility.DisplayDialog("床の候補", plan.ToString(), "閉じる");
                else if (EditorUtility.DisplayDialog("床の候補", plan.ToString(), "シーンに反映（未保存）", "破棄")) plan.Apply();
            }
            catch (InvalidOperationException error) { EditorUtility.DisplayDialog("床の候補", error.Message, "閉じる"); }
        }
    }
}
