using System;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>
    /// 遠征の累計プレイ時間。周回をまたいで引き継ぎ、スロットには秒単位の整数で保存する。
    /// 項目のない旧セーブでは 0 から数え直す。
    /// </summary>
    public sealed class ExpeditionPlayTime : ISaveableWithMissingEntry, ISaveableWithLoadRollback, ISaveableLoadPreflight
    {
        public const string k_SaveId = "ExpeditionPlayTime";
        // double で正確に表せ、long へ戻しても範囲を超えない上限（約2.85億年）。
        private const double k_MaxSeconds = 9e15;

        private double _seconds;

        public string SaveId => k_SaveId;

        /// <summary>累計の秒数（端数を含む）。</summary>
        public double TotalSeconds => _seconds;

        /// <summary>経過時間を加える。負・非数・無限大の値は無視する。</summary>
        public void Add(float deltaSeconds)
        {
            if (float.IsNaN(deltaSeconds) || float.IsInfinity(deltaSeconds) || deltaSeconds <= 0f) { return; }
            _seconds = Math.Min(_seconds + deltaSeconds, k_MaxSeconds);
        }

        object ISaveable.Serialize() => (long)Math.Floor(_seconds);

        void ISaveable.Deserialize(object data) => _seconds = Math.Min(RequireSeconds(data), k_MaxSeconds);

        void ISaveableLoadPreflight.ValidateLoad(object data) => RequireSeconds(data);

        object ISaveableWithLoadRollback.CaptureLoadRollback() => _seconds;

        void ISaveableWithLoadRollback.RestoreLoadRollback(object snapshot) => _seconds = (double)snapshot;

        void ISaveableWithMissingEntry.RestoreMissingEntry() => _seconds = 0d;

        /// <summary>保存された秒数を読む。0 以上の整数だけを受け付ける。</summary>
        internal static bool TryReadSeconds(object data, out long seconds)
        {
            if (data is JValue value && value.Type == JTokenType.Integer)
            {
                return long.TryParse(value.ToString(Formatting.None), NumberStyles.None, CultureInfo.InvariantCulture, out seconds);
            }
            seconds = data switch
            {
                int number when number >= 0 => number,
                long number when number >= 0 => number,
                _ => -1,
            };
            return seconds >= 0;
        }

        private static long RequireSeconds(object data) => TryReadSeconds(data, out long seconds)
            ? seconds : throw new FormatException("ExpeditionPlayTime のプレイ時間が無効です。");
    }
}
