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

        [LabelText("総MP最大値"), MinValue(0)]
        public int maxReserveMp;

        [LabelText("総MP枯渇時の最低復帰MP（最大MP比）"), Range(0f, 1f)]
        public float exhaustedReturnRatio;

        private const float k_DefaultExhaustedReturnRatio = 0.1f;

        public readonly float ResolveExhaustedReturnRatio()
        {
            return exhaustedReturnRatio > 0f ? Math.Min(1f, exhaustedReturnRatio) : k_DefaultExhaustedReturnRatio;
        }
    }
}
