using Array = System.Array;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>予備動作から着弾まで、実際に支えていた床と接触面を保持する。</summary>
    internal readonly struct GroundAttack3D
    {
        private const float k_PlaneTolerance = 0.08f;
        private const float k_MinimumNormalAlignment = 0.9f;
        private const int k_WarningResolution = 64;
        private const int k_WarningSortingOrder = 5;

        // ShowWarning runs on the main thread. SetPixels32 copies this scratch buffer into each texture.
        private static readonly Color32[] s_Pixels = new Color32[k_WarningResolution * k_WarningResolution];
        private static readonly Color32 s_Fill = new Color32(255, 37, 34, 55);
        private static readonly Color32 s_Outline = new Color32(255, 37, 34, 215);
        private static readonly int[] s_FirstDiskColumn = BuildDiskRows();

        private readonly Collider _surface;
        private readonly PhysicsScene _world;
        private readonly Vector3 _localCenter;
        private readonly Quaternion _localRotation;
        private readonly float _radius;

        private GroundAttack3D(Collider surface, PhysicsScene world, Vector3 point, Vector3 normal, float radius)
        {
            Transform frame = surface.transform;
            _surface = surface;
            _world = world;
            _localCenter = frame.InverseTransformPoint(point);
            Vector3 up = Vector3.ProjectOnPlane(Vector3.forward, normal);
            if (up.sqrMagnitude < 0.001f) { up = Vector3.ProjectOnPlane(Vector3.right, normal); }
            _localRotation = Quaternion.Inverse(frame.rotation) * Quaternion.LookRotation(normal, up);
            _radius = radius;
        }

        public Collider Surface => _surface;
        public Vector3 Center => _surface != null ? _surface.transform.TransformPoint(_localCenter) : default;
        public Vector3 Normal => Rotation * Vector3.forward;
        internal Quaternion Rotation => _surface != null ? _surface.transform.rotation * _localRotation : Quaternion.identity;
        internal bool IsValid => _surface != null && _surface.enabled && _surface.gameObject.activeInHierarchy
            && _world.IsValid() && _surface.gameObject.scene.GetPhysicsScene() == _world;

        public static bool TryCreate(CharacterActor3D caster, float radius, out GroundAttack3D floor)
        {
            floor = default;
            if (caster == null || caster.Motor == null || !caster.IsAlive || !(radius > 0f) || float.IsInfinity(radius))
            {
                return false;
            }
            CharacterMotor3D.GroundContact ground = caster.Motor.Ground;
            PhysicsScene world = caster.gameObject.scene.GetPhysicsScene();
            if (!ground.IsGrounded || ground.Normal.sqrMagnitude < 0.01f
                || ground.Surface.gameObject.scene.GetPhysicsScene() != world)
            {
                return false;
            }
            floor = new GroundAttack3D(ground.Surface, world, ground.Point, ground.Normal.normalized, radius);
            return floor.IsValid;
        }

        public static bool TryCreateAhead(CharacterActor3D caster, float aimRange, float radius, out GroundAttack3D impact)
        {
            impact = default;
            if (!(aimRange > 0f) || float.IsInfinity(aimRange) || !TryCreate(caster, radius, out GroundAttack3D floor))
            {
                return false;
            }

            Vector3 normal = floor.Normal;
            Vector3 forward = Vector3.ProjectOnPlane(caster.Motor.Facing, normal).normalized;
            if (forward.sqrMagnitude == 0f) { return false; }
            Ray ray = ProbeRay(floor.Center + forward * aimRange, normal);
            if (!TryProbeSurface(floor.Surface, ray, normal, out RaycastHit hit))
            {
                // 照準面の近くで高さと傾きが合う床だけを候補にする。
                int layer = 1 << floor.Surface.gameObject.layer;
                if (!floor._world.Raycast(ray.origin, ray.direction, out hit, 2f * k_PlaneTolerance,
                    layer, QueryTriggerInteraction.Ignore) || Vector3.Dot(hit.normal, normal) <= k_MinimumNormalAlignment)
                {
                    return false;
                }
            }

            impact = new GroundAttack3D(hit.collider, floor._world, hit.point, hit.normal, radius);
            return impact.IsValid;
        }

        public bool BelongsTo(PhysicsScene world) => _world == world && IsValid;

        public bool Contains(CharacterActor3D target)
        {
            if (target == null || !target.IsAlive || target.Motor == null
                || !BelongsTo(target.gameObject.scene.GetPhysicsScene()))
            {
                return false;
            }

            CharacterMotor3D.GroundContact ground = target.Motor.Ground;
            return ground.Surface == _surface && ContainsPoint(ground.Point, ground.Normal);
        }

        internal bool IsLandingContact(in RaycastHit hit) =>
            IsValid && hit.collider == _surface && ContainsPoint(hit.point, hit.normal);

        private bool ContainsPoint(Vector3 point, Vector3 surfaceNormal)
        {
            Vector3 delta = point - Center;
            Vector3 normal = Normal;
            float height = Vector3.Dot(delta, normal);
            return Mathf.Abs(height) <= k_PlaneTolerance
                && Vector3.Dot(surfaceNormal, normal) > k_MinimumNormalAlignment
                && (delta - normal * height).sqrMagnitude <= _radius * _radius;
        }

        public GameObject ShowWarning()
        {
            if (!IsValid) { return null; }
            Scene floorScene = _surface.gameObject.scene;
            if (!floorScene.isLoaded) { return null; }

            GameObject warning = new GameObject("[Ground Impact Warning 3D]");
            warning.SetActive(false);
            try
            {
                SceneManager.MoveGameObjectToScene(warning, floorScene);
            }
            catch (System.ArgumentException)
            {
                // 床のコライダーが残っていても、Unity はアンロード中の移動を拒否する。
                Object.Destroy(warning);
                return null;
            }

            Texture2D texture = CreateWarningTexture();
            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, k_WarningResolution, k_WarningResolution),
                new Vector2(0.5f, 0.5f), k_WarningResolution, 0, SpriteMeshType.FullRect);
            warning.transform.localScale = Vector3.one * (2f * _radius);
            SpriteRenderer renderer = warning.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sortingOrder = k_WarningSortingOrder;
            warning.AddComponent<GroundAttackWarning3D>().Initialize(this, sprite, texture);
            warning.SetActive(true);
            return warning;
        }

        private static Ray ProbeRay(Vector3 point, Vector3 normal) =>
            new Ray(point + normal * k_PlaneTolerance, -normal);

