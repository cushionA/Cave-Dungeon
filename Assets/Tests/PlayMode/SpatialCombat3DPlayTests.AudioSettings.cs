using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [Test]
        public void SoundEffectsVolume_UpdatesPlayingAttacksAndWarningsAndTheNextVoice()
        {
            float original = ExpeditionDeviceSettings.SoundEffectsVolume;
            using AttackWarningPresentation warning = new();
            try
            {
                ExpeditionDeviceSettings.SoundEffectsVolume = 0.6f;
                AudioClip clip = AudioClip.Create("Settings test attack", 8000, 1, 8000, false);
                _assets.Add(clip);
                AttackPresentationCue cue = new(null, clip);
                AttackPresentation3D.Play(_room, Vector3.zero, Quaternion.identity, cue);
                warning.PlayDangerousMelee(null);
                AudioSource voice = FindCueSources(clip)[0];
                AudioSource alert = FindMeleeWarningAudio();
                Assert.AreEqual("SE", voice.outputAudioMixerGroup.name);
                Assert.AreSame(voice.outputAudioMixerGroup, alert.outputAudioMixerGroup);
                AudioClip warningClip = alert.clip;
                Assert.That(voice.volume, Is.EqualTo(0.6f).Within(0.001f));
                Assert.That(alert.volume, Is.EqualTo(0.6f).Within(0.001f));

                ExpeditionDeviceSettings.SoundEffectsVolume = 0f;
                Assert.AreEqual(0f, voice.volume);
                Assert.AreEqual(0f, alert.volume);
                Assert.AreSame(clip, voice.clip);
                Assert.AreSame(warningClip, alert.clip);
                AttackPresentation3D.Play(_room, Vector3.right, Quaternion.identity, cue);
                var voices = FindCueSources(clip);
                Assert.AreEqual(2, voices.Count);
                foreach (AudioSource source in voices) { Assert.AreEqual(0f, source.volume); }
                ExpeditionDeviceSettings.SoundEffectsVolume = 0.35f;
                foreach (AudioSource source in voices) { Assert.That(source.volume, Is.EqualTo(0.35f).Within(0.001f)); }
                Assert.That(alert.volume, Is.EqualTo(0.35f).Within(0.001f));
            }
            finally { ExpeditionDeviceSettings.SoundEffectsVolume = original; }
        }

        [Test]
        public void MusicAndAmbienceVolumes_PreserveAuthoredGainAcrossRepeatedChangesAndReenable()
        {
            float originalMusic = ExpeditionDeviceSettings.MusicVolume;
            float originalAmbience = ExpeditionDeviceSettings.AmbienceVolume;
            try
            {
                ExpeditionDeviceSettings.MusicVolume = 0.5f;
                ExpeditionDeviceSettings.AmbienceVolume = 0.25f;
                AudioSource music = CreateRoutedSource(ExpeditionAudioChannel.Music, 0.4f);
                AudioSource ambience = CreateRoutedSource(ExpeditionAudioChannel.Ambience, 0.8f);
                Assert.That(music.volume, Is.EqualTo(0.2f).Within(0.001f));
                Assert.That(ambience.volume, Is.EqualTo(0.2f).Within(0.001f));
                ambience.gameObject.SetActive(false);
                ExpeditionDeviceSettings.MusicVolume = 0f;
                ExpeditionDeviceSettings.AmbienceVolume = 0.75f;
                ambience.gameObject.SetActive(true);
                Assert.AreEqual(0f, music.volume);
                Assert.That(ambience.volume, Is.EqualTo(0.6f).Within(0.001f));
                ExpeditionDeviceSettings.MusicVolume = 1f;
                Assert.That(music.volume, Is.EqualTo(0.4f).Within(0.001f));
                Assert.That(ambience.volume, Is.EqualTo(0.6f).Within(0.001f));
            }
            finally
            {
                ExpeditionDeviceSettings.MusicVolume = originalMusic;
                ExpeditionDeviceSettings.AmbienceVolume = originalAmbience;
            }
        }

        private AudioSource CreateRoutedSource(ExpeditionAudioChannel channel, float authoredVolume)
        {
            GameObject emitter = new GameObject(channel.ToString());
            SceneManager.MoveGameObjectToScene(emitter, _room);
            AudioSource source = emitter.AddComponent<AudioSource>();
            source.volume = authoredVolume;
            ExpeditionAudioChannelSource.Bind(source, channel);
            return source;
        }
    }
}
