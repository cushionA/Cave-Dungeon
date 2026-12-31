using System;
using UnityEngine;

namespace Game.Core
{
    public struct GuardEvaluation
    {
        public GuardResult result;
        public float staminaDrain;
    }

    /// <summary>
    /// ガード判定ロジック。
    /// タイミングベースのジャストガード、スタミナ削り、GuardAttack効果による保護を処理する。
    /// ダメージ軽減は GuardStats の属性別カット率に一本化し、ここでは軽減率を返さない。
    /// </summary>
    public static class GuardJudgmentLogic
    {
        /// <summary>装備で持続時間を指定しなかった場合の受付時間（秒）</summary>
        public const float k_JustGuardWindow = 0.1f;

        /// <summary>次の構えで発生待ちを省略できる時間（秒）。</summary>
        public const float k_ContinuousJustGuardWindow = 2f;

        /// <summary>ジャストガード時のスタミナ回復量</summary>
        public const float k_JustGuardStaminaRecovery = 15f;

        /// <summary>ジャストガード時のアーマー回復量</summary>
        public const float k_JustGuardArmorRecovery = 10f;

        private const double k_AngleBoundaryToleranceDegrees = 0.0001d;

        /// <summary>通常ガードが新たに成立した瞬間だけ、直前の成功による補正を使う。</summary>
        public static void BeginGuard(ref CharacterDefenseState defense, float currentTime)
        {
            defense.skipJustGuardStartup = currentTime < defense.continuousJustGuardUntil;
            defense.continuousJustGuardUntil = -1f;
            defense.justGuardReadySignaled = false;
        }

        public static bool IsJustGuardWindow(float elapsed, bool skipStartup, in GuardStats stats)
        {
            float start = skipStartup || !(stats.justGuardStartTime > 0f) ? 0f : stats.justGuardStartTime;
            float duration = stats.justGuardDuration > 0f ? stats.justGuardDuration : k_JustGuardWindow;
            return elapsed >= start && elapsed <= start + duration;
        }

        /// <summary>
        /// ガード結果を判定する。
        /// 判定優先順:
        ///   1. isGuarding=false => NoGuard
        ///   2. ガード方向不一致 => NoGuard
        ///   3. ジャストガードの受付中（構え直しの補正は開始を早めるだけ）:
        ///      - !JustGuardImmune => JustGuard (Unguardable でもジャスガは可能)
        ///      - JustGuardImmune:
        ///        - Unguardable => NoGuard (両方立つと完全防御不能)
        ///        - else => Guarded (通常ガード成立、スタミナ判定へ)
        ///   4. ジャスガタイミング窓外:
        ///      - Unguardable => NoGuard (通常ガード不成立)
        ///      - else => Guarded (スタミナ判定へ)
        ///   5. スタミナ削り(=max(0, guardDamage - guardStrength)) &gt; currentStamina
        ///      &amp;&amp; !GuardAttack効果 => GuardBreak
        /// </summary>
        /// <param name="isGuarding">ガードボタン押下中か</param>
        /// <param name="guardTimeSinceStart">ガード開始からの経過秒数</param>
        /// <param name="inContinuousJustGuardWindow">構え始めに発生待ちの省略が確定したか</param>
        /// <param name="attackFeature">攻撃フィーチャー(Unguardable/JustGuardImmune)</param>
        /// <param name="guardDirection">ガード方向(Front/Back/Both)</param>
        /// <param name="isAttackFromFront">攻撃が前方から来ているか</param>
        /// <param name="hasGuardAttackEffect">GuardAttack行動特殊効果が有効か(スタミナ枯渇でもブレイクしない)</param>
        /// <param name="currentStamina">被弾側の現在スタミナ</param>
        /// <param name="guardStrength">ガード側の受け値(スタミナ削り抵抗)</param>
        /// <param name="guardDamage">攻撃側のガード削り値</param>
        public static GuardResult Judge(
            bool isGuarding,
            float guardTimeSinceStart,
            bool inContinuousJustGuardWindow,
            AttackFeature attackFeature,
            GuardDirection guardDirection,
            bool isAttackFromFront,
            bool hasGuardAttackEffect,
            float currentStamina,
            float guardStrength,
            float guardDamage)
        {
            return Evaluate(isGuarding, guardTimeSinceStart, inContinuousJustGuardWindow,
                attackFeature, guardDirection, isAttackFromFront, hasGuardAttackEffect,
                currentStamina, guardStrength, guardDamage).result;
        }

