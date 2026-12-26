namespace Game.Core
{
    /// <summary>
    /// プロジェクト共通の定数。複数ファイルで重複していたマジックナンバーを一元管理する。
    /// </summary>
    public static class GameConstants
    {
        /// <summary>キャラクター共通の重力スケール。</summary>
        public const float k_GravityScale = 3.0f;

        /// <summary>AI追尾時のデフォルト攻撃範囲（この距離以内で停止）。</summary>
        public const float k_DefaultAttackRange = 1.5f;

        /// <summary>AI移動時のフォールバック速度。</summary>
        public const float k_FallbackMoveSpeed = 3f;
    }
}
