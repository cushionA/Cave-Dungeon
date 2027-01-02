using System;
using System.Globalization;
using System.Linq;
using Game.Runtime;
using Newtonsoft.Json.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    /// <summary>Unity Pipeline からも制作画面と同じ予定・保存・再読込を使う。</summary>
    public static class CaveAgent
    {
        private const string k_Group = "cave";
        private static string s_Ticket;
        private static PlaceholderBinding.Plan s_Plan;

        private static ExitCode Run(CommandContext cmd, Func<object> action)
        {
            try
            {
                cmd.Result.Write(action());
                return ExitCode.Success;
            }
            catch (Exception e)
            {
                cmd.Log.Error(e.Message);
                return ExitCode.Failed;
            }
        }

        public static string Summary(Object value)
        {
            if (value == null) return "未指定";
            string detail = value switch
            {
                AnimationClip clip => $"{clip.length:F3} 秒 / {clip.frameRate:g} fps / {(clip.isLooping ? "ループ" : "単発")}",
                Mesh mesh => $"{mesh.vertexCount} 頂点 / {mesh.subMeshCount} 面グループ / {mesh.bounds.size}",
                Texture texture => $"{texture.width} × {texture.height}",
                Material material => $"Shader {material.shader?.name}",
                AudioClip audio => $"{audio.length:F2} 秒 / {audio.frequency} Hz / {audio.channels} ch",
                GameObject model => $"{model.GetComponentsInChildren<Renderer>(true).Length} Renderer / "
                    + $"{model.GetComponentsInChildren<Animator>(true).Length} Animator",
                _ => ""
            };
            return $"{value.name} ({value.GetType().Name}) {detail}";
        }

        private static Object[] Objects(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Assets/", StringComparison.Ordinal)
                || path.Contains('\\') || path.Contains(':') || path.Split('/').Any(part => part is "" or "." or "..")
                || AssetDatabase.GetMainAssetTypeAtPath(path) == null || path.EndsWith(".unity"))
                throw new InvalidOperationException("Assets 内の取り込み済み素材を指定してください。");
            return AssetDatabase.LoadAllAssetsAtPath(path).Where(item => item != null && item is not Component).ToArray();
        }

        private static string LocalId(Object value) =>
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out string _, out long id) && id != 0
                ? id.ToString(CultureInfo.InvariantCulture) : null;

        public static JArray Inspect(string path) => new JArray(Objects(path).Select(value => new JObject
        {
            ["name"] = value.name, ["type"] = value.GetType().Name, ["summary"] = Summary(value),
            ["guid"] = AssetDatabase.AssetPathToGUID(path), ["localId"] = LocalId(value)
        }));

        public static Object Resolve(string path, string localId)
        {
            Object[] values = Objects(path).Where(item => LocalId(item) != null && LocalId(item) == localId).ToArray();
            if (values.Length != 1) throw new InvalidOperationException("cave inspect の localId を文字列で指定してください。");
            return values[0];
        }

        [CliGroupCommand(k_Group, "素材とサブアセットの GUID・local ID・仕様を列挙", Name = "inspect", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode InspectCommand(CommandContext cmd, string path) => Run(cmd, () => Inspect(path));

        [CliGroupCommand(k_Group, "用途別の取り込み設定と差分を確認", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode ImportPlan(CommandContext cmd, string path, string usage, string intent, string project) =>
            Run(cmd, () => ImportProfiles.Plan(path, usage, intent, project));

        [CliGroupCommand(k_Group, "確認した1素材を再インポートし識別子と参照を照合", Effect = CommandEffect.Destructive)]
        internal static ExitCode ApplyImport(CommandContext cmd, string path, string usage, string intent, string project,
            string revision, bool confirm = false) => Run(cmd, () => confirm
                ? ImportProfiles.Apply(path, usage, intent, project, revision)
                : throw new InvalidOperationException("import_plan の差分を確認後に --confirm true を指定してください。"));

        [CliGroupCommand(k_Group, "既存グループへの新規登録予定を確認", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode AddressPlan(CommandContext cmd, string project, string path, string group, string address,
            string owner, string labels = "") => Run(cmd, () => ImportAddress.Plan(
                AddressableAssetSettingsDefaultObject.GetSettings(false), project, path, group, address, labels, owner));

        [CliGroupCommand(k_Group, "確認したアドレスを追加。移動・改名は拒否", Effect = CommandEffect.Destructive)]
        internal static ExitCode ApplyAddress(CommandContext cmd, string project, string path, string group, string address,
            string owner, string revision, string labels = "", bool confirm = false) => Run(cmd, () => confirm
                ? ImportAddress.Apply(AddressableAssetSettingsDefaultObject.GetSettings(false), project, path, group,
                    address, labels, owner, revision)
                : throw new InvalidOperationException("address_plan の内容を確認後に --confirm true を指定してください。"));

        [CliGroupCommand(k_Group, "台帳 ID から直接の参照欄を列挙（対象のシーンは保存して閉じる）", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Uses(CommandContext cmd, string id) => Run(cmd, () =>
            PlaceholderBinding.Uses(PlaceholderBinding.Manifest, id).Select(use => new
            {
                key = use.Key, target = use.Target, source = use.Source.ToString()
            }).ToArray());

        [CliGroupCommand(k_Group, "差し替えの予定を作成。追加の共有欄は uses の key で指定", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Preview(CommandContext cmd, string id, string path,
            [CliArg("local-id", "inspect で得たサブアセットの ID", Required = true)] string localId,
            string key = "") => Run(cmd, () =>
        {
            s_Plan = null;
            Object selected = Resolve(path, localId);
            if (string.IsNullOrEmpty(key))
                s_Plan = PlaceholderBinding.Preview(PlaceholderBinding.Manifest, id, selected);
            else
            {
                var use = PlaceholderBinding.Uses(PlaceholderBinding.Manifest, id).SingleOrDefault(item => item.Key == key)
                    ?? throw new InvalidOperationException("共有欄が変わりました。uses から再確認してください。");
                s_Plan = PlaceholderBinding.PreviewAdditional(PlaceholderBinding.Manifest, id, use, selected);
            }
            s_Ticket = Guid.NewGuid().ToString("N");
            return new { ticket = s_Ticket, description = s_Plan.Description, updatedIds = s_Plan.UpdatedIds };
        });

        public static PlaceholderBinding.Plan Consume(string ticket)
        {
            if (s_Plan == null || ticket != s_Ticket)
                throw new InvalidOperationException("この Editor の直前の preview で得た未使用の ticket が必要です。");
            var result = s_Plan;
            s_Plan = null;
            s_Ticket = null;
            return result;
        }

        [CliGroupCommand(k_Group, "直前の予定を一度だけ保存して再照合し、対象 ID のローカル DB を同期", Effect = CommandEffect.Destructive)]
        internal static ExitCode Apply(CommandContext cmd, string ticket, bool confirm = false) => Run(cmd, () =>
        {
            if (!confirm) throw new InvalidOperationException("予定を確認後に --confirm true を指定してください。");
            var plan = Consume(ticket);
            PlaceholderBinding.Apply(plan);
            string sync = PlaceholderBindingWindow.Sync(plan, Application.platform == RuntimePlatform.WindowsEditor ? "python" : "python3",
                System.IO.Path.GetDirectoryName(Application.dataPath));
            return new { saved = true, updatedIds = plan.UpdatedIds, sync };
        });

        [CliGroupCommand(k_Group, "保存済みの欄と GUID・local ID の照合", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Verify(CommandContext cmd, string id) =>
            Run(cmd, () => PlaceholderBinding.Verify(PlaceholderBinding.Manifest, id));

        [CliGroupCommand(k_Group, "台帳のモデル ID または Prefab・FBX と候補の足元、外接箱、発射点とリグを比較", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Compare(CommandContext cmd, string before, string after) =>
            Run(cmd, () => ModelComparison.Compare(before, after));

        [CliGroupCommand(k_Group, "工兵の表示診断。target を指定すると Variant の適用予定も確認", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Profile(CommandContext cmd, string source, string target = "") =>
            Run(cmd, () => string.IsNullOrEmpty(target)
                ? VisualProfile.Inspect(PrefabTransfer.Load(source, true)) : VisualProfile.Plan(source, target));

        [CliGroupCommand(k_Group, "確認した表示欄だけを工兵 Variant に適用し、再読込", Effect = CommandEffect.Destructive)]
        internal static ExitCode ApplyProfile(CommandContext cmd, string source, string target, string revision, bool confirm = false) =>
            Run(cmd, () => confirm ? VisualProfile.Apply(source, target, revision)
                : throw new InvalidOperationException("profile で確認後 --confirm true を指定してください。"));

        [CliGroupCommand(k_Group, "開いているシーンの宝箱・レバーを検査", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Props(CommandContext cmd) => Run(cmd, () => ExpeditionProps.CheckLoaded());

        [CliGroupCommand(k_Group, "新しいスキンと既存 Prefab のボーン・初期姿勢・ウェイトを照合", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Rig(CommandContext cmd, string source, string target) =>
            Run(cmd, () => RigTransfer.Preview(source, target));

        [CliGroupCommand(k_Group, "互換性を確認したスキンを既存骨格に合わせた別の Prefab を作成", Effect = CommandEffect.Additive)]
        internal static ExitCode CreateRig(CommandContext cmd, string source, string target, string output) =>
            Run(cmd, () => RigTransfer.Create(source, target, output));

        [CliGroupCommand(k_Group, "移行先で動くカーブとパスの対応を確認。path 指定時は作成済みクリップと照合", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Clip(CommandContext cmd, string plan, string path = "") =>
            Run(cmd, () => string.IsNullOrEmpty(path) ? ClipTransfer.Preview(plan) : ClipTransfer.Verify(plan, path));

        [CliGroupCommand(k_Group, "カーブのパスを移行した新しい .anim を作成", Effect = CommandEffect.Additive)]
        internal static ExitCode CreateClip(CommandContext cmd, string plan, string path) =>
            Run(cmd, () => ClipTransfer.Create(plan, path));

        [CliGroupCommand(k_Group, "召喚用モデルの差し替え前後の接地・高さと倍率を比較", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Visual(CommandContext cmd, string template, string source, string pose = "") =>
            Run(cmd, () => VisualAssembly.Preview(template, source, pose));

        [CliGroupCommand(k_Group, "Body と ShotAnchor を維持した召喚用外見を新規作成", Effect = CommandEffect.Additive)]
        internal static ExitCode CreateVisual(CommandContext cmd, string template, string source, string output, string pose = "") =>
            Run(cmd, () => VisualAssembly.Create(template, source, output, pose));

        [CliGroupCommand(k_Group, "召喚用外見の比較画像を Library に保存", Effect = CommandEffect.Additive)]
        internal static ExitCode RenderVisual(CommandContext cmd, string template, string candidate) =>
            Run(cmd, () => VisualAssembly.Render(template, candidate));

        private static ExpeditionDebug3D DebugExpedition()
        {
            var expedition = EditorApplication.isPlaying ? ExpeditionDebug3D.Instance : null;
            if (expedition == null) { throw new InvalidOperationException("ExpeditionDebug3DScene を単独で開いて Play してください。"); }
            return expedition;
        }

        [CliGroupCommand(k_Group, "遠征デバッグの状態・移動先・操作を確認", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Expedition(CommandContext cmd) => Run(cmd, () => DebugExpedition().Inspect());

        [CliGroupCommand(k_Group, "遠征デバッグの一時データで移動・状態変更を実行", Name = "debug", Effect = CommandEffect.Additive)]
        internal static ExitCode DebugExpeditionCommand(CommandContext cmd,
            [CliArg("id", "cave expedition の移動先または操作 ID", Required = true)] string id) => Run(cmd, () =>
        {
            ExpeditionDebug3D debug = DebugExpedition();
            if (!debug.TryRun(id))
            {
                throw new InvalidOperationException($"実行できませんでした ({id})。cave expedition で地点・戦闘・操作可能状態を確認してください。");
            }
            return new { id, moving = debug.IsMoving, status = debug.Status };
        });

        [CliGroupCommand(k_Group, "既存の仲間戦術・開幕集合検査を実行", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Decisions(CommandContext cmd) => Run(cmd, () =>
        {
            var warnings = new JArray();
            int count = DecisionAuthoring.CheckProject((path, owner, message) =>
                warnings.Add(new JObject { ["path"] = path, ["owner"] = owner, ["message"] = message }));
            return new { count, warnings };
        });

        [CliGroupCommand(k_Group, "演出の JSON を検査。path 指定時は既存 Timeline と照合", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Timeline(CommandContext cmd, string plan, string path = "") =>
            Run(cmd, () => JToken.Parse(string.IsNullOrEmpty(path)
                ? EventTimelineAuthoring.Preview(plan) : EventTimelineAuthoring.Verify(plan, path)));

        [CliGroupCommand(k_Group, "検査済みの指示から新しい Timeline を作成", Effect = CommandEffect.Additive)]
        internal static ExitCode CreateTimeline(CommandContext cmd, string plan, string path) =>
            Run(cmd, () => JToken.Parse(EventTimelineAuthoring.Create(plan, path)));
    }
}
