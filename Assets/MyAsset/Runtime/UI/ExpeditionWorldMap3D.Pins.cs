using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>全体マップのピン。平面図の上でカーソルを動かし、決定で置く・外す。</summary>
    public sealed partial class ExpeditionWorldMap3D
    {
        /// <summary>十字キー1回でカーソルが動く距離（メートル）。</summary>
        private const float k_CursorStep = 1f;
        /// <summary>この距離以内のピンは、置く代わりに外す（メートル）。</summary>
        private const float k_PinPickRadius = 1.5f;

        private VisualElement _cursor;
        private Label _pinStatus;
        private Vector2 _cursorPoint;

        private void BindPinControls(VisualElement view)
        {
            VisualElement chart = view.Q("map-chart");
            chart.focusable = true;
            chart.pickingMode = PickingMode.Position;
            chart.RegisterCallback<NavigationMoveEvent>(OnChartMove);
            chart.RegisterCallback<NavigationSubmitEvent>(OnChartSubmit);
            chart.RegisterCallback<PointerDownEvent>(OnChartPointerDown);
            _pinStatus = view.Q<Label>("map-pin-status");
            _cursorPoint = TryGetKnightPoint(out Vector2 knightPoint) ? knightPoint : _world.center;
            _cursorPoint = MapProjection.Clamp(_world, _cursorPoint);
        }

        private void RenderPins(VisualElement chart)
        {
            MapPins pins = GameManager.MapPins;
            int count = pins != null ? pins.Count : 0;
            for (int i = 0; i < count; i++)
            {
                Vector2 pin = pins.Get(i);
                VisualElement mark = new VisualElement { name = $"map-pin-{i}", pickingMode = PickingMode.Ignore };
                mark.AddToClassList("map-pin");
                mark.style.left = PercentX(pin.x);
                mark.style.top = PercentFromNorth(pin.y);
                chart.Add(mark);
            }
            _cursor = new VisualElement { name = "map-cursor", pickingMode = PickingMode.Ignore };
            _cursor.AddToClassList("map-cursor");
            chart.Add(_cursor);
            PositionCursor();
            ShowPinStatus(null);
        }

        private void OnChartMove(NavigationMoveEvent evt)
        {
            Vector2 step = evt.direction switch
            {
                NavigationMoveEvent.Direction.Up => Vector2.up,
                NavigationMoveEvent.Direction.Down => Vector2.down,
                NavigationMoveEvent.Direction.Left => Vector2.left,
                NavigationMoveEvent.Direction.Right => Vector2.right,
                _ => Vector2.zero,
            };
            if (step == Vector2.zero || _cursor == null) { return; }
            ((VisualElement)evt.currentTarget).focusController?.IgnoreEvent(evt);
            evt.StopPropagation();
            _cursorPoint = MapProjection.Clamp(_world, _cursorPoint + step * k_CursorStep);
            PositionCursor();
        }

        private void OnChartSubmit(NavigationSubmitEvent evt)
        {
            evt.StopPropagation();
            TogglePinAtCursor();
        }

        private void OnChartPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || _cursor == null) { return; }
            VisualElement chart = (VisualElement)evt.currentTarget;
            Rect area = chart.contentRect;
            if (area.width <= 0f || area.height <= 0f) { return; }
            Vector2 fraction = new Vector2(evt.localPosition.x / area.width, evt.localPosition.y / area.height);
            _cursorPoint = MapProjection.Clamp(_world, MapProjection.FromFraction(_world, fraction));
            chart.Focus();
            evt.StopPropagation();
            TogglePinAtCursor();
        }

        private void TogglePinAtCursor()
        {
            MapPins pins = GameManager.MapPins;
            if (_overlay == null || pins == null || !CanKeepOpen()) { return; }
            int near = pins.FindNearest(_cursorPoint, k_PinPickRadius);
            string message = null;
            if (near >= 0) { pins.RemoveAt(near); }
            else if (!pins.TryAdd(_cursorPoint)) { message = $"ピンは{MapPins.k_Capacity}個まで置けます"; }
            _isMinimapDirty = true;
            Render();
            if (message != null) { ShowPinStatus(message); }
        }

        private void PositionCursor()
        {
            _cursor.style.left = PercentX(_cursorPoint.x);
            _cursor.style.top = PercentFromNorth(_cursorPoint.y);
        }

        private void ShowPinStatus(string message)
        {
            if (_pinStatus == null) { return; }
            int count = GameManager.MapPins != null ? GameManager.MapPins.Count : 0;
            _pinStatus.text = message ?? $"十字キーで場所を選び、決定でピンを置く・外す（{count}/{MapPins.k_Capacity}）";
        }

        private bool TryGetKnightPoint(out Vector2 point)
        {
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null || knight == null || !spatial.TryGetSampled(knight.Actor, out ActorPose3D pose, out _, out _))
            {
                point = default;
                return false;
            }
            point = new Vector2(pose.feet.x, pose.feet.z);
            return true;
        }
    }
}
