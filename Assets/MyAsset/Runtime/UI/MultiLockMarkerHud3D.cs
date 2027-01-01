using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class MultiLockMarkerHud3D : MonoBehaviour
    {
        private const float LockMarkerSize = 24f;
        private static readonly Color LockMarkerColor = new Color(1f, 0.84f, 0.4f);

        [SerializeField] private CharacterActor3D character;

        private readonly VisualElement[] _markers = new VisualElement[ActionTargetSelection.MaxTargets];
        private UIDocument _document;
        private VisualElement _root;
        private VisualElement _focus;
        private VisualElement _aim;
        private Label _count;
        private int _shownCount = -1, _shownLimit;
        private PlayerCharacterInput3D _input;

        private void Awake()
        {
            _document = GetComponent<UIDocument>();
            if (character != null) { _input = character.GetComponent<PlayerCharacterInput3D>(); }
        }

        private void OnDisable()
        {
            for (int i = 0; i < _markers.Length; i++)
            {
                _markers[i]?.RemoveFromHierarchy();
                _markers[i] = null;
            }
            _focus?.RemoveFromHierarchy();
            _focus = null;
            _aim?.RemoveFromHierarchy();
            _aim = null;
            _count = null;
            _root = null;
        }

        private void LateUpdate()
        {
            VisualElement root = _document.rootVisualElement;
            if (root == null || root.panel == null) { return; }
            if (_root != root)
            {
                _root = root;
                _aim?.RemoveFromHierarchy();
                _aim = new VisualElement { name = "aim-overlay", pickingMode = PickingMode.Ignore };
                _aim.style.position = Position.Absolute;
                _aim.style.top = _aim.style.left = _aim.style.right = _aim.style.bottom = 0f;
                _aim.generateVisualContent += DrawAim;
                _count = new Label { name = "aim-count", pickingMode = PickingMode.Ignore };
                _count.style.position = Position.Absolute;
                _count.style.width = 68f;
                _count.style.unityTextAlign = TextAnchor.MiddleCenter;
                _count.style.fontSize = 16f;
                _count.style.color = LockMarkerColor;
                _count.style.backgroundColor = new Color(.03f, .04f, .07f, .8f);
                _aim.Add(_count);
                _shownCount = -1;
                _root.Add(_aim);
                _focus?.RemoveFromHierarchy();
                _focus = CreateMultiLockMarker();
                _focus.name = "camera-lock";
                _focus.style.width = _focus.style.height = 12f;
                _focus.style.backgroundColor = new Color(.65f, .96f, 1f);
                Color shadow = new Color(.04f, .14f, .2f);
                _focus.style.borderLeftColor = _focus.style.borderRightColor = shadow;
                _focus.style.borderTopColor = _focus.style.borderBottomColor = shadow;
                _root.Add(_focus);
                for (int i = 0; i < _markers.Length; i++)
                {
                    _markers[i]?.RemoveFromHierarchy();
                    _markers[i] = CreateMultiLockMarker();
                    _root.Add(_markers[i]);
                }
            }

            Camera camera = _input != null ? _input.GameplayCamera : null;
            bool aiming = camera != null && _input.IsAiming;
            _aim.style.display = aiming ? DisplayStyle.Flex : DisplayStyle.None;
            if (aiming)
            {
                _aim.MarkDirtyRepaint();
                _count.style.display = _input.HasAimRing ? DisplayStyle.Flex : DisplayStyle.None;
                if (_input.HasAimRing)
                {
                    int n = _input.MultiLockTargets.Count;
                    int limit = _input.LockLimit;
                    if (n != _shownCount || limit != _shownLimit)
                    {
                        _shownCount = n;
                        _shownLimit = limit;
                        _count.text = $"{n} / {limit}";
                    }
                    Vector2 pos = ToLocal(camera.pixelRect.center - Vector2.up * _input.RingRadius(camera));
                    _count.style.translate = new Translate(pos.x - 34f, pos.y + 6f, 0f);
                }
            }
            if (!aiming && camera != null && _input.CameraLockTarget.IsValid
                && PlayerCharacterInput3D.TryGetMarkPosition(_input.CameraLockTarget, out Vector3 point)
                && PlayerCharacterInput3D.TryProjectMark(camera, point, out Vector2 focusScreen))
            {
                PlaceMultiLockMarker(_root, _focus, focusScreen, 12f);
            }
            else if (_focus.style.display.value != DisplayStyle.None) { _focus.style.display = DisplayStyle.None; }

            IReadOnlyList<ActorRef> targets = _input != null ? _input.MultiLockTargets : null;
            for (int i = 0; i < _markers.Length; i++)
            {
                VisualElement marker = _markers[i];
                if (camera == null || targets == null || i >= targets.Count
                    || !PlayerCharacterInput3D.TryGetMarkPosition(targets[i], out Vector3 world)
                    || !PlayerCharacterInput3D.TryProjectMark(camera, world, out Vector2 screen))
                {
                    if (marker.style.display.value != DisplayStyle.None) { marker.style.display = DisplayStyle.None; }
                    continue;
                }
                PlaceMultiLockMarker(_root, marker, screen);
            }
        }

        private Vector2 ToLocal(Vector2 screen) => _aim.WorldToLocal(RuntimePanelUtils.ScreenToPanel(
            _aim.panel, new Vector2(screen.x, Screen.height - screen.y)));

        private void DrawAim(MeshGenerationContext context)
        {
            if (_input == null || !_input.IsAiming || _input.GameplayCamera == null) { return; }
            Camera camera = _input.GameplayCamera;
            Vector2 screen = camera.pixelRect.center;
            Vector2 center = ToLocal(screen);
            Painter2D p = context.painter2D;
            bool ring = _input.HasAimRing;
            Vector3 point = default;
            float radius = 0f;
            bool valid = ring || _input.TryPreviewImpact(out point, out radius);
            Circle(p, center, 6f, 1f, Color.black, 4f);
            Circle(p, center, 6f, 1f, valid ? Color.white : Color.red, 2f);
            if (ring)
            {
                float size = ToLocal(screen + Vector2.right * _input.RingRadius(camera)).x - center.x;
                Circle(p, center, size, 1f, new Color(.06f, .09f, .12f, .7f), 4f);
                Circle(p, center, size, 1f, new Color(.6f, .9f, 1f, .9f), 2f);
                foreach (var pair in _input.CaptureTimes)
                {
                    if (!PlayerCharacterInput3D.TryGetMarkPosition(pair.Key, out Vector3 body)
                        || !PlayerCharacterInput3D.TryProjectMark(camera, body, out Vector2 mark)) { continue; }
                    Vector2 pos = ToLocal(mark);
                    Circle(p, pos, 12f, 1f, new Color(.05f, .07f, .1f, .8f), 4f);
                    Circle(p, pos, 12f, pair.Value / _input.LockSeconds, LockMarkerColor, 3f);
                }
            }
            else if (valid && PlayerCharacterInput3D.TryProjectMark(camera, point, out Vector2 impact))
            {
                Vector2 edge = camera.WorldToScreenPoint(point + camera.transform.right * radius);
                Vector2 pos = ToLocal(impact);
                Circle(p, pos, 3f, 1f, LockMarkerColor, 3f);
                if (radius > 0f) { Circle(p, pos, Vector2.Distance(pos, ToLocal(edge)), 1f, LockMarkerColor, 2f); }
            }
        }

        private static void Circle(Painter2D painter, Vector2 center, float radius, float progress, Color color, float width)
        {
            painter.strokeColor = color;
            painter.lineWidth = width;
            painter.BeginPath();
            painter.Arc(center, radius, -90f, -90f + 360f * progress);
            painter.Stroke();
        }

        internal static VisualElement CreateMultiLockMarker()
        {
            VisualElement marker = new VisualElement
            {
                pickingMode = PickingMode.Ignore,
                usageHints = UsageHints.DynamicTransform
            };
            marker.style.position = Position.Absolute;
            marker.style.left = 0;
            marker.style.top = 0;
            marker.style.display = DisplayStyle.None;
            marker.style.width = LockMarkerSize;
            marker.style.height = LockMarkerSize;
            marker.style.borderTopWidth = marker.style.borderBottomWidth = 2f;
            marker.style.borderLeftWidth = marker.style.borderRightWidth = 2f;
            marker.style.borderTopColor = marker.style.borderBottomColor = LockMarkerColor;
            marker.style.borderLeftColor = marker.style.borderRightColor = LockMarkerColor;
            marker.style.borderTopLeftRadius = marker.style.borderTopRightRadius = LockMarkerSize / 2f;
            marker.style.borderBottomLeftRadius = marker.style.borderBottomRightRadius = LockMarkerSize / 2f;
            return marker;
        }

        internal static void PlaceMultiLockMarker(VisualElement root, VisualElement marker, Vector2 screen, float size = LockMarkerSize)
        {
            Vector2 panel = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screen.x, Screen.height - screen.y));
            Vector2 position = root.WorldToLocal(panel);
            marker.style.translate = new Translate(position.x - size / 2f, position.y - size / 2f, 0f);
            if (marker.style.display.value != DisplayStyle.Flex) { marker.style.display = DisplayStyle.Flex; }
        }
    }
}
