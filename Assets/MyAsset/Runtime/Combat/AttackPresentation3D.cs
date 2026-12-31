using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal sealed partial class AttackPresentation3D : MonoBehaviour
    {
        private sealed class Voice
        {
            public AudioSource source;
            public Effect effect;
            public double endTime;
        }

        private sealed class Effect
        {
            public GameObject root;
            public bool activeOnStart;
            public Stack<Effect> idle;
            public PooledCombatVisual3D state;
            public Voice voice;
            public float endTime;
            public bool playedParticles;
            public bool stoppedLoops;
        }

        private const int k_MaxVoices = 32;
        private const float k_DefaultEffectLifetime = 1.25f;
        [AutoStaticsCleanup]
        private static readonly Dictionary<SceneHandle, AttackPresentation3D> s_Pools = new();
        private readonly List<Voice> _playing = new(k_MaxVoices);
        private readonly Stack<Voice> _available = new(k_MaxVoices);
        private readonly Dictionary<GameObject, Stack<Effect>> _idleEffects = new();
        private readonly List<Effect> _playingEffects = new();
        private Transform _inactiveParent;
        private SceneHandle _sceneHandle;

        private PauseClock _hitStop;
        private float _remainingStop;
        private int _stopFrame;

        internal static bool IsHitStopped(Scene scene)
            => s_Pools.TryGetValue(scene.handle, out AttackPresentation3D pool) && pool._hitStop.IsPaused;

        internal static void Play(Scene scene, Vector3 position, Quaternion rotation, in AttackPresentationCue cue,
            float hitStop = 0f)
        {
            if (!scene.isLoaded) { return; }
            GameObject effect = GameManager.ResolveCombatPrefab3D(cue.EffectPrefabGuid, cue.Effect);
            if (cue.Sound == null && effect == null && hitStop <= 0f) { return; }

            SceneHandle sceneHandle = scene.handle;
            if (!s_Pools.TryGetValue(sceneHandle, out AttackPresentation3D pool))
            {
                GameObject root = CreateSceneRoot(scene, "[Attack Presentation 3D]");
                if (root == null) { return; }
                pool = root.AddComponent<AttackPresentation3D>();
                pool._sceneHandle = sceneHandle;
                s_Pools.Add(sceneHandle, pool);
            }
            Voice voice = cue.Sound != null ? pool.PlayVoice(position, rotation, cue.Sound) : null;
            if (effect != null) { pool.PlayEffect(effect, position, rotation, voice); }
            pool.enabled = true;
            if (hitStop > 0f && pool.isActiveAndEnabled && pool._hitStop.TryPause(Time.timeScale))
            {
                pool._remainingStop = hitStop;
                pool._stopFrame = Time.frameCount;
                Time.timeScale = 0f;
            }
        }

        private static GameObject CreateSceneRoot(Scene scene, string name)
        {
            GameObject root = new GameObject(name);
            if (root.scene == scene) { return root; }
            try { SceneManager.MoveGameObjectToScene(root, scene); }
            catch (System.ArgumentException) { Destroy(root); return null; }
            return root;
        }

        private Voice PlayVoice(Vector3 position, Quaternion rotation, AudioClip sound)
        {
            Voice voice;
            if (_playing.Count == k_MaxVoices)
            {
                voice = _playing[0];
                ReleaseVoice(0);
            }
            else if (!_available.TryPop(out voice))
            {
                GameObject emitter = new GameObject("[Attack Presentation 3D]");
                emitter.transform.SetParent(transform, false);
                AudioSource source = emitter.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 1f;
                ExpeditionAudioChannelSource.Bind(source, ExpeditionAudioChannel.SoundEffects);
                voice = new Voice { source = source };
            }
            AudioSource output = voice.source;
            output.transform.SetPositionAndRotation(position, rotation);
            output.gameObject.SetActive(true);
            output.clip = sound;
            output.Play();
            voice.endTime = Time.unscaledTimeAsDouble + sound.length;
            _playing.Add(voice);
            return voice;
        }

        private void PlayEffect(GameObject prefab, Vector3 position, Quaternion rotation, Voice voice)
        {
            if (!_idleEffects.TryGetValue(prefab, out Stack<Effect> idle))
            {
                idle = PooledCombatVisual3D.SupportsPrefab(prefab, disablePhysics: false) ? new Stack<Effect>() : null;
                _idleEffects.Add(prefab, idle);
            }

            Effect effect = null;
            while (idle != null && idle.TryPop(out Effect candidate))
            {
                if (candidate.root == null) { continue; }
                effect = candidate;
                break;
            }

            Transform parent = voice == null ? transform : voice.source.transform;
            if (effect == null)
            {
                if (idle == null)
                {
                    effect = new Effect { root = Instantiate(prefab, position, rotation, parent) };
                }
                else
                {
                    GameObject clone = Instantiate(prefab, InactiveParent(), false);
                    clone.SetActive(false);
                    effect = new Effect
                    {
                        root = clone,
                        activeOnStart = prefab.activeSelf,
                        idle = idle,
                        state = new PooledCombatVisual3D(clone, oneShot: true),
                    };
                }
            }

            if (effect.state != null)
            {
                effect.root.transform.SetParent(parent, false);
                effect.root.transform.SetPositionAndRotation(position, rotation);
                effect.state.PrepareForReuse();
                effect.root.SetActive(effect.activeOnStart);
                effect.state.Play();
            }

            effect.endTime = Time.time + k_DefaultEffectLifetime;
            effect.playedParticles = false;
            effect.stoppedLoops = false;
            effect.voice = voice;
            if (voice != null) { voice.effect = effect; }
            _playingEffects.Add(effect);
        }

        private Transform InactiveParent()
        {
            if (_inactiveParent != null) { return _inactiveParent; }
            GameObject staging = new("[Attack Effect Staging]");
            staging.SetActive(false);
            staging.transform.SetParent(transform, false);
            _inactiveParent = staging.transform;
            return _inactiveParent;
        }

        private void ReleaseVoice(int index)
        {
            Voice voice = _playing[index];
            // 音が終わっても演出は元の位置で粒子の消滅まで再生する。
            if (voice.effect != null)
            {
                if (voice.effect.root != null) { voice.effect.root.transform.SetParent(transform, true); }
                voice.effect.voice = null;
                voice.effect = null;
            }
            voice.source.Stop();
            voice.source.clip = null;
            voice.source.gameObject.SetActive(false);
            _playing.RemoveAt(index);
        }

        private void EndHitStop()
        {
            if (_hitStop.IsPaused) { Time.timeScale = _hitStop.Resume(Time.timeScale); }
        }

        private void OnDisable() => EndHitStop();

        private void LateUpdate()
        {
            // 命中フレームの経過時間は停止前のもの。停止中も実時間で復帰させる。
            if (_hitStop.IsPaused && _stopFrame != Time.frameCount)
            {
                _remainingStop -= Time.unscaledDeltaTime;
                if (_remainingStop <= 0f || Time.timeScale != 0f) { EndHitStop(); }
            }
            double now = Time.unscaledTimeAsDouble;
            for (int i = _playing.Count - 1; i >= 0; i--)
            {
                Voice voice = _playing[i];
                if (now < voice.endTime || voice.source.isPlaying || AudioListener.pause) { continue; }
                ReleaseVoice(i);
                _available.Push(voice);
            }

            float effectTime = Time.time;
            for (int i = _playingEffects.Count - 1; i >= 0; i--)
            {
                Effect effect = _playingEffects[i];
                if (effect.root != null)
                {
                    bool durationElapsed = effectTime >= effect.endTime;
                    if (durationElapsed && !effect.stoppedLoops)
                    {
                        effect.state?.StopLoopingParticles();
                        effect.stoppedLoops = true;
                    }
                    bool particlesAlive = effect.state?.HasLiveParticles() ?? false;
                    effect.playedParticles |= particlesAlive;
                    if (particlesAlive || (!effect.playedParticles && !durationElapsed)) { continue; }
                }
                if (effect.voice != null) { effect.voice.effect = null; effect.voice = null; }
                if (effect.root != null)
                {
                    if (effect.idle == null || effect.idle.Count >= PooledCombatVisual3D.k_MaxIdlePerPrefab)
                    {
                        Destroy(effect.root);
                    }
                    else
                    {
                        effect.state.Clear();
                        effect.root.SetActive(false);
                        effect.root.transform.SetParent(transform, false);
                        effect.idle.Push(effect);
                    }
                }
                int last = _playingEffects.Count - 1;
                _playingEffects[i] = _playingEffects[last];
                _playingEffects.RemoveAt(last);
            }
            enabled = _hitStop.IsPaused || _playing.Count > 0 || _playingEffects.Count > 0;
        }

        internal static void ClearAll()
        {
            foreach (AttackPresentation3D pool in s_Pools.Values)
            {
                if (pool != null) { Destroy(pool.gameObject); }
            }
            s_Pools.Clear();
        }

        private void OnDestroy()
        {
            if (s_Pools.TryGetValue(_sceneHandle, out AttackPresentation3D pool) && ReferenceEquals(pool, this))
            {
                s_Pools.Remove(_sceneHandle);
            }
        }
    }
}
