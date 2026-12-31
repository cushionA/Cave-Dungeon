using System.Collections.Generic;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class ExpeditionAudioPlayerTests
    {
        private readonly List<Object> _created = new List<Object>();
        private float _savedMusicVolume;
        private float _savedAmbienceVolume;

        [SetUp]
        public void SetUp()
        {
            _savedMusicVolume = ExpeditionDeviceSettings.MusicVolume;
            _savedAmbienceVolume = ExpeditionDeviceSettings.AmbienceVolume;
            ExpeditionDeviceSettings.MusicVolume = 1f;
            ExpeditionDeviceSettings.AmbienceVolume = 1f;
        }

        [TearDown]
        public void TearDown()
        {
            ExpeditionDeviceSettings.MusicVolume = _savedMusicVolume;
            ExpeditionDeviceSettings.AmbienceVolume = _savedAmbienceVolume;
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }
            _created.Clear();
        }

        private AudioClip CreateDummyClip(string name)
        {
            AudioClip clip = AudioClip.Create(name, 4410, 1, 44100, false);
            _created.Add(clip);
            return clip;
        }

        [Test]
        public void Crossfade_TransitionsFadeFactorsAndStopsPreviousDeck()
        {
            GameObject host = new GameObject("AudioPlayerHost");
            _created.Add(host);
            ExpeditionMusicAmbiencePlayer3D player = host.AddComponent<ExpeditionMusicAmbiencePlayer3D>();
            AudioClip first = CreateDummyClip("FieldBgm");
            AudioClip second = CreateDummyClip("BossBgm");

            player.PlayMusic(first, fadeSeconds: 0f);
            Assert.AreSame(first, player.ActiveMusicClip);
            Assert.IsFalse(player.IsMusicFading);
            Assert.AreEqual(1f, player.MusicActiveFadeForTest, 0.001f);

            player.PlayMusic(second, fadeSeconds: 1f);
            Assert.AreSame(second, player.ActiveMusicClip);
            Assert.IsTrue(player.IsMusicFading);
            Assert.AreEqual(0f, player.MusicActiveFadeForTest, 0.001f);

            player.TickFade(0.5f);
            Assert.IsTrue(player.IsMusicFading);
            Assert.AreEqual(0.5f, player.MusicActiveFadeForTest, 0.001f);
            Assert.AreEqual(0.5f, player.MusicOutgoingFadeForTest, 0.001f);

            player.TickFade(0.5f);
            Assert.IsFalse(player.IsMusicFading);
            Assert.AreEqual(1f, player.MusicActiveFadeForTest, 0.001f);
            Assert.AreEqual(0f, player.MusicOutgoingFadeForTest, 0.001f);
        }

        [Test]
        public void ChannelSource_MultipliesAuthoredFadeAndDeviceSettingVolumes()
        {
            GameObject host = new GameObject("ChannelHost");
            _created.Add(host);
            AudioSource source = host.AddComponent<AudioSource>();
            source.volume = 0.8f;

            ExpeditionAudioChannelSource binding = ExpeditionAudioChannelSource.Bind(source, ExpeditionAudioChannel.Music);
            ExpeditionDeviceSettings.MusicVolume = 0.5f;
            binding.SetFadeFactor(0.5f);

            Assert.AreEqual(0.2f, source.volume, 0.001f);
        }

        [Test]
        public void StopMusic_ImmediatelyClearsClipWhenFadeIsZero()
        {
            GameObject host = new GameObject("StopHost");
            _created.Add(host);
            ExpeditionMusicAmbiencePlayer3D player = host.AddComponent<ExpeditionMusicAmbiencePlayer3D>();
            AudioClip clip = CreateDummyClip("CaveTheme");

            player.PlayMusic(clip, fadeSeconds: 0f);
            Assert.AreSame(clip, player.ActiveMusicClip);

            player.StopMusic(fadeSeconds: 0f);
            Assert.IsNull(player.ActiveMusicClip);
            Assert.IsFalse(player.IsMusicFading);
        }
    }
}
