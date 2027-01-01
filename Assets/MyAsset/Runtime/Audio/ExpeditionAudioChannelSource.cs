using UnityEngine;
using UnityEngine.Audio;

namespace Game.Runtime
{
    public enum ExpeditionAudioChannel { SoundEffects, Music, Ambience }

    /// <summary>音源に設定された音量を基準に、フェード倍率と端末のカテゴリ別音量を重ねる。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(AudioSource))]
    public sealed class ExpeditionAudioChannelSource : MonoBehaviour
    {
        [SerializeField] private ExpeditionAudioChannel channel;
        [SerializeField] private AudioMixerGroup outputMixerGroup;

        private AudioSource _source;
        private float _authoredVolume = 1f;
        private float _fadeFactor = 1f;
        private bool _initialized;

        public ExpeditionAudioChannel Channel => channel;
        public float FadeFactor => _fadeFactor;

        internal static ExpeditionAudioChannelSource Bind(AudioSource source, ExpeditionAudioChannel category,
            AudioMixerGroup mixerGroup = null)
        {
            if (source == null) { return null; }
            if (!source.TryGetComponent(out ExpeditionAudioChannelSource binding))
            {
                binding = source.gameObject.AddComponent<ExpeditionAudioChannelSource>();
            }
            binding.EnsureInitialized();
            binding.channel = category;
            binding.SetOutputMixerGroup(mixerGroup != null ? mixerGroup : binding.outputMixerGroup);
            if (binding.isActiveAndEnabled) { binding.ApplyVolume(); }
            return binding;
        }

        public void SetFadeFactor(float factor)
        {
            EnsureInitialized();
            _fadeFactor = Mathf.Clamp01(factor);
            ApplyVolume();
        }

        public void SetAuthoredVolume(float volume)
        {
            EnsureInitialized();
            _authoredVolume = Mathf.Clamp01(volume);
            ApplyVolume();
        }

        public void SetOutputMixerGroup(AudioMixerGroup mixerGroup)
        {
            EnsureInitialized();
            outputMixerGroup = mixerGroup;
            ApplyOutput();
        }

        private void ApplyOutput()
        {
            if (_source != null)
            {
                _source.outputAudioMixerGroup = outputMixerGroup != null ? outputMixerGroup : ExpeditionAudioRouting.Resolve(channel);
            }
        }

        private void Awake() => EnsureInitialized();

        private void EnsureInitialized()
        {
            if (_initialized) { return; }
            _source = GetComponent<AudioSource>();
            // 制作時の音量を一度だけ記録する。フェードを追加するときも ApplyVolume で倍率を掛け、最終音量を一元管理する。
            _authoredVolume = _source != null ? _source.volume : 1f;
            if (_source != null && (outputMixerGroup != null || _source.outputAudioMixerGroup == null))
            {
                ApplyOutput();
            }
            _initialized = true;
        }

        private void OnEnable()
        {
            EnsureInitialized();
            ExpeditionDeviceSettings.AudioChanged += ApplyVolume;
            ApplyVolume();
        }

        private void OnDisable() => ExpeditionDeviceSettings.AudioChanged -= ApplyVolume;

        private void ApplyVolume()
        {
            if (_source == null) { return; }
            float level = channel switch
            {
                ExpeditionAudioChannel.Music => ExpeditionDeviceSettings.MusicVolume,
                ExpeditionAudioChannel.Ambience => ExpeditionDeviceSettings.AmbienceVolume,
                _ => ExpeditionDeviceSettings.SoundEffectsVolume,
            };
            _source.volume = _authoredVolume * _fadeFactor * level;
        }
    }
}
