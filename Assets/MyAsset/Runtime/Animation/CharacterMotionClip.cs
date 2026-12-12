using System;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Runtime
{
    /// <summary>クリップの開始でモーションを再生し、ループするモーションはクリップの終わりで終える。</summary>
    [Serializable]
    public sealed class CharacterMotionClip : PlayableAsset, ITimelineClipAsset
    {
        [Tooltip("キャラのモーション一覧の名前（例: bow）。")]
        public string motionName;

        /// <summary>トラックが Timeline の組み立て時に渡す役名。</summary>
        internal string TrackRole { get; set; }

        public ClipCaps clipCaps => ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
        {
            ScriptPlayable<CharacterMotionBehaviour> playable = ScriptPlayable<CharacterMotionBehaviour>.Create(graph);
            CharacterMotionBehaviour behaviour = playable.GetBehaviour();
            // 組み立て時に1回だけ探す。Director はイベントシーンの再生側と同じ階層に置く。
            behaviour.Configure(owner != null ? owner.GetComponentInParent<ExpeditionEventPlayback3D>() : null,
                TrackRole, motionName);
            return playable;
        }
    }
}
