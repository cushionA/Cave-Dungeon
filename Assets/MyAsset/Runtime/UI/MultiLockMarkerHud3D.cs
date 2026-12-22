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
            _root = null;
        }

        private void LateUpdate()
        {
            VisualElement root = _document.rootVisualElement;
            if (root == null || root.panel == null) { return; }
            if (_root != root)
            {
                _root = root;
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
            if (camera != null && _input.CameraLockTarget.IsValid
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
