using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Audio;

namespace Game.Runtime
{
    /// <summary>起動時に読み込むミキサーの出力先。メニュー操作音は未設定なら無音。</summary>
    [NoAutoStaticsCleanup]
    public sealed class ExpeditionAudioRouting : ScriptableObject
    {
        [SerializeField] private AudioMixerGroup music;
        [SerializeField] private AudioMixerGroup ambience;
        [SerializeField] private AudioMixerGroup soundEffects;
        [Header("遠征メニューの操作音（未設定なら無音）")]
        [SerializeField] private AudioClip menuMove;
        [SerializeField] private AudioClip menuConfirm;
        [SerializeField] private AudioClip menuBack;
        [SerializeField] private AudioClip menuRejected;
        private static ExpeditionAudioRouting s_Current;

        internal static AudioClip Clip(MenuCue cue)
        {
            ExpeditionAudioRouting routing = Current;
            if (routing == null) { return null; }
            return cue switch
            {
                MenuCue.Move => routing.menuMove,
                MenuCue.Confirm => routing.menuConfirm,
                MenuCue.Back => routing.menuBack,
                MenuCue.Rejected => routing.menuRejected,
                _ => null
            };
        }

        private void OnEnable() => s_Current = this;

        private void OnDisable()
        {
            if (s_Current == this) { s_Current = null; }
        }

        private static ExpeditionAudioRouting Current
        {
            get
            {
#if UNITY_EDITOR
            // EditMode では Player 起動時のプリロードが行われない。
            if (s_Current == null)
            {
                foreach (Object asset in UnityEditor.PlayerSettings.GetPreloadedAssets())
                {
                    if (asset is ExpeditionAudioRouting routing) { s_Current = routing; break; }
                }
            }
#endif
                return s_Current;
            }
        }

        internal static AudioMixerGroup Resolve(ExpeditionAudioChannel channel)
        {
            if (Current == null) { return null; }
            return channel switch
            {
                ExpeditionAudioChannel.Music => s_Current.music,
                ExpeditionAudioChannel.Ambience => s_Current.ambience,
                _ => s_Current.soundEffects,
            };
        }
    }
}
