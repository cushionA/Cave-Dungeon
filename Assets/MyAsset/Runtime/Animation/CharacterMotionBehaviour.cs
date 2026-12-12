using UnityEngine;
using UnityEngine.Playables;

namespace Game.Runtime
{
    /// <summary>モーションクリップ1つ分の再生。始めたモーションはイベントの再生側の記録に残す。</summary>
    public sealed class CharacterMotionBehaviour : PlayableBehaviour
    {
        private ExpeditionEventPlayback3D _playback;
        private string _role;
        private string _motionName;
        private long _instanceId;
        private bool _isLoop;

        internal void Configure(ExpeditionEventPlayback3D playback, string role, string motionName)
        {
            _playback = playback;
            _role = role;
            _motionName = motionName;
        }

        public override void OnBehaviourPlay(Playable playable, FrameData info)
        {
            // 編集中のプレビューでは再生しない（実行して確認する）。
            if (!Application.isPlaying || ScriptedMotionTracker.IsPlaying(_instanceId)) { return; }
            if (_playback == null)
            {
                Debug.LogWarning($"[Event] Motion({_motionName}) の再生側（ExpeditionEventPlayback3D）が見つかりません。");
                return;
            }
            _playback.TryPlayRoleMotion(_role, _motionName, out _instanceId, out _isLoop);
        }

        public override void OnBehaviourPause(Playable playable, FrameData info)
        {
            if (_instanceId == 0) { return; }
            if (_isLoop && _playback != null) { _playback.StopRoleMotion(_instanceId); }
            _instanceId = 0;
            _isLoop = false;
        }
    }
}
