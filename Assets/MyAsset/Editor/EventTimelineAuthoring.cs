using System;
using System.IO;
using System.Linq;
using Game.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.Timeline;

namespace Game.Editor
{
    /// <summary>イベント指示を検査し、接続前の Timeline を新規作成する。シーンと既存アセットは編集しない。</summary>
    public static class EventTimelineAuthoring
    {
        public static string Preview(string json) => EventTimelinePlan.Read(json).Describe();

        public static string Verify(string json, string assetPath)
        {
            EventTimelinePlan plan = EventTimelinePlan.Read(json);
            Check(plan, assetPath);
            return plan.Describe();
        }

        public static string Create(string json, string assetPath)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("再生を停止してから作成してください。");
            CheckNewPath(assetPath);
            EventTimelinePlan plan = EventTimelinePlan.Read(json);
            // CreateAsset は同名ファイルを上書きするため、一時アセットだけを作成して検査後に移動する。
            string temporary = assetPath.Substring(0, assetPath.LastIndexOf('/') + 1) + Guid.NewGuid().ToString("N") + ".playable";
            TimelineAsset timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            try
            {
                AssetDatabase.CreateAsset(timeline, temporary);
                if (!AssetDatabase.Contains(timeline)) { throw new InvalidOperationException($"作成に失敗しました。{temporary}"); }
                Populate(plan, timeline);
                EditorUtility.SetDirty(timeline);
                AssetDatabase.SaveAssetIfDirty(timeline);
                AssetDatabase.ImportAsset(temporary, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                Check(plan, temporary);
                CheckNewPath(assetPath);
                string error = AssetDatabase.MoveAsset(temporary, assetPath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
                return plan.Describe();
            }
            finally
            {
                if (File.Exists(temporary)) { AssetDatabase.DeleteAsset(temporary); }
                if (timeline != null && !AssetDatabase.Contains(timeline)) { UnityEngine.Object.DestroyImmediate(timeline); }
            }
        }

        private static void CheckNewPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Assets/", StringComparison.Ordinal)
                || !path.EndsWith(".playable", StringComparison.Ordinal) || path.Contains('\\') || path.Contains(':')
                || path.StartsWith("Assets/StreamingAssets/", StringComparison.OrdinalIgnoreCase)
                || path.Split('/').Any(part => part is "" or "." or ".." || part.StartsWith(".", StringComparison.Ordinal))
                || File.Exists(path) || File.Exists(path + ".meta") || Directory.Exists(path)
                || !AssetDatabase.IsValidFolder(path.Substring(0, path.LastIndexOf('/')))
                || AssetDatabase.GenerateUniqueAssetPath(path) != path)
                throw new InvalidOperationException($"Assets 内の既存フォルダーに新しい .playable のパスを指定してください。{path}");
            for (string folder = Path.GetDirectoryName(path); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException($"リンク先には作成できません。{folder}");
            }
        }

        private static void Populate(EventTimelinePlan plan, TimelineAsset timeline)
        {
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = plan.Duration;
            foreach (var group in plan.Clips.GroupBy(c => c.Target))
            {
                TrackAsset track;
                if (group.First().Animation == null)
                {
                    CharacterMotionTrack motion = timeline.CreateTrack<CharacterMotionTrack>(null, group.Key);
                    motion.role = group.Key;
                    track = motion;
                }
                else { track = timeline.CreateTrack<AnimationTrack>(null, group.Key); }

                foreach (EventTimelinePlan.Clip cue in group.OrderBy(c => c.Start))
                {
                    TimelineClip clip;
                    if (track is AnimationTrack prop) { clip = prop.CreateClip(cue.Animation); }
                    else
                    {
                        clip = track.CreateClip<CharacterMotionClip>();
                        ((CharacterMotionClip)clip.asset).motionName = cue.Name;
                    }
                    clip.displayName = cue.Name;
                    clip.start = cue.Start;
                    clip.duration = cue.Duration;
                    EditorUtility.SetDirty(clip.asset);
                }
                EditorUtility.SetDirty(track);
            }

            if (plan.Signals.Count == 0) { return; }
            SignalTrack signals = timeline.CreateTrack<SignalTrack>(null, "Event signals");
            foreach (EventTimelinePlan.Signal cue in plan.Signals)
            {
                SignalAsset signal = ScriptableObject.CreateInstance<SignalAsset>();
                signal.name = cue.Name;
                AssetDatabase.AddObjectToAsset(signal, timeline);
                SignalEmitter emitter = signals.CreateMarker<SignalEmitter>(cue.Time);
                emitter.asset = signal;
                emitter.emitOnce = true;
                EditorUtility.SetDirty(emitter);
            }
            EditorUtility.SetDirty(signals);
        }

