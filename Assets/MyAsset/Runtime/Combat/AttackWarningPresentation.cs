using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Game.Runtime
{
    internal sealed class AttackWarningPresentation : IDisposable
    {
        private const int k_GroundSpriteSize = 128;
        private const int k_GroundSortingOrder = 5;
        private const int k_MeleeSampleRate = 22050;
        private const float k_MeleeDuration = 0.35f;

        private readonly Dictionary<Scene, GroundWarningPool> _groundPools = new();
        private Sprite _groundSprite;
        private Texture2D _groundTexture;
        private AudioSource _meleeSource;
        private AudioClip _fallbackClip;
        private bool _watchingScenes;
        private bool _disposed;

        internal GroundAttackWarning3D.Lease ShowGroundImpact(in GroundAttack3D area)
        {
            if (_disposed || !area.IsValid) { return default; }
            Scene floorScene = area.Surface.gameObject.scene;
            if (!floorScene.isLoaded) { return default; }

            if (!_groundPools.TryGetValue(floorScene, out GroundWarningPool pool))
            {
                pool = new GroundWarningPool();
                _groundPools.Add(floorScene, pool);
                if (!_watchingScenes)
                {
                    SceneManager.sceneUnloaded += RemoveGroundPool;
                    _watchingScenes = true;
                }
            }

            bool reused = pool.TryRent(out GroundAttackWarning3D marker);
            GameObject warning = reused ? marker.gameObject : new GameObject("[Ground Impact Warning 3D]");
            if (!reused) { warning.SetActive(false); }
            try
            {
                // 貸出済みの区画でも、アンロードを始めた後はUnityの移動チェックで拒否する。
                SceneManager.MoveGameObjectToScene(warning, floorScene);
            }
            catch (ArgumentException)
            {
                if (reused) { pool.Return(marker); }
                else { Object.Destroy(warning); }
                return default;
            }
            if (reused) { return marker.Show(area); }

            EnsureGroundSprite();
            SpriteRenderer renderer = warning.AddComponent<SpriteRenderer>();
            renderer.sprite = _groundSprite;
            renderer.sortingOrder = k_GroundSortingOrder;
            marker = warning.AddComponent<GroundAttackWarning3D>();
            pool.Track(marker);
            return marker.Show(area);
        }

        private void RemoveGroundPool(Scene scene) => _groundPools.Remove(scene);

        internal sealed class GroundWarningPool
        {
            private readonly List<GroundAttackWarning3D> _created = new();
            private readonly Stack<GroundAttackWarning3D> _idle = new();

            internal void Track(GroundAttackWarning3D warning)
            {
                _created.Add(warning);
                warning.Bind(this);
            }

            internal bool TryRent(out GroundAttackWarning3D warning)
            {
                while (_idle.TryPop(out warning))
                {
                    if (warning != null) { return true; }
                }
                return false;
            }

            internal void Return(GroundAttackWarning3D warning) => _idle.Push(warning);

            internal void Destroy()
            {
                foreach (GroundAttackWarning3D warning in _created)
                {
                    if (warning == null) { continue; }
                    warning.gameObject.SetActive(false);
                    Object.Destroy(warning.gameObject);
                }
                _created.Clear();
                _idle.Clear();
            }
        }

        internal void PlayDangerousMelee(AudioClip clip)
        {
            if (_meleeSource == null)
            {
                GameObject warning = new GameObject("[Dangerous Melee Warning]");
                warning.transform.SetParent(GameManager.Instance.transform, false);
                _meleeSource = warning.AddComponent<AudioSource>();
                _meleeSource.playOnAwake = false;
                ExpeditionAudioChannelSource.Bind(_meleeSource, ExpeditionAudioChannel.SoundEffects);
            }
            if (clip == null)
            {
                if (_fallbackClip == null) { _fallbackClip = CreateMeleeWarningClip(); }
                clip = _fallbackClip;
            }
            _meleeSource.clip = clip;
            _meleeSource.Play();
        }

        private void EnsureGroundSprite()
        {
            if (_groundSprite != null) { return; }
            _groundTexture = new Texture2D(k_GroundSpriteSize, k_GroundSpriteSize, TextureFormat.RGBA32, false)
            {
                name = "Ground Impact Warning",
                wrapMode = TextureWrapMode.Clamp,
            };
            Color32[] pixels = new Color32[k_GroundSpriteSize * k_GroundSpriteSize];
            const float pixelRadius = k_GroundSpriteSize * 0.5f;
            const float outlineWidth = 3f;
            Color32 outline = new Color32(255, 37, 34, 215);
            Color32 fill = new Color32(255, 37, 34, 55);
            for (int y = 0; y < k_GroundSpriteSize; y++)
            {
                float dy = y + 0.5f - pixelRadius;
                for (int x = 0; x < k_GroundSpriteSize; x++)
                {
                    float dx = x + 0.5f - pixelRadius;
                    float squaredDistance = dx * dx + dy * dy;
                    if (squaredDistance >= pixelRadius * pixelRadius) { continue; }
                    pixels[y * k_GroundSpriteSize + x] = squaredDistance >= (pixelRadius - outlineWidth) * (pixelRadius - outlineWidth)
                        ? outline : fill;
                }
            }
            _groundTexture.SetPixels32(pixels);
            _groundTexture.Apply(false, true);
            _groundSprite = Sprite.Create(_groundTexture, new Rect(0f, 0f, k_GroundSpriteSize, k_GroundSpriteSize),
                new Vector2(0.5f, 0.5f), k_GroundSpriteSize, 0, SpriteMeshType.FullRect);
        }

        private static AudioClip CreateMeleeWarningClip()
        {
            // Placeholder until a warning clip is authored on the attack. Fade both ends to avoid clicks.
            int count = Mathf.RoundToInt(k_MeleeSampleRate * k_MeleeDuration);
            float[] samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                float time = (float)i / k_MeleeSampleRate;
                float envelope = Mathf.Min(1f, time / 0.025f) * Mathf.Pow(1f - time / k_MeleeDuration, 1.4f);
                float phase = 2f * Mathf.PI * time;
                samples[i] = envelope * (0.28f * Mathf.Sin(96f * phase) + 0.14f * Mathf.Sin(143f * phase));
            }
            AudioClip clip = AudioClip.Create("Dangerous melee warning", count, 1, k_MeleeSampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            if (_watchingScenes) { SceneManager.sceneUnloaded -= RemoveGroundPool; }
            foreach (GroundWarningPool pool in _groundPools.Values) { pool.Destroy(); }
            _groundPools.Clear();
            if (_meleeSource != null) { Object.Destroy(_meleeSource.gameObject); }
            if (_fallbackClip != null) { Object.Destroy(_fallbackClip); }
            if (_groundSprite != null) { Object.Destroy(_groundSprite); }
            if (_groundTexture != null) { Object.Destroy(_groundTexture); }
        }
    }
}
