using System;
using UnityEngine;
using UnityEngine.Serialization;

namespace Game.Core
{
    [Serializable]
    public struct BulletProfile
    {
        public BulletMoveType moveType;
        public float speed;
        public float acceleration;
        [Tooltip("3D追加弾では基準方向からの水平角度。負で左、正で右。")]
        public float spreadAngle;
        public float lifeTime;
        [Min(0), Tooltip("直接命中できる個体数。0・1で初撃停止、2で1体を貫通。")]
        public int hitLimit;

        [HideInInspector] public BulletFeature features;
        [Min(0f), Tooltip("直撃時に周囲を巻き込む半径。直撃した個体は重ねて攻撃しない。")]
        public float explodeRadius;
        [HideInInspector] public Vector2 knockbackForce;

        // --- 弾丸拡張 (C# 9 のため struct 初期化子は使えない。既定値ゼロを「無効/互換」と解釈する) ---

        [FormerlySerializedAs("spawnDelay"), Min(0f), Tooltip("非表示のまま射出口に追従する秒数。")]
        public float appearDelay;
        [Min(0f), Tooltip("表示後、移動と命中判定を開始するまでの秒数。")]
        public float moveStartDelay;
        [Tooltip("有効な標的がいれば射出口の代わりに標的の中心から開始。")]
        public bool spawnAtTarget;

        /// <summary>旧コードの初期化も非表示時間に統一する。</summary>
        public float spawnDelay { readonly get => appearDelay; set => appearDelay = value; }

        /// <summary>旧2Dデータの読み込み用。3Dの射出口はモデルの ShotAnchor で指定する。</summary>
        [HideInInspector] public Vector2 spawnOffset;

        /// <summary>ホーミング追尾力。0 の場合は既定 5f（旧ハードコード値）にフォールバック。</summary>
        public float homingStrength;

        /// <summary>homingStrength の時間変動量。0 で一定（互換）。</summary>
        public float homingAcceleration;

        /// <summary>3D追尾弾が自動取得・維持に使う索敵半径。0で無効。</summary>
        public float homingSearchRadius3D;

        public readonly bool IsValidFlight3D()
            => (moveType == BulletMoveType.Straight || moveType == BulletMoveType.Homing)
                && speed > 0f && float.IsFinite(speed) && lifeTime > 0f && float.IsFinite(lifeTime)
                && appearDelay >= 0f && float.IsFinite(appearDelay)
                && moveStartDelay >= 0f && float.IsFinite(moveStartDelay)
                && float.IsFinite(acceleration) && float.IsFinite(spreadAngle)
                && hitLimit >= 0 && explodeRadius >= 0f && float.IsFinite(explodeRadius * explodeRadius)
                && float.IsFinite(homingStrength) && float.IsFinite(homingAcceleration)
                && homingSearchRadius3D >= 0f && float.IsFinite(homingSearchRadius3D);

        /// <summary>homingStrength を安全に取得する（0 は旧ハードコード 5f にフォールバック）。</summary>
        public readonly float GetEffectiveHomingStrength()
        {
            return homingStrength == 0f ? 5f : homingStrength;
        }
    }
}
