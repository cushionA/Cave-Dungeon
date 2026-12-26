using System;

namespace Game.Core
{
    internal static class SimulationTime
    {
        // 0.02f × 30 は 0.6f に僅かに届かない。累積は double、境界の比較だけ float 入力の丸め幅を許す。
        private const double k_RelativeTolerance = 1e-7;

        public static bool Reached(double elapsed, double duration)
        {
            if (elapsed >= duration) { return true; }
            // 入力精度のまま区別できる「期限の直前」は丸めない。
            return duration - elapsed <= duration * k_RelativeTolerance
                && (elapsed != (float)elapsed || duration != (float)duration);
        }

        // 秒の入力は元の float に戻せる場合だけミリ秒・マイクロ秒の値として積算する。
        // 0.3f × 3 と 0.9f の差を抑えつつ、隣接する float や極小の周期を潰さない。
        public static double EffectSeconds(float seconds)
        {
            double rounded = Math.Round(seconds * 1000d) / 1000d;
            if ((float)rounded == seconds) { return rounded; }
            rounded = Math.Round(seconds * 1000000d) / 1000000d;
            return (float)rounded == seconds ? rounded : seconds;
        }

        // 積算値は変えず、到達判定だけ入力と同じ精度で行う。
        public static bool ReachedEffectTime(double elapsed, double duration)
            => (float)elapsed >= (float)duration;

        public static double ConsumePeriods(ref double timer, double interval, double elapsed)
        {
            double periods = Math.Max(0d, Math.Floor(timer / interval));
            timer -= periods * interval;
            // 0.1f を100回足した時刻も10秒として扱う。端数の補正は次回に引き継ぐ。
            if (timer > interval * 0.5d && ReachedEffectTime(elapsed, elapsed + interval - timer))
            {
                periods++;
                timer -= interval;
            }
            return periods;
        }
    }
}
