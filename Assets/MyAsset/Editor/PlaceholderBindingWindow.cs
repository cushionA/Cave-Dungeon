using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    public sealed class PlaceholderBindingWindow : EditorWindow
    {
        private JObject[] _pending = Array.Empty<JObject>();
        private JObject _selected;
        private Object _replacement;
        private string _query = "";
        private bool _placedOnly;
        private bool _running;
        private string _message;
        private string _report;
        private Vector2 _listScroll;
        private Vector2 _reportScroll;

        [MenuItem("Game/制作/仮素材の差し替え")]
        public static void Open() => GetWindow<PlaceholderBindingWindow>("仮素材の差し替え");

        private void OnEnable()
        {
            minSize = new Vector2(620, 460);
            Reload();
        }

        private void Reload()
        {
            _selected = null;
            _replacement = null;
            _message = null;
            _pending = Array.Empty<JObject>();
            try
            {
                _pending = PlaceholderBinding.Read(File.ReadAllText(PlaceholderBinding.Manifest)).OfType<JObject>()
                    .Where(row => (string)row["status"] == "pending")
                    .OrderByDescending(HasFile).ThenByDescending(row => (string)row["priority"] == "high").ToArray();
            }
            catch (Exception error) { _message = error.Message; }
        }

        private static bool HasFile(JObject row) => File.Exists((string)row["path"]);

        private void OnGUI()
        {
            using (new EditorGUI.DisabledScope(_running || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
                {
                    if (GUILayout.Button("再読込", EditorStyles.toolbarButton)) Reload();
                    if (GUILayout.Button("リリース検査", EditorStyles.toolbarButton)) Check(false);
                    _query = EditorGUILayout.TextField(_query, EditorStyles.toolbarSearchField);
                    _placedOnly = GUILayout.Toggle(_placedOnly, "配置済みのみ", EditorStyles.toolbarButton);
                }
                EditorGUILayout.LabelField($"差し替え待ち {_pending.Length} 件　うち本番素材を配置済み {_pending.Count(HasFile)} 件",
                    EditorStyles.boldLabel);
                _listScroll = EditorGUILayout.BeginScrollView(_listScroll);
                foreach (JObject row in _pending)
                {
                    bool placed = HasFile(row);
                    string label = $"{(placed ? "配置済み" : "未配置")}　{row["priority"]}　{row["type"]}　{row["id"]}";
                    if ((_placedOnly && !placed) || (!string.IsNullOrEmpty(_query)
                        && row.ToString().IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                    if (GUILayout.Toggle(row == _selected, label, EditorStyles.miniButton) && row != _selected)
                    {
                        _selected = row;
                        _replacement = placed ? AssetDatabase.LoadMainAssetAtPath((string)row["path"]) : null;
                    }
                }
                EditorGUILayout.EndScrollView();
                if (_selected != null) DrawSelection();
            }

            if (_running) EditorGUILayout.HelpBox("リリース対象のシーンと依存素材を検査中…", MessageType.Info);
            if (!string.IsNullOrEmpty(_message)) EditorGUILayout.HelpBox(_message, MessageType.Warning);
            if (!string.IsNullOrEmpty(_report))
            {
                _reportScroll = EditorGUILayout.BeginScrollView(_reportScroll, GUILayout.Height(105));
                EditorGUILayout.TextArea(_report, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndScrollView();
            }
        }

        private void DrawSelection()
        {
            JToken target = _selected["target"];
            EditorGUILayout.LabelField((string)_selected["description"], EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"仮素材　{_selected["placeholder"]}\n置き場所　{_selected["path"]}", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"差し替え先　{target?["file"]}\n{target?["object"]}　{target?["component"]}.{target?["property"]}",
                EditorStyles.wordWrappedLabel);
            _replacement = EditorGUILayout.ObjectField("本番素材", _replacement, typeof(Object), false);
            if (target?["file"] == null || target["object"] == null || target["component"] == null || target["property"] == null)
            {
                EditorGUILayout.HelpBox("差し替え先が未指定です。共有の一覧に追記するか、手動で差し替えてください。", MessageType.Info);
                return;
            }
            using (new EditorGUI.DisabledScope(_replacement == null))
            {
                if (!GUILayout.Button("この欄に差し替えて保存・検査")) return;
                try
                {
                    PlaceholderBinding.Apply(PlaceholderBinding.Manifest, (string)_selected["id"],
                        AssetDatabase.GetAssetPath(_replacement), _selected);
                    Reload();
                    Check(true);
                }
                catch (Exception error) { _message = error.Message; }
            }
        }

        private async void Check(bool import)
        {
            _running = true;
            _report = "";
            string python = Application.platform == RuntimePlatform.WindowsEditor ? "python" : "python3";
            string root = Path.GetDirectoryName(Application.dataPath);
            try
            {
                _report = await Task.Run(() =>
                {
                    string message = "";
                    if (import)
                    {
                        try
                        {
                            Run(python, root, "tools/feature-db.py init");
                            Run(python, root, "tools/feature-db.py import-assets --file designs/asset-manifest.json --create-missing-features");
                        }
                        catch (Exception error)
                        {
                            message = $"共有の一覧は保存済みです。ローカル DB の再取り込みが必要です。{error.Message}\n";
                        }
                    }
                    try { return message + Run(python, root, "tools/check_build_placeholders.py --mode release", release: true); }
                    catch (Exception error) { return message + "リリース検査を完了できませんでした。" + error.Message; }
                });
            }
            finally
            {
                _running = false;
                _reportScroll = Vector2.zero;
                if (this != null) Repaint();
            }
        }

        private static string Run(string python, string root, string arguments, bool release = false)
        {
            // 一覧の値をコマンドラインに渡さず、既存の検査と DB への取り込みだけを実行する。
            using Process process = Process.Start(new ProcessStartInfo(python, "-X utf8 " + arguments)
            {
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            });
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60000))
            {
                process.Kill();
                throw new TimeoutException("Python の応答待ちが 60 秒を超えました。");
            }
            if (process.ExitCode != 0 && !(release && process.ExitCode == 1 && output.Result.Contains("[PLACEHOLDER]")))
                throw new IOException(errors.Result + output.Result);
            return output.Result;
        }
    }
}
