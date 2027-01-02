using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    public sealed class VisualProfileWindow : EditorWindow
    {
        private GameObject _source, _target;
        private string _revision, _report;
        private Vector2 _scroll;

        [MenuItem("Game/制作/工兵の表示設定")]
        public static void Open() => GetWindow<VisualProfileWindow>("工兵の表示設定");

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("正本と対象を保存して閉じてください。対象が空なら正本だけ診断します。個別の上書きは維持します。", MessageType.Info);
            EditorGUI.BeginChangeCheck();
            _source = (GameObject)EditorGUILayout.ObjectField("正本・候補モデル", _source, typeof(GameObject), false);
            _target = (GameObject)EditorGUILayout.ObjectField("適用先の Variant", _target, typeof(GameObject), false);
            if (EditorGUI.EndChangeCheck()) { _report = _revision = null; }
            string source = AssetDatabase.GetAssetPath(_source);
            string target = AssetDatabase.GetAssetPath(_target);
            using (new EditorGUI.DisabledScope(_source == null))
            {
                if (GUILayout.Button("接続と変更予定を確認")) Run(source, target, null);
            }
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (!string.IsNullOrEmpty(_report)) EditorGUILayout.TextArea(_report, EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndScrollView();
            using (new EditorGUI.DisabledScope(_revision == null || _source == null || _target == null))
            {
                if (GUILayout.Button("確認した欄を Variant に保存")
                    && EditorUtility.DisplayDialog("表示設定の保存", target, "保存", "戻る"))
                    Run(source, target, _revision);
            }
        }

        private void Run(string source, string target, string revision)
        {
            _revision = null;
            _scroll = Vector2.zero;
            try
            {
                JObject report;
                if (revision != null) report = VisualProfile.Apply(source, target, revision);
                else if (_target == null) report = VisualProfile.Inspect(PrefabTransfer.Load(source, true));
                else
                {
                    report = VisualProfile.Plan(source, target);
                    if ((bool)report["diagnostics"]["valid"] && report["fields"].Any(f => (bool)f["change"]))
                        _revision = (string)report["revision"];
                }
                _report = report.ToString();
            }
            catch (Exception e) { _report = e.Message; }
        }
    }
}
