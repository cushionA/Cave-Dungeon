using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Runtime
{
    /// <summary>
    /// 非レーダー戦況通知の3D・画面端・3D音響プレゼンテーションを管理する。
    /// 敵攻撃予告（赤・鋭角アーク・収束）と分離した琥珀色丸型エッジシグナル、
    /// 防衛地点の3D旗、ミキサー接続済みの2D/3D分離オーディオを提供する。
    /// </summary>
    internal sealed class BattlefieldPresentation3D : IDisposable
    {
        private const float k_EdgeMargin = 54f;
        private const float k_BadgeSize = 36f;
        private const int k_AudioSampleRate = 22050;
        private const float k_AudioMinDistance = 4f;
        private const float k_AudioMaxDistance = 36f;
        private const int k_SpatialAudioPoolSize = 3;

        private static readonly Color s_FlagStableColor = new Color(0.31f, 0.76f, 0.97f, 0.92f);
        private static readonly Color s_FlagStrainedColor = new Color(0.98f, 0.75f, 0.24f, 0.95f);
        private static readonly Color s_FlagCriticalColor = new Color(0.98f, 0.56f, 0.14f, 0.98f);
        private static readonly Color s_FlagCollapsedColor = new Color(0.58f, 0.26f, 0.22f, 0.85f);
        private static readonly Color s_FlagPoleColor = new Color(0.86f, 0.86f, 0.88f, 1f);

        private VisualElement _edgeLayer;
        private readonly VisualElement[] _edgeBadges = new VisualElement[BattlefieldSituationTracker.k_MaxEdgeCrisisSignals];
        private readonly Label[] _edgeGlyphs = new Label[BattlefieldSituationTracker.k_MaxEdgeCrisisSignals];

        private GameObject _defenseFlagRoot;
        private Transform _defenseFlagPivot;
        private Material _poleMaterial;
        private Material _bannerMaterial;
        private FrontlineState _lastFlagState = (FrontlineState)255;

        private AudioSource _audio2DSource;
        private readonly AudioSource[] _spatialAudioPool = new AudioSource[k_SpatialAudioPoolSize];
        private int _nextSpatialVoice;
        private readonly AudioClip[] _fallbackClips = new AudioClip[6];
        private bool _disposed;

        internal void BindEdgeLayer(VisualElement layer)
        {
            if (ReferenceEquals(_edgeLayer, layer)) { return; }
            ClearEdgeLayer();
            _edgeLayer = layer;
            if (_edgeLayer == null) { return; }

            for (int i = 0; i < _edgeBadges.Length; i++)
            {
                VisualElement badge = new VisualElement
                {
                    name = $"edge-crisis-signal-{i}",
                    pickingMode = PickingMode.Ignore,
                    usageHints = UsageHints.DynamicTransform
                };
                badge.AddToClassList("edge-crisis-signal");
                badge.style.display = DisplayStyle.None;

                Label glyph = new Label("!")
                {
                    name = $"edge-crisis-glyph-{i}",
                    pickingMode = PickingMode.Ignore
                };
                glyph.AddToClassList("edge-crisis-glyph");
                badge.Add(glyph);

                _edgeLayer.Add(badge);
                _edgeBadges[i] = badge;
                _edgeGlyphs[i] = glyph;
            }
        }

        internal void UpdateEdgeSignals(Camera camera, IReadOnlyList<EdgeCrisisSignal> signals, float unscaledTime)
        {
            if (_disposed || _edgeLayer == null) { return; }

            bool canProject = camera != null && camera.targetTexture == null && _edgeLayer.panel != null;
            int signalCount = canProject && signals != null ? Mathf.Min(signals.Count, _edgeBadges.Length) : 0;
            float pulseScale = 1f + 0.08f * Mathf.Sin(unscaledTime * 5.5f);
            float flashScale = 1.18f + 0.10f * Mathf.Sin(unscaledTime * 18f);

            int placed = 0;
            for (int i = 0; i < signalCount; i++)
            {
                EdgeCrisisSignal signal = signals[i];
                Vector3 projected = camera.WorldToScreenPoint(signal.WorldPosition);
                Rect pixels = camera.pixelRect;
                Vector2 local = new Vector2(projected.x - pixels.x, projected.y - pixels.y);
                if (!EdgeDirection.TryPlace(local, projected.z < 0f, pixels.size, k_EdgeMargin, out Vector2 edge, out _))
                {
                    continue;
                }

                Vector2 screen = new Vector2(edge.x + pixels.x, Screen.height - (edge.y + pixels.y));
                Vector2 panelPosition = RuntimePanelUtils.ScreenToPanel(_edgeLayer.panel, screen);
                Vector2 localPosition = _edgeLayer.WorldToLocal(panelPosition);

                VisualElement badge = _edgeBadges[placed];
                Label glyph = _edgeGlyphs[placed];
                badge.style.display = DisplayStyle.Flex;
                badge.style.translate = new Translate(localPosition.x - k_BadgeSize * 0.5f, localPosition.y - k_BadgeSize * 0.5f, 0f);
                float scale = signal.IsCollapseFlash ? flashScale : pulseScale;
                badge.style.scale = new Scale(new Vector3(scale, scale, 1f));
                badge.EnableInClassList("edge-crisis-signal--collapse", signal.IsCollapseFlash);
                string glyphText = signal.Group == SquadTaskGroup.Defend ? "盾" : "旗";
                if (glyph.text != glyphText) { glyph.text = glyphText; }
                placed++;
            }

            for (int i = placed; i < _edgeBadges.Length; i++)
            {
                if (_edgeBadges[i] != null && _edgeBadges[i].style.display.value != DisplayStyle.None)
                {
                    _edgeBadges[i].style.display = DisplayStyle.None;
                }
            }
        }

        internal void UpdateDefenseFlag(bool active, Vector3 worldPosition, FrontlineState state, Scene targetScene)
        {
            if (_disposed) { return; }
            if (!active)
            {
                if (_defenseFlagRoot != null && _defenseFlagRoot.activeSelf)
                {
                    _defenseFlagRoot.SetActive(false);
                }
                return;
            }

            EnsureDefenseFlag(targetScene);
            if (_defenseFlagRoot == null) { return; }

            if (targetScene.IsValid() && targetScene.isLoaded && _defenseFlagRoot.scene != targetScene)
            {
                TryMoveToScene(_defenseFlagRoot, targetScene);
            }

            if (!_defenseFlagRoot.activeSelf) { _defenseFlagRoot.SetActive(true); }
            _defenseFlagRoot.transform.position = worldPosition;

            if (_lastFlagState != state)
            {
                _lastFlagState = state;
                float tiltDegrees = state switch
                {
                    FrontlineState.Strained => 22f,
                    FrontlineState.Critical => 38f,
                    FrontlineState.Collapsed => 78f,
                    _ => 0f
                };
                if (_defenseFlagPivot != null)
                {
                    _defenseFlagPivot.localRotation = Quaternion.Euler(0f, 0f, tiltDegrees);
                }
                if (_bannerMaterial != null)
                {
                    _bannerMaterial.color = state switch
                    {
                        FrontlineState.Strained => s_FlagStrainedColor,
                        FrontlineState.Critical => s_FlagCriticalColor,
                        FrontlineState.Collapsed => s_FlagCollapsedColor,
                        _ => s_FlagStableColor
                    };
                }
            }
        }

        internal void PlayAudioRequests(IReadOnlyList<BattlefieldAudioRequest> requests)
        {
            if (_disposed || requests == null || requests.Count == 0) { return; }
            for (int i = 0; i < requests.Count; i++)
            {
                PlayAudioRequest(requests[i]);
            }
        }

        private void PlayAudioRequest(in BattlefieldAudioRequest request)
        {
            if (request.Cue == BattlefieldAudioCue.None) { return; }
            AudioClip clip = GetOrCreateFallbackClip(request.Cue);
            if (clip == null) { return; }

            if (request.IsSpatial)
            {
                AudioSource spatial = AcquireSpatialAudioSource();
                if (spatial == null) { return; }
                spatial.transform.position = request.WorldPosition;
                spatial.PlayOneShot(clip);
            }
            else
            {
                AudioSource flat = Ensure2DAudioSource();
                if (flat == null) { return; }
                flat.PlayOneShot(clip);
            }
        }

        private AudioSource Ensure2DAudioSource()
        {
            if (_audio2DSource != null) { return _audio2DSource; }
            _audio2DSource = CreateChannelAudioSource("[Battlefield Situation Audio 2D]", spatialBlend: 0f);
            return _audio2DSource;
        }

        private AudioSource AcquireSpatialAudioSource()
        {
            int voiceIndex = _nextSpatialVoice;
            _nextSpatialVoice = (_nextSpatialVoice + 1) % k_SpatialAudioPoolSize;
            if (_spatialAudioPool[voiceIndex] == null)
            {
                _spatialAudioPool[voiceIndex] = CreateChannelAudioSource(
                    $"[Battlefield Situation Audio 3D #{voiceIndex}]", spatialBlend: 1f);
            }
            return _spatialAudioPool[voiceIndex];
        }

        private static AudioSource CreateChannelAudioSource(string name, float spatialBlend)
        {
            GameObject host = new GameObject(name);
            if (GameManager.Instance != null)
            {
                host.transform.SetParent(GameManager.Instance.transform, false);
            }
            AudioSource source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = spatialBlend;
            source.minDistance = k_AudioMinDistance;
            source.maxDistance = k_AudioMaxDistance;
            source.rolloffMode = AudioRolloffMode.Linear;
            ExpeditionAudioChannelSource.Bind(source, ExpeditionAudioChannel.SoundEffects);
            return source;
        }

        private AudioClip GetOrCreateFallbackClip(BattlefieldAudioCue cue)
        {
            int index = (int)cue;
            if (index <= 0 || index >= _fallbackClips.Length) { return null; }
            if (_fallbackClips[index] != null) { return _fallbackClips[index]; }

            float frequency;
            float endFrequency;
            float duration;
            float gain;
            switch (cue)
            {
                case BattlefieldAudioCue.OrderAccepted:
                    frequency = 660f;
                    endFrequency = 880f;
                    duration = 0.12f;
                    gain = 0.18f;
                    break;
                case BattlefieldAudioCue.FrontlineStrained:
                    frequency = 240f;
                    endFrequency = 190f;
                    duration = 0.22f;
                    gain = 0.22f;
                    break;
                case BattlefieldAudioCue.FrontlineCritical:
                    frequency = 520f;
                    endFrequency = 360f;
                    duration = 0.28f;
                    gain = 0.28f;
                    break;
                case BattlefieldAudioCue.FrontlineCollapsed:
                    frequency = 320f;
                    endFrequency = 120f;
                    duration = 0.42f;
                    gain = 0.34f;
                    break;
                case BattlefieldAudioCue.FrontlineRecovered:
                    frequency = 523.25f;
                    endFrequency = 783.99f;
                    duration = 0.18f;
                    gain = 0.18f;
                    break;
                default:
                    return null;
            }

            int samples = Mathf.Max(1, Mathf.RoundToInt(k_AudioSampleRate * duration));
            float[] buffer = new float[samples];
            double phase = 0.0;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                float freq = Mathf.Lerp(frequency, endFrequency, t);
                phase += (2.0 * Math.PI * freq) / k_AudioSampleRate;
                float envelope = Mathf.Sin(Mathf.PI * t);
                buffer[i] = (float)Math.Sin(phase) * envelope * gain;
            }

            AudioClip clip = AudioClip.Create($"BattlefieldCue_{cue}", samples, 1, k_AudioSampleRate, false);
            clip.SetData(buffer, 0);
            _fallbackClips[index] = clip;
            return clip;
        }

        private void EnsureDefenseFlag(Scene targetScene)
        {
            if (_defenseFlagRoot != null) { return; }

            _defenseFlagRoot = new GameObject("[Battlefield Defense Flag 3D]");
            if (targetScene.IsValid() && targetScene.isLoaded)
            {
                TryMoveToScene(_defenseFlagRoot, targetScene);
            }

            GameObject pivotObj = new GameObject("Pivot");
            pivotObj.transform.SetParent(_defenseFlagRoot.transform, false);
            _defenseFlagPivot = pivotObj.transform;

            EnsureFlagMaterials();

            GameObject pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "Pole";
            RemoveCollider(pole);
            pole.transform.SetParent(_defenseFlagPivot, false);
            pole.transform.localPosition = new Vector3(0f, 1.1f, 0f);
            pole.transform.localScale = new Vector3(0.06f, 1.1f, 0.06f);
            if (_poleMaterial != null && pole.TryGetComponent(out Renderer poleRenderer))
            {
                poleRenderer.sharedMaterial = _poleMaterial;
            }

            GameObject banner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            banner.name = "Banner";
            RemoveCollider(banner);
            banner.transform.SetParent(_defenseFlagPivot, false);
            banner.transform.localPosition = new Vector3(0.36f, 1.85f, 0f);
            banner.transform.localScale = new Vector3(0.68f, 0.42f, 0.04f);
            if (banner.TryGetComponent(out Renderer bannerRenderer) && _bannerMaterial != null)
            {
                bannerRenderer.sharedMaterial = _bannerMaterial;
            }
            _lastFlagState = (FrontlineState)255;
        }

        private void EnsureFlagMaterials()
        {
            if (_poleMaterial != null && _bannerMaterial != null) { return; }
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) { shader = Shader.Find("Sprites/Default"); }
            if (shader == null) { return; }
            if (_poleMaterial == null) { _poleMaterial = new Material(shader) { color = s_FlagPoleColor }; }
            if (_bannerMaterial == null) { _bannerMaterial = new Material(shader) { color = s_FlagStableColor }; }
        }

        private static void TryMoveToScene(GameObject obj, Scene targetScene)
        {
            try
            {
                SceneManager.MoveGameObjectToScene(obj, targetScene);
            }
            catch (ArgumentException)
            {
                // アンロード中シーンへの移動失敗時は既定シーンに留める。
            }
        }

        private static void RemoveCollider(GameObject obj)
        {
            if (obj != null && obj.TryGetComponent(out Collider collider))
            {
                Object.Destroy(collider);
            }
        }

        private void ClearEdgeLayer()
        {
            for (int i = 0; i < _edgeBadges.Length; i++)
            {
                if (_edgeBadges[i] != null) { _edgeBadges[i].RemoveFromHierarchy(); }
                _edgeBadges[i] = null;
                _edgeGlyphs[i] = null;
            }
            _edgeLayer = null;
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            ClearEdgeLayer();
            if (_defenseFlagRoot != null)
            {
                Object.Destroy(_defenseFlagRoot);
                _defenseFlagRoot = null;
                _defenseFlagPivot = null;
            }
            if (_poleMaterial != null) { Object.Destroy(_poleMaterial); _poleMaterial = null; }
            if (_bannerMaterial != null) { Object.Destroy(_bannerMaterial); _bannerMaterial = null; }
            if (_audio2DSource != null)
            {
                Object.Destroy(_audio2DSource.gameObject);
                _audio2DSource = null;
            }
            for (int i = 0; i < _spatialAudioPool.Length; i++)
            {
                if (_spatialAudioPool[i] != null)
                {
                    Object.Destroy(_spatialAudioPool[i].gameObject);
                    _spatialAudioPool[i] = null;
                }
            }
            for (int i = 0; i < _fallbackClips.Length; i++)
            {
                if (_fallbackClips[i] != null)
                {
                    Object.Destroy(_fallbackClips[i]);
                    _fallbackClips[i] = null;
                }
            }
        }
    }
}
