using System;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>端末単位の音量・描画設定。操作中は直ちに反映し、確定時にまとめて保存する。</summary>
    [NoAutoStaticsCleanup] // ResetSession で Application の購読と設定の状態を一緒に解除する。
    public static class ExpeditionDeviceSettings
    {
        private const string k_Preference = "CaveDungeon.DeviceSettings.v1";

        [Serializable]
        private sealed class Values
        {
            public float soundEffectsVolume = 1f;
            public float musicVolume = 1f;
            public float ambienceVolume = 1f;
            public int frameRate;
            public bool longExpeditionMinimap;
            public bool hasBloom;
            public bool bloom;
            public bool hasVignette;
            public bool vignette;
        }

        private static Values s_Current;
        private static bool s_Dirty;
        private static Values Current => s_Current ??= Read();

        public static event Action AudioChanged;
        public static event Action DisplayChanged;

        public static float SoundEffectsVolume
        {
            get => Current.soundEffectsVolume;
            set => SetVolume(ref Current.soundEffectsVolume, value);
        }

        public static float MusicVolume
        {
            get => Current.musicVolume;
            set => SetVolume(ref Current.musicVolume, value);
        }

        public static float AmbienceVolume
        {
            get => Current.ambienceVolume;
            set => SetVolume(ref Current.ambienceVolume, value);
        }

        public static int FrameRate
        {
            get => Current.frameRate;
            set
            {
                if (!IsSupportedFrameRate(value) || Current.frameRate == value) { return; }
                Current.frameRate = value;
                s_Dirty = true;
                DisplayChanged?.Invoke();
            }
        }

        public static bool LongExpeditionMinimap
        {
            get => Current.longExpeditionMinimap;
            set
            {
                if (Current.longExpeditionMinimap == value) { return; }
                Current.longExpeditionMinimap = value;
                s_Dirty = true;
                DisplayChanged?.Invoke();
            }
        }

        public static bool HasBloom => Current.hasBloom;
        public static bool Bloom
        {
            get => Current.bloom;
            set => SetEffect(ref Current.hasBloom, ref Current.bloom, value);
        }

        public static bool HasVignette => Current.hasVignette;
        public static bool Vignette
        {
            get => Current.vignette;
            set => SetEffect(ref Current.hasVignette, ref Current.vignette, value);
        }

        public static void ResetPostEffects()
        {
            Values values = Current;
            if (!values.hasBloom && !values.hasVignette) { return; }
            values.hasBloom = false;
            values.bloom = false;
            values.hasVignette = false;
            values.vignette = false;
            s_Dirty = true;
            DisplayChanged?.Invoke();
        }

        public static void SavePending()
        {
            if (!s_Dirty) { return; }
            try
            {
                PlayerPrefs.SetString(k_Preference, JsonUtility.ToJson(Current));
                PlayerPrefs.Save();
                s_Dirty = false;
            }
            catch (PlayerPrefsException ex)
            {
                Debug.LogWarning($"音量・映像設定を保存できませんでした。{ex.Message}");
            }
        }

        /// <summary>保存済みの端末設定を読み直し、値が変化したサービスに通知する。</summary>
        public static void Reload()
        {
            Values before = s_Current;
            Values after = Read();
            s_Current = after;
            s_Dirty = false;
            if (before == null || before.soundEffectsVolume != after.soundEffectsVolume
                || before.musicVolume != after.musicVolume || before.ambienceVolume != after.ambienceVolume)
            {
                AudioChanged?.Invoke();
            }
            if (before == null || before.longExpeditionMinimap != after.longExpeditionMinimap
                || before.frameRate != after.frameRate || before.hasBloom != after.hasBloom
                || before.bloom != after.bloom || before.hasVignette != after.hasVignette || before.vignette != after.vignette)
            {
                DisplayChanged?.Invoke();
            }
        }

        private static Values Read()
        {
            Values values = new Values();
            string json = PlayerPrefs.GetString(k_Preference, string.Empty);
            if (string.IsNullOrEmpty(json)) { return values; }
            try { JsonUtility.FromJsonOverwrite(json, values); }
            catch (ArgumentException) { return new Values(); }

            values.soundEffectsVolume = NormalizeVolume(values.soundEffectsVolume, 1f);
            values.musicVolume = NormalizeVolume(values.musicVolume, 1f);
            values.ambienceVolume = NormalizeVolume(values.ambienceVolume, 1f);
            if (!IsSupportedFrameRate(values.frameRate)) { values.frameRate = 0; }
            values.bloom &= values.hasBloom;
            values.vignette &= values.hasVignette;
            return values;
        }

        private static bool IsSupportedFrameRate(int value) => value is -2 or -1 or 0 or 30 or 60 or 120;

        private static float NormalizeVolume(float value, float fallback)
            => float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp01(value);

        private static void SetVolume(ref float current, float value)
        {
            float normalized = NormalizeVolume(value, current);
            if (current == normalized) { return; }
            current = normalized;
            s_Dirty = true;
            AudioChanged?.Invoke();
        }

        private static void SetEffect(ref bool hasSetting, ref bool current, bool value)
        {
            if (hasSetting && current == value) { return; }
            hasSetting = true;
            current = value;
            s_Dirty = true;
            DisplayChanged?.Invoke();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            Application.focusChanged -= OnFocusChanged;
            Application.quitting -= SavePending;
            AudioChanged = null;
            DisplayChanged = null;
            s_Current = null;
            s_Dirty = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            _ = Current;
            Application.focusChanged += OnFocusChanged;
            Application.quitting += SavePending;
        }

        private static void OnFocusChanged(bool focused)
        {
            if (!focused) { SavePending(); }
        }
    }
}
