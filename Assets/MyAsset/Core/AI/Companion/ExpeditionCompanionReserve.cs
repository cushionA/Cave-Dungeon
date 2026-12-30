using System;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>遠征中のシスターの予備MP。個体の生成前にロードしても同じ枠の値を参照する。</summary>
    public sealed class ExpeditionCompanionReserve : IResetOnNextPlaythrough, ISaveableLoadPreflight
    {
        [Serializable]
        private sealed class Snapshot
        {
            public double? remaining { get; set; }
        }

        public string SaveId => nameof(ExpeditionCompanionReserve);
        internal double? Remaining { get; set; }

        object ISaveable.Serialize() => new Snapshot { remaining = Remaining };
        void ISaveableWithMissingEntry.RestoreMissingEntry() => Remaining = null;
        void ISaveableLoadPreflight.ValidateLoad(object data) => Read(data);
        void ISaveable.Deserialize(object data) => Remaining = Read(data);

        private static double? Read(object data)
        {
            Snapshot saved = data is JObject json ? json.ToObject<Snapshot>() : data as Snapshot;
            if (saved == null || (saved.remaining is double amount && (!double.IsFinite(amount) || amount < 0)))
            {
                throw new ArgumentException("シスターの予備MPが不正です。");
            }
            return saved.remaining;
        }
    }
}
