using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>予備動作から着弾まで、実際に支えていた床と接触面を保持する。</summary>
    internal readonly partial struct GroundAttack3D
    {
        private const float k_PlaneTolerance = 0.08f;
        private const float k_MinimumNormalAlignment = 0.9f;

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
        public float Radius => _radius;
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

        internal static bool TryBelow(CharacterActor3D owner, Vector3 point, float range, float radius,
            out GroundAttack3D impact)
        {
            impact = default;
            PhysicsScene world = owner.gameObject.scene.GetPhysicsScene();
            Vector3 offset = point - owner.Motor.FeetPosition;
            offset.y = 0f;
            if (offset.sqrMagnitude > range * range || !world.Raycast(point + Vector3.up * k_PlaneTolerance,
                Vector3.down, out RaycastHit hit, range + k_PlaneTolerance, LayerMask.GetMask("Ground"),
                QueryTriggerInteraction.Ignore) || hit.normal.y < .7f) { return false; }
            impact = new GroundAttack3D(hit.collider, world, hit.point, hit.normal, radius);
            return impact.IsValid;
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

        private static Ray ProbeRay(Vector3 point, Vector3 normal) =>
            new Ray(point + normal * k_PlaneTolerance, -normal);

#if UNITY_INCLUDE_TESTS
        [AutoStaticsCleanup]
        internal static int SurfaceProbeCount { get; private set; }
#endif

        private static bool TryProbeSurface(Collider surface, Ray ray, Vector3 normal, out RaycastHit hit)
        {
#if UNITY_INCLUDE_TESTS
            SurfaceProbeCount++;
#endif
            return surface.Raycast(ray, out hit, 2f * k_PlaneTolerance) && Vector3.Dot(hit.normal, normal) > k_MinimumNormalAlignment;
        }
    }
}
