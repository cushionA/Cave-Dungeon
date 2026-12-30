using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Game.Core;
using Game.Runtime;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>シーンも Timeline も変更せず、現在のカタログと実際のクリップから時間割を組む。</summary>
    internal sealed class EventTimelinePlan
    {
        internal sealed class Clip
        {
            public string Target;
            public string Name;
            public double Start;
            public double Duration;
            public string Source;
            public string LocalId;
            [JsonIgnore] public AnimationClip Animation;
            public string Kind => Animation != null ? "animation" : "motion";
        }

        internal sealed class Signal
        {
            public double Time;
            public string Name;
        }

        // MotionDefinition と AnimationClip の秒数は float。境界での丸めだけを吸収する。
        internal const double Tolerance = 1e-6;
        public double Duration;
        public readonly List<Clip> Clips = new List<Clip>();
        public readonly List<Signal> Signals = new List<Signal>();

        internal string Describe() => JsonConvert.SerializeObject(this, Formatting.Indented);

        internal static EventTimelinePlan Read(string json)
        {
            using JsonTextReader reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            JObject root = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read()) { throw new InvalidOperationException("指示は JSON オブジェクトを1つだけ指定してください。"); }
            CheckKeys(root, "duration", "motions", "props", "conversations", "finish");
            EventTimelinePlan plan = new EventTimelinePlan { Duration = Seconds(root, "duration") };
            if (plan.Duration <= 0) { throw new InvalidOperationException("duration には正の秒数が必要です。"); }
            double end = plan.Duration;
            if (root["finish"] != null)
            {
                end = Seconds(root, "finish");
                if (end <= 0 || end >= plan.Duration)
                    throw new InvalidOperationException("finish は開始後かつ duration より前に置きます。終端で終了する場合は省略します。");
                plan.Signals.Add(new Signal { Time = end, Name = nameof(ExpeditionEventPlayback3D.Finish) });
            }

            foreach (JObject row in Rows(root, "conversations", "title", "start"))
            {
                double time = Seconds(row, "start");
                if (time >= end || plan.Signals.Any(s => Math.Abs(s.Time - time) < Tolerance))
                    throw new InvalidOperationException($"{row.Path}: 会話を終了前の重ならない時刻に置いてください。");
                plan.Signals.Add(new Signal { Time = time, Name = $"StartConversation({Text(row, "title")})" });
            }
            plan.Signals.Sort((a, b) => a.Time.CompareTo(b.Time));

            HashSet<string> roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ExpeditionEventPlayback3D.k_KnightRole, ExpeditionEventPlayback3D.k_SisterRole
            };
            foreach (JObject row in Rows(root, "motions", "role", "name", "start", "duration", "catalog"))
            {
                Clip clip = ResolveMotion(row);
                roles.Add(clip.Target);
                plan.Clips.Add(clip);
            }
            foreach (JObject row in Rows(root, "props", "target", "path", "localId", "start"))
            {
                string target = Text(row, "target");
                if (roles.Contains(target)) { throw new InvalidOperationException($"{row.Path}: {target} は motions に指定します。"); }
                plan.Clips.Add(ResolveProp(row, target));
            }
            if (plan.Clips.Count == 0 && plan.Signals.Count == 0)
                throw new InvalidOperationException("再生するクリップまたはシグナルが必要です。");
            foreach (var track in plan.Clips.GroupBy(c => c.Target))
            {
                double previousEnd = 0;
                foreach (Clip clip in track.OrderBy(c => c.Start))
                {
                    if (clip.Animation == null && clip.Source != track.First().Source)
                        throw new InvalidOperationException($"{clip.Target}: 同じ役には同じカタログを使います。");
                    if (clip.Start < previousEnd - Tolerance || clip.Start >= end || !(clip.Duration > 0)
                        || !(clip.Start + clip.Duration <= end + Tolerance))
                        throw new InvalidOperationException($"{clip.Target} / {clip.Name}: {clip.Start} 秒のクリップが重複するか再生範囲を外れます。");
                    previousEnd = clip.Start + clip.Duration;
                }
            }
            return plan;
        }

        private static Clip ResolveMotion(JObject row)
        {
            string role = Text(row, "role");
            if (!Regex.IsMatch(role, "^[a-z]+$")) { throw new InvalidOperationException($"{row.Path}: 役名には小文字の英字を使います。"); }
            string path = Text(row, "catalog");
            string name = Text(row, "name");
            MotionCatalog catalog = AssetDatabase.LoadMainAssetAtPath(path) as MotionCatalog;
            if (catalog == null) { throw new InvalidOperationException($"{row.Path}: MotionCatalog がありません。{path}"); }
            List<string> problems = new List<string>();
            for (MotionCatalog source = catalog; source != null; source = source.Shared)
            {
                source.CollectProblems(problems);
                if (problems.Count != 0) { throw new InvalidOperationException(string.Join("\n", problems)); }
            }
            if (!catalog.TryResolve(name, out MotionDefinition motion))
                throw new InvalidOperationException($"{row.Path}: {path} から {name} を解決できません。");
            MotionInfo info = motion.info;
            if (!ValidPhase(info.preMotionDuration, info.preMotionClip) || !ValidPhase(info.activeMotionDuration, info.activeClip)
                || !ValidPhase(info.recoveryDuration, info.recoveryClip) || !(motion.Duration > 0))
                throw new InvalidOperationException($"{row.Path}: {name} の時間または対応するクリップを確認してください。");
            if (!motion.loop && row["duration"] != null)
                throw new InvalidOperationException($"{row.Path}: 繰り返さない {name} の長さは MotionDefinition で決まります。");
            return new Clip
            {
                Target = role, Name = name, Start = Seconds(row, "start"), Source = path,
                Duration = motion.loop ? Seconds(row, "duration") : motion.Duration
            };
        }

        private static bool ValidPhase(float seconds, AnimationClip clip)
            => seconds == 0 || (seconds > 0 && !float.IsInfinity(seconds) && clip != null && !clip.legacy && clip.length > 0);

        private static Clip ResolveProp(JObject row, string target)
        {
            string path = Text(row, "path");
            string localId = row["localId"] == null ? null : Text(row, "localId");
            AnimationClip[] matches = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .Where(c => localId == null || LocalId(c) == localId).ToArray();
            if (matches.Length != 1 || matches[0].legacy)
                throw new InvalidOperationException($"{row.Path}: {path} の AnimationClip を1つ指定してください。localId={localId}");
            AnimationClip animation = matches[0];
            return new Clip
            {
                Target = target, Name = animation.name, Start = Seconds(row, "start"), Duration = animation.length,
                Animation = animation, Source = path, LocalId = LocalId(animation)
            };
        }

        private static string LocalId(AnimationClip clip)
        {
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(clip, out string _, out long id))
                throw new InvalidOperationException($"{clip.name} の localId を取得できません。");
            return id.ToString(CultureInfo.InvariantCulture);
        }

        private static IEnumerable<JObject> Rows(JObject root, string key, params string[] keys)
        {
            if (root[key] == null) { yield break; }
            if (root[key] is not JArray rows) { throw new InvalidOperationException($"{key} は配列です。"); }
            foreach (JToken token in rows)
            {
                if (token is not JObject row) { throw new InvalidOperationException($"{token.Path} はオブジェクトです。"); }
                CheckKeys(row, keys);
                yield return row;
            }
        }

        private static void CheckKeys(JObject row, params string[] keys)
        {
            foreach (JProperty property in row.Properties())
                if (!keys.Contains(property.Name)) { throw new InvalidOperationException($"未対応の項目です。{property.Path}"); }
        }

        private static double Seconds(JObject row, string key)
        {
            if (row[key]?.Type is JTokenType.Float or JTokenType.Integer)
            {
                double value = (double)row[key];
                if (value >= 0 && value <= 1000000) { return value; } // TimelineClip の上限
            }
            throw new InvalidOperationException($"{row.Path} {key} に Timeline の範囲内の秒数を指定してください。");
        }

        private static string Text(JObject row, string key)
        {
            if (row[key]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)row[key]))
                return (string)row[key];
            throw new InvalidOperationException($"{row.Path} {key} に文字列を指定してください。");
        }
    }
}
