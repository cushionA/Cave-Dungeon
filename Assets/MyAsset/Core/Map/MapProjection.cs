using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 北を上にした地図の座標変換。地図上の位置はワールドの X と Z を Vector2 の x と y で表す。
    /// 割合は左上を (0, 0)、右下を (1, 1) とする。
    /// </summary>
    public static class MapProjection
    {
        /// <summary><paramref name="world"/> の範囲に対する割合。範囲外の点は 0〜1 の外になる。</summary>
        public static Vector2 ToFraction(Rect world, Vector2 point)
            => new Vector2(Ratio(world.xMin, world.xMax, point.x), Ratio(world.yMax, world.yMin, point.y));

        /// <summary>割合から地図上の位置に戻す。</summary>
        public static Vector2 FromFraction(Rect world, Vector2 fraction)
            => new Vector2(Mathf.LerpUnclamped(world.xMin, world.xMax, fraction.x),
                Mathf.LerpUnclamped(world.yMax, world.yMin, fraction.y));

        /// <summary>
        /// <paramref name="center"/> を中心に一辺 <paramref name="span"/> の正方形を、一辺 <paramref name="size"/> の表示に収めたときの位置。
        /// </summary>
        public static Vector2 ToWindow(Vector2 center, float span, float size, Vector2 point)
        {
            float scale = span > 0f ? size / span : 0f;
            return new Vector2(size * 0.5f + (point.x - center.x) * scale, size * 0.5f - (point.y - center.y) * scale);
        }

        /// <summary>位置を <paramref name="world"/> の範囲に収める。</summary>
        public static Vector2 Clamp(Rect world, Vector2 point)
            => new Vector2(Mathf.Clamp(point.x, world.xMin, world.xMax), Mathf.Clamp(point.y, world.yMin, world.yMax));

        private static float Ratio(float from, float to, float value)
            => Mathf.Approximately(from, to) ? 0.5f : (value - from) / (to - from);
    }
}
