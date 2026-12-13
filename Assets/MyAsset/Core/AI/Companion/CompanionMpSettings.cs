using System;
using Sirenix.OdinInspector;
using UnityEngine;

namespace Game.Core
{
    [Serializable]
    public struct CompanionMpSettings
    {
        [LabelText("MP自然回復速度(/秒)"), MinValue(0)]
        public float baseRecoveryRate;

        [LabelText("MP回復行動時の回復速度(/秒)"), MinValue(0)]
        public float mpRecoverActionRate;

        [LabelText("消滅中の回復倍率"), MinValue(1f)]
        public float vanishRecoveryMultiplier;

        [LabelText("復帰閾値(maxMP比率)"), Range(0f, 1f)]
        public float returnThresholdRatio;

        [LabelText("reserveMP最大値"), MinValue(0)]
        public int maxReserveMp;

        /// <summary>
        /// 消滅中にreserveMPが尽きたとき、無償で回復して復帰するMPの比率（maxMP比）。
        /// 0以下は既定値（10%）として扱う。復帰閾値より大きい値は復帰閾値に揃える。
        /// </summary>
        [LabelText("reserveMP枯渇時の復帰MP(maxMP比率)"), Range(0f, 1f)]
        public float exhaustedReturnRatio;

        private const float k_DefaultExhaustedReturnRatio = 0.1f;

        /// <summary>reserveMP枯渇時に回復して復帰するMPの比率。未設定は10%。</summary>
        public readonly float ResolveExhaustedReturnRatio()
        {
            float ratio = exhaustedReturnRatio > 0f ? exhaustedReturnRatio : k_DefaultExhaustedReturnRatio;
            return returnThresholdRatio > 0f ? Math.Min(ratio, returnThresholdRatio) : ratio;
        }
    }
}
