namespace Game.Core
{
    /// <summary>
    /// ダメージ計算の静的ユーティリティ。
    /// 7属性別ダメージ計算 + ガードカット率適用を提供する。
    /// 弱点倍率・クリティカル機構は仕様外のため非搭載
    /// (弱点は defense[channel] を属性別に低く設定することで表現)。
    /// </summary>
    public static class DamageCalculator
    {
        public const int k_MinDamage = 1;

        public static ElementalStatus ScaleStats(in ElementalStatus stats, float multiplier)
        {
            if (multiplier == 1f) { return stats; }
            double units = ToUnits(multiplier);
            return new ElementalStatus
            {
                slash = ScaleByUnits(stats.slash, units),
                strike = ScaleByUnits(stats.strike, units),
                pierce = ScaleByUnits(stats.pierce, units),
                fire = ScaleByUnits(stats.fire, units),
                thunder = ScaleByUnits(stats.thunder, units),
                light = ScaleByUnits(stats.light, units),
                dark = ScaleByUnits(stats.dark, units),
            };
        }

        internal static int ScaleDamage(int damage, float multiplier)
        {
            return multiplier == 1f ? damage : System.Math.Max(0, ScaleByUnits(damage, ToUnits(multiplier)));
        }

        private static int ScaleByUnits(int value, double units)
        {
            if (value == 0) { return 0; }
            return (int)System.Math.Clamp(value * units / k_UnitsPerPoint, int.MinValue, int.MaxValue);
        }

        /// <summary>
        /// 単一属性の基本ダメージ計算。
        /// 式: (atk² × motionValue) / (atk + def)
        /// </summary>
        public static int CalculateBaseDamage(int attack, float motionValue, int defense)
        {
            if (attack <= 0)
            {
                return 0;
            }

            double motionUnits = ToUnits(motionValue);
            double numerator = (double)attack * attack * motionUnits;
            double denominator = ((double)attack + System.Math.Max(0, defense)) * k_UnitsPerPoint;
            if (!(numerator > denominator)) { return k_MinDamage; }
            if (numerator > int.MaxValue * denominator) { return int.MaxValue; }

            // 巨大な強化で分子が double の整数精度を超えた場合だけ、切り捨て前の誤差を避ける。
            if (numerator > (1L << 53))
            {
                return (int)((decimal)attack * attack * (decimal)motionUnits / (decimal)denominator);
            }
            return (int)(numerator / denominator);
        }

        /// <summary>
        /// 7属性それぞれについてダメージ計算し、合計を返す。
        /// 各属性: CalculateBaseDamage(atk, motionValue, def)
        /// </summary>
        public static int CalculateTotalDamage(
            in ElementalStatus attackStats,
            float motionValue,
            in ElementalStatus defenseStats)
        {
            return CalculateTotalDamageWithElementalCut(attackStats, motionValue, defenseStats, default, false);
        }

        /// <summary>
        /// 単一属性チャネルのダメージ計算。attackが0なら0を返す。
        /// </summary>
        public static int CalculateChannelDamage(
            int attack, float motionValue, int defense)
        {
            if (attack <= 0)
            {
                return 0;
            }

            return CalculateBaseDamage(attack, motionValue, defense);
        }

        /// <summary>
        /// 7属性それぞれについてダメージ計算し、属性別ガードカット率を適用して合計を返す。
        /// applyCuts=false なら CalculateTotalDamage と等価（回帰互換）。
        /// 各チャネル: CalculateBaseDamage × (1 - xxxCut) を floor して合算。
        /// </summary>
        public static int CalculateTotalDamageWithElementalCut(
            in ElementalStatus attackStats,
            float motionValue,
            in ElementalStatus defenseStats,
            in GuardStats guardCuts,
            bool applyCuts)
        {
            long total = 0;
            total += ApplyChannelWithCut(attackStats.slash,   motionValue, defenseStats.slash,   applyCuts ? guardCuts.slashCut   : 0f);
            total += ApplyChannelWithCut(attackStats.strike,  motionValue, defenseStats.strike,  applyCuts ? guardCuts.strikeCut  : 0f);
            total += ApplyChannelWithCut(attackStats.pierce,  motionValue, defenseStats.pierce,  applyCuts ? guardCuts.pierceCut  : 0f);
            total += ApplyChannelWithCut(attackStats.fire,    motionValue, defenseStats.fire,    applyCuts ? guardCuts.fireCut    : 0f);
            total += ApplyChannelWithCut(attackStats.thunder, motionValue, defenseStats.thunder, applyCuts ? guardCuts.thunderCut : 0f);
            total += ApplyChannelWithCut(attackStats.light,   motionValue, defenseStats.light,   applyCuts ? guardCuts.lightCut   : 0f);
            total += ApplyChannelWithCut(attackStats.dark,    motionValue, defenseStats.dark,    applyCuts ? guardCuts.darkCut    : 0f);
            return (int)System.Math.Clamp(total, k_MinDamage, int.MaxValue);
        }

        /// <summary>
        /// 単一属性チャネルに属性別カット率を適用する。cut=0ならそのままのチャネルダメージを返す。
        /// </summary>
        private static int ApplyChannelWithCut(
            int attack, float motionValue, int defense, float cut)
        {
            if (attack <= 0)
            {
                return 0;
            }

            int baseDmg = CalculateBaseDamage(attack, motionValue, defense);
            return (int)ApplyReduction(baseDmg, cut);
        }

        // 0.6f をそのまま 1 から引くと 10 の 60% カットが 3 になる。
        // 元の float に戻る最短の小数を使う。33.3f を直接100万倍して丸めると1単位足りない。
        internal const double k_UnitsPerPoint = 1_000_000d;

        internal static double ToUnits(float value)
        {
            if (value == 0f) { return 0d; }
            for (double scale = 1d; scale <= k_UnitsPerPoint; scale *= 10d)
            {
                double rounded = System.Math.Round(value * scale);
                if ((float)(rounded / scale) == value) { return rounded * (k_UnitsPerPoint / scale); }
            }
            return value * k_UnitsPerPoint;
        }

        internal static double ApplyReduction(double amount, float cut)
        {
            if (!(cut > 0f)) { return amount; }
            if (cut >= 1f) { return 0d; }
            return amount * (k_UnitsPerPoint - ToUnits(cut)) / k_UnitsPerPoint;
        }
    }
}
