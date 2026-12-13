using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 個体の知覚（視野距離・視野角・聴覚距離）で、相手に気づけるかを判定する。射線の確認は呼び出し側で行う。
    /// </summary>
    public static class PerceptionLogic
    {
        /// <summary>この水平速度（m/秒）以上で動く相手は足音を立てる。</summary>
        public const float k_NoisySpeed = 0.5f;

        /// <summary>自分から相手を探す設定か。視野距離か聴覚距離のどちらかを個別に設定した個体だけが探す。</summary>
        public static bool SeeksTargets(in PerceptionProfile profile)
            => IsPositive(profile.sightDistance) || IsPositive(profile.hearingDistance);

        /// <summary>個体の視野距離。未設定（0や不正値）なら共通の距離を使う。</summary>
        public static float ResolveSightDistance(in PerceptionProfile profile, float fallback)
            => IsPositive(profile.sightDistance) ? profile.sightDistance : fallback;

        /// <summary>相手の方向が視野角の内側か。上下の差は見ず、水平面で比べる。</summary>
        public static bool IsWithinViewAngle(Vector3 forward, Vector3 toTarget, float viewAngleDegrees)
        {
            if (!(viewAngleDegrees > 0f) || !(viewAngleDegrees < 360f)) { return true; }
            Vector2 facing = new Vector2(forward.x, forward.z);
            Vector2 offset = new Vector2(toTarget.x, toTarget.z);
            float facingLength = facing.magnitude;
            float offsetLength = offset.magnitude;
            if (!(facingLength > 0f) || !float.IsFinite(facingLength) || !(offsetLength > 0f)) { return true; }
            if (!float.IsFinite(offsetLength)) { return false; }
            float cosine = Vector2.Dot(facing, offset) / (facingLength * offsetLength);
            float limit = Mathf.Cos(viewAngleDegrees * 0.5f * Mathf.Deg2Rad);
            return cosine >= limit;
        }

        /// <summary>射線を確かめる前の、見える候補かどうか。距離と視野角だけを見る。</summary>
        public static bool IsSightCandidate(in PerceptionProfile profile, float fallbackSightDistance, Vector3 forward, Vector3 toTarget)
        {
            float distance = ResolveSightDistance(profile, fallbackSightDistance);
            if (!IsPositive(distance)) { return false; }
            float distanceSquared = toTarget.sqrMagnitude;
            return float.IsFinite(distanceSquared) && distanceSquared <= distance * distance
                && IsWithinViewAngle(forward, toTarget, profile.viewAngleDegrees);
        }

        /// <summary>音で気づけるか。音を立てる相手が聴覚距離の内側にいれば、向きと遮蔽物に関係なく気づく。</summary>
        public static bool CanHear(in PerceptionProfile profile, Vector3 toTarget, bool targetIsNoisy)
        {
            if (!targetIsNoisy || !IsPositive(profile.hearingDistance)) { return false; }
            float distanceSquared = toTarget.sqrMagnitude;
            return float.IsFinite(distanceSquared) && distanceSquared <= profile.hearingDistance * profile.hearingDistance;
        }

        /// <summary>相手が音を立てているか。歩いている・攻撃の予備動作から硬直までの間を音ありとする。</summary>
        public static bool IsNoisy(Vector3 velocity, ActState state)
        {
            if (state == ActState.AttackPrep || state == ActState.Attacking || state == ActState.AttackRecovery) { return true; }
            float horizontalSquared = velocity.x * velocity.x + velocity.z * velocity.z;
            return float.IsFinite(horizontalSquared) && horizontalSquared >= k_NoisySpeed * k_NoisySpeed;
        }

        private static bool IsPositive(float value) => value > 0f && float.IsFinite(value);
    }
}