        public static GuardEvaluation Evaluate(
            bool isGuarding,
            float guardTimeSinceStart,
            bool inContinuousJustGuardWindow,
            AttackFeature attackFeature,
            GuardDirection guardDirection,
            bool isAttackFromFront,
            bool hasGuardAttackEffect,
            float currentStamina,
            float guardStrength,
            float guardDamage)
            => Evaluate(isGuarding, guardTimeSinceStart, inContinuousJustGuardWindow, attackFeature,
                new GuardStats { guardDirection = guardDirection, guardStrength = guardStrength },
                isAttackFromFront, hasGuardAttackEffect, currentStamina, guardDamage, GuardPointCoverage.None);

        internal static GuardEvaluation Evaluate(
            bool isGuarding,
            float guardTimeSinceStart,
            bool skipJustGuardStartup,
            AttackFeature attackFeature,
            in GuardStats stats,
            bool isAttackFromFront,
            bool hasGuardAttackEffect,
            float currentStamina,
            float guardDamage,
            GuardPointCoverage guardPoints,
            Vector2 horizontalAttackOffset = default)
        {
            if (!isGuarding && guardPoints == GuardPointCoverage.None)
            {
                return default;
            }

            // 手動ガードの範囲外を技で受けても、ジャストガードの受付範囲は広げない。
            bool inEquipmentArc = IsGuardDirectionValid(stats.guardDirection, isAttackFromFront,
                horizontalAttackOffset, stats.horizontalGuardAngle3D);
            isGuarding &= inEquipmentArc;
            if (!isGuarding && !IsCoveredByGuardPoint(guardPoints, inEquipmentArc, isAttackFromFront,
                horizontalAttackOffset, stats.horizontalGuardAngle3D))
            {
                return default;
            }

            bool isUnguardable = (attackFeature & AttackFeature.Unguardable) != 0;
            bool isJustGuardImmune = (attackFeature & AttackFeature.JustGuardImmune) != 0;
            // ガードポイント中も、ジャストガードには通常のガード行動が必要。
            bool inJustGuardWindow = isGuarding && IsJustGuardWindow(guardTimeSinceStart, skipJustGuardStartup, stats);

            // ジャスガタイミング窓内: ジャスガが成立できるなら最優先
            if (inJustGuardWindow && !isJustGuardImmune)
            {
                return new GuardEvaluation { result = GuardResult.JustGuard };
            }

            // ジャスガ不成立 (タイミング外 or JustGuardImmune): 通常ガードを試みる
            if (isUnguardable)
            {
                return default;
            }

            // スタミナ削り判定: 削り量がスタミナ残量を超える場合、GuardAttack効果が無ければブレイク
            float drain = CalculateStaminaDrain(guardDamage, stats.guardStrength);
            if (drain > 0f && currentStamina < drain && !hasGuardAttackEffect)
            {
                return new GuardEvaluation { result = GuardResult.GuardBreak, staminaDrain = drain };
            }

            return new GuardEvaluation { result = GuardResult.Guarded, staminaDrain = drain };
        }

