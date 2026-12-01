using UnityEngine;

namespace Game.Core
{
    public readonly struct AttackPresentationCue
    {
        public GameObject Effect { get; }
        public AudioClip Sound { get; }
        public bool IsConfigured => Effect != null || Sound != null;

        public AttackPresentationCue(GameObject effect, AudioClip sound)
        {
            Effect = effect;
            Sound = sound;
        }
    }
}
