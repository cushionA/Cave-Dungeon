using System;
using UnityEngine;

namespace Game.Core
{
    [Serializable]
    public struct BulletProfile
    {
        public BulletMoveType moveType;
        public float speed;
        public float acceleration;
        public float spreadAngle;
        public float lifeTime;
        /// <summary>シリアライズ済みの飛翔体定義に保持する命中数の設定。</summary>
        public int hitLimit;

        public BulletFeature features;
        public float explodeRadius;
        public Vector2 knockbackForce;

        // --- 弾丸拡張 (C# 9 のため struct 初期化子は使えない。既定値ゼロを「無効/互換」と解釈する) ---

        /// <summary>スポーンから実際に移動・当たり判定が有効化されるまでの遅延秒数。0 で即時（互換）。</summary>
        public float spawnDelay;

        /// <summary>発射方向ローカル座標系でのスポーンオフセット。
        /// x=forward (発射方向), y=up (forward を 90 度反時計回りに回転した方向)。</summary>
        public Vector2 spawnOffset;

        /// <summary>ホーミング追尾力。0 の場合は既定 5f（旧ハードコード値）にフォールバック。</summary>
        public float homingStrength;

        /// <summary>homingStrength の時間変動量。0 で一定（互換）。</summary>
        public float homingAcceleration;

        /// <summary>3D追尾弾が自動取得・維持に使う索敵半径。0で無効。</summary>
        public float homingSearchRadius3D;

        /// <summary>homingStrength を安全に取得する（0 は旧ハードコード 5f にフォールバック）。</summary>
        public readonly float GetEffectiveHomingStrength()
        {
            return homingStrength == 0f ? 5f : homingStrength;
        }
    }
}
