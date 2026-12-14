using System;
using Sirenix.OdinInspector;
using UnityEngine;

namespace Game.Core
{

    [Serializable]
    public struct AICondition
    {
        /// <summary>条件の種類</summary>
        public AIConditionType conditionType;

        /// <summary>比較演算子</summary>
        public CompareOp compareOp;

        /// <summary>
        /// 比較値A（閾値下限、ビットフラグ等）。
        /// conditionTypeに応じて意味が変わる:
        /// - HpRatio/MpRatio等: 数値閾値
        /// - ProjectileNear: 旧データの距離[m]（現在は評価しない）
        /// - NearbyHostileProjectileCount: 固定半径の敵対飛翔体の数
        /// - ObjectNearby: RecognizeObjectTypeのビットフラグ
        /// - EventFired: 直近の出来事の件数の閾値（種類と期間は <see cref="eventQuery"/>）
        /// </summary>
        public int operandA;

        /// <summary>
        /// 比較値B（InRangeの上限値）。
        /// InRange以外では未使用。
        /// </summary>
        public int operandB;

        /// <summary>MP・スタミナの現在量と比較する閾値。小数を保持する。</summary>
        public float amountOperandA;

        /// <summary>現在量の InRange 条件の上限値。</summary>
        public float amountOperandB;

        public readonly bool UsesResourceAmount =>
            conditionType is AIConditionType.MpAmount or AIConditionType.StaminaAmount;

        /// <summary>チェック対象を絞り込むフィルター</summary>
        public TargetFilter filter;

        /// <summary>EventFired で数える出来事の種類・印・期間。</summary>
        public AIEventQuery eventQuery;
    }
}
