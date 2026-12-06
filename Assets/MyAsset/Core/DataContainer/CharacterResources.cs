using System;

namespace Game.Core
{
    /// <summary>固定更新や被弾で変わる現在のリソース。</summary>
    public struct CharacterResources
    {
        public int currentHp;
        public float currentMp;
        public float currentStamina;
        public float currentArmor;

        internal static byte CalculateMpRatio(float current, int max) => max > 0
            ? (byte)Math.Min(100f, Math.Max(0f, 100f * current / max)) : (byte)0;
    }
}
