using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>弾の命中やロックのリースとは独立に、表示だけを発射した区画で再利用する。</summary>
    internal sealed class ProjectileVisualPool3D
    {
        internal sealed class Presenter
        {
            internal readonly GameObject Root;
            internal readonly Transform Sphere;
            internal readonly Stack<Presenter> Idle;
            internal readonly PooledCombatVisual3D State;

            internal Presenter(GameObject root, Transform sphere, Stack<Presenter> idle, PooledCombatVisual3D state = null)
            {
                Root = root;
                Sphere = sphere;
                Idle = idle;
                State = state;
            }
        }

        private readonly Scene _scene;
        private readonly Stack<Presenter> _spheres = new();
        private readonly Dictionary<GameObject, Stack<Presenter>> _prefabs = new();
        private readonly HashSet<GameObject> _prewarmed = new();
        private readonly List<Collider> _colliders = new();
        private readonly List<Rigidbody> _bodies = new();
        private bool _disposed;

        internal ProjectileVisualPool3D(Scene scene) => _scene = scene;

        internal Presenter Rent(GameObject prefab, Vector3 position, Vector3 direction, float radius)
        {
            Stack<Presenter> idle = GetIdleStack(prefab);
            Presenter presenter = null;
            while (idle != null && idle.TryPop(out Presenter candidate))
            {
                if (candidate.Root == null) { continue; }
                presenter = candidate;
                break;
            }
            presenter ??= CreateVisual(prefab, idle);
            presenter.Root.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction));
            if (presenter.Sphere != null) { presenter.Sphere.localScale = Vector3.one * (2f * radius); }
            presenter.State?.PrepareForReuse();
            return presenter;
        }

        internal void Prewarm(GameObject prefab, int count)
        {
            if (!_prewarmed.Add(prefab)) { return; }
            Stack<Presenter> idle = GetIdleStack(prefab);
            if (idle == null) { return; }
            int target = Mathf.Min(count, PooledCombatVisual3D.k_MaxIdlePerPrefab);
            while (idle.Count < target) { idle.Push(CreateVisual(prefab, idle)); }
        }

        private Stack<Presenter> GetIdleStack(GameObject prefab)
        {
            if (prefab == null) { return _spheres; }
            if (!_prefabs.TryGetValue(prefab, out Stack<Presenter> idle))
            {
                // null も保存し、初期化契約のないPrefabは次の発射で調べ直さない。
                idle = PooledCombatVisual3D.SupportsPrefab(prefab, disablePhysics: true) ? new Stack<Presenter>() : null;
                _prefabs.Add(prefab, idle);
            }
            return idle;
        }

        internal void Return(Presenter presenter)
        {
            if (presenter.Root == null) { return; }
            presenter.State?.Clear();
            presenter.Root.SetActive(false);
            if (presenter.Root == null) { return; }
            if (presenter.Idle == null || _disposed || presenter.Idle.Count >= PooledCombatVisual3D.k_MaxIdlePerPrefab)
            {
                Object.Destroy(presenter.Root);
                return;
            }
            presenter.Idle.Push(presenter);
        }

        internal void Dispose()
        {
            _disposed = true;
            DestroyIdle(_spheres);
            foreach (Stack<Presenter> idle in _prefabs.Values)
            {
                if (idle != null) { DestroyIdle(idle); }
            }
            _prefabs.Clear();
            _prewarmed.Clear();
        }

        private static void DestroyIdle(Stack<Presenter> idle)
        {
            while (idle.TryPop(out Presenter presenter))
            {
                if (presenter.Root != null) { Object.Destroy(presenter.Root); }
            }
        }

        private Presenter CreateVisual(GameObject prefab, Stack<Presenter> idle)
        {
            GameObject root = new("[Projectile 3D]");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, _scene);
            if (prefab == null)
            {
                GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                sphere.GetComponent<Collider>().enabled = false;
                sphere.transform.SetParent(root.transform, false);
                return new Presenter(root, sphere.transform, _spheres);
            }

            GameObject visual = Object.Instantiate(prefab, root.transform, false);
            visual.GetComponentsInChildren(true, _colliders);
            foreach (Collider collider in _colliders) { collider.enabled = false; }
            _colliders.Clear();
            visual.GetComponentsInChildren(true, _bodies);
            foreach (Rigidbody body in _bodies)
            {
                body.isKinematic = true;
                body.detectCollisions = false;
            }
            _bodies.Clear();
            PooledCombatVisual3D state = idle != null ? new PooledCombatVisual3D(visual, oneShot: false) : null;
            return new Presenter(root, null, idle, state);
        }
    }
}
