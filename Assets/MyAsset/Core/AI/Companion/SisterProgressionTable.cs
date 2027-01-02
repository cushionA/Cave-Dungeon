using System;
using Unity.Scripting.LifecycleManagement;

namespace Game.Core
{
    /// <summary>加護の調整表。撃破数も能力補正も各レベルでの累計値。</summary>
    public static class SisterProgressionTable
    {
        public const int k_InitialLevel = 1;
        public const int k_PrayerLevel = 2;

        [NoAutoStaticsCleanup]
        private static readonly (int defeats, int maxMpBonus, int reserveMpBonus, float magicMultiplier, float guardStrength)[] s_Levels =
        {
            ( 0,   0,   0, 1.0f, 0.30f),
            ( 1,  30, 105, 1.1f, 0.40f),
            ( 5,  70, 245, 1.2f, 0.50f),
            (12, 110, 385, 1.3f, 0.60f),
            (20, 150, 525, 1.4f, 0.70f),
        };

        public static int LevelForDefeats(int count)
        {
            int level = k_InitialLevel;
            while (level < s_Levels.Length && count >= s_Levels[level].defeats) { level++; }
            return level;
        }

        public static int NextRequiredDefeats(int level)
        {
            int nextIndex = LevelIndex(level) + 1;
            return nextIndex < s_Levels.Length ? s_Levels[nextIndex].defeats : 0;
        }

        public static int MaxMpBonus(int level) => s_Levels[LevelIndex(level)].maxMpBonus;
        public static int ReserveMpBonus(int level) => s_Levels[LevelIndex(level)].reserveMpBonus;
        public static float MagicMultiplier(int level) => s_Levels[LevelIndex(level)].magicMultiplier;
        public static float GuardStrength(int level) => s_Levels[LevelIndex(level)].guardStrength;

        private static int LevelIndex(int level) => Math.Clamp(level, k_InitialLevel, s_Levels.Length) - 1;
    }
}
