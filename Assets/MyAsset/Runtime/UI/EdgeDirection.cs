using UnityEngine;

namespace Game.Runtime
{
    /// <summary>画面外の位置を、画面端の矢印の位置と向きに直す。</summary>
    public static class EdgeDirection
    {
        private const float k_MinDirectionSqr = 0.0001f;

        /// <summary>
        /// 画面座標（左下原点、ピクセル）を画面端に寄せる。カメラの後ろ（behind）なら向きを反転する。
        /// 画面内なら false。angle は右向きを 0 とした反時計回りの角度（度）。
        /// </summary>
        public static bool TryPlace(Vector2 screen, bool isBehind, Vector2 screenSize, float margin,
            out Vector2 edge, out float angle)
        {
            edge = default;
            angle = 0f;
            Vector2 center = screenSize * 0.5f;
            bool isInside = !isBehind && screen.x >= margin && screen.x <= screenSize.x - margin
                && screen.y >= margin && screen.y <= screenSize.y - margin;
            if (isInside) { return false; }

            Vector2 direction = screen - center;
            if (isBehind) { direction = -direction; }
            // 真後ろで向きが定まらないときは下を示す。
            if (direction.sqrMagnitude < k_MinDirectionSqr) { direction = Vector2.down; }

            float halfWidth = Mathf.Max(center.x - margin, 1f);
            float halfHeight = Mathf.Max(center.y - margin, 1f);
            float scaleX = Mathf.Abs(direction.x) > Mathf.Epsilon ? halfWidth / Mathf.Abs(direction.x) : float.PositiveInfinity;
            float scaleY = Mathf.Abs(direction.y) > Mathf.Epsilon ? halfHeight / Mathf.Abs(direction.y) : float.PositiveInfinity;
            edge = center + direction * Mathf.Min(scaleX, scaleY);
            angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            return true;
        }
    }
}
