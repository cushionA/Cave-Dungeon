using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Game.Runtime
{
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed class ExpeditionCameraEffects3D : MonoBehaviour
    {
        private const string k_LayerName = "ExpeditionPostEffects";
        // ResetLayerCache でプレイ開始時とテスト時の両方を扱う。
        [NoAutoStaticsCleanup]
        private static int? s_EffectsLayer;

        private UniversalAdditionalCameraData _cameraData;
        private bool _overridingCamera;
        private bool _originalPostProcessing;
        private LayerMask _originalLayers;
        private Volume _volume;
        private VolumeProfile _profile;
        private Bloom _bloom;
        private Vignette _vignette;

        public float BloomIntensity => _volume != null && _volume.enabled && _bloom.active ? _bloom.intensity.value : 0f;
        public float VignetteIntensity => _volume != null && _volume.enabled && _vignette.active ? _vignette.intensity.value : 0f;

        private void OnEnable()
        {
            ExpeditionDeviceSettings.DisplayChanged += Apply;
            Apply();
        }

        private void Apply()
        {
            bool hasBloom = ExpeditionDeviceSettings.HasBloom;
            bool hasVignette = ExpeditionDeviceSettings.HasVignette;
            bool bloom = ExpeditionDeviceSettings.Bloom;
            bool vignette = ExpeditionDeviceSettings.Vignette;
            if (!hasBloom && !hasVignette)
            {
                RestoreCamera();
                return;
            }
            if (!_overridingCamera)
            {
                TryGetComponent(out _cameraData);
                _originalPostProcessing = _cameraData != null && _cameraData.renderPostProcessing;
            }
            if (!_originalPostProcessing && !bloom && !vignette)
            {
                RestoreCamera();
                return;
            }
            if (_volume == null)
            {
                int layer = ResolveEffectsLayer(k_LayerName);
                if (layer < 0) { return; }
                CreateVolume(layer);
            }
            if (!_overridingCamera)
            {
                if (_cameraData == null) { _cameraData = GetComponent<Camera>().GetUniversalAdditionalCameraData(); }
                _originalLayers = _cameraData.volumeLayerMask;
                _overridingCamera = true;
            }

            _bloom.active = hasBloom;
            _bloom.intensity.Override(bloom ? 0.55f : 0f);
            _bloom.threshold.Override(0.7f);
            _bloom.threshold.overrideState = bloom;
            _vignette.active = hasVignette;
            _vignette.intensity.Override(vignette ? 0.32f : 0f);
            _cameraData.volumeLayerMask = _originalLayers.value | (1 << _volume.gameObject.layer);
            _cameraData.renderPostProcessing = true;
            _volume.enabled = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetLayerCache() => s_EffectsLayer = null;

        internal static int ResolveEffectsLayer(string layerName)
        {
            if (s_EffectsLayer.HasValue) { return s_EffectsLayer.Value; }
            int layer = LayerMask.NameToLayer(layerName);
            s_EffectsLayer = layer;
            if (layer < 0)
            {
                Debug.LogWarning($"画面効果を適用できません。Tags and Layers に {layerName} レイヤーを追加してください。");
            }
            return layer;
        }

        private void CreateVolume(int layer)
        {
            GameObject child = new("Expedition display effects");
            child.SetActive(false);
            child.transform.SetParent(transform, false);
            child.layer = layer;
            _volume = child.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = float.MaxValue;
            _profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _bloom = _profile.Add<Bloom>();
            _vignette = _profile.Add<Vignette>();
            _volume.sharedProfile = _profile;
            child.SetActive(true);
        }

        private void RestoreCamera()
        {
            if (!_overridingCamera) { return; }
            _overridingCamera = false;
            if (_volume != null) { _volume.enabled = false; }
            if (_cameraData == null) { return; }
            _cameraData.renderPostProcessing = _originalPostProcessing;
            _cameraData.volumeLayerMask = _originalLayers;
        }

        private void OnDisable()
        {
            ExpeditionDeviceSettings.DisplayChanged -= Apply;
            RestoreCamera();
        }

        private void OnDestroy()
        {
            if (_profile == null) { return; }
            Destroy(_bloom);
            Destroy(_vignette);
            Destroy(_profile);
            if (_volume != null) { Destroy(_volume.gameObject); }
        }
    }
}
