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

            internal Presenter(GameObject root, Transform sphere, Stack<Presenter> idle)
            {
                Root = root;
                Sphere = sphere;
                Idle = idle;
            }
        }

        private readonly Scene _scene;
        private readonly Stack<Presenter> _spheres = new();
        private readonly Dictionary<GameObject, Stack<Presenter>> _prefabs = new();
        private bool _disposed;

        internal ProjectileVisualPool3D(Scene scene) => _scene = scene;

        internal Presenter Rent(GameObject prefab, Vector3 position, Vector3 direction, float radius)
        {
            Stack<Presenter> idle = _spheres;
            if (prefab != null) { _prefabs.TryGetValue(prefab, out idle); }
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
            return presenter;
        }

        internal void Return(Presenter presenter)
        {
            if (presenter.Root == null) { return; }
            presenter.Root.SetActive(false);
            if (presenter.Root == null) { return; }
            if (presenter.Idle == null || _disposed)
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
            foreach (Stack<Presenter> idle in _prefabs.Values) { DestroyIdle(idle); }
            _prefabs.Clear();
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
            // スクリプト、軌跡、パーティクル等の固有状態は初期化契約がない。従来どおり一発ごとに複製する。
            bool reusable = true;
            foreach (Component component in visual.GetComponentsInChildren<Component>(true))
            {
                switch (component)
                {
                    case Transform:
                    case MeshFilter:
                    case MeshRenderer:
                    case SpriteRenderer:
                        break;
                    case Collider collider:
                        collider.enabled = false;
                        break;
                    case Collider2D collider2D:
                        collider2D.enabled = false;
                        break;
                    case Rigidbody body:
                        body.isKinematic = true;
                        body.detectCollisions = false;
                        break;
                    case Rigidbody2D body2D:
                        body2D.simulated = false;
                        break;
                    default:
                        reusable = false;
                        break;
                }
            }
            if (reusable && idle == null)
            {
                idle = new Stack<Presenter>();
                _prefabs.Add(prefab, idle);
            }
            return new Presenter(root, null, reusable ? idle : null);
        }
    }
}
