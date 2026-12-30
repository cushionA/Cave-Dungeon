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
        private JObject[] _rows = Array.Empty<JObject>();
        private JObject _selected;
        private Object _replacement;
        private string _query = "";
        private bool _placedOnly;
        private bool _rebind;
        private PlaceholderBinding.Plan _plan;
        private Vector2 _detailScroll;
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
            _plan = null;
            _message = null;
            _rows = Array.Empty<JObject>();
            try
            {
                _rows = PlaceholderBinding.Read(File.ReadAllText(PlaceholderBinding.Manifest)).OfType<JObject>()
                    .Where(row => (string)row["status"] == (_rebind ? "placed" : "pending"))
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
                    if (GUILayout.Button("再読込", EditorStyles.toolbarButton))
                    {
                        Reload();
                        _report = null;
                    }
                    if (GUILayout.Button("リリース検査", EditorStyles.toolbarButton)) Check();
                    if (GUILayout.Toggle(_rebind, "再差し替え", EditorStyles.toolbarButton) != _rebind)
                    {
                        _rebind = !_rebind;
                        _report = null;
                        Reload();
                    }
                    _query = EditorGUILayout.TextField(_query, EditorStyles.toolbarSearchField);
                    _placedOnly = GUILayout.Toggle(_placedOnly, "配置済みのみ", EditorStyles.toolbarButton);
                }
                EditorGUILayout.LabelField($"{(_rebind ? "差し替え済み" : "差し替え待ち")} {_rows.Length} 件　うち本番ファイルあり {_rows.Count(HasFile)} 件",
                    EditorStyles.boldLabel);
                _listScroll = EditorGUILayout.BeginScrollView(_listScroll, GUILayout.MinHeight(55));
                foreach (JObject row in _rows)
                {
                    bool placed = HasFile(row);
                    string label = $"{(placed ? "配置済み" : "未配置")}　{row["priority"]}　{row["type"]}　{row["id"]}";
                    if ((_placedOnly && !placed) || (!string.IsNullOrEmpty(_query)
                        && row.ToString().IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                    if (GUILayout.Toggle(row == _selected, label, EditorStyles.miniButton) && row != _selected)
                    {
                        _selected = row;
                        _replacement = null;
                        _plan = null;
                        _message = null;
                        _report = null;
                        _detailScroll = Vector2.zero;
                    }
                }
                EditorGUILayout.EndScrollView();
                if (_selected != null)
                {
                    _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll, GUILayout.MaxHeight(position.height * 0.55f));
                    DrawSelection();
                    EditorGUILayout.EndScrollView();
                }
            }

            if (_running) EditorGUILayout.HelpBox("ローカル DB とリリース対象を確認中…", MessageType.Info);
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
            string current = (string)_selected[_rebind ? "path" : "placeholder"];
            if (_rebind && _selected["binding"] is JObject saved)
                current += $"（一覧の GUID {saved["guid"]} / local ID {saved["localId"]}）";
            string destination = _rebind ? "本番素材を選択してください" : (string)_selected["path"];
            EditorGUILayout.LabelField($"現在　{current}\n交換先　{destination}", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"差し替え先　{target?["file"]}\n{target?["object"]}　{target?["component"]}.{target?["property"]}",
                EditorStyles.wordWrappedLabel);
            EditorGUI.BeginChangeCheck();
            _replacement = EditorGUILayout.ObjectField("本番素材・サブアセット", _replacement, typeof(Object), false);
            if (EditorGUI.EndChangeCheck())
            {
                _plan = null;
                _message = null;
            }

            if (GUILayout.Button("変更予定を確認"))
            {
                _plan = null;
                _message = null;
                try { _plan = PlaceholderBinding.Preview(PlaceholderBinding.Manifest, (string)_selected["id"], _replacement, _selected); }
                catch (Exception error) { _message = error.Message; }
            }
            if (_plan == null) return;
            EditorGUILayout.HelpBox(_plan.Description, MessageType.Info);
            if (!GUILayout.Button(_rebind ? "この欄を再差し替えして保存・検査" : "この欄に差し替えて保存・検査")) return;
            try
            {
                PlaceholderBinding.Apply(_plan);
                var applied = _plan;
                Reload();
                Check(applied);
            }
            catch (Exception error)
            {
                _plan = null;
                _message = error.Message;
            }
        }

        private async void Check(PlaceholderBinding.Plan applied = null)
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
                    if (applied != null)
                    {
                        message = "参照と共有一覧を保存しました。\n" + applied.Description + "\n";
                        foreach (string id in applied.UpdatedIds)
                        {
                            try
                            {
                                if (!System.Text.RegularExpressions.Regex.IsMatch(id, @"\A[\w.-]+\z"))
                                    throw new InvalidOperationException("特殊文字を含む ID は手動で同期してください。");
                                Run(python, root, "tools/feature-db.py init");
                                message += Run(python, root, "tools/feature-db.py resync-asset " + id);
                            }
                            catch (Exception error)
                            {
                                message += $"ローカル DB の同期を確認できません。交換を繰り返さず、原因を解消して python3 tools/feature-db.py resync-asset {id} を実行してください。{error.Message}\n";
                            }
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
            // 外部からの引数は検証した素材 ID のみに限定する。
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