        private static bool IsCoveredByGuardPoint(GuardPointCoverage points, bool inEquipmentArc,
            bool isAttackFromFront, Vector2 offset, float angle)
        {
            return (points & GuardPointCoverage.Both) != 0
                || ((points & GuardPointCoverage.Equipment) != 0 && inEquipmentArc)
                || ((points & GuardPointCoverage.Front) != 0
                    && IsGuardDirectionValid(GuardDirection.Front, isAttackFromFront, offset, angle))
                || ((points & GuardPointCoverage.Back) != 0
                    && IsGuardDirectionValid(GuardDirection.Back, isAttackFromFront, offset, angle));
        }

        /// <summary>
        /// スタミナ削り量を計算する。
        /// 削り = max(0, guardDamage - guardStrength)
        /// guardStrength が guardDamage 以上なら完全受け流し(削りなし)。
        /// </summary>
        public static float CalculateStaminaDrain(float guardDamage, float guardStrength)
        {
            float drain = guardDamage - guardStrength;
            return drain > 0f ? drain : 0f;
        }

        /// <summary>
        /// ガード方向が攻撃方向に対して有効か判定する。
        /// </summary>
        public static bool IsGuardDirectionValid(GuardDirection guardDirection, bool isAttackFromFront)
        {
            switch (guardDirection)
            {
                case GuardDirection.Front:
                    return isAttackFromFront;
                case GuardDirection.Back:
                    return !isAttackFromFront;
                case GuardDirection.Both:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>現在の正面を基準に、攻撃元への水平変位を右・前の順で表す。</summary>
        public static Vector2 HorizontalAttackOffset3D(Vector3 facing, Vector3 toSource)
            => new Vector2(facing.z * toSource.x - facing.x * toSource.z, facing.x * toSource.x + facing.z * toSource.z);

        public static bool CanGuardFrom3D(in GuardStats guard, Vector3 facing, Vector3 toSource)
        {
            Vector2 offset = HorizontalAttackOffset3D(facing, toSource);
            return IsGuardDirectionValid(guard.guardDirection, offset.y >= 0f, offset, guard.horizontalGuardAngle3D);
        }

        private static bool IsGuardDirectionValid(GuardDirection guardDirection, bool isAttackFromFront,
            Vector2 horizontalAttackOffset, float horizontalGuardAngle3D)
        {
            if ((guardDirection != GuardDirection.Front && guardDirection != GuardDirection.Back)
                || !float.IsFinite(horizontalGuardAngle3D) || horizontalGuardAngle3D <= 0f
                || !float.IsFinite(horizontalAttackOffset.x) || !float.IsFinite(horizontalAttackOffset.y)
                || (horizontalAttackOffset.x == 0f && horizontalAttackOffset.y == 0f))
            {
                return IsGuardDirectionValid(guardDirection, isAttackFromFront);
            }

            float alongGuard = guardDirection == GuardDirection.Back ? -horizontalAttackOffset.y : horizontalAttackOffset.y;
            double angle = Math.Atan2(Math.Abs(horizontalAttackOffset.x), alongGuard) * (180d / Math.PI);
            double halfAngle = Math.Min(horizontalGuardAngle3D * 0.5d, 180d);
            return angle <= halfAngle + Math.Min(halfAngle * k_AngleBoundaryToleranceDegrees,
                k_AngleBoundaryToleranceDegrees);
        }

        /// <summary>
        /// ガードが成功したかどうかを判定する（Guarded / JustGuard）。
        /// NoGuard / GuardBreak は false を返す。
        /// </summary>
        public static bool IsGuardSucceeded(GuardResult result)
        {
            return result == GuardResult.Guarded
                || result == GuardResult.JustGuard;
        }

        /// <summary>
        /// ジャストガード成功時のスタミナ・アーマー回復を適用する。
        /// </summary>
        public static void ApplyJustGuardRecovery(
            ref float currentStamina, float maxStamina,
            ref float currentArmor, float maxArmor)
        {
            currentStamina = Math.Min(maxStamina, currentStamina + k_JustGuardStaminaRecovery);
            currentArmor = Math.Min(maxArmor, currentArmor + k_JustGuardArmorRecovery);
        }
    }
}
