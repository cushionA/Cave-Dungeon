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
            private readonly UnityEngine.Object _logContext;
            private readonly AudioSource[] _sources = new AudioSource[2];
            private readonly ExpeditionAudioChannelSource[] _bindings = new ExpeditionAudioChannelSource[2];
            private readonly AsyncOperationHandle<AudioClip>[] _handles = new AsyncOperationHandle<AudioClip>[2];
            private readonly bool[] _hasHandle = new bool[2];
            private readonly string[] _assetGuids = new string[2];

            private int _activeIndex;
            private float _fadeDuration;
            private float _fadeElapsed;
            private float _incomingStartFade;
            private float _outgoingStartFade;
            private bool _fading;
            private bool _stopping;
            private bool _disposed;
            private int _loadGeneration;
            private string _pendingAssetGuid;

            public AudioClip ActiveClip => !_disposed && _sources[_activeIndex] != null ? _sources[_activeIndex].clip : null;
            public bool IsFading => !_disposed && _fading;
            public float ActiveFadeFactor => !_disposed && _bindings[_activeIndex] != null ? _bindings[_activeIndex].FadeFactor : 0f;
            public float OutgoingFadeFactor => !_disposed && _bindings[1 - _activeIndex] != null ? _bindings[1 - _activeIndex].FadeFactor : 0f;

            public Deck(Transform parent, ExpeditionAudioChannel channel, AudioMixerGroup mixerGroup, UnityEngine.Object logContext)
            {
                _logContext = logContext;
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
                if (_disposed) { return; }
                for (int i = 0; i < 2; i++)
                {
                    if (_bindings[i] != null) { _bindings[i].SetOutputMixerGroup(mixerGroup); }
                }
            }

            public void PlayClip(AudioClip clip, float fadeSeconds, float baseVolume = 1f)
            {
                if (_disposed) { return; }
                _loadGeneration++;
                _pendingAssetGuid = null;
                if (clip == null)
                {
                    Stop(fadeSeconds);
                    return;
                }
                if (TryResumeExistingClip(clip, null, fadeSeconds, baseVolume)) { return; }
                StartTransition(clip, null, fadeSeconds, baseVolume, default, false);
            }

            public async UniTask<bool> PlayAddressableAsync(AssetReferenceT<AudioClip> clipRef, float fadeSeconds,
                float baseVolume, CancellationToken cancellationToken)
            {
                if (_disposed) { return false; }
                if (clipRef == null || !clipRef.RuntimeKeyIsValid())
                {
                    Stop(fadeSeconds);
                    return false;
                }
                string guid = clipRef.AssetGUID;
                if (!string.IsNullOrEmpty(guid))
                {
                    if (TryResumeExistingClip(null, guid, fadeSeconds, baseVolume))
                    {
                        _loadGeneration++;
                        _pendingAssetGuid = null;
                        return true;
                    }
                    if (string.Equals(_pendingAssetGuid, guid, StringComparison.Ordinal))
                    {
                        return false;
                    }
                }

                int generation = ++_loadGeneration;
                _pendingAssetGuid = guid;
                AsyncOperationHandle<AudioClip> handle = default;
                try
                {
                    handle = Addressables.LoadAssetAsync<AudioClip>(clipRef);
                    AudioClip clip = await AwaitHandleAsync(handle, cancellationToken);
                    if (_disposed || generation != _loadGeneration || clip == null)
                    {
                        if (handle.IsValid()) { Addressables.Release(handle); }
                        return false;
                    }
                    _pendingAssetGuid = null;
                    StartTransition(clip, guid, fadeSeconds, baseVolume, handle, true);
                    return true;
                }
                catch (OperationCanceledException)
                {
                    if (generation == _loadGeneration) { _pendingAssetGuid = null; }
                    if (handle.IsValid()) { Addressables.Release(handle); }
                    return false;
                }
                catch (Exception error)
                {
                    if (generation == _loadGeneration) { _pendingAssetGuid = null; }
                    if (handle.IsValid()) { Addressables.Release(handle); }
                    Debug.LogException(error, _logContext);
                    return false;
                }
            }

            public void Stop(float fadeSeconds)
            {
                if (_disposed) { return; }
                _loadGeneration++;
                _pendingAssetGuid = null;

                AudioSource activeSource = _sources[_activeIndex];
                ExpeditionAudioChannelSource activeBinding = _bindings[_activeIndex];
                int otherIndex = 1 - _activeIndex;
                AudioSource otherSource = _sources[otherIndex];
                ExpeditionAudioChannelSource otherBinding = _bindings[otherIndex];

                bool activeHasAudio = activeSource != null && activeSource.clip != null
                    && activeBinding != null && activeBinding.FadeFactor > 0f;
                bool otherHasAudio = otherSource != null && otherSource.clip != null
                    && otherBinding != null && otherBinding.FadeFactor > 0f;

                if (fadeSeconds <= 0f || (!activeHasAudio && !otherHasAudio))
                {
                    for (int i = 0; i < 2; i++)
                    {
                        StopSlot(i);
                    }
                    _fading = false;
                    return;
                }

                // 片方だけ鳴っている場合は従来どおり outgoing 側に置く。
                if (!otherHasAudio) { _activeIndex = otherIndex; }
                if (!activeHasAudio || !otherHasAudio) { StopSlot(_activeIndex); }
                _incomingStartFade = ActiveFadeFactor;
                _outgoingStartFade = OutgoingFadeFactor;
                _stopping = true;
                _fadeDuration = fadeSeconds;
                _fadeElapsed = 0f;
                _fading = true;
            }

            public void Tick(float deltaTime)
            {
                if (_disposed || !_fading || deltaTime <= 0f) { return; }
                _fadeElapsed += deltaTime;
                float t = _fadeDuration > 0f ? Mathf.Clamp01(_fadeElapsed / _fadeDuration) : 1f;
                int outgoing = 1 - _activeIndex;
                if (_sources[_activeIndex] != null && _sources[_activeIndex].clip != null && _bindings[_activeIndex] != null)
                {
                    _bindings[_activeIndex].SetFadeFactor(Mathf.Lerp(_incomingStartFade, _stopping ? 0f : 1f, t));
                }
                if (_sources[outgoing] != null && _sources[outgoing].clip != null && _bindings[outgoing] != null)
                {
                    _bindings[outgoing].SetFadeFactor(Mathf.Lerp(_outgoingStartFade, 0f, t));
                }
                if (t >= 1f)
                {
                    StopSlot(outgoing);
                    if (_stopping) { StopSlot(_activeIndex); }
                    _fading = false;
                }
            }

            public void Dispose()
            {
                if (_disposed) { return; }
                _disposed = true;
                _loadGeneration++;
                _pendingAssetGuid = null;
                _fading = false;
                for (int i = 0; i < 2; i++)
                {
                    StopSlot(i);
                }
            }

            private bool MatchesSlot(int slot, AudioClip clip, string guid)
            {
                if (_sources[slot] == null || _sources[slot].clip == null) { return false; }
                if (clip != null && ReferenceEquals(_sources[slot].clip, clip)) { return true; }
                return !string.IsNullOrEmpty(guid) && string.Equals(_assetGuids[slot], guid, StringComparison.Ordinal);
            }

            private bool TryResumeExistingClip(AudioClip clip, string guid, float fadeSeconds, float baseVolume)
            {
                if (MatchesSlot(_activeIndex, clip, guid))
                {
                    _stopping = false;
                    ExpeditionAudioChannelSource activeBinding = _bindings[_activeIndex];
                    if (activeBinding != null) { activeBinding.SetAuthoredVolume(baseVolume); }
                    if (fadeSeconds <= 0f)
                    {
                        if (activeBinding != null) { activeBinding.SetFadeFactor(1f); }
                        StopSlot(1 - _activeIndex);
                        _fading = false;
                    }
                    else if (_fading)
                    {
                        _incomingStartFade = activeBinding != null ? activeBinding.FadeFactor : 0f;
                        ExpeditionAudioChannelSource outBinding = _bindings[1 - _activeIndex];
                        _outgoingStartFade = outBinding != null ? outBinding.FadeFactor : 0f;
                        _fadeDuration = fadeSeconds;
                        _fadeElapsed = 0f;
                    }
                    return true;
                }

                int outgoing = 1 - _activeIndex;
                if (MatchesSlot(outgoing, clip, guid))
                {
                    // フェードアウト中の同一曲を途切れさせず、現在のフェード値から滑らかに復帰させる。
                    _stopping = false;
                    ExpeditionAudioChannelSource resumedBinding = _bindings[outgoing];
                    ExpeditionAudioChannelSource prevActiveBinding = _bindings[_activeIndex];
                    if (resumedBinding != null) { resumedBinding.SetAuthoredVolume(baseVolume); }
                    _activeIndex = outgoing;
                    if (fadeSeconds <= 0f)
                    {
                        if (resumedBinding != null) { resumedBinding.SetFadeFactor(1f); }
                        StopSlot(1 - _activeIndex);
                        _fading = false;
                    }
                    else
                    {
                        _incomingStartFade = resumedBinding != null ? resumedBinding.FadeFactor : 0f;
                        _outgoingStartFade = prevActiveBinding != null ? prevActiveBinding.FadeFactor : 0f;
                        _fadeDuration = fadeSeconds;
                        _fadeElapsed = 0f;
                        _fading = true;
                    }
                    return true;
                }

                return false;
            }

            private void StartTransition(AudioClip clip, string assetGuid, float fadeSeconds, float baseVolume,
                AsyncOperationHandle<AudioClip> handle, bool ownsHandle)
            {
                // 停止フェード中は空き側を使い、両方が鳴っていれば音量係数の大きい側を残す。
                int previousIndex = _stopping && OutgoingFadeFactor > ActiveFadeFactor
                    ? 1 - _activeIndex : _activeIndex;
                int nextIndex = 1 - previousIndex;
                StopSlot(nextIndex);

                AudioSource incoming = _sources[nextIndex];
                ExpeditionAudioChannelSource incomingBinding = _bindings[nextIndex];
                if (incoming == null || incomingBinding == null)
                {
                    if (ownsHandle && handle.IsValid()) { Addressables.Release(handle); }
                    return;
                }

                _stopping = false;
                _handles[nextIndex] = handle;
                _hasHandle[nextIndex] = ownsHandle;
                _assetGuids[nextIndex] = assetGuid;

                incoming.clip = clip;
                incomingBinding.SetAuthoredVolume(baseVolume);

                ExpeditionAudioChannelSource previousBinding = _bindings[previousIndex];
                _activeIndex = nextIndex;

                if (fadeSeconds <= 0f)
                {
                    incomingBinding.SetFadeFactor(1f);
                    incoming.Play();
                    StopSlot(previousIndex);
                    _fading = false;
                    return;
                }

                _incomingStartFade = 0f;
                _outgoingStartFade = previousBinding != null ? previousBinding.FadeFactor : 0f;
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
                _assetGuids[index] = null;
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

            private static async UniTask<AudioClip> AwaitHandleAsync(AsyncOperationHandle<AudioClip> handle,
                CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (handle.IsDone)
                {
                    if (handle.Status == AsyncOperationStatus.Succeeded) { return handle.Result; }
                    throw handle.OperationException ?? new InvalidOperationException("Failed to load Addressable AudioClip.");
                }

                UniTaskCompletionSource<AudioClip> completion = new UniTaskCompletionSource<AudioClip>();
                void OnCompleted(AsyncOperationHandle<AudioClip> completed)
                {
                    if (completed.Status == AsyncOperationStatus.Succeeded)
                    {
                        completion.TrySetResult(completed.Result);
                        return;
                    }
                    completion.TrySetException(completed.OperationException
                        ?? new InvalidOperationException("Failed to load Addressable AudioClip."));
                }

                handle.Completed += OnCompleted;
                CancellationTokenRegistration registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
                try
                {
                    return await completion.Task;
                }
                finally
                {
                    registration.Dispose();
                    if (handle.IsValid())
                    {
                        handle.Completed -= OnCompleted;
                    }
                }
            }
        }

        [SerializeField] private AudioMixerGroup musicMixerGroup;
        [SerializeField] private AudioMixerGroup ambienceMixerGroup;
        [SerializeField, Min(0f)] private float defaultFadeSeconds = 0.75f;

        private Deck _musicDeck;
        private Deck _ambienceDeck;
        private bool _initialized;
        private bool _destroyed;

        public AudioClip ActiveMusicClip => _musicDeck != null ? _musicDeck.ActiveClip : null;
        public AudioClip ActiveAmbienceClip => _ambienceDeck != null ? _ambienceDeck.ActiveClip : null;
        public bool IsMusicFading => _musicDeck != null && _musicDeck.IsFading;
        public bool IsAmbienceFading => _ambienceDeck != null && _ambienceDeck.IsFading;

        private void Awake() => EnsureInitialized();

        private void Update() => TickFade(Time.unscaledDeltaTime);

        private void OnDestroy()
        {
            _destroyed = true;
            _musicDeck?.Dispose();
            _ambienceDeck?.Dispose();
        }

        public void SetMixerGroups(AudioMixerGroup musicGroup, AudioMixerGroup ambienceGroup)
        {
            if (!EnsureInitialized()) { return; }
            musicMixerGroup = musicGroup;
            ambienceMixerGroup = ambienceGroup;
            _musicDeck.SetMixerGroup(musicGroup);
            _ambienceDeck.SetMixerGroup(ambienceGroup);
        }

        public void PlayMusic(AudioClip clip, float fadeSeconds = -1f, float baseVolume = 1f)
        {
            if (!EnsureInitialized()) { return; }
            _musicDeck.PlayClip(clip, ResolveFade(fadeSeconds), baseVolume);
        }

        public void PlayAmbience(AudioClip clip, float fadeSeconds = -1f, float baseVolume = 1f)
        {
            if (!EnsureInitialized()) { return; }
            _ambienceDeck.PlayClip(clip, ResolveFade(fadeSeconds), baseVolume);
        }

        public UniTask<bool> PlayMusicAddressableAsync(AssetReferenceT<AudioClip> clipRef, float fadeSeconds = -1f,
            float baseVolume = 1f, CancellationToken cancellationToken = default)
        {
            if (!EnsureInitialized()) { return UniTask.FromResult(false); }
            return PlayAddressableLinkedAsync(_musicDeck, clipRef, ResolveFade(fadeSeconds), baseVolume, cancellationToken);
        }

        public UniTask<bool> PlayAmbienceAddressableAsync(AssetReferenceT<AudioClip> clipRef, float fadeSeconds = -1f,
            float baseVolume = 1f, CancellationToken cancellationToken = default)
        {
            if (!EnsureInitialized()) { return UniTask.FromResult(false); }
            return PlayAddressableLinkedAsync(_ambienceDeck, clipRef, ResolveFade(fadeSeconds), baseVolume, cancellationToken);
        }

        public void StopMusic(float fadeSeconds = -1f)
        {
            if (!EnsureInitialized()) { return; }
            _musicDeck.Stop(ResolveFade(fadeSeconds));
        }

        public void StopAmbience(float fadeSeconds = -1f)
        {
            if (!EnsureInitialized()) { return; }
            _ambienceDeck.Stop(ResolveFade(fadeSeconds));
        }

        internal void TickFade(float deltaTime)
        {
            if (!_initialized || _destroyed) { return; }
            _musicDeck.Tick(deltaTime);
            _ambienceDeck.Tick(deltaTime);
        }

