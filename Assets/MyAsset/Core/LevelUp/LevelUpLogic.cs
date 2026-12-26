using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>
    /// LevelUpLogicのセーブデータ。
    /// </summary>
    [Serializable]
    [JsonConverter(typeof(LevelUpSaveDataReader))]
    public struct LevelUpSaveData
    {
        public int level;
        public int currentExp;
        public int availablePoints;
        public StatModifier allocatedStats;
    }

    // Json.NET の暗黙の文字列・小数変換で破損した値が正常な割り振りに見えないようにする。
    internal sealed class LevelUpSaveDataReader : JsonConverter<LevelUpSaveData>
    {
        public override bool CanWrite => false;

        public override void WriteJson(JsonWriter writer, LevelUpSaveData value, JsonSerializer serializer)
            => throw new NotSupportedException();

        public override LevelUpSaveData ReadJson(JsonReader reader, Type objectType, LevelUpSaveData existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            JObject json = JObject.Load(reader);
            JToken allocated = json["allocatedStats"];
            if (allocated != null && allocated.Type != JTokenType.Object)
            {
                throw new JsonSerializationException("成長データの能力配分が不正です。");
            }
            return new LevelUpSaveData
            {
                level = ReadInt(json, "level"),
                currentExp = ReadInt(json, "currentExp"),
                availablePoints = ReadInt(json, "availablePoints"),
                allocatedStats = new StatModifier
                {
                    str = ReadInt(allocated, "str"), dex = ReadInt(allocated, "dex"),
                    intel = ReadInt(allocated, "intel"), vit = ReadInt(allocated, "vit"),
                    mnd = ReadInt(allocated, "mnd"), end = ReadInt(allocated, "end"),
                },
            };
        }

        private static int ReadInt(JToken parent, string name)
        {
            JToken field = parent?[name];
            if (field == null) { return 0; }
            if (field.Type != JTokenType.Integer) { throw new JsonSerializationException($"成長データの{name}が整数ではありません。"); }
            return (int)field;
        }
    }

    /// <summary>
    /// Handles experience accumulation, level-up judgment, stat point allocation,
    /// and vitals recalculation.
    /// </summary>
    public class LevelUpLogic : ISaveableWithMissingEntry, ISaveableLoadPreflight
    {
        public const int k_PointsPerLevel = 3;
        public const int k_HpPerVit = 10;
        public const int k_MpPerMnd = 5;

        /// <summary>
        /// LevelUpConfig 未注入時のデフォルト最大レベル。
        /// 本番は GameManager 初期化時または SetDefaultConfig で LevelUpConfig SO を差し替える。
        /// </summary>
        public const int k_DefaultMaxLevel = 99;

        /// <summary>
        /// 後方互換用の最大レベル定数。既存テストやコードからの参照を保持するため残置。
        /// 新規コードは LevelUpConfig SO の maxLevel を参照すること。
        /// </summary>
        public const int k_MaxLevel = k_DefaultMaxLevel;

        /// <summary>
        /// プロセス全体でのデフォルト LevelUpConfig。GameManager 初期化時にセットされる想定。
        /// 未セット時はコンストラクタが内部でランタイム default (maxLevel = k_DefaultMaxLevel) を用意する。
        /// </summary>
        private static LevelUpConfig s_defaultConfig;

        private int _currentExp;
        private int _level;
        private int _availablePoints;
        private StatModifier _allocatedStats;
        private readonly int _initialLevel;
        private readonly LevelUpConfig _config;
        private Func<int[]> _resolveStatCaps;

        /// <summary>復元時の現世代の騎士から、ポイント割り振りと同じ順の上限を取得する。</summary>
        public void SetStatCapsResolver(Func<int[]> resolveStatCaps) => _resolveStatCaps = resolveStatCaps;

        public int CurrentExp => _currentExp;
        public int Level => _level;
        public int AvailablePoints => _availablePoints;
        public StatModifier AllocatedStats => _allocatedStats;
        public CharacterGrowth Growth => new CharacterGrowth { level = _level, allocatedStats = _allocatedStats };

        /// <summary>このインスタンスが参照する最大レベルキャップ。</summary>
        public int MaxLevel => _config != null ? _config.maxLevel : k_DefaultMaxLevel;

        /// <summary>
        /// プロセス全体のデフォルト LevelUpConfig を設定する。
        /// GameManager 初期化時に呼び出し、以降生成される LevelUpLogic に適用される。
        /// null を渡すとリセットされ、k_DefaultMaxLevel が使用される。
        /// </summary>
        public static void SetDefaultConfig(LevelUpConfig config)
        {
            s_defaultConfig = config;
        }

        /// <summary>現在のデフォルト LevelUpConfig を取得する (null 可)。</summary>
        public static LevelUpConfig GetDefaultConfig()
        {
            return s_defaultConfig;
        }

        public LevelUpLogic(int initialLevel = 1)
            : this(initialLevel, s_defaultConfig)
        {
        }

        public LevelUpLogic(int initialLevel, LevelUpConfig config)
        {
            if (initialLevel < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(initialLevel), "Level must be at least 1.");
            }

            _config = config;
            _initialLevel = initialLevel;
            Reset();
        }

        /// <summary>
        /// 次のレベルに必要な経験値。上限到達後は次のレベルがないため 0。
        /// </summary>
        public int GetExpForNextLevel()
        {
            return _level >= MaxLevel ? 0 : (int)Math.Min((long)_level * 100, int.MaxValue);
        }

        /// <summary>
        /// Adds experience points and triggers level-ups as needed.
        /// Returns the number of levels gained.
        /// </summary>
        public int AddExp(int amount)
        {
            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Experience amount cannot be negative.");
            }

            long remainingExp = (long)_currentExp + amount;
            int levelsGained = 0;
            int maxLevel = MaxLevel;

            while (_level < maxLevel && remainingExp >= GetExpForNextLevel())
            {
                remainingExp -= GetExpForNextLevel();
                _level++;
                _availablePoints += k_PointsPerLevel;
                levelsGained++;
            }

            // 最大レベル到達時は余剰 exp を破棄（無限蓄積防止）
            _currentExp = _level < maxLevel ? (int)remainingExp : 0;

            return levelsGained;
        }

        /// <summary>装備・素体の能力値を含めず、現在の配分と残りポイントだけで判定する。</summary>
        public bool CanAllocatePoint(StatType stat, int[] statCaps = null)
        {
            if (_availablePoints <= 0 || (int)stat > (int)StatType.End) { return false; }
            int allocated = GetAllocatedValue(stat);
            return allocated < int.MaxValue
                && (statCaps == null || statCaps.Length < 6 || allocated < statCaps[(int)stat]);
        }

        /// <summary>
        /// Allocates one stat point to the specified stat.
        /// Returns true if allocation succeeded, false if no points available
        /// or the stat has reached its cap.
        /// </summary>
        /// <param name="stat">振るステータスの種類。</param>
        /// <param name="statCaps">
        /// 各ステータスの上限値（Str/Dex/Intel/Vit/Mnd/End の順、要素数 6）。
        /// null または要素数不足なら上限チェックをスキップする。
        /// </param>
        public bool AllocatePoint(StatType stat, int[] statCaps = null)
        {
            if (!CanAllocatePoint(stat, statCaps)) { return false; }
            _availablePoints--;

            switch (stat)
            {
                case StatType.Str:
                    _allocatedStats.str++;
                    break;
                case StatType.Dex:
                    _allocatedStats.dex++;
                    break;
                case StatType.Intel:
                    _allocatedStats.intel++;
                    break;
                case StatType.Vit:
                    _allocatedStats.vit++;
                    break;
                case StatType.Mnd:
                    _allocatedStats.mnd++;
                    break;
                case StatType.End:
                    _allocatedStats.end++;
                    break;
                default:
                    _availablePoints++;
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 振り直し: 全てのステータスを 0 に戻し、
        /// 振れるポイントを `_level * k_PointsPerLevel` に復元する。
        /// 特殊アイテム消費トリガーを想定しているため、コスト処理は呼び出し元の責任。
        /// </summary>
        public void RefundAllStatusPoints()
        {
            _allocatedStats = default;
            _availablePoints = _level * k_PointsPerLevel;
        }

        /// <summary>
        /// 指定ステータスを指定ポイント分減らし、振れるポイントを増やす。
        /// 負の points または現在値を超える points が渡された場合は false を返し、状態を変更しない。
        /// </summary>
        public bool RefundStatus(StatType stat, int points)
        {
            if (points < 0)
            {
                return false;
            }
            if (points == 0)
            {
                return true;
            }

            int currentValue = GetAllocatedValue(stat);
            if (points > currentValue)
            {
                return false;
            }

            switch (stat)
            {
                case StatType.Str:
                    _allocatedStats.str -= points;
                    break;
                case StatType.Dex:
                    _allocatedStats.dex -= points;
                    break;
                case StatType.Intel:
                    _allocatedStats.intel -= points;
                    break;
                case StatType.Vit:
                    _allocatedStats.vit -= points;
                    break;
                case StatType.Mnd:
                    _allocatedStats.mnd -= points;
                    break;
                case StatType.End:
                    _allocatedStats.end -= points;
                    break;
                default:
                    return false;
            }

            _availablePoints += points;
            return true;
        }

        /// <summary>
        /// 指定ステータスの現在の割り振り値を返す。
        /// </summary>
        private int GetAllocatedValue(StatType stat)
        {
            switch (stat)
            {
                case StatType.Str: return _allocatedStats.str;
                case StatType.Dex: return _allocatedStats.dex;
                case StatType.Intel: return _allocatedStats.intel;
                case StatType.Vit: return _allocatedStats.vit;
                case StatType.Mnd: return _allocatedStats.mnd;
                case StatType.End: return _allocatedStats.end;
                default: return 0;
            }
        }

        /// <summary>
        /// statCaps から動的最大レベルを算出し、ハードキャップ (LevelUpConfig.maxLevel) との min を返す。
        /// 動的最大レベル = sum(statCaps) / k_PointsPerLevel
        /// 実効最大レベル = Min(dynamicMaxLevel, hardCap)
        /// statCaps が null または要素数不足の場合は hardCap を返す。
        ///
        /// ハードキャップは B3 で導入された <see cref="LevelUpConfig"/> SO (静的デフォルト) を優先参照し、
        /// SO 未設定時は <see cref="k_DefaultMaxLevel"/> にフォールバックする。これにより SO で
        /// maxLevel を差し替えれば動的最大レベル算出も自動連動する。
        /// </summary>
        public static int GetEffectiveMaxLevel(int[] statCaps)
        {
            LevelUpConfig config = GetDefaultConfig();
            int hardCap = config != null ? config.maxLevel : k_DefaultMaxLevel;

            if (statCaps == null || statCaps.Length < 6)
            {
                return hardCap;
            }

            int sum = 0;
            for (int i = 0; i < 6; i++)
            {
                int cap = statCaps[i];
                if (cap < 0)
                {
                    cap = 0;
                }
                sum += cap;
            }

            int dynamicMaxLevel = sum / k_PointsPerLevel;
            return Math.Min(dynamicMaxLevel, hardCap);
        }

        public CharacterVitals RecalculateVitals(in CharacterBaseStats basis, in CharacterVitals current)
        {
            return CharacterStatCalculator.RecalculateVitals(basis, Growth, current);
        }

        // ===== ISaveable =====

        public string SaveId => "LevelUpLogic";

        void ISaveableWithMissingEntry.RestoreMissingEntry() => Reset();

        private void Reset()
        {
            _level = _initialLevel;
            _currentExp = 0;
            _availablePoints = 0;
            _allocatedStats = default;
        }

        object ISaveable.Serialize()
        {
            return new LevelUpSaveData
            {
                level = _level,
                currentExp = _currentExp,
                availablePoints = _availablePoints,
                allocatedStats = _allocatedStats
            };
        }

        private static LevelUpSaveData ReadSaveData(object data) => data switch
        {
            LevelUpSaveData direct => direct,
            JObject json => json.ToObject<LevelUpSaveData>(),
            _ => throw new FormatException("成長データの形式が不正です。"),
        };

        void ISaveableLoadPreflight.ValidateLoad(object data)
        {
            LevelUpSaveData saved = ReadSaveData(data);
            int maxLevel = MaxLevel;
            if (saved.level < 1 || saved.level > maxLevel || saved.currentExp < 0
                || saved.currentExp >= Math.Min((long)saved.level * 100, int.MaxValue)
                || (saved.level == maxLevel && saved.currentExp != 0) || saved.availablePoints < 0)
            {
                throw new FormatException("成長データのレベル、経験値または未使用ポイントが不正です。");
            }

            int[] caps = _resolveStatCaps?.Invoke();
            StatModifier stats = saved.allocatedStats;
            int[] points = { stats.str, stats.dex, stats.intel, stats.vit, stats.mnd, stats.end };
            long total = saved.availablePoints;
            for (int i = 0; i < points.Length; i++)
            {
                if (points[i] < 0 || (caps != null && caps.Length >= points.Length && points[i] > Math.Max(0, caps[i])))
                {
                    throw new FormatException($"成長データの{(StatType)i}の配分が不正です。");
                }
                total += points[i];
            }
            // 初期ポイントを持たない旧形式と、全振り直しによる level × 3 の両方を許す。
            if (total > (long)saved.level * k_PointsPerLevel) { throw new FormatException("成長ポイントの総量が上限を超えています。"); }
        }

        void ISaveable.Deserialize(object data)
        {
            LevelUpSaveData saveData = ReadSaveData(data);
            _level = saveData.level;
            _currentExp = saveData.currentExp;
            _availablePoints = saveData.availablePoints;
            _allocatedStats = saveData.allocatedStats;
        }
    }

    public enum StatType : byte
    {
        Str,
        Dex,
        Intel,
        Vit,
        Mnd,
        End
    }
}
