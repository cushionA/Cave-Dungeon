using System;

namespace Game.Core
{
    /// <summary>
    /// HP・MP・スタミナ・アーマーの現在値、上限と回復設定のスナップショット。
    /// </summary>
    [Serializable]
    public struct CharacterVitals
    {
        public int currentHp;
        public int maxHp;
        public float currentMp;
        public int maxMp;
        public float currentStamina;
        public float maxStamina;
        public float currentArmor;
        public float maxArmor;
        public int level;
        public float staminaRecoveryRate;     // スタミナ回復速度(/秒)
        public float staminaRecoveryDelay;    // 消費後回復開始遅延(秒)
        // 割合の正本は現在値と最大値。独立したキャッシュの書き戻しは持たない。
        public readonly byte hpRatio => maxHp > 0
            ? (byte)Math.Min(100L, Math.Max(0L, 100L * currentHp / maxHp)) : (byte)0;
        public readonly byte mpRatio => CharacterResources.CalculateMpRatio(currentMp, maxMp);

        internal readonly CharacterResources Resources => new CharacterResources
        {
            currentHp = currentHp, currentMp = currentMp,
            currentStamina = currentStamina, currentArmor = currentArmor,
        };

        internal readonly CharacterVitalLimits Limits => new CharacterVitalLimits
        {
            maxHp = maxHp, maxMp = maxMp, maxStamina = maxStamina, maxArmor = maxArmor, level = level,
        };

        internal readonly CharacterStaminaRecovery Recovery => new CharacterStaminaRecovery
        {
            rate = staminaRecoveryRate, delay = staminaRecoveryDelay,
        };

        internal static CharacterVitals FromColumns(in CharacterResources resources, in CharacterVitalLimits limits,
            in CharacterStaminaRecovery recovery) => new CharacterVitals
        {
            currentHp = resources.currentHp, maxHp = limits.maxHp,
            currentMp = resources.currentMp, maxMp = limits.maxMp,
            currentStamina = resources.currentStamina, maxStamina = limits.maxStamina,
            currentArmor = resources.currentArmor, maxArmor = limits.maxArmor,
            level = limits.level, staminaRecoveryRate = recovery.rate, staminaRecoveryDelay = recovery.delay,
        };

        internal void CopyResourcesFrom(in CharacterResources resources)
        {
            currentHp = resources.currentHp;
            currentMp = resources.currentMp;
            currentStamina = resources.currentStamina;
            currentArmor = resources.currentArmor;
        }
    }
}
