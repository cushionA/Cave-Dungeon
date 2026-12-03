#if UNITY_EDITOR
using System.Collections;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionDisplayRuntimePlayTests
    {
        [Test]
        public void FrameRate_FixedUnlimitedAndVerticalSyncRestoreOriginalPair()
        {
            using DeviceSettingsTestScope preferences = new();
            int originalSync = QualitySettings.vSyncCount;
            int originalTarget = Application.targetFrameRate;
            try
            {
                QualitySettings.vSyncCount = 2;
                Application.targetFrameRate = 47;
                foreach (int rate in new[] { 30, 60, 120, -1 })
                {
                    ExpeditionDeviceSettings.FrameRate = rate;
                    Assert.That((QualitySettings.vSyncCount, Application.targetFrameRate), Is.EqualTo((0, rate)));
                }
                if (ExpeditionDisplayRuntime.SupportsVerticalSync)
                {
                    ExpeditionDeviceSettings.FrameRate = -2;
                    Assert.That(QualitySettings.vSyncCount, Is.EqualTo(1));
                }
                ExpeditionDeviceSettings.FrameRate = 0;
                Assert.That((QualitySettings.vSyncCount, Application.targetFrameRate), Is.EqualTo((2, 47)));
            }
            finally
            {
                ExpeditionDeviceSettings.FrameRate = 0;
                QualitySettings.vSyncCount = originalSync;
                Application.targetFrameRate = originalTarget;
            }
        }

        [Test]
        public void FrameRate_SessionResetReleasesItsOverridesAndSubscriptions()
        {
            using DeviceSettingsTestScope preferences = new();
            int originalSync = QualitySettings.vSyncCount;
            int originalTarget = Application.targetFrameRate;
            try
            {
                QualitySettings.vSyncCount = 2;
                Application.targetFrameRate = 47;
                ExpeditionDisplayRuntime.Initialize();
                ExpeditionDeviceSettings.FrameRate = 30;

                // Simulate Unity resetting vSync before a new session with domain reload off.
                QualitySettings.vSyncCount = 1;
                ExpeditionDisplayRuntime.ResetSession();
                Assert.That((QualitySettings.vSyncCount, Application.targetFrameRate), Is.EqualTo((1, 47)));
                ExpeditionDeviceSettings.FrameRate = 120;
                Assert.That((QualitySettings.vSyncCount, Application.targetFrameRate), Is.EqualTo((1, 47)));

                ExpeditionDisplayRuntime.Initialize();
                Assert.That((QualitySettings.vSyncCount, Application.targetFrameRate), Is.EqualTo((0, 120)));
                ExpeditionDeviceSettings.FrameRate = 0;
                Assert.That((QualitySettings.vSyncCount, Application.targetFrameRate), Is.EqualTo((1, 47)));
            }
            finally
            {
                ExpeditionDisplayRuntime.ResetSession();
                ExpeditionDeviceSettings.FrameRate = 0;
                QualitySettings.vSyncCount = originalSync;
                Application.targetFrameRate = originalTarget;
                ExpeditionDisplayRuntime.Initialize();
            }
        }

        [Test]
        public void MissingEffectsLayer_LeavesAuthoredCameraAloneAndWarnsOnce()
        {
            using DeviceSettingsTestScope preferences = new();
            GameObject go = new("Missing effects layer", typeof(Camera));
            try
            {
                const string missing = "UnregisteredExpeditionEffects";
                ExpeditionCameraEffects3D.ResetLayerCache();
                LogAssert.Expect(LogType.Warning, $"画面効果を適用できません。Tags and Layers に {missing} レイヤーを追加してください。");
                Assert.That(ExpeditionCameraEffects3D.ResolveEffectsLayer(missing), Is.EqualTo(-1));
                go.AddComponent<ExpeditionCameraEffects3D>();
                ExpeditionDeviceSettings.Bloom = true;
                ExpeditionDeviceSettings.Vignette = true;
                Assert.That(go.GetComponentInChildren<Volume>(true), Is.Null);
                Assert.That(go.GetComponent<UniversalAdditionalCameraData>(), Is.Null);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                go.SetActive(false);
                Object.Destroy(go);
                ExpeditionCameraEffects3D.ResetLayerCache();
            }
        }

        [UnityTest]
        public IEnumerator CameraEffects_OverrideOnlyChosenEffectsAndReleaseThePrivateProfile()
        {
            using DeviceSettingsTestScope preferences = new();
            GameObject go = new("Camera effects test", typeof(Camera));
            try
            {
                go.GetComponent<Camera>().enabled = false;
                UniversalAdditionalCameraData data = go.AddComponent<UniversalAdditionalCameraData>();
                data.renderPostProcessing = true;
                data.volumeLayerMask = 1 << 4;
                ExpeditionCameraEffects3D effects = go.AddComponent<ExpeditionCameraEffects3D>();
                Assert.That(go.GetComponentInChildren<Volume>(true), Is.Null);
                Assert.That(data.volumeLayerMask.value, Is.EqualTo(1 << 4));

                ExpeditionDeviceSettings.Vignette = true;
                Volume volume = go.GetComponentInChildren<Volume>();
                Assert.That(volume.enabled && volume.isGlobal, Is.True);
                Assert.That(data.volumeLayerMask.value, Is.EqualTo((1 << 4) | (1 << volume.gameObject.layer)));
                VolumeProfile profile = volume.sharedProfile;
                Assert.That(profile.TryGet(out Bloom bloom), Is.True);
                Assert.That(profile.TryGet(out Vignette vignette), Is.True);
                Assert.That(vignette.intensity.value, Is.Positive);
                Assert.That(bloom.active, Is.False, "The authored bloom must still win until the user chooses.");
                ExpeditionDeviceSettings.Bloom = true;
                ExpeditionDeviceSettings.Vignette = false;
                Assert.That(bloom.IsActive() && bloom.intensity.overrideState, Is.True);
                Assert.That(vignette.intensity.overrideState && vignette.intensity.value == 0f, Is.True);
                ExpeditionDeviceSettings.Bloom = false;
                Assert.That(data.renderPostProcessing, Is.True, "Other authored post effects still render.");
                Assert.That(bloom.intensity.value, Is.Zero);

                ExpeditionDeviceSettings.ResetPostEffects();
                Assert.That(data.renderPostProcessing, Is.True);
                Assert.That(data.volumeLayerMask.value, Is.EqualTo(1 << 4));
                Assert.That(volume.enabled, Is.False);

                ExpeditionDeviceSettings.Vignette = true;
                effects.enabled = false;
                Assert.That(data.renderPostProcessing, Is.True);
                Assert.That(data.volumeLayerMask.value, Is.EqualTo(1 << 4));
                Assert.That(volume.enabled, Is.False);
                Object.Destroy(volume.gameObject);
                yield return null;
                Object.Destroy(go);
                yield return null;
                yield return null;
                Assert.That(!profile && !bloom && !vignette, Is.True);
            }
            finally
            {
                if (go != null) { Object.Destroy(go); }
            }
        }

        [Test]
        public void UnconfiguredCamera_OnlyEnablesThePostPassForActiveEffects()
        {
            using DeviceSettingsTestScope preferences = new();
            GameObject go = new("Unconfigured camera", typeof(Camera));
            try
            {
                go.GetComponent<Camera>().enabled = false;
                go.AddComponent<ExpeditionCameraEffects3D>();
                ExpeditionDeviceSettings.Vignette = false;
                Assert.That(go.GetComponent<UniversalAdditionalCameraData>(), Is.Null);
                Assert.That(go.GetComponentInChildren<Volume>(true), Is.Null);
                ExpeditionDeviceSettings.Bloom = true;
                UniversalAdditionalCameraData data = go.GetComponent<UniversalAdditionalCameraData>();
                Assert.That(data.renderPostProcessing, Is.True);
                ExpeditionDeviceSettings.Bloom = false;
                Assert.That(data.renderPostProcessing, Is.False);
                Assert.That(go.GetComponentInChildren<Volume>(true).enabled, Is.False);
            }
            finally
            {
                Object.Destroy(go);
            }
        }
    }
}
#endif
