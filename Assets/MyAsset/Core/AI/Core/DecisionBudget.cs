using System;
using System.Diagnostics;

namespace Game.Core
{
    /// <summary>観測値の固定を含めて同期判断の期限を測る。テストでは時刻だけ差し替える。</summary>
    internal readonly struct DecisionBudget
    {
        private readonly Func<long> _clock;
        private readonly long _duration;

        internal DecisionBudget(int microseconds, Func<long> clock = null)
        {
            _clock = clock ?? Stopwatch.GetTimestamp;
            _duration = Math.Max(1L, Stopwatch.Frequency * microseconds / 1_000_000L);
        }

        internal long Begin() => _clock();
        internal bool Expired(long start) => _clock() - start >= _duration;
    }
}
