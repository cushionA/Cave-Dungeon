using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>3Dの騎士に向かう明示ロック弾を、操作カメラの画面端に表示する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class ProjectileLockWarningHud3D : MonoBehaviour
    {
        [SerializeField] private CharacterActor3D character;
        [SerializeField, Min(0f)] private float projectileWarningRadius = ProjectileSpatialIndex.DefaultQueryRadius;

        private readonly List<ProjectileLockWarning> _warnings = new List<ProjectileLockWarning>(4);
        private UIDocument _document;
        private PlayerCharacterInput3D _input;
        private VisualElement _root;
        private ProjectileWarningOverlay _overlay;

        private void Awake()
        {
            _document = GetComponent<UIDocument>();
            _input = character != null ? character.GetComponent<PlayerCharacterInput3D>() : null;
        }

        private void OnEnable() => BindOverlay();

        private void OnDisable()
        {
            _overlay?.RemoveFromHierarchy();
            _overlay = null;
            _root = null;
            _warnings.Clear();
        }

        private void LateUpdate()
        {
            if (!BindOverlay()) { return; }

            ActorRef target = character != null && character.isActiveAndEnabled ? character.Actor : default;
            Camera camera = _input != null ? _input.GameplayCamera : Camera.main;
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            if (target.IsValid && camera != null && projectiles != null)
            {
                projectiles.CollectLockWarnings(target, _warnings, projectileWarningRadius);
            }
            else
            {
                _warnings.Clear();
            }

            _overlay.UpdateWarnings(camera, _warnings);
        }

        private bool BindOverlay()
        {
            VisualElement root = _document.isActiveAndEnabled ? _document.rootVisualElement : null;
            if (ReferenceEquals(root, _root)) { return _overlay != null; }
            _overlay?.RemoveFromHierarchy();
            _root = root;
            if (root == null)
            {
                _overlay = null;
                return false;
            }
            _overlay ??= new ProjectileWarningOverlay();
            root.Add(_overlay);
            return true;
        }
    }

    internal sealed class ProjectileWarningOverlay : VisualElement
    {
        private static readonly Color ArcColor = new Color32(247, 64, 61, 255);
        private static readonly Color ArcOutlineColor = new Color32(39, 10, 15, 230);

        private const float k_EdgeInset = 22f;
        private const float k_ArcRadius = 50f;
        private const float k_ArcHalfAngle = 20f;
        private const float k_ArcWidth = 5f;
        private const float k_ArcOutlineWidth = 9f;
        private const float k_CameraAxisTolerance = 0.000001f;
        private const float k_ArcCenter = k_ArcRadius + k_ArcOutlineWidth;
        private const int k_InitialArcCount = 4;

        private readonly List<Vector2> _directions = new List<Vector2>(k_InitialArcCount);
        private Rect _viewport;
        private int _visibleArcCount;

        internal IReadOnlyList<Vector2> Directions => _directions;

        internal ProjectileWarningOverlay()
        {
            name = "projectile-lock-warnings";
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = 0;
            style.top = 0;
            style.right = 0;
            style.bottom = 0;
            for (int i = 0; i < k_InitialArcCount; i++) { Add(CreateArc()); }
            RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        }

        internal void UpdateWarnings(Camera camera, List<ProjectileLockWarning> warnings)
        {
            _directions.Clear();
            if (camera != null)
            {
                _viewport = camera.rect;
                Transform cameraTransform = camera.transform;
                foreach (ProjectileLockWarning warning in warnings)
                {
                    Vector2 direction = ProjectWarningDirection(cameraTransform, warning.FromTarget);
                    if (direction != Vector2.zero) { _directions.Add(direction); }
                }
            }
            // The projectile manager has no warning limit. Keep extra arcs after a new peak.
            while (childCount < _directions.Count) { Add(CreateArc()); }
            UpdateArcTransforms();
        }

        internal static Vector2 ProjectWarningDirection(Transform cameraTransform, Vector3 fromTarget)
        {
            Vector3 cameraBearing = cameraTransform.InverseTransformDirection(fromTarget);
            Vector2 direction = new Vector2(cameraBearing.x, -cameraBearing.y);
            if (direction.sqrMagnitude > k_CameraAxisTolerance * fromTarget.sqrMagnitude)
            {
                return direction.normalized;
            }

            // Directly towards or away from the view, keep the warning on the vertical edge.
            if (cameraBearing.z > 0f) { return Vector2.down; }
            return cameraBearing.z < 0f ? Vector2.up : Vector2.zero;
        }

        private void OnGeometryChanged(GeometryChangedEvent evt) => UpdateArcTransforms();

        private void UpdateArcTransforms()
        {
            Rect bounds = contentRect;
            Rect viewport = new Rect(
                bounds.x + _viewport.x * bounds.width,
                bounds.y + (1f - _viewport.yMax) * bounds.height,
                _viewport.width * bounds.width,
                _viewport.height * bounds.height);
            Vector2 inset = viewport.size * 0.5f - Vector2.one * k_EdgeInset;
            int visibleCount = inset.x > 0f && inset.y > 0f ? _directions.Count : 0;
            for (int i = _visibleArcCount; i < visibleCount; i++) { this[i].style.display = DisplayStyle.Flex; }
            for (int i = visibleCount; i < _visibleArcCount; i++) { this[i].style.display = DisplayStyle.None; }
            _visibleArcCount = visibleCount;

            for (int i = 0; i < visibleCount; i++)
            {
                // Intersect the warning bearing with the inset viewport rectangle.
                Vector2 direction = _directions[i];
                float distanceToEdge = 1f / Mathf.Max(Mathf.Abs(direction.x) / inset.x, Mathf.Abs(direction.y) / inset.y);
                Vector2 arcCenter = viewport.center + direction * (distanceToEdge - k_ArcRadius);
                float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
                VisualElement arc = this[i];
                arc.style.translate = new Translate(arcCenter.x - k_ArcCenter, arcCenter.y - k_ArcCenter, 0f);
                arc.style.rotate = new Rotate(new Angle(angle));
            }
        }

        private static VisualElement CreateArc()
        {
            VisualElement arc = new VisualElement
            {
                pickingMode = PickingMode.Ignore,
                usageHints = UsageHints.DynamicTransform
            };
            arc.style.position = Position.Absolute;
            arc.style.left = 0f;
            arc.style.top = 0f;
            arc.style.width = k_ArcCenter * 2f;
            arc.style.height = k_ArcCenter * 2f;
            arc.style.display = DisplayStyle.None;
            arc.generateVisualContent += DrawWarning;
            return arc;
        }

        private static void DrawWarning(MeshGenerationContext context)
        {
            Painter2D painter = context.painter2D;
            painter.lineCap = LineCap.Round;
            painter.BeginPath();
            painter.Arc(new Vector2(k_ArcCenter, k_ArcCenter), k_ArcRadius, -k_ArcHalfAngle, k_ArcHalfAngle);
            painter.lineWidth = k_ArcOutlineWidth;
            painter.strokeColor = ArcOutlineColor;
            painter.Stroke();
            painter.lineWidth = k_ArcWidth;
            painter.strokeColor = ArcColor;
            painter.Stroke();
        }
    }
}
