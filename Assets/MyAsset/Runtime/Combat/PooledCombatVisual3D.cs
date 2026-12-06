using System.Collections.Generic;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>再利用を宣言する表示専用コンポーネント。有効化の前に呼ばれ、初回はAwakeより先に呼ばれる。</summary>
    public interface ICombatVisualReset3D
    {
        void ResetForReuse();
    }

    internal sealed class PooledCombatVisual3D
    {
        /// <summary>区画・プレハブごとに待機させておく表示の上限。超えて返却された分は破棄する。</summary>
        internal const int k_MaxIdlePerPrefab = 32;

        private readonly struct Particles
        {
            internal readonly ParticleSystem System;
            internal readonly bool PlayOnAwake;

            internal Particles(ParticleSystem system, bool oneShot)
            {
                System = system;
                ParticleSystem.MainModule main = system.main;
                PlayOnAwake = main.playOnAwake;
                main.playOnAwake = false;
                if (main.stopAction is ParticleSystemStopAction.Destroy or ParticleSystemStopAction.Disable)
                {
                    main.stopAction = ParticleSystemStopAction.None;
                }
                if (oneShot)
                {
                    // 画面外の命中演出も粒子の消滅時に返却する。
                    main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                }
            }
        }

        private readonly struct Trail
        {
            internal readonly TrailRenderer Renderer;
            internal readonly bool Emitting;

            internal Trail(TrailRenderer renderer)
            {
                Renderer = renderer;
                Emitting = renderer.emitting;
                renderer.autodestruct = false;
            }
        }

        private readonly List<Particles> _particles = new();
        private readonly List<Trail> _trails = new();
        private readonly List<ICombatVisualReset3D> _scripts = new();

        internal static bool SupportsPrefab(GameObject prefab, bool disablePhysics)
        {
            foreach (Component component in prefab.GetComponentsInChildren<Component>(true))
            {
                switch (component)
                {
                    case Transform:
                    case MeshFilter:
                    case MeshRenderer:
                    case SpriteRenderer:
                    case ParticleSystem:
                    case ParticleSystemRenderer:
                    case TrailRenderer:
                    case ICombatVisualReset3D:
                    case Collider when disablePhysics:
                    case Rigidbody when disablePhysics:
                        break;
                    default:
                        return false;
                }
            }
            return true;
        }

        internal PooledCombatVisual3D(GameObject clone, bool oneShot)
        {
            foreach (Component component in clone.GetComponentsInChildren<Component>(true))
            {
                switch (component)
                {
                    case ParticleSystem system:
                        _particles.Add(new Particles(system, oneShot));
                        break;
                    case TrailRenderer renderer:
                        _trails.Add(new Trail(renderer));
                        break;
                    case ICombatVisualReset3D script:
                        _scripts.Add(script);
                        break;
                }
            }
            Clear();
        }

        internal void PrepareForReuse()
        {
            foreach (ICombatVisualReset3D script in _scripts) { script.ResetForReuse(); }
        }

        internal void Play()
        {
            foreach (Particles particles in _particles)
            {
                ParticleSystem system = particles.System;
                if (particles.PlayOnAwake && system != null && system.gameObject.activeInHierarchy) { system.Play(false); }
            }
            foreach (Trail trail in _trails)
            {
                TrailRenderer renderer = trail.Renderer;
                if (renderer == null) { continue; }
                renderer.Clear();
                renderer.emitting = trail.Emitting;
            }
        }

        internal bool HasLiveParticles()
        {
            foreach (Particles particles in _particles)
            {
                ParticleSystem system = particles.System;
                if (system != null && system.gameObject.activeInHierarchy && system.IsAlive(false)) { return true; }
            }
            return false;
        }

        internal void StopLoopingParticles()
        {
            foreach (Particles particles in _particles)
            {
                ParticleSystem system = particles.System;
                if (system != null && system.main.loop) { system.Stop(false, ParticleSystemStopBehavior.StopEmitting); }
            }
        }

        internal void Clear()
        {
            foreach (Particles particles in _particles)
            {
                if (particles.System != null) { particles.System.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear); }
            }
            foreach (Trail trail in _trails)
            {
                TrailRenderer renderer = trail.Renderer;
                if (renderer == null) { continue; }
                renderer.emitting = false;
                renderer.Clear();
            }
        }
    }
}
