using UnityEngine;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    internal sealed class ExpeditionMenuAudio : MonoBehaviour
    {
        private AudioSource _output;
        private MenuCue _pending;

        internal void Request(MenuCue cue)
        {
            if (cue > _pending) { _pending = cue; }
            enabled = true;
        }

        private void LateUpdate()
        {
            AudioClip clip = ExpeditionAudioRouting.Clip(_pending);
            enabled = false;
            if (clip == null) { return; }
            if (_output == null)
            {
                GameObject host = new GameObject("Menu SE");
                host.transform.SetParent(transform, false);
                _output = host.AddComponent<AudioSource>();
                _output.playOnAwake = false;
                _output.ignoreListenerPause = true;
                ExpeditionAudioChannelSource.Bind(_output, ExpeditionAudioChannel.SoundEffects);
            }
            _output.PlayOneShot(clip);
        }

        private void OnDisable() => _pending = MenuCue.None;
    }
}
