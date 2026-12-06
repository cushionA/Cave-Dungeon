using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class ProjectileManager3D
    {
        private const int k_PrewarmCount = 4;

        internal void PrewarmVisuals(Scene scene, IReadOnlyList<GameObject> prefabs)
        {
            if (!scene.isLoaded || _data == null || !isActiveAndEnabled || _isClearing || prefabs.Count == 0) { return; }
            ProjectileVisualPool3D pool = GetVisualPool(scene);
            foreach (GameObject prefab in prefabs)
            {
                if (prefab != null) { pool.Prewarm(prefab, k_PrewarmCount); }
            }
        }

        private ProjectileVisualPool3D GetVisualPool(Scene scene)
        {
            if (!_visualPools.TryGetValue(scene, out ProjectileVisualPool3D pool))
            {
                pool = new ProjectileVisualPool3D(scene);
                _visualPools.Add(scene, pool);
            }
            return pool;
        }

        private static void ShowProjectile(Shot shot)
        {
            GameObject visual = shot.visual;
            if (visual == null) { return; }
            visual.SetActive(true);
            if (shot.active && visual != null && visual.activeSelf) { shot.presenter.State?.Play(); }
        }
    }
}
