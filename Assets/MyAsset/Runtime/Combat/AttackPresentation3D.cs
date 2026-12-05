using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal sealed class AttackPresentation3D : MonoBehaviour
    {
        private sealed class Voice
        {
            public AudioSource source;
            public GameObject effect;
            public double endTime;
        }

        private const float k_EffectLifetime = 1.25f;
        private static readonly Dictionary<Scene, AttackPresentation3D> s_Pools = new();
        private readonly List<Voice> _playing = new();
        private readonly Stack<Voice> _available = new();
        private Scene _scene;

        internal static void Play(Scene scene, Vector3 position, Quaternion rotation, in AttackPresentationCue cue)
        {
            if (!scene.isLoaded || !cue.IsConfigured) { return; }
            GameObject effect = GameManager.ResolveCombatPrefab3D(cue.EffectPrefabGuid, cue.Effect);
            if (cue.Sound == null && effect == null) { return; }

            if (!s_Pools.TryGetValue(scene, out AttackPresentation3D pool))
            {
                GameObject root = CreateSceneRoot(scene, "[Attack Presentation 3D]");
                if (root == null) { return; }
                pool = root.AddComponent<AttackPresentation3D>();
                pool._scene = scene;
                s_Pools.Add(scene, pool);
            }
            if (cue.Sound == null)
            {
                Destroy(Instantiate(effect, position, rotation, pool.transform), k_EffectLifetime);
                return;
            }
            pool.PlayVoice(position, rotation, cue.Sound, effect);
        }

        private static GameObject CreateSceneRoot(Scene scene, string name)
        {
            GameObject root = new GameObject(name);
            if (root.scene == scene) { return root; }
            try { SceneManager.MoveGameObjectToScene(root, scene); }
            catch (System.ArgumentException) { Destroy(root); return null; }
            return root;
        }

        private void PlayVoice(Vector3 position, Quaternion rotation, AudioClip sound, GameObject effect)
        {
            if (!_available.TryPop(out Voice voice))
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
            enabled = true;
            if (effect != null)
            {
                voice.effect = Instantiate(effect, position, rotation, output.transform);
                Destroy(voice.effect, k_EffectLifetime);
            }
        }

        private void LateUpdate()
        {
            double now = Time.unscaledTimeAsDouble;
            for (int i = _playing.Count - 1; i >= 0; i--)
            {
                Voice voice = _playing[i];
                if (now < voice.endTime || voice.source.isPlaying || AudioListener.pause) { continue; }
                // ゲーム停止中は音だけが先に終わる。表示中のPrefabは元の位置に残す。
                if (voice.effect != null) { voice.effect.transform.SetParent(transform, true); }
                voice.effect = null;
                voice.source.Stop();
                voice.source.clip = null;
                voice.source.gameObject.SetActive(false);
                _available.Push(voice);
                int last = _playing.Count - 1;
                _playing[i] = _playing[last];
                _playing.RemoveAt(last);
            }
            enabled = _playing.Count > 0;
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
            if (s_Pools.TryGetValue(_scene, out AttackPresentation3D pool) && ReferenceEquals(pool, this))
            {
                s_Pools.Remove(_scene);
            }
        }
    }
}
