using Game.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class ExpeditionDeviceSettingsTests
    {
        private const string k_Key = "CaveDungeon.DeviceSettings.v1";
        private bool _hadValue;
        private string _originalValue;

        [SetUp]
        public void SetUp()
        {
            ExpeditionDeviceSettings.SavePending();
            _hadValue = PlayerPrefs.HasKey(k_Key);
            _originalValue = PlayerPrefs.GetString(k_Key);
            PlayerPrefs.DeleteKey(k_Key);
            ExpeditionDeviceSettings.Reload();
        }

        [TearDown]
        public void TearDown()
        {
            if (_hadValue) { PlayerPrefs.SetString(k_Key, _originalValue); }
            else { PlayerPrefs.DeleteKey(k_Key); }
            PlayerPrefs.Save();
            ExpeditionDeviceSettings.Reload();
        }

        [Test]
        public void LongExpeditionMinimap_OldPreferencesStartHiddenAndOptInSurvivesReload()
        {
            PlayerPrefs.SetString(k_Key, "{\"frameRate\":30}");
            ExpeditionDeviceSettings.Reload();
            Assert.IsFalse(ExpeditionDeviceSettings.LongExpeditionMinimap);
            ExpeditionDeviceSettings.LongExpeditionMinimap = true;
            ExpeditionDeviceSettings.SavePending();
            ExpeditionDeviceSettings.Reload();
            Assert.IsTrue(ExpeditionDeviceSettings.LongExpeditionMinimap);
            Assert.AreEqual(30, ExpeditionDeviceSettings.FrameRate);
        }

        [Test]
        public void Sliders_NotifyImmediatelyAndCommitOnlyTheirLastValues()
        {
            int audioChanges = 0;
            int displayChanges = 0;
            void OnAudio() { audioChanges++; }
            void OnDisplay() { displayChanges++; }
            ExpeditionDeviceSettings.AudioChanged += OnAudio;
            ExpeditionDeviceSettings.DisplayChanged += OnDisplay;
            try
            {
                Assert.AreEqual((1f, 1f, 1f), Audio());
                ExpeditionDeviceSettings.SoundEffectsVolume = 0.7f;
                ExpeditionDeviceSettings.SoundEffectsVolume = 0.2f;
                ExpeditionDeviceSettings.MusicVolume = 0.5f;
                ExpeditionDeviceSettings.MusicVolume = 0.5f;
                ExpeditionDeviceSettings.AmbienceVolume = 0f;
                Assert.AreEqual((0.2f, 0.5f, 0f), Audio());
                Assert.AreEqual((4, 0), (audioChanges, displayChanges));
                Assert.IsFalse(PlayerPrefs.HasKey(k_Key));

                ExpeditionDeviceSettings.SavePending();
                string committed = PlayerPrefs.GetString(k_Key);
                Assert.IsNotEmpty(committed);
                ExpeditionDeviceSettings.MusicVolume = 0.75f;
                Assert.AreEqual(committed, PlayerPrefs.GetString(k_Key));
                ExpeditionDeviceSettings.Reload();
                Assert.AreEqual((0.2f, 0.5f, 0f), Audio());
                Assert.AreEqual((6, 0), (audioChanges, displayChanges));
            }
            finally
            {
                ExpeditionDeviceSettings.AudioChanged -= OnAudio;
                ExpeditionDeviceSettings.DisplayChanged -= OnDisplay;
            }
        }

        [Test]
        public void Display_DistinguishesAuthoredValuesFromAnExplicitOffAndRestoresThem()
        {
            Assert.AreEqual(0, ExpeditionDeviceSettings.FrameRate);
            Assert.IsFalse(ExpeditionDeviceSettings.HasBloom);
            Assert.IsFalse(ExpeditionDeviceSettings.HasVignette);
            int changes = 0;
            void Changed() { changes++; }
            ExpeditionDeviceSettings.DisplayChanged += Changed;
            try
            {
                ExpeditionDeviceSettings.Bloom = false;
                ExpeditionDeviceSettings.Bloom = false;
                ExpeditionDeviceSettings.Vignette = true;
                ExpeditionDeviceSettings.FrameRate = 60;
                Assert.AreEqual(3, changes);
                Assert.IsFalse(PlayerPrefs.HasKey(k_Key));
                ExpeditionDeviceSettings.SavePending();
                ExpeditionDeviceSettings.FrameRate = 120;
                ExpeditionDeviceSettings.Reload();
                Assert.AreEqual(60, ExpeditionDeviceSettings.FrameRate);
                Assert.IsTrue(ExpeditionDeviceSettings.HasBloom);
                Assert.IsFalse(ExpeditionDeviceSettings.Bloom);
                Assert.IsTrue(ExpeditionDeviceSettings.HasVignette);
                Assert.IsTrue(ExpeditionDeviceSettings.Vignette);
                Assert.AreEqual((1f, 1f, 1f), Audio());
            }
            finally { ExpeditionDeviceSettings.DisplayChanged -= Changed; }
        }

        [Test]
        public void ResetPostEffects_HandsBothEffectsBackToTheSceneInOneNotification()
        {
            ExpeditionDeviceSettings.ResetPostEffects();
            Assert.IsFalse(PlayerPrefs.HasKey(k_Key));
            ExpeditionDeviceSettings.FrameRate = -2;
            ExpeditionDeviceSettings.SoundEffectsVolume = 0.75f;
            ExpeditionDeviceSettings.MusicVolume = 0.25f;
            ExpeditionDeviceSettings.AmbienceVolume = 0.5f;
            ExpeditionDeviceSettings.Bloom = true;
            ExpeditionDeviceSettings.Vignette = false;
            ExpeditionDeviceSettings.SavePending();
            string before = PlayerPrefs.GetString(k_Key);

            int audioChanges = 0;
            int displayChanges = 0;
            void OnAudio() { audioChanges++; }
            void OnDisplay()
            {
                displayChanges++;
                Assert.IsFalse(ExpeditionDeviceSettings.HasBloom);
                Assert.IsFalse(ExpeditionDeviceSettings.Bloom);
                Assert.IsFalse(ExpeditionDeviceSettings.HasVignette);
                Assert.IsFalse(ExpeditionDeviceSettings.Vignette);
            }

            string bindingsKey = ExpeditionKeyBindings.k_Preference;
            bool hadBindings = PlayerPrefs.HasKey(bindingsKey);
            string savedBindings = PlayerPrefs.GetString(bindingsKey);
            PlayerPrefs.SetString(bindingsKey, "preserve-bindings");
            ExpeditionDeviceSettings.AudioChanged += OnAudio;
            ExpeditionDeviceSettings.DisplayChanged += OnDisplay;
            try
            {
                ExpeditionDeviceSettings.ResetPostEffects();
                ExpeditionDeviceSettings.ResetPostEffects();
                Assert.AreEqual((0, 1), (audioChanges, displayChanges));
                Assert.AreEqual(before, PlayerPrefs.GetString(k_Key));
                ExpeditionDeviceSettings.SavePending();
                ExpeditionDeviceSettings.Reload();
                Assert.AreEqual((0, 1), (audioChanges, displayChanges));
                Assert.AreEqual(-2, ExpeditionDeviceSettings.FrameRate);
                Assert.AreEqual((0.75f, 0.25f, 0.5f), Audio());
                Assert.AreEqual("preserve-bindings", PlayerPrefs.GetString(bindingsKey));
            }
            finally
            {
                ExpeditionDeviceSettings.AudioChanged -= OnAudio;
                ExpeditionDeviceSettings.DisplayChanged -= OnDisplay;
                if (hadBindings) { PlayerPrefs.SetString(bindingsKey, savedBindings); }
                else { PlayerPrefs.DeleteKey(bindingsKey); }
            }
        }

        [TestCase(-2)]
        [TestCase(-1)]
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void FrameRate_RoundTripsEachOverrideAndCanReturnToTheProjectDefault(int selected)
        {
            ExpeditionDeviceSettings.FrameRate = selected;
            ExpeditionDeviceSettings.SavePending();
            ExpeditionDeviceSettings.FrameRate = 0;
            ExpeditionDeviceSettings.Reload();
            Assert.AreEqual(selected, ExpeditionDeviceSettings.FrameRate);
            ExpeditionDeviceSettings.FrameRate = 0;
            ExpeditionDeviceSettings.SavePending();
            ExpeditionDeviceSettings.Reload();
            Assert.AreEqual(0, ExpeditionDeviceSettings.FrameRate);
        }

        [Test]
        public void Reload_PartialAndBrokenPreferencesFallBackWithoutWritingOverTheOriginal()
        {
            PlayerPrefs.SetString(k_Key, "{\"musicVolume\":0.3,\"frameRate\":77}");
            ExpeditionDeviceSettings.Reload();
            Assert.AreEqual((1f, 0.3f, 1f), Audio());
            Assert.AreEqual(0, ExpeditionDeviceSettings.FrameRate);
            Assert.IsFalse(ExpeditionDeviceSettings.HasBloom);
            PlayerPrefs.SetString(k_Key, "{");
            ExpeditionDeviceSettings.Reload();
            Assert.AreEqual((1f, 1f, 1f), Audio());
            ExpeditionDeviceSettings.SavePending();
            Assert.AreEqual("{", PlayerPrefs.GetString(k_Key));
        }

        private static (float, float, float) Audio() =>
            (ExpeditionDeviceSettings.SoundEffectsVolume, ExpeditionDeviceSettings.MusicVolume, ExpeditionDeviceSettings.AmbienceVolume);
    }
}
