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

        [TestCase(ExpeditionAudioChannel.Music, "BGM")]
        [TestCase(ExpeditionAudioChannel.Ambience, "Ambience")]
        [TestCase(ExpeditionAudioChannel.SoundEffects, "SE")]
        public void Bind_RoutesToExpeditionMixer(ExpeditionAudioChannel channel, string group)
        {
            GameObject host = new GameObject("MixerRoute");
            _created.Add(host);
            AudioSource source = host.AddComponent<AudioSource>();
            ExpeditionAudioChannelSource.Bind(source, channel);
            Assert.IsNotNull(source.outputAudioMixerGroup);
            Assert.AreEqual(group, source.outputAudioMixerGroup.name);
            Assert.AreEqual("Expedition", source.outputAudioMixerGroup.audioMixer.name);
        }

        [Test]
        public void Mixer_UsesPreloadedRoutingAndRestoresDefaultsOnBothDecks()
        {
            ExpeditionAudioRouting routing = UnityEditor.AssetDatabase.LoadAssetAtPath<ExpeditionAudioRouting>(
                "Assets/MyAsset/Data/Audio/ExpeditionAudioRouting.asset");
            Assert.IsNotNull(routing);
            CollectionAssert.Contains(UnityEditor.PlayerSettings.GetPreloadedAssets(), routing);
            GameObject host = new GameObject("MixerDecks");
            _created.Add(host);
            ExpeditionMusicAmbiencePlayer3D player = host.AddComponent<ExpeditionMusicAmbiencePlayer3D>();
            UnityEngine.Audio.AudioMixerGroup se = ExpeditionAudioRouting.Resolve(ExpeditionAudioChannel.SoundEffects);
            Assert.IsNotNull(se);
            Assert.AreEqual(4, se.audioMixer.FindMatchingGroups("Master").Length);
            player.SetMixerGroups(se, se);
            AudioSource[] sources = host.GetComponentsInChildren<AudioSource>(true);
            Assert.AreEqual(4, sources.Length);
            foreach (AudioSource source in sources) { Assert.AreSame(se, source.outputAudioMixerGroup); }
            player.SetMixerGroups(null, null);
            foreach (AudioSource source in sources)
            {
                ExpeditionAudioChannel channel = source.GetComponent<ExpeditionAudioChannelSource>().Channel;
                Assert.AreEqual(channel == ExpeditionAudioChannel.Music ? "BGM" : "Ambience",
                    source.outputAudioMixerGroup.name);
            }
        }

        [Test]
        public void PlayMusic_DuringStopFade_KeepsFadingTrackWhenStartingAnother()
        {
            GameObject host = new GameObject("StopThenReplace");
            _created.Add(host);
            var player = host.AddComponent<ExpeditionMusicAmbiencePlayer3D>();
            AudioClip second = CreateDummyClip("Second");
            player.PlayMusic(CreateDummyClip("First"), 0f);
            player.StopMusic(1f);
            player.TickFade(0.25f);
            player.PlayMusic(second, 1f);
            Assert.AreEqual(0.75f, player.MusicOutgoingFadeForTest, 0.001f);
            player.TickFade(0.5f);
            Assert.AreEqual(0.375f, player.MusicOutgoingFadeForTest, 0.001f);
            Assert.AreEqual(0.5f, player.MusicActiveFadeForTest, 0.001f);
            player.TickFade(0.5f);
            Assert.AreSame(second, player.ActiveMusicClip);
            Assert.IsFalse(player.IsMusicFading);
        }

        [Test]
        public void StopMusic_DuringCrossfade_FadesBothClipsFromTheirCurrentLevels()
        {
            GameObject host = new GameObject("CrossfadeStop");
            _created.Add(host);
            var player = host.AddComponent<ExpeditionMusicAmbiencePlayer3D>();
            player.PlayMusic(CreateDummyClip("First"), 0f);
            player.PlayMusic(CreateDummyClip("Second"), 1f);
            player.TickFade(0.25f);
            player.StopMusic(1f);
            Assert.AreEqual(0.25f, player.MusicActiveFadeForTest, 0.001f);
            Assert.AreEqual(0.75f, player.MusicOutgoingFadeForTest, 0.001f);
            player.TickFade(0.5f);
            Assert.AreEqual(0.125f, player.MusicActiveFadeForTest, 0.001f);
            Assert.AreEqual(0.375f, player.MusicOutgoingFadeForTest, 0.001f);
            player.TickFade(0.5f);
            Assert.IsFalse(player.IsMusicFading);
            foreach (AudioSource source in host.GetComponentsInChildren<AudioSource>(true))
            {
                Assert.IsNull(source.clip);
            }
        }

        [Test]
        public void StopMusic_DuringCrossfade_CanResumeIncomingClip()
        {
            GameObject host = new GameObject("CrossfadeResume");
            _created.Add(host);
            var player = host.AddComponent<ExpeditionMusicAmbiencePlayer3D>();
            AudioClip second = CreateDummyClip("Second");
            player.PlayMusic(CreateDummyClip("First"), 0f);
            player.PlayMusic(second, 1f);
            player.TickFade(0.5f);
            player.StopMusic(1f);
            player.TickFade(0.5f);
            player.PlayMusic(second, 1f);
            player.TickFade(0.5f);
            Assert.AreEqual(0.625f, player.MusicActiveFadeForTest, 0.001f);
            player.TickFade(0.5f);
            Assert.AreSame(second, player.ActiveMusicClip);
            Assert.IsFalse(player.IsMusicFading);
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
        public void InterruptingFadeIn_DoesNotSpikeOutgoingVolumeAndSmoothlyResumesSameClip()
        {
            GameObject host = new GameObject("InterruptHost");
            _created.Add(host);
            ExpeditionMusicAmbiencePlayer3D player = host.AddComponent<ExpeditionMusicAmbiencePlayer3D>();
            AudioClip first = CreateDummyClip("FirstTheme");
            AudioClip second = CreateDummyClip("SecondTheme");

            // 途中までフェードイン（0.2）させた直後に停止フェードを指示しても音量が跳ね上がらない。
            player.PlayMusic(first, fadeSeconds: 1f);
            player.TickFade(0.2f);
            Assert.AreEqual(0.2f, player.MusicActiveFadeForTest, 0.001f);

            player.StopMusic(fadeSeconds: 1f);
            Assert.IsTrue(player.IsMusicFading);
            player.TickFade(0.5f);
            Assert.AreEqual(0.1f, player.MusicOutgoingFadeForTest, 0.001f);

            // フェードアウト中の同一曲を再指定すると、0.1 から 1.0 へ滑らかに復帰する。
            player.PlayMusic(first, fadeSeconds: 1f);
            Assert.AreSame(first, player.ActiveMusicClip);
            player.TickFade(0.5f);
            Assert.AreEqual(0.55f, player.MusicActiveFadeForTest, 0.001f);

            // 同一曲を fade=0 で再指定すると即座にフェードを確定する。
            player.PlayMusic(first, fadeSeconds: 0f);
            Assert.IsFalse(player.IsMusicFading);
            Assert.AreEqual(1f, player.MusicActiveFadeForTest, 0.001f);

            // 別曲へフェード中に即時切替しても問題ない。
            player.PlayMusic(second, fadeSeconds: 1f);
            player.TickFade(0.25f);
            player.PlayMusic(second, fadeSeconds: 0f);
            Assert.IsFalse(player.IsMusicFading);
            Assert.AreEqual(1f, player.MusicActiveFadeForTest, 0.001f);
        }

        [Test]
        public void StopMusic_WhenAlreadySilent_DoesNotStartEmptyFade()
        {
            GameObject host = new GameObject("SilentStopHost");
            _created.Add(host);
            ExpeditionMusicAmbiencePlayer3D player = host.AddComponent<ExpeditionMusicAmbiencePlayer3D>();

            player.StopMusic(fadeSeconds: 1f);
            Assert.IsFalse(player.IsMusicFading);
            Assert.IsNull(player.ActiveMusicClip);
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
