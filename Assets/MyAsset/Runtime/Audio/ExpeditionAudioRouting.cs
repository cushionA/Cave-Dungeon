using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Audio;

namespace Game.Runtime
{
    /// <summary>起動時に読み込むミキサーの出力先。音源クリップは保持しない。</summary>
    [NoAutoStaticsCleanup]
    public sealed class ExpeditionAudioRouting : ScriptableObject
    {
        [SerializeField] private AudioMixerGroup music;
        [SerializeField] private AudioMixerGroup ambience;
        [SerializeField] private AudioMixerGroup soundEffects;
        private static ExpeditionAudioRouting s_Current;

        private void OnEnable() => s_Current = this;

        private void OnDisable()
        {
            if (s_Current == this) { s_Current = null; }
        }

        internal static AudioMixerGroup Resolve(ExpeditionAudioChannel channel)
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
            if (s_Current == null) { return null; }
            return channel switch
            {
                ExpeditionAudioChannel.Music => s_Current.music,
                ExpeditionAudioChannel.Ambience => s_Current.ambience,
                _ => s_Current.soundEffects,
            };
        }
    }
}