#if UNITY_INCLUDE_TESTS
        internal static int SurfaceProbeCount { get; private set; }
#endif

        private static bool TryProbeSurface(Collider surface, Ray ray, Vector3 normal, out RaycastHit hit)
        {
#if UNITY_INCLUDE_TESTS
            SurfaceProbeCount++;
#endif
            return surface.Raycast(ray, out hit, 2f * k_PlaneTolerance) && Vector3.Dot(hit.normal, normal) > k_MinimumNormalAlignment;
        }

        private static int[] BuildDiskRows()
        {
            var starts = new int[k_WarningResolution];
            for (int y = 0; y < starts.Length; y++)
            {
                float v = PixelCoordinate(y);
                int x = 0;
                while (PixelCoordinate(x) * PixelCoordinate(x) + v * v > 1f) { x++; }
                starts[y] = x;
            }
            return starts;
        }

        private static float PixelCoordinate(int index) => (index + 0.5f) * (2f / k_WarningResolution) - 1f;

        private Texture2D CreateWarningTexture()
        {
            Array.Clear(s_Pixels, 0, s_Pixels.Length);
            Vector3 center = Center;
            Quaternion rotation = Rotation;
            Vector3 normal = rotation * Vector3.forward;
            Vector3 right = rotation * Vector3.right;
            Vector3 up = rotation * Vector3.up;
            for (int y = 0; y < k_WarningResolution; y++)
            {
                PaintWarningRow(y, center, normal, right, up * PixelCoordinate(y));
            }

            for (int y = 0; y < k_WarningResolution; y++)
            {
                for (int x = 0; x < k_WarningResolution; x++)
                {
                    int index = y * k_WarningResolution + x;
                    if (s_Pixels[index].a == 0) { continue; }
                    if (x == 0 || x == k_WarningResolution - 1 || y == 0 || y == k_WarningResolution - 1
                        || s_Pixels[index - 1].a == 0 || s_Pixels[index + 1].a == 0
                        || s_Pixels[index - k_WarningResolution].a == 0 || s_Pixels[index + k_WarningResolution].a == 0)
                    {
                        s_Pixels[index] = s_Outline;
                    }
                }
            }

            var texture = new Texture2D(k_WarningResolution, k_WarningResolution, TextureFormat.RGBA32, false)
            {
                name = "Ground Impact Warning 3D",
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(s_Pixels);
            texture.Apply();
            return texture;
        }

        private void PaintWarningRow(int y, Vector3 center, Vector3 normal, Vector3 right, Vector3 rowOffset)
        {
            Collider surface = _surface;
            float radius = _radius;
            int row = y * k_WarningResolution;
            int first = s_FirstDiskColumn[y];
            int last = k_WarningResolution - 1 - first;
            if (surface is BoxCollider)
            {
                RaycastHit leftHit = default;
                while (first <= last && !Probe(first, out leftHit)) { first++; }
                if (first > last) { return; }
                s_Pixels[row + first] = s_Fill;

                RaycastHit rightHit = default;
                while (last > first && !Probe(last, out rightHit)) { last--; }
                if (last == first) { return; }
                s_Pixels[row + last] = s_Fill;

                // A box face is convex. The parallel rays between two hits on that face enter it
                // at interpolated distances, inside the very same probe interval.
                if (leftHit.distance > 0f && rightHit.distance > 0f
                    && Vector3.Dot(leftHit.normal, rightHit.normal) > 0.9999f)
                {
                    Array.Fill(s_Pixels, s_Fill, row + first, last - first + 1);
                    return;
                }
                first++;
                last--;
            }

            for (int x = first; x <= last; x++)
            {
                if (Probe(x, out _)) { s_Pixels[row + x] = s_Fill; }
            }

            bool Probe(int x, out RaycastHit hit)
            {
                Vector3 point = center + (right * PixelCoordinate(x) + rowOffset) * radius;
                return TryProbeSurface(surface, ProbeRay(point, normal), normal, out hit);
            }
        }
    }
}
