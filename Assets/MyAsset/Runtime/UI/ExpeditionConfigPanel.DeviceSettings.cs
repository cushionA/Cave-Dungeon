using System;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    internal sealed partial class ExpeditionConfigPanel
    {
        [NoAutoStaticsCleanup]
        private static readonly (int rate, string id)[] s_FrameRateChoices =
        {
            (0, "config-fps-default"), (-2, "config-fps-vsync"),
            (30, "config-fps-30"), (60, "config-fps-60"), (120, "config-fps-120"), (-1, "config-fps-unlimited"),
        };

        private (SliderInt slider, Label percent, Func<float> read)[] _volumes;
        private Toggle _bloom;
        private Toggle _vignette;
        private Toggle _longExpeditionMinimap;
        private string _bloomLabel;
        private string _vignetteLabel;

        private void BindDeviceSettings()
        {
            RevealFocusedControl(_view.Q<ScrollView>("config-audio-scroll"));
            RevealFocusedControl(_view.Q<ScrollView>("config-display-scroll"));
            _volumes = new[]
            {
                BindVolume("config-volume-se", () => ExpeditionDeviceSettings.SoundEffectsVolume,
                    value => ExpeditionDeviceSettings.SoundEffectsVolume = value),
                BindVolume("config-volume-bgm", () => ExpeditionDeviceSettings.MusicVolume,
                    value => ExpeditionDeviceSettings.MusicVolume = value),
                BindVolume("config-volume-ambience", () => ExpeditionDeviceSettings.AmbienceVolume,
                    value => ExpeditionDeviceSettings.AmbienceVolume = value),
            };
            Bind("config-audio", () =>
            {
                SetPage(Page.Audio);
                RefreshAudio();
                Focus(_volumes[0].slider);
            });
            Bind("config-audio-back", ShowHome);

            foreach (var choice in s_FrameRateChoices)
            {
                Button button = Bind(choice.id, () => ExpeditionDeviceSettings.FrameRate = choice.rate);
                if (!SupportsFrameRate(choice.rate))
                {
                    button.style.display = DisplayStyle.None;
                    button.SetEnabled(false);
                }
            }
            _bloom = BindEffect("config-bloom", value => ExpeditionDeviceSettings.Bloom = value);
            _longExpeditionMinimap = BindEffect("config-long-minimap", value => ExpeditionDeviceSettings.LongExpeditionMinimap = value);
            _vignette = BindEffect("config-vignette", value => ExpeditionDeviceSettings.Vignette = value);
            _bloomLabel = _bloom.text;
            _vignetteLabel = _vignette.text;
            Bind("config-reset-effects", ExpeditionDeviceSettings.ResetPostEffects);
            Bind("config-display", () =>
            {
                SetPage(Page.Display);
                RefreshDisplay();
                Focus(_view.Q("config-frame-options").Q<Button>(className: "expedition-menu-tab--selected"));
            });
            Bind("config-display-back", ShowHome);
            ExpeditionDeviceSettings.AudioChanged += RefreshAudio;
            ExpeditionDeviceSettings.DisplayChanged += RefreshDisplay;
        }

        private (SliderInt, Label, Func<float>) BindVolume(string id, Func<float> read, Action<float> write)
        {
            SliderInt slider = _view.Q<SliderInt>(id);
            Label percent = _view.Q<Label>(id + "-value");
            BindHelp(slider);
            slider.RegisterValueChangedCallback(evt => write(evt.newValue / 100f));
            slider.RegisterCallback<NavigationMoveEvent>(evt =>
            {
                int step = evt.direction switch
                {
                    NavigationMoveEvent.Direction.Left => -5,
                    NavigationMoveEvent.Direction.Right => 5,
                    _ => 0,
                };
                if (step == 0) { return; }
                slider.value = Mathf.Clamp(slider.value + step, slider.lowValue, slider.highValue);
                evt.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            return (slider, percent, read);
        }

        private Toggle BindEffect(string id, Action<bool> write)
        {
            Toggle control = _view.Q<Toggle>(id);
            BindHelp(control);
            control.RegisterValueChangedCallback(evt => write(evt.newValue));
            return control;
        }

        private static void RevealFocusedControl(ScrollView scroll)
        {
            scroll.RegisterCallback<FocusInEvent>(evt =>
            {
                if (evt.target is not VisualElement control || !scroll.contentContainer.Contains(control)) { return; }
                scroll.schedule.Execute(() =>
                {
                    if (control.panel != null && ReferenceEquals(scroll.focusController.focusedElement, control))
                    {
                        scroll.ScrollTo(control);
                    }
                });
            });
        }

        private void RefreshAudio()
        {
            if (_page != Page.Audio) { return; }
            foreach (var volume in _volumes)
            {
                int percent = Mathf.RoundToInt(volume.read() * 100f);
                volume.slider.SetValueWithoutNotify(percent);
                volume.percent.text = $"{percent}%";
            }
        }

        private void RefreshDisplay()
        {
            if (_page != Page.Display) { return; }
            int rate = ExpeditionDeviceSettings.FrameRate;
            if (!SupportsFrameRate(rate)) { rate = 0; }
            foreach (var choice in s_FrameRateChoices)
            {
                Button button = _view.Q<Button>(choice.id);
                bool selected = rate == choice.rate;
                button.EnableInClassList("expedition-menu-tab--selected", selected);
                if (selected) { _view.Q<Label>("config-fps-value").text = button.text; }
            }
            RefreshEffect(_bloom, _bloomLabel, ExpeditionDeviceSettings.Bloom, ExpeditionDeviceSettings.HasBloom);
            _longExpeditionMinimap.SetValueWithoutNotify(ExpeditionDeviceSettings.LongExpeditionMinimap);
            RefreshEffect(_vignette, _vignetteLabel, ExpeditionDeviceSettings.Vignette, ExpeditionDeviceSettings.HasVignette);
        }

        private static bool SupportsFrameRate(int rate) => rate switch
        {
            -2 => ExpeditionDisplayRuntime.SupportsVerticalSync,
            -1 => ExpeditionDisplayRuntime.SupportsUncappedFrameRate,
            _ => true,
        };

        private static void RefreshEffect(Toggle control, string label, bool value, bool hasOverride)
        {
            control.SetValueWithoutNotify(value);
            control.showMixedValue = !hasOverride;
            control.text = hasOverride ? label : $"{label}　既定";
        }

        private void UnbindDeviceSettings()
        {
            ExpeditionDeviceSettings.AudioChanged -= RefreshAudio;
            ExpeditionDeviceSettings.DisplayChanged -= RefreshDisplay;
            if (_page == Page.Audio || _page == Page.Display) { ExpeditionDeviceSettings.SavePending(); }
            _volumes = null;
            _bloom = _vignette = _longExpeditionMinimap = null;
            _bloomLabel = _vignetteLabel = null;
        }
    }
}
