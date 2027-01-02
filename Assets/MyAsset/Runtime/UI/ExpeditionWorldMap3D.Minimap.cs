using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>
    /// 画面右上のミニマップ。全体マップと同じ区画の平面図を、北を上にして騎士を中心に拡大する。
    /// 騎士の操作中だけ表示し、全体マップやメニューを開いている間は隠す。
    /// </summary>
    public sealed partial class ExpeditionWorldMap3D
    {
        /// <summary>ミニマップに映す範囲の一辺（メートル）。</summary>
        private const float k_MinimapSpan = 30f;
        /// <summary>ミニマップの一辺（px）。</summary>
        private const float k_MinimapSize = 160f;
        private const float k_MinimapMargin = 16f;
        internal const float MinimapInset = k_MinimapSize + 2f * k_MinimapMargin;
        private const float k_MinimapBorder = 2f;
        private const float k_MinimapRadius = 6f;
        private const float k_KnightMarkSize = 12f;
        private const float k_HeadingWidth = 4f;
        private const float k_HeadingLength = 7f;
        private const float k_SisterMarkSize = 9f;
        private const float k_PinMarkSize = 8f;
        private const float k_MinimapScale = k_MinimapSize / k_MinimapSpan;

        private static readonly Color s_MinimapBackground = new Color(0.08f, 0.1f, 0.11f, 0.82f);
        private static readonly Color s_MinimapFrame = new Color(0.5f, 0.56f, 0.57f);
        private static readonly Color s_VisitedFloor = new Color(0.39f, 0.42f, 0.41f);
        private static readonly Color s_VisitedEdge = new Color(0.89f, 0.84f, 0.7f);
        private static readonly Color s_CurrentFloor = new Color(0.45f, 0.36f, 0.22f);
        private static readonly Color s_CurrentEdge = new Color(1f, 0.83f, 0.47f);
        private static readonly Color s_KnightFill = new Color(0.79f, 0.59f, 0.21f);
        private static readonly Color s_MarkEdge = new Color(1f, 0.96f, 0.83f);
        private static readonly Color s_SisterFill = new Color(0.45f, 0.75f, 0.92f);
        private static readonly Color s_PinFill = new Color(0.77f, 0.28f, 0.28f);

        [SerializeField] private bool optionalMinimap;
        private VisualElement _minimap, _minimapWorld, _minimapKnight, _minimapSister;
        private bool _isMinimapDirty = true;
        private Vector2 _minimapCenter = new Vector2(float.NaN, float.NaN);
        private float _minimapHeading = float.NaN;
        private Vector2 _minimapSisterPoint = new Vector2(float.NaN, float.NaN);

        private void UpdateMinimap()
        {
            if (!ShouldShowMinimap())
            {
                if (_minimap != null) { _minimap.style.display = DisplayStyle.None; }
                return;
            }
            // UIDocument を作り直すと前の要素はパネルから外れる。新しいルートに作り直す。
            if (_minimap != null && _minimap.panel == null) { RemoveMinimap(); }
            if (_minimap == null && !TryCreateMinimap()) { return; }
            _minimap.style.display = DisplayStyle.Flex;
            if (_isMinimapDirty) { RenderMinimap(); }

            CharacterSpatialTable spatial = GameManager.Spatial;
            ActorPose3D pose = default;
            bool hasKnight = spatial != null && spatial.TryGetSampled(knight.Actor, out pose, out _, out _);
            _minimapWorld.visible = hasKnight;
            _minimapKnight.visible = hasKnight;
            if (!hasKnight) { return; }

            Vector2 center = new Vector2(pose.feet.x, pose.feet.z);
            if (center != _minimapCenter)
            {
                _minimapCenter = center;
                Vector2 origin = MapProjection.ToWindow(center, k_MinimapSpan, k_MinimapSize, new Vector2(_world.xMin, _world.yMax));
                _minimapWorld.style.translate = new Translate(origin.x, origin.y, 0f);
            }
            float heading = pose.yawRadians * Mathf.Rad2Deg;
            if (heading != _minimapHeading)
            {
                _minimapHeading = heading;
                _minimapKnight.style.rotate = new Rotate(new Angle(heading));
            }
            PositionMinimapSister(spatial);
        }

        private bool ShouldShowMinimap()
            => (!optionalMinimap || ExpeditionDeviceSettings.LongExpeditionMinimap)
                && _overlay == null && _streaming != null && knight != null && knight.IsAlive
                && _input != null && _input.isActiveAndEnabled && _input.inputIsActive && _shortcut != null
                && ReferenceEquals(_input.currentActionMap, _shortcut.actionMap) && !ConversationState.IsActive
                && GameManager.Flags != null && _document != null && _document.isActiveAndEnabled
                && _document.rootVisualElement?.panel != null;

        private bool TryCreateMinimap()
        {
            _minimap = new VisualElement { name = "expedition-minimap", pickingMode = PickingMode.Ignore };
            IStyle frame = _minimap.style;
            frame.position = Position.Absolute;
            frame.top = k_MinimapMargin;
            frame.right = k_MinimapMargin;
            frame.width = k_MinimapSize;
            frame.height = k_MinimapSize;
            frame.overflow = Overflow.Hidden;
            frame.backgroundColor = s_MinimapBackground;
            SetBorder(frame, k_MinimapBorder, s_MinimapFrame);
            SetRadius(frame, k_MinimapRadius);

            _minimapWorld = new VisualElement { name = "minimap-world", pickingMode = PickingMode.Ignore };
            _minimapWorld.style.position = Position.Absolute;
            // 絶対配置の原点は枠線の内側。投影と騎士マークを同じフレーム中央に合わせる。
            _minimapWorld.style.left = -k_MinimapBorder;
            _minimapWorld.style.top = -k_MinimapBorder;
            _minimapWorld.style.width = _world.width * k_MinimapScale;
            _minimapWorld.style.height = _world.height * k_MinimapScale;
            _minimap.Add(_minimapWorld);

            _minimapSister = CreateMark("minimap-sister", k_SisterMarkSize, s_SisterFill, true);

            _minimapKnight = CreateMark("minimap-knight", k_KnightMarkSize, s_KnightFill, true);
            _minimapKnight.style.left = k_MinimapSize * 0.5f - k_MinimapBorder;
            _minimapKnight.style.top = k_MinimapSize * 0.5f - k_MinimapBorder;
            // 向きを示す小さな突起。印ごと回すと、騎士の向いている方角を指す。
            VisualElement heading = new VisualElement { name = "minimap-knight-heading", pickingMode = PickingMode.Ignore };
            heading.style.position = Position.Absolute;
            heading.style.width = k_HeadingWidth;
            heading.style.height = k_HeadingLength;
            heading.style.left = (k_KnightMarkSize - k_HeadingWidth) * 0.5f - k_MinimapBorder;
            heading.style.top = -k_HeadingLength - k_MinimapBorder;
            heading.style.backgroundColor = s_MarkEdge;
            _minimapKnight.Add(heading);
            _minimap.Add(_minimapKnight);

            _document.rootVisualElement.Add(_minimap);
            _isMinimapDirty = true;
            _minimapCenter = new Vector2(float.NaN, float.NaN);
            _minimapHeading = float.NaN;
            return true;
        }

        private void RenderMinimap()
        {
            _isMinimapDirty = false;
            _minimapWorld.Clear();
            FlagManager flags = GameManager.Flags;
            for (int i = 0; i < areas.Length; i++)
            {
                bool current = i == _currentArea;
                if (!current && !flags.GetLocalFlag(areas[i].scenePath, _visitKeys[i])) { continue; }
                bool isReach = LongExpeditionRoute.TryGetIndex(areas[i].shape.areaId, out int reach);
                if (isReach && (_currentArea < 0 || Mathf.Abs(i - _currentArea) > 1)) { continue; }
                Rect bounds = areas[i].shape.bounds;
                VisualElement floor = new VisualElement { name = $"minimap-floor-{i}", pickingMode = PickingMode.Ignore };
                IStyle style = floor.style;
                Vector2 corner = ToMinimapWorld(new Vector2(bounds.xMin, bounds.yMax));
                style.position = Position.Absolute;
                style.left = corner.x;
                style.top = corner.y;
                style.width = bounds.width * k_MinimapScale;
                style.height = bounds.height * k_MinimapScale;
                Color fill = current ? s_CurrentFloor : s_VisitedFloor;
                Color edge = current ? s_CurrentEdge : s_VisitedEdge;
                Rect[] corridors = _areaCorridors != null && i < _areaCorridors.Length ? _areaCorridors[i] : null;
                if (corridors != null && corridors.Length > 0)
                {
                    DrawCorridors(floor, bounds, corridors, fill, edge);
                }
                else if (isReach) { DrawReach(floor, bounds, reach, i - _currentArea, fill, edge); }
                else
                {
                    style.backgroundColor = fill;
                    SetBorder(style, k_MinimapBorder, edge);
                }
                _minimapWorld.Add(floor);
            }
            MapPins pins = GameManager.MapPins;
            int count = pins != null ? pins.Count : 0;
            for (int i = 0; i < count; i++)
            {
                VisualElement pin = CreateMark($"minimap-pin-{i}", k_PinMarkSize, s_PinFill, false);
                Vector2 point = ToMinimapWorld(pins.Get(i));
                pin.style.left = point.x;
                pin.style.top = point.y;
                pin.style.rotate = new Rotate(new Angle(45f));
                _minimapWorld.Add(pin);
            }
            _minimapWorld.Add(_minimapSister);
            _minimapSisterPoint = new Vector2(float.NaN, float.NaN);
        }

        private static void DrawCorridors(VisualElement floor, Rect bounds, Rect[] corridors, Color fill, Color edge)
        {
            const float inset = k_MinimapBorder / k_MinimapScale;
            DrawPass(0f, edge);
            DrawPass(inset, fill);

            void DrawPass(float shrink, Color color)
            {
                for (int i = 0; i < corridors.Length; i++)
                {
                    Rect rect = corridors[i];
                    if (rect.width <= 0f || rect.height <= 0f) { continue; }
                    float s = Mathf.Min(shrink, Mathf.Min(rect.width, rect.height) * 0.45f);
                    float left = rect.xMin + s;
                    float south = rect.yMin + s;
                    float right = rect.xMax - s;
                    float north = rect.yMax - s;
                    VisualElement strip = new VisualElement { pickingMode = PickingMode.Ignore };
                    IStyle style = strip.style;
                    style.position = Position.Absolute;
                    style.left = (left - bounds.xMin) * k_MinimapScale;
                    style.top = (bounds.yMax - north) * k_MinimapScale;
                    style.width = (right - left) * k_MinimapScale;
                    style.height = (north - south) * k_MinimapScale;
                    style.backgroundColor = color;
                    floor.Add(strip);
                }
            }
        }

        private static void DrawReach(VisualElement floor, Rect bounds, int reach, int offset, Color fill, Color edge)
        {
            // 壁を先にすべて描き、分岐や曲がり角で重なる縁を道で覆う。
            DrawLayer(LongExpeditionRoute.Step / 2, edge);
            DrawLayer(LongExpeditionRoute.Step / 2 - 1, fill);

            void DrawLayer(int radius, Color color)
            {
                const int step = LongExpeditionRoute.Step;
                // 隣の区画で半径15 mの窓に入るのは境界の直線部分だけ。
                if (offset < 0) { Add(-radius, 420, radius, LongExpeditionRoute.Length); return; }
                if (offset > 0) { Add(-radius, 0, radius, step); return; }
                LongExpeditionRoute.ForEachRoad(reach, (x, row, endX, endRow, _) =>
                {
                    if (x == endX && row == endRow) { return; }
                    Add(Mathf.Min(x, endX) * step - radius, Mathf.Min(row, endRow) * step - radius,
                        Mathf.Max(x, endX) * step + radius, Mathf.Max(row, endRow) * step + radius);
                });
                // 入口、戦闘床の手前、戦闘床、次の区画への渡り廊下。
                Add(-radius, 0, radius, step);
                Add(-radius, 18 * step, radius, 380);
                Add(-radius - 2, 380, radius + 2, 420);
                Add(-radius, 420, radius, LongExpeditionRoute.Length);

                void Add(int left, int south, int right, int north)
                {
                    VisualElement strip = new VisualElement { pickingMode = PickingMode.Ignore };
                    IStyle style = strip.style;
                    style.position = Position.Absolute;
                    style.left = (left - bounds.xMin) * k_MinimapScale;
                    style.top = (bounds.height - north) * k_MinimapScale;
                    style.width = (right - left) * k_MinimapScale;
                    style.height = (north - south) * k_MinimapScale;
                    style.backgroundColor = color;
                    floor.Add(strip);
                }
            }
        }

        private void PositionMinimapSister(CharacterSpatialTable spatial)
        {
            ActorRef companion = sister != null && sister.isActiveAndEnabled ? sister.Caster : default;
            ActorPose3D pose = default;
            bool hasSister = companion.IsValid && spatial.TryGetSampled(companion, out pose, out _, out _);
            _minimapSister.visible = hasSister;
            if (!hasSister) { return; }
            Vector2 point = new Vector2(pose.feet.x, pose.feet.z);
            if (point == _minimapSisterPoint) { return; }
            _minimapSisterPoint = point;
            Vector2 local = ToMinimapWorld(point);
            _minimapSister.style.left = local.x;
            _minimapSister.style.top = local.y;
        }

        /// <summary>全体の平面図（北西の角が原点）の中での位置（px）。</summary>
        private Vector2 ToMinimapWorld(Vector2 point)
            => new Vector2((point.x - _world.xMin) * k_MinimapScale, (_world.yMax - point.y) * k_MinimapScale);

        private void RemoveMinimap()
        {
            _minimap?.RemoveFromHierarchy();
            _minimap = _minimapWorld = _minimapKnight = _minimapSister = null;
            _isMinimapDirty = true;
        }

        private static VisualElement CreateMark(string name, float size, Color fill, bool isRound)
        {
            VisualElement mark = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            IStyle style = mark.style;
            style.position = Position.Absolute;
            style.width = size;
            style.height = size;
            // 実ピクセルに丸めた後の幅・高さの半分だけ動かし、異なる大きさの印も中心を揃える。
            style.translate = new Translate(Length.Percent(-50), Length.Percent(-50), 0f);
            style.backgroundColor = fill;
            SetBorder(style, k_MinimapBorder, s_MarkEdge);
            if (isRound) { SetRadius(style, size * 0.5f); }
            return mark;
        }

        private static void SetBorder(IStyle style, float width, Color color)
        {
            style.borderLeftWidth = style.borderRightWidth = style.borderTopWidth = style.borderBottomWidth = width;
            style.borderLeftColor = style.borderRightColor = style.borderTopColor = style.borderBottomColor = color;
        }

        private static void SetRadius(IStyle style, float radius)
        {
            style.borderTopLeftRadius = style.borderTopRightRadius = radius;
            style.borderBottomLeftRadius = style.borderBottomRightRadius = radius;
        }
    }
}
