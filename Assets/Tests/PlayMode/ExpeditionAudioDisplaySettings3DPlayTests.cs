#if UNITY_EDITOR
using System;
using System.Collections;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        [UnityTest]
        public IEnumerator TitleAudio_ThreeIndependentSlidersPersistIntoThePlayingExpedition()
        {
            using var preferences = new DeviceSettingsTestScope();
            yield return LoadTitle();
            VisualElement root = TitleRoot();
            var music = Find<AudioSource>(_title, "Title camera");
            Assert.That(music.clip, Is.Not.Null);
            Assert.That(music.clip.samples, Is.GreaterThan(0));
            Assert.That(music.loop && music.playOnAwake, Is.True);
            Assert.AreEqual("BGM", music.outputAudioMixerGroup.name);
            UnityEngine.Audio.AudioMixer mixer = music.outputAudioMixerGroup.audioMixer;
            float authoredMusicGain = music.volume;
            Assert.That(authoredMusicGain, Is.Positive);
            ConfigPanelTestInput.Submit(root.Q<Button>("title-config-open"));
            // The shipped width-matched panel maps a 1280×720 game window to 1920×1080 UI units.
            var overlay = root.Q("config-panel");
            var desktop = new Vector2(1920, 1080);
            overlay.style.width = desktop.x;
            overlay.style.height = desktop.y;
            ConfigPanelTestInput.Submit(root.Q<Button>("config-audio"));
            yield return null;
            VisualElement audio = root.Q("config-audio-page");
            SliderInt effectsSlider = audio.Q<SliderInt>("config-volume-se");
            SliderInt musicSlider = audio.Q<SliderInt>("config-volume-bgm");
            SliderInt ambienceSlider = audio.Q<SliderInt>("config-volume-ambience");
            SliderInt[] sliders = { effectsSlider, musicSlider, ambienceSlider };
            ScrollView scroll = audio.Q<ScrollView>("config-audio-scroll");
            yield return WaitFor(() => Vector2.Distance(overlay.worldBound.size, desktop) <= 1f
                && scroll.contentViewport.worldBound.height > 0f && ambienceSlider.worldBound.height > 0f,
                "The authored title's audio page must finish its desktop layout.");
            Rect viewport = scroll.contentViewport.worldBound;
            Rect visible = Rect.MinMaxRect(viewport.xMin - 1f, viewport.yMin - 1f, viewport.xMax + 1f, viewport.yMax + 1f);
            foreach (SliderInt slider in sliders)
            {
                Rect bounds = slider.worldBound;
                Assert.That(visible.Contains(bounds.min) && visible.Contains(bounds.max), Is.True,
                    $"{slider.name} bounds {bounds} must fit the initial scroll viewport {viewport}.");
            }

            Assert.That((effectsSlider.value, musicSlider.value, ambienceSlider.value), Is.EqualTo((100, 100, 100)));
            foreach (SliderInt slider in sliders)
            {
                Assert.That(slider.enabledInHierarchy, Is.True);
                Assert.That(slider.worldBound.width, Is.Positive);
                Assert.That((slider.lowValue, slider.highValue), Is.EqualTo((0, 100)));
                DeviceSettingsTestScope.CheckHelp(root, slider, audio.Q<Button>("config-audio-back"));
            }

            effectsSlider.Focus();
            using (NavigationMoveEvent left = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Left))
            {
                left.target = effectsSlider;
                effectsSlider.SendEvent(left);
            }
            Assert.That(effectsSlider.value, Is.EqualTo(95));
            Assert.That(audio.Q<Label>("config-volume-se-value").text, Does.Contain("95"));
            effectsSlider.value = 63;
            Assert.That(ExpeditionDeviceSettings.SoundEffectsVolume, Is.EqualTo(0.63f).Within(0.001f));
            Assert.That((musicSlider.value, ambienceSlider.value), Is.EqualTo((100, 100)));
            Assert.That(music.volume, Is.EqualTo(authoredMusicGain).Within(0.001f));
            musicSlider.value = 42;
            ambienceSlider.value = 27;
            Assert.That((effectsSlider.value, musicSlider.value, ambienceSlider.value), Is.EqualTo((63, 42, 27)));
            Assert.That(music.volume, Is.EqualTo(authoredMusicGain * 0.42f).Within(0.001f));

            ConfigPanelTestInput.Cancel(audio.Q<Button>("config-audio-back"));
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(root.Q<Button>("config-audio")));
            ConfigPanelTestInput.Submit(root.Q<Button>("config-close"));
            ExpeditionDeviceSettings.Reload();
            Submit(Slot(0));
            yield return WaitFor(WorldStarted, "Changing volume must leave the title's slot selection available.");
            yield return null;
            Scene world = SceneManager.GetActiveScene();
            var nature = Find<AudioSource>(world, "Main Camera");
            Assert.AreEqual("Ambience", nature.outputAudioMixerGroup.name);
            Assert.AreSame(mixer, nature.outputAudioMixerGroup.audioMixer);
            Assert.That(nature.clip, Is.Not.Null);
            Assert.That(nature.clip.samples, Is.GreaterThan(0));
            Assert.That(nature.loop && nature.playOnAwake, Is.True);
            float configuredNatureGain = nature.volume;
            var preparation = Find<ExpeditionLoadoutPanel3D>(world, "Expedition loadout and growth");
            yield return WaitFor(() => preparation.HasPreparationTemplates, "The expedition's menu templates should load.");
            preparation.Open();
            root = preparation.GetComponent<UIDocument>().rootVisualElement;
            ConfigPanelTestInput.Submit(root.Q<Button>("prep-tab-items"));
            ConfigPanelTestInput.Submit(root.Q<Button>("prep-tab-settings"));
            ConfigPanelTestInput.Submit(root.Q<Button>("config-audio"));
            effectsSlider = root.Q<SliderInt>("config-volume-se");
            musicSlider = root.Q<SliderInt>("config-volume-bgm");
            ambienceSlider = root.Q<SliderInt>("config-volume-ambience");
            Assert.That((effectsSlider.value, musicSlider.value, ambienceSlider.value), Is.EqualTo((63, 42, 27)));
            musicSlider.value = 0;
            Assert.That(nature.volume, Is.EqualTo(configuredNatureGain).Within(0.001f));
            ambienceSlider.value = 100;
            Assert.That(nature.volume, Is.Positive);
            Assert.That(configuredNatureGain, Is.EqualTo(nature.volume * 0.27f).Within(0.001f));
            ambienceSlider.value = 0;
            Assert.That(nature.volume, Is.Zero);
            Assert.That((effectsSlider.value, musicSlider.value, ambienceSlider.value), Is.EqualTo((63, 0, 0)));
            ConfigPanelTestInput.Submit(root.Q<Button>("config-audio-back"));
            ConfigPanelTestInput.Submit(root.Q<Button>("config-bindings"));
            Assert.That(root.Q<ScrollView>("config-binding-list").Q<Button>(), Is.Not.Null);
            ConfigPanelTestInput.Cancel(root.Q<Button>("config-back"));
            ConfigPanelTestInput.Cancel(root.Q<Button>("config-close"));
            Assert.That(root.Q("prep-page-items").Q("item-display-mode"), Is.Not.Null);
            var input = Find<PlayerInput>(world, "[PLACEHOLDER] Knight");
            Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
            ConfigPanelTestInput.Submit(root.Q<Button>("loadout-close"));
            Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
        }
    }

    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator ExpeditionDisplay_ChangesTheLiveCameraAndFramePacingAndRestoresTheItemsTab()
        {
            using var preferences = new DeviceSettingsTestScope();
            yield return LoadMock(makeActive: true);
            var effects = Find<ExpeditionCameraEffects3D>("Main Camera");
            var preparation = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            var root = preparation.GetComponent<UIDocument>().rootVisualElement;
            float sceneBloom = effects.BloomIntensity;
            float sceneVignette = effects.VignetteIntensity;
            int initialTarget = Application.targetFrameRate;
            int initialVSync = QualitySettings.vSyncCount;
            preparation.Open();
            Submit(root, "prep-tab-items");
            Submit(root, "prep-tab-settings");
            Submit(root, "config-display");
            yield return null;
            var display = root.Q("config-display-page");
            var back = display.Q<Button>("config-display-back");
            Toggle bloom = display.Q<Toggle>("config-bloom");
            Toggle vignette = display.Q<Toggle>("config-vignette");
            Toggle minimap = display.Q<Toggle>("config-long-minimap");
            DeviceSettingsTestScope.CheckHelp(root, minimap, back);
            Assert.IsFalse(minimap.value);
            DeviceSettingsTestScope.Toggle(minimap);
            Assert.IsTrue(ExpeditionDeviceSettings.LongExpeditionMinimap);
            DeviceSettingsTestScope.CheckHelp(root, bloom, back);
            DeviceSettingsTestScope.CheckHelp(root, vignette, back);
            DeviceSettingsTestScope.CheckHelp(root, display.Q<Button>("config-fps-60"), back);

            foreach (int limit in new[] { 30, 120, 60 })
            {
                Submit(root, "config-fps-" + limit);
                Assert.That(Application.targetFrameRate, Is.EqualTo(limit));
                Assert.That(QualitySettings.vSyncCount, Is.Zero);
                Assert.That(display.Q<Button>("config-fps-" + limit).ClassListContains("expedition-menu-tab--selected"), Is.True);
            }
            Submit(root, "config-fps-unlimited");
            Assert.That((Application.targetFrameRate, QualitySettings.vSyncCount), Is.EqualTo((-1, 0)));
            if (ExpeditionDisplayRuntime.SupportsVerticalSync)
            {
                Submit(root, "config-fps-vsync");
                Assert.That(QualitySettings.vSyncCount, Is.EqualTo(1));
            }
            Submit(root, "config-fps-default");
            Assert.That((Application.targetFrameRate, QualitySettings.vSyncCount), Is.EqualTo((initialTarget, initialVSync)));

            Assert.That((bloom.value, vignette.value), Is.EqualTo((false, false)));
            DeviceSettingsTestScope.Toggle(bloom);
            Assert.That(effects.BloomIntensity, Is.Positive);
            DeviceSettingsTestScope.Toggle(vignette);
            Assert.That(effects.VignetteIntensity, Is.Positive);
            DeviceSettingsTestScope.Toggle(bloom);
            Assert.That(effects.BloomIntensity, Is.Zero);
            Assert.That(effects.VignetteIntensity, Is.Positive);
            Submit(root, "config-fps-30");
            ConfigPanelTestInput.Cancel(back);
            Assert.That(root.panel.focusController.focusedElement, Is.SameAs(root.Q<Button>("config-display")));
            Submit(root, "config-close");
            Assert.That(root.Q("prep-page-items").Q("item-display-mode"), Is.Not.Null);
            Submit(root, "loadout-close");
            ExpeditionDeviceSettings.Reload();

            preparation.Open();
            Submit(root, "prep-tab-settings");
            Submit(root, "config-display");
            Assert.That(root.Q<Toggle>("config-bloom").value, Is.False);
            Assert.That(root.Q<Toggle>("config-vignette").value, Is.True);
            Assert.That(root.Q<Button>("config-fps-30").ClassListContains("expedition-menu-tab--selected"), Is.True);
            Assert.That(ExpeditionDeviceSettings.HasBloom && ExpeditionDeviceSettings.HasVignette, Is.True);
            Assert.That(effects.BloomIntensity, Is.Zero);
            Assert.That(effects.VignetteIntensity, Is.Positive);
            Submit(root, "config-reset-effects");
            Assert.IsTrue(root.Q<Toggle>("config-long-minimap").value);
            Assert.That((ExpeditionDeviceSettings.HasBloom, ExpeditionDeviceSettings.HasVignette), Is.EqualTo((false, false)));
            Assert.That((effects.BloomIntensity, effects.VignetteIntensity), Is.EqualTo((sceneBloom, sceneVignette)));
            Assert.That(Application.targetFrameRate, Is.EqualTo(30));
            Submit(root, "config-display-back");
            Submit(root, "config-close");
            Submit(root, "loadout-close");
        }
    }

    internal sealed class DeviceSettingsTestScope : IDisposable
    {
        private const string k_Key = "CaveDungeon.DeviceSettings.v1";
        private readonly string _saved;

        internal DeviceSettingsTestScope()
        {
            ExpeditionDeviceSettings.SavePending();
            _saved = PlayerPrefs.HasKey(k_Key) ? PlayerPrefs.GetString(k_Key) : null;
            PlayerPrefs.DeleteKey(k_Key);
            ExpeditionDeviceSettings.Reload();
        }

        public void Dispose()
        {
            if (_saved == null) { PlayerPrefs.DeleteKey(k_Key); }
            else { PlayerPrefs.SetString(k_Key, _saved); }
            PlayerPrefs.Save();
            ExpeditionDeviceSettings.Reload();
        }

        internal static void Toggle(Toggle toggle)
        {
            toggle.Focus();
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = toggle;
            toggle.SendEvent(submit);
        }

        internal static void CheckHelp(VisualElement root, VisualElement control, Button back)
        {
            Assert.That(control.tooltip, Is.Not.Null.And.Not.Empty, control.name);
            back.Focus();
            control.Focus();
            Assert.That(root.Q<Label>("config-help").text, Is.EqualTo(control.tooltip), control.name);
            back.Focus();
            Assert.That(root.Q<Label>("config-help").text, Is.EqualTo(back.tooltip), back.name);
            using PointerEnterEvent hover = PointerEnterEvent.GetPooled();
            hover.target = control;
            control.SendEvent(hover);
            Assert.That(root.Q<Label>("config-help").text, Is.EqualTo(control.tooltip), control.name);
        }
    }
}
#endif
