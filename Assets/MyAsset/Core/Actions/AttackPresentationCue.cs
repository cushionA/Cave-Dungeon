using UnityEngine;

namespace Game.Core
{
    public readonly struct AttackPresentationCue
    {
        public GameObject Effect { get; }
        public AudioClip Sound { get; }
        public string EffectPrefabGuid { get; }
        public bool IsConfigured => Effect != null || Sound != null || !string.IsNullOrEmpty(EffectPrefabGuid);

        public AttackPresentationCue(GameObject effect, AudioClip sound, string effectPrefabGuid = null)
        {
            Effect = effect;
            Sound = sound;
            EffectPrefabGuid = effectPrefabGuid;
        }
    }
}
