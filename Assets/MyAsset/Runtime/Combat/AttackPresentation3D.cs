using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal static class AttackPresentation3D
    {
        private const float k_EffectLifetime = 1.25f;

        internal static void Play(Scene scene, Vector3 position, Quaternion rotation, in AttackPresentationCue cue)
        {
            if (!scene.isLoaded || !cue.IsConfigured) { return; }

            GameObject emission = new GameObject("[Attack Presentation 3D]");
            if (emission.scene != scene) { SceneManager.MoveGameObjectToScene(emission, scene); }
            emission.transform.SetPositionAndRotation(position, rotation);

            float lifetime = 0f;
            if (cue.Sound != null)
            {
                AudioSource source = emission.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 1f;
                source.clip = cue.Sound;
                source.Play();
                lifetime = cue.Sound.length;
            }
            if (cue.Effect == null)
            {
                Object.Destroy(emission, lifetime);
                return;
            }

            Object.Destroy(emission, Mathf.Max(lifetime, k_EffectLifetime));
            GameObject effect = Object.Instantiate(cue.Effect, position, rotation, emission.transform);
            if (lifetime > k_EffectLifetime) { Object.Destroy(effect, k_EffectLifetime); }
        }
    }
}
