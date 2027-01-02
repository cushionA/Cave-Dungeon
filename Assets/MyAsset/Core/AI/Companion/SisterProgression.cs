using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>撃破済みの強敵と祭壇で確定したシスターの加護を次の周回へ引き継ぐ。</summary>
    public sealed class SisterProgression : ISaveableWithMissingEntry, ISaveableLoadPreflight
    {
        [Serializable]
        private sealed class Snapshot
        {
            public int level;
            public string[] defeatedIds;
        }

        private HashSet<string> _defeatedIds = new(StringComparer.Ordinal);

        public string SaveId => nameof(SisterProgression);
        public int Level { get; private set; } = SisterProgressionTable.k_InitialLevel;
        /// <summary>非消費の貴重品「加護の欠片」。旧セーブも初回撃破1件を1個として扱う。</summary>
        public int ShardCount => _defeatedIds.Count;
        public int DefeatCount => ShardCount;
        /// <summary>祭壇で今「許しを得る」を選んだ場合の到達レベル。</summary>
        public int PendingLevel => SisterProgressionTable.LevelForDefeats(ShardCount);
        /// <summary>現在の加護を一段上げるために必要な累計撃破数。最大レベルでは0。</summary>
        public int NextRequiredDefeats => SisterProgressionTable.NextRequiredDefeats(Level);
        public int MaxMpBonus => SisterProgressionTable.MaxMpBonus(Level);
        public int ReserveMpBonus => SisterProgressionTable.ReserveMpBonus(Level);
        public float MagicMultiplier => SisterProgressionTable.MagicMultiplier(Level);
        public float GuardStrength => SisterProgressionTable.GuardStrength(Level);
        /// <summary>戦術の「祈る」を使えるか。祭壇での成長が確定してから解放する。</summary>
        public bool CanPray => Level >= SisterProgressionTable.k_PrayerLevel;

        public event Action Advanced;

        public bool RecordDefeat(string stableId) =>
            !string.IsNullOrWhiteSpace(stableId) && _defeatedIds.Add(stableId.Trim());

        /// <summary>祭壇の「許しを得る」で達した段階まで進める。セーブやロードでは呼ばない。</summary>
        public void AdvanceAtAltar()
        {
            int next = PendingLevel;
            if (next <= Level) { return; }
            Level = next;
            Advanced?.Invoke();
        }

        object ISaveable.Serialize()
        {
            string[] ids = new string[DefeatCount];
            _defeatedIds.CopyTo(ids);
            Array.Sort(ids, StringComparer.Ordinal);
            return new Snapshot { level = Level, defeatedIds = ids };
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry()
        {
            Level = SisterProgressionTable.k_InitialLevel;
            _defeatedIds.Clear();
        }

        void ISaveableLoadPreflight.ValidateLoad(object data) => Read(data);
        void ISaveable.Deserialize(object data) => (Level, _defeatedIds) = Read(data);

        private static (int level, HashSet<string> ids) Read(object data)
        {
            Snapshot saved = data is JObject json ? json.ToObject<Snapshot>() : data as Snapshot;
            if (saved?.defeatedIds == null || saved.level < SisterProgressionTable.k_InitialLevel
                || saved.level > SisterProgressionTable.LevelForDefeats(saved.defeatedIds.Length))
            {
                throw new ArgumentException("シスターの加護レベルと撃破記録が一致しません。");
            }

            HashSet<string> ids = new(StringComparer.Ordinal);
            foreach (string id in saved.defeatedIds)
            {
                if (string.IsNullOrWhiteSpace(id) || id != id.Trim() || !ids.Add(id))
                {
                    throw new ArgumentException("シスターの強敵撃破記録に無効なIDまたは重複があります。");
                }
            }
            return (saved.level, ids);
        }
    }
}
