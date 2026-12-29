using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>全体マップのピン。平面図の上でカーソルを動かし、決定で置く・外す。</summary>
    public sealed partial class ExpeditionWorldMap3D
    {
        private const float k_MinCursorStep = 1f;
        private const float k_ChartStep = 6f;

        private VisualElement _pinLayer;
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
            _cursorPoint = TryGetKnightPoint(out Vector2 knightPoint) ? knightPoint
                : _currentArea >= 0 ? areas[_currentArea].shape.bounds.center : _world.center;
            _cursorPoint = MapProjection.Clamp(_world, _cursorPoint);
        }

        private void RenderPins(VisualElement chart)
        {
            _pinLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            _pinLayer.StretchToParentSize();
            chart.Add(_pinLayer);
            _cursor = new VisualElement { name = "map-cursor", pickingMode = PickingMode.Ignore };
            _cursor.AddToClassList("map-cursor");
            _cursor.RegisterCallback<GeometryChangedEvent>(OnCursorMoved);
            chart.Add(_cursor);
            RefreshPins();
        }

        private void OnCursorMoved(GeometryChangedEvent evt)
        {
            _cursor.schedule.Execute(ScrollToCursor);
        }

        private void ScrollToCursor() => _cursor?.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(_cursor);

        private void RefreshPins()
        {
            _pinLayer.Clear();
            MapPins pins = GameManager.MapPins;
            int count = pins != null ? pins.Count : 0;
            for (int i = 0; i < count; i++)
            {
                Vector2 pin = pins.Get(i);
                VisualElement mark = new VisualElement { name = $"map-pin-{i}", pickingMode = PickingMode.Ignore };
                mark.AddToClassList("map-pin");
                mark.style.left = PercentX(pin.x);
                mark.style.top = PercentFromNorth(pin.y);
                _pinLayer.Add(mark);
            }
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
            VisualElement chart = (VisualElement)evt.currentTarget;
            chart.focusController?.IgnoreEvent(evt);
            evt.StopPropagation();
            // 1m が表示上の1単位に満たない遠征では、縮尺に合わせて移動量を増やす。
            bool horizontal = step.x != 0f;
            float extent = horizontal ? _world.width : _world.height;
            float length = horizontal ? chart.contentRect.width : chart.contentRect.height;
            float distance = length > 0f && extent > length ? k_ChartStep * extent / length : k_MinCursorStep;
            _cursorPoint = MapProjection.Clamp(_world, _cursorPoint + step * distance);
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
            int near = FindVisiblePin(pins);
            string message = null;
            if (near >= 0) { pins.RemoveAt(near); }
            else if (!pins.TryAdd(_cursorPoint)) { message = $"ピンは{MapPins.k_Capacity}個まで置けます"; }
            _isMinimapDirty = true;
            RefreshPins();
            if (message != null) { ShowPinStatus(message); }
        }

        private int FindVisiblePin(MapPins pins)
        {
            Vector2 fraction = MapProjection.ToFraction(_world, _cursorPoint);
            Vector2 point = _pinLayer.LocalToWorld(Vector2.Scale(fraction, _pinLayer.contentRect.size));
            int nearest = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < pins.Count; i++)
            {
                // 同じフレームに再決定したときは、まだマークのレイアウトが確定していない。
                if (pins.Get(i) == _cursorPoint) { return i; }
                if (i >= _pinLayer.childCount) { break; }
                VisualElement mark = _pinLayer[i];
                if (!mark.ContainsPoint(mark.WorldToLocal(point))) { continue; }
                float distance = (mark.worldBound.center - point).sqrMagnitude;
                if (distance < best) { best = distance; nearest = i; }
            }
            return nearest;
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