        private static void Check(EventTimelinePlan plan, string path)
        {
            TimelineAsset timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
            if (timeline == null || timeline.durationMode != TimelineAsset.DurationMode.FixedLength || !Matches(timeline.fixedDuration, plan.Duration))
                throw new InvalidOperationException($"{path}: Timeline がないか固定長が異なります。");
            TrackAsset[] tracks = timeline.GetRootTracks().ToArray();
            var groups = plan.Clips.GroupBy(c => c.Target).ToArray();
            if (tracks.Length != groups.Length + (plan.Signals.Count == 0 ? 0 : 1)
                || tracks.Any(t => t.muted || t.GetChildTracks().Any()))
                throw new InvalidOperationException($"{path}: トラック数、ミュート、子トラックを確認してください。");
            foreach (var group in groups)
            {
                TrackAsset track = tracks.SingleOrDefault(t => t.name == group.Key && t is not SignalTrack);
                if (track == null || track.GetMarkers().Any() || track.GetClips().Count() != group.Count())
                    throw new InvalidOperationException($"{path}: {group.Key} のトラック名またはクリップ数が異なります。");
                TimelineClip[] clips = track.GetClips().OrderBy(c => c.start).ToArray();
                int i = 0;
                foreach (EventTimelinePlan.Clip cue in group.OrderBy(c => c.Start))
                {
                    TimelineClip clip = clips[i++];
                    bool correct = cue.Animation != null
                        ? track is AnimationTrack && clip.animationClip == cue.Animation
                        : track is CharacterMotionTrack actor && actor.role == group.Key
                            && clip.asset is CharacterMotionClip motion && motion.motionName == cue.Name;
                    if (!correct || !Matches(clip.start, cue.Start) || !Matches(clip.duration, cue.Duration)
                        || !Matches(clip.clipIn, 0) || !Matches(clip.timeScale, 1))
                        throw new InvalidOperationException($"{path}: {group.Key} の {cue.Name}（{cue.Start} 秒）の設定が異なります。");
                }
            }
            if (plan.Signals.Count == 0) { return; }
            SignalTrack signals = tracks.OfType<SignalTrack>().SingleOrDefault();
            if (signals == null || signals.GetMarkers().Count() != plan.Signals.Count)
                throw new InvalidOperationException($"{path}: シグナル数が異なります。");
            int index = 0;
            foreach (IMarker marker in signals.GetMarkers().OrderBy(m => m.time))
            {
                EventTimelinePlan.Signal cue = plan.Signals[index++];
                if (marker is not SignalEmitter emitter || emitter.asset == null || emitter.asset.name != cue.Name
                    || !Matches(emitter.time, cue.Time) || !emitter.emitOnce || emitter.retroactive
                    || AssetDatabase.GetAssetPath(emitter.asset) != path)
                    throw new InvalidOperationException($"{path}: {cue.Name}（{cue.Time} 秒）のシグナルが異なります。");
            }
        }

        private static bool Matches(double actual, double expected) => Math.Abs(actual - expected) <= EventTimelinePlan.Tolerance;

        [MenuItem("Game/制作/イベント Timeline/指示を確認して新規作成")]
        private static void CreateFromFile()
        {
            string input = EditorUtility.OpenFilePanel("Timeline 指示", "designs/events", "json");
            if (string.IsNullOrEmpty(input)) { return; }
            string json = File.ReadAllText(input);
            Debug.Log(Preview(json));
            string path = EditorUtility.SaveFilePanelInProject("Timeline を新規作成", Path.GetFileNameWithoutExtension(input),
                "playable", "Console の内容を確認し、新しいファイル名を指定してください。");
            if (string.IsNullOrEmpty(path)) { return; }
            Create(json, path);
            Selection.activeObject = AssetDatabase.LoadMainAssetAtPath(path);
        }

        [MenuItem("Game/制作/イベント Timeline/選択中の Timeline と指示を照合")]
        private static void VerifySelected()
        {
            string path = AssetDatabase.GetAssetPath(Selection.activeObject);
            string input = EditorUtility.OpenFilePanel("Timeline 指示", "designs/events", "json");
            if (!string.IsNullOrEmpty(input)) { Debug.Log(Verify(File.ReadAllText(input), path)); }
        }
    }
}
