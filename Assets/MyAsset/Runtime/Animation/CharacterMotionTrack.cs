using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Runtime
{
    /// <summary>
    /// イベントの Timeline で、役名で指定したキャラにモーション一覧の名前でモーションを再生させるトラック。
    /// 騎士とシスターは探索側のシーンにいるため、標準のバインドではなく役名（例: knight / sister）で引く。
    /// 登録済みのキャラには標準の Animation トラックを使わない（Architect/09_アニメーション規約.md）。
    /// </summary>
    [TrackColor(0.85f, 0.55f, 0.2f)]
    [TrackClipType(typeof(CharacterMotionClip))]
    public sealed class CharacterMotionTrack : TrackAsset
    {
        [Tooltip("対象のキャラの役名。騎士は knight、シスターは sister。イベントシーンのキャラは再生側の配役で決める。")]
        public string role;

        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            foreach (TimelineClip clip in GetClips())
            {
                if (clip.asset is CharacterMotionClip motionClip) { motionClip.TrackRole = role; }
            }
            return base.CreateTrackMixer(graph, go, inputCount);
        }
    }
}
