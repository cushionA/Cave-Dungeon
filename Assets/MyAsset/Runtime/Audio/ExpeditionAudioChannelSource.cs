using UnityEngine;

namespace Game.Runtime
{
    public enum ExpeditionAudioChannel { SoundEffects, Music, Ambience }

    /// <summary>音源に設定された音量を基準に、端末のカテゴリ別音量を重ねる。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(AudioSource))]
    public sealed class ExpeditionAudioChannelSource : MonoBehaviour
    {
        [SerializeField] private ExpeditionAudioChannel channel;

        private AudioSource _source;
        private float _authoredVolume;

        public ExpeditionAudioChannel Channel => channel;

        internal static void Bind(AudioSource source, ExpeditionAudioChannel category)
        {
            if (source == null) { return; }
            if (!source.TryGetComponent(out ExpeditionAudioChannelSource binding))
            {
                binding = source.gameObject.AddComponent<ExpeditionAudioChannelSource>();
            }
            binding.channel = category;
            if (binding.isActiveAndEnabled) { binding.ApplyVolume(); }
        }

        private void Awake()
        {
            _source = GetComponent<AudioSource>();
            // 制作時の音量を一度だけ記録する。フェードを追加するときも ApplyVolume で倍率を掛け、最終音量を一元管理する。
            _authoredVolume = _source.volume;
        }

        private void OnEnable()
        {
            ExpeditionDeviceSettings.AudioChanged += ApplyVolume;
            ApplyVolume();
        }

        private void OnDisable() => ExpeditionDeviceSettings.AudioChanged -= ApplyVolume;

        private void ApplyVolume()
        {
            float level = channel switch
            {
                ExpeditionAudioChannel.Music => ExpeditionDeviceSettings.MusicVolume,
                ExpeditionAudioChannel.Ambience => ExpeditionDeviceSettings.AmbienceVolume,
                _ => ExpeditionDeviceSettings.SoundEffectsVolume,
            };
            _source.volume = _authoredVolume * level;
        }
    }
}
