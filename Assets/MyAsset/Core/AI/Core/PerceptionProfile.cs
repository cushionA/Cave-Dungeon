using System;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 個体ごとの知覚の広さ。値が0の項目は従来どおりの共通設定に従う。
    /// </summary>
    [Serializable]
    public struct PerceptionProfile
    {
        [Tooltip("見える距離（m、胴の中心どうし）。0なら遭遇・仲間に設定した共通の視界距離を使う。敵が自分から相手を探すのは、見える距離か音で気づく距離を設定したときだけ（視野角だけでは探さない）。")]
        [Min(0f)]
        public float sightDistance;

        [Tooltip("視野角（度、正面を中心にした全幅）。0または360なら全周が見える。")]
        [Range(0f, 360f)]
        public float viewAngleDegrees;

        [Tooltip("移動中・攻撃中の相手に音で気づく距離（m）。遮蔽物を無視する。0なら音では気づかない。")]
        [Min(0f)]
        public float hearingDistance;

        public PerceptionProfile(float sightDistance, float viewAngleDegrees, float hearingDistance)
        {
            this.sightDistance = sightDistance;
            this.viewAngleDegrees = viewAngleDegrees;
            this.hearingDistance = hearingDistance;
        }
    }
}
