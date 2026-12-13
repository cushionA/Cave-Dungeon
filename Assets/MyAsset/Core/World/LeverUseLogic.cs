using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// レバーを引けるか、AIが引くべきかを判定する。位置と範囲だけを扱い、物理やシーンには触れない。
    /// </summary>
    public static class LeverUseLogic
    {
        /// <summary>操作地点との上下差の許容（m）。段差の上下からは引けない。</summary>
        public const float k_VerticalReach = 0.6f;

        /// <summary>足元が操作地点の水平距離 reach 以内で、上下差が許容内か。</summary>
        public static bool IsWithinReach(Vector3 feet, Vector3 operationPoint, float reach)
        {
            if (!(reach > 0f) || !float.IsFinite(reach)) { return false; }
            Vector3 offset = operationPoint - feet;
            float horizontalSquared = offset.x * offset.x + offset.z * offset.z;
            return float.IsFinite(horizontalSquared) && horizontalSquared <= reach * reach
                && Mathf.Abs(offset.y) <= k_VerticalReach;
        }

        /// <summary>使い切りで引き済みでなく、次に引ける時刻を過ぎているか。</summary>
        public static bool IsReady(bool singleUse, bool hasBeenPulled, double now, double nextPullTime)
            => !(singleUse && hasBeenPulled) && now >= nextPullTime;

        /// <summary>引いた後に次に引ける時刻。間隔が0以下や不正値なら同じ時刻から引ける。</summary>
        public static double NextPullTime(double now, float cooldownSeconds)
            => cooldownSeconds > 0f && float.IsFinite(cooldownSeconds) ? now + cooldownSeconds : now;

        /// <summary>AIが引くのは、効果範囲に相手が1体以上いて、味方が1体もいないときだけ。</summary>
        public static bool ShouldAIPull(int opponentsInside, int alliesInside) => opponentsInside > 0 && alliesInside == 0;

        /// <summary>点がいずれかの球範囲（中心と半径の2乗）に入るか。</summary>
        public static bool IsInsideAny(Vector3 point, IReadOnlyList<(Vector3 center, float radiusSquared)> areas)
        {
            if (areas == null) { return false; }
            for (int i = 0; i < areas.Count; i++)
            {
                (Vector3 center, float radiusSquared) area = areas[i];
                float distance = (point - area.center).sqrMagnitude;
                if (float.IsFinite(distance) && distance <= area.radiusSquared) { return true; }
            }
            return false;
        }
    }
}