#if UNITY_INCLUDE_TESTS
        internal float MusicActiveFadeForTest => _musicDeck != null ? _musicDeck.ActiveFadeFactor : 0f;
        internal float MusicOutgoingFadeForTest => _musicDeck != null ? _musicDeck.OutgoingFadeFactor : 0f;
#endif

        private async UniTask<bool> PlayAddressableLinkedAsync(Deck deck, AssetReferenceT<AudioClip> clipRef,
            float fadeSeconds, float baseVolume, CancellationToken externalToken)
        {
            if (!externalToken.CanBeCanceled)
            {
                return await deck.PlayAddressableAsync(clipRef, fadeSeconds, baseVolume, destroyCancellationToken);
            }
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(externalToken, destroyCancellationToken);
            return await deck.PlayAddressableAsync(clipRef, fadeSeconds, baseVolume, linked.Token);
        }

        private bool EnsureInitialized()
        {
            if (_destroyed) { return false; }
            if (_initialized) { return true; }
            _musicDeck = new Deck(transform, ExpeditionAudioChannel.Music, musicMixerGroup, this);
            _ambienceDeck = new Deck(transform, ExpeditionAudioChannel.Ambience, ambienceMixerGroup, this);
            _initialized = true;
            return true;
        }

        private float ResolveFade(float fadeSeconds) => fadeSeconds < 0f ? defaultFadeSeconds : fadeSeconds;
    }
}
