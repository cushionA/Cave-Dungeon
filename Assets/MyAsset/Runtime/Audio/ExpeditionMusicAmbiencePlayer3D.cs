using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Audio;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Game.Runtime
{
    /// <summary>
    /// BGM と環境音の A/B クロスフェード再生および Addressables ロード／解放を管理する軽量プレイヤー。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ExpeditionMusicAmbiencePlayer3D : MonoBehaviour
    {
        private sealed class Deck : IDisposable
        {
            private readonly ExpeditionAudioChannel _channel;
            private readonly AudioSource[] _sources = new AudioSource[2];
            private readonly ExpeditionAudioChannelSource[] _bindings = new ExpeditionAudioChannelSource[2];
            private readonly AsyncOperationHandle<AudioClip>[] _handles = new AsyncOperationHandle<AudioClip>[2];
            private readonly bool[] _hasHandle = new bool[2];

            private int _activeIndex;
            private float _fadeDuration;
            private float _fadeElapsed;
            private bool _fading;
            private int _loadGeneration;
            private string _pendingAssetGuid;

            public AudioClip ActiveClip => _sources[_activeIndex] != null ? _sources[_activeIndex].clip : null;
            public bool IsFading => _fading;

            public Deck(Transform parent, ExpeditionAudioChannel channel, AudioMixerGroup mixerGroup)
            {
                _channel = channel;
                for (int i = 0; i < 2; i++)
                {
                    GameObject child = new GameObject($"{channel}Deck_{i}");
                    child.transform.SetParent(parent, false);
                    AudioSource source = child.AddComponent<AudioSource>();
                    source.playOnAwake = false;
                    source.loop = true;
                    source.spatialBlend = 0f;
                    source.volume = 1f;
                    ExpeditionAudioChannelSource binding = ExpeditionAudioChannelSource.Bind(source, channel, mixerGroup);
                    binding.SetFadeFactor(0f);
                    _sources[i] = source;
                    _bindings[i] = binding;
                }
            }

            public void SetMixerGroup(AudioMixerGroup mixerGroup)
            {
                for (int i = 0; i < 2; i++)
                {
                    if (_bindings[i] != null) { _bindings[i].SetOutputMixerGroup(mixerGroup); }
                }
            }

            public void PlayClip(AudioClip clip, float fadeSeconds, float baseVolume = 1f)
            {
                _loadGeneration++;
                _pendingAssetGuid = null;
                if (clip == null)
                {
                    Stop(fadeSeconds);
                    return;
                }
                if (_sources[_activeIndex] != null && ReferenceEquals(_sources[_activeIndex].clip, clip)
                    && _sources[_activeIndex].isPlaying)
                {
                    _bindings[_activeIndex].SetAuthoredVolume(baseVolume);
                    return;
                }
                StartTransition(clip, fadeSeconds, baseVolume, default, false);
            }

            public async UniTask<bool> PlayAddressableAsync(AssetReferenceT<AudioClip> clipRef, float fadeSeconds,
                float baseVolume, CancellationToken cancellationToken)
            {
                if (clipRef == null || !clipRef.RuntimeKeyIsValid())
                {
                    Stop(fadeSeconds);
                    return false;
                }
                string guid = clipRef.AssetGUID;
                if (!string.IsNullOrEmpty(guid) && string.Equals(_pendingAssetGuid, guid, StringComparison.Ordinal))
                {
                    return false;
                }
                int generation = ++_loadGeneration;
                _pendingAssetGuid = guid;
                AsyncOperationHandle<AudioClip> handle = Addressables.LoadAssetAsync<AudioClip>(clipRef);
                try
                {
                    AudioClip clip = await handle.ToUniTask(cancellationToken: cancellationToken);
                    if (generation != _loadGeneration || clip == null)
                    {
                        if (handle.IsValid()) { Addressables.Release(handle); }
                        return false;
                    }
                    _pendingAssetGuid = null;
                    StartTransition(clip, fadeSeconds, baseVolume, handle, true);
                    return true;
                }
                catch
                {
                    if (generation == _loadGeneration) { _pendingAssetGuid = null; }
                    if (handle.IsValid()) { Addressables.Release(handle); }
                    return false;
                }
            }

            public void Stop(float fadeSeconds)
            {
                _loadGeneration++;
                _pendingAssetGuid = null;
                if (fadeSeconds <= 0f)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        StopSlot(i);
                    }
                    _fading = false;
                    return;
                }
                int nextIndex = 1 - _activeIndex;
                StopSlot(nextIndex);
                _activeIndex = nextIndex;
                _fadeDuration = fadeSeconds;
                _fadeElapsed = 0f;
                _fading = true;
            }

            public void Tick(float deltaTime)
            {
                if (!_fading || deltaTime <= 0f) { return; }
                _fadeElapsed += deltaTime;
                float t = _fadeDuration > 0f ? Mathf.Clamp01(_fadeElapsed / _fadeDuration) : 1f;
                int outgoing = 1 - _activeIndex;
                if (_sources[_activeIndex] != null && _sources[_activeIndex].clip != null)
                {
                    _bindings[_activeIndex].SetFadeFactor(t);
                }
                if (_sources[outgoing] != null && _sources[outgoing].clip != null)
                {
                    _bindings[outgoing].SetFadeFactor(1f - t);
                }
                if (t >= 1f)
                {
                    StopSlot(outgoing);
                    _fading = false;
                }
            }

            public float ActiveFadeFactor => _bindings[_activeIndex] != null ? _bindings[_activeIndex].FadeFactor : 0f;
            public float OutgoingFadeFactor => _bindings[1 - _activeIndex] != null ? _bindings[1 - _activeIndex].FadeFactor : 0f;

            public void Dispose()
            {
                _loadGeneration++;
                _pendingAssetGuid = null;
                for (int i = 0; i < 2; i++)
                {
                    StopSlot(i);
                }
            }

            private void StartTransition(AudioClip clip, float fadeSeconds, float baseVolume,
                AsyncOperationHandle<AudioClip> handle, bool ownsHandle)
            {
                int nextIndex = 1 - _activeIndex;
                StopSlot(nextIndex);
                _handles[nextIndex] = handle;
                _hasHandle[nextIndex] = ownsHandle;

                AudioSource incoming = _sources[nextIndex];
                ExpeditionAudioChannelSource incomingBinding = _bindings[nextIndex];
                incoming.clip = clip;
                incomingBinding.SetAuthoredVolume(baseVolume);

                int previousIndex = _activeIndex;
                _activeIndex = nextIndex;

                if (fadeSeconds <= 0f)
                {
                    incomingBinding.SetFadeFactor(1f);
                    incoming.Play();
                    StopSlot(previousIndex);
                    _fading = false;
                    return;
                }

                incomingBinding.SetFadeFactor(0f);
                incoming.Play();
                _fadeDuration = fadeSeconds;
                _fadeElapsed = 0f;
                _fading = true;
            }

            private void StopSlot(int index)
            {
                AudioSource source = _sources[index];
                if (source != null)
                {
                    source.Stop();
                    source.clip = null;
                }
                if (_bindings[index] != null)
                {
                    _bindings[index].SetFadeFactor(0f);
                }
                if (_hasHandle[index])
                {
                    _hasHandle[index] = false;
                    if (_handles[index].IsValid())
                    {
                        Addressables.Release(_handles[index]);
                    }
                    _handles[index] = default;
                }
            }
        }

        [SerializeField] private AudioMixerGroup musicMixerGroup;
        [SerializeField] private AudioMixerGroup ambienceMixerGroup;
        [SerializeField, Min(0f)] private float defaultFadeSeconds = 0.75f;

        private Deck _musicDeck;
        private Deck _ambienceDeck;
        private bool _initialized;

        public AudioClip ActiveMusicClip => _musicDeck != null ? _musicDeck.ActiveClip : null;
        public AudioClip ActiveAmbienceClip => _ambienceDeck != null ? _ambienceDeck.ActiveClip : null;
        public bool IsMusicFading => _musicDeck != null && _musicDeck.IsFading;
        public bool IsAmbienceFading => _ambienceDeck != null && _ambienceDeck.IsFading;

        private void Awake() => EnsureInitialized();

        private void Update() => TickFade(Time.unscaledDeltaTime);

        private void OnDestroy()
        {
            _musicDeck?.Dispose();
            _ambienceDeck?.Dispose();
        }

        public void SetMixerGroups(AudioMixerGroup musicGroup, AudioMixerGroup ambienceGroup)
        {
            EnsureInitialized();
            musicMixerGroup = musicGroup;
            ambienceMixerGroup = ambienceGroup;
            _musicDeck.SetMixerGroup(musicGroup);
            _ambienceDeck.SetMixerGroup(ambienceGroup);
        }

        public void PlayMusic(AudioClip clip, float fadeSeconds = -1f, float baseVolume = 1f)
        {
            EnsureInitialized();
            _musicDeck.PlayClip(clip, ResolveFade(fadeSeconds), baseVolume);
        }

        public void PlayAmbience(AudioClip clip, float fadeSeconds = -1f, float baseVolume = 1f)
        {
            EnsureInitialized();
            _ambienceDeck.PlayClip(clip, ResolveFade(fadeSeconds), baseVolume);
        }

        public UniTask<bool> PlayMusicAddressableAsync(AssetReferenceT<AudioClip> clipRef, float fadeSeconds = -1f,
            float baseVolume = 1f, CancellationToken cancellationToken = default)
        {
            EnsureInitialized();
            return _musicDeck.PlayAddressableAsync(clipRef, ResolveFade(fadeSeconds), baseVolume,
                cancellationToken == default ? this.GetCancellationTokenOnDestroy() : cancellationToken);
        }

        public UniTask<bool> PlayAmbienceAddressableAsync(AssetReferenceT<AudioClip> clipRef, float fadeSeconds = -1f,
            float baseVolume = 1f, CancellationToken cancellationToken = default)
        {
            EnsureInitialized();
            return _ambienceDeck.PlayAddressableAsync(clipRef, ResolveFade(fadeSeconds), baseVolume,
                cancellationToken == default ? this.GetCancellationTokenOnDestroy() : cancellationToken);
        }

        public void StopMusic(float fadeSeconds = -1f)
        {
            EnsureInitialized();
            _musicDeck.Stop(ResolveFade(fadeSeconds));
        }

        public void StopAmbience(float fadeSeconds = -1f)
        {
            EnsureInitialized();
            _ambienceDeck.Stop(ResolveFade(fadeSeconds));
        }

        internal void TickFade(float deltaTime)
        {
            if (!_initialized) { return; }
            _musicDeck.Tick(deltaTime);
            _ambienceDeck.Tick(deltaTime);
        }

#if UNITY_INCLUDE_TESTS
        internal float MusicActiveFadeForTest => _musicDeck != null ? _musicDeck.ActiveFadeFactor : 0f;
        internal float MusicOutgoingFadeForTest => _musicDeck != null ? _musicDeck.OutgoingFadeFactor : 0f;
#endif

        private void EnsureInitialized()
        {
            if (_initialized) { return; }
            _musicDeck = new Deck(transform, ExpeditionAudioChannel.Music, musicMixerGroup);
            _ambienceDeck = new Deck(transform, ExpeditionAudioChannel.Ambience, ambienceMixerGroup);
            _initialized = true;
        }

        private float ResolveFade(float fadeSeconds) => fadeSeconds < 0f ? defaultFadeSeconds : fadeSeconds;
    }
}
