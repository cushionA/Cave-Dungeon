using System;
using UnityEngine;

namespace Game.Core
{
    [Serializable]
    public sealed class CatalystScaling
    {
        [Tooltip("横軸は装備補正込みの知力。縦軸は攻撃魔法の威力・回復魔法の回復量の倍率。")]
        public AnimationCurve power;
        [Tooltip("詠唱時間倍率。1未満で短縮する。")]
        public AnimationCurve castTime;
        [Tooltip("魔法自体が付与する状態効果の持続時間倍率。")]
        public AnimationCurve effectDuration;
        [Tooltip("消費MP倍率。小数分もそのまま消費する。")]
        public AnimationCurve manaCost;

        public CatalystModifiers Evaluate(int intelligence)
        {
            return new CatalystModifiers(Read(power), Read(castTime), Read(effectDuration), Read(manaCost));

            float Read(AnimationCurve curve)
            {
                if (curve == null || curve.length == 0) { return 1f; }
                float value = curve.Evaluate(intelligence);
                return float.IsFinite(value) && value >= 0f ? value : 1f;
            }
        }
    }

    /// <summary>詠唱を受け付けた時点で固定する。共有する魔法や装備の定義は変更しない。</summary>
    public readonly struct CatalystModifiers
    {
        public readonly float Power;
        public readonly float CastTime;
        public readonly float EffectDuration;
        public readonly float ManaCost;
        public static readonly CatalystModifiers Identity = new(1f, 1f, 1f, 1f);

        internal CatalystModifiers(float power, float castTime, float effectDuration, float manaCost)
        {
            Power = power;
            CastTime = castTime;
            EffectDuration = effectDuration;
            ManaCost = manaCost;
        }

        // 正の回復量は着弾処理に必要な最小値を保つ。
        public int HealAmount(int amount) => amount <= 0 ? 0
            : (int)Math.Clamp(Math.Round((double)amount * Power), 1d, int.MaxValue);
    }
}
