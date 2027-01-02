using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Game.Core
{
    /// <summary>本編の召喚魔物を区別する役割（ロール）軸。エリア追加に合わせて拡張する基準とする。</summary>
    public enum SummonRole : byte
    {
        Unspecified = 0,
        Vanguard = 1,
        Marksman = 2,
        Disruptor = 3,
        Exploration = 4,
        Apex = 5,
        Trickster = 6,
        Support = 7
    }

    /// <summary>通常探索で呼べる種と一体のコストから、出発前の編成を確定する。</summary>
    public sealed class ExpeditionSquad : ISaveableWithMissingEntry, ISaveableWithOwnedSnapshot
    {
        /// <summary>編成画面に表示する役割ラベルを返す。未指定または定義外は空文字を返す。</summary>
        public static string FormatRole(SummonRole role)
        {
            switch (role)
            {
                case SummonRole.Vanguard:
                    return "盾・足止め";
                case SummonRole.Marksman:
                    return "遠距離・対高台";
                case SummonRole.Disruptor:
                    return "崩し・状態異常";
                case SummonRole.Exploration:
                    return "探索・ギミック";
                case SummonRole.Apex:
                    return "切り札";
                case SummonRole.Trickster:
                    return "撹乱・陽動";
                case SummonRole.Support:
                    return "支援・補助";
                default:
                    return string.Empty;
            }
        }

        [Serializable]
        public struct Species
        {
            [Tooltip("解放イベントと同じ種ID")]
            [SerializeField] private string speciesId;
            [Min(1)]
            [SerializeField] private int costPerUnit;
            [SerializeField] private string displayName;
            [Tooltip("編成画面に表示する役割（ロール）区分")]
            [SerializeField] private SummonRole role;
            [Tooltip("得意な地形や敵構成を短く示す補足文")]
            [SerializeField] private string roleSummary;

            public string SpeciesId => speciesId;
            public int CostPerUnit => costPerUnit;
            public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? speciesId : displayName;
            public SummonRole Role => role;
            public string RoleLabel => FormatRole(role);
            public string RoleSummary => NormalizeSummary(roleSummary);

            public Species(
                string speciesId,
                int costPerUnit,
                string displayName = null,
                SummonRole role = SummonRole.Unspecified,
                string roleSummary = null)
            {
                this.speciesId = speciesId;
                this.costPerUnit = costPerUnit;
                this.displayName = displayName;
                this.role = role;
                this.roleSummary = NormalizeSummary(roleSummary);
            }

            internal Species Normalize()
            {
                roleSummary = NormalizeSummary(roleSummary);
                return this;
            }

            private static string NormalizeSummary(string value)
                => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        }

        public const int k_TeamCount = 4;

        [Serializable]
        public readonly struct Selection
        {
            [JsonProperty("speciesId")]
            public string SpeciesId { get; }
            [JsonProperty("count")]
            public int Count { get; }

            // 旧セーブの省略値 0 は第1隊。表示時にだけ 1 を足す。
            [JsonProperty("team")]
            public int Team { get; }

            [JsonConstructor]
            public Selection(string speciesId, int count, int team = 0)
            {
                SpeciesId = speciesId;
                Count = count;
                Team = team;
            }
        }

        private readonly ExpeditionAidUnlocks _unlocks;
        private readonly Species[] _species;
        private readonly Dictionary<string, int> _costBySpecies = new Dictionary<string, int>(StringComparer.Ordinal);

        public bool UsesSisterSummoning { get; }
        // 単価は正の整数。コスト制のとき、配置の見積もりに使える最大体数は予算以下。
        public int MaxCount => UsesSisterSummoning ? MaxCost : _maxCount;
        private readonly int _maxCount;
        private readonly int _baseCost;
        private readonly SisterProgression _blessing;
        public int BlessingLevel => _blessing?.Level ?? SisterProgressionTable.k_InitialLevel;
        public int MaxCost => CostAtLevel(BlessingLevel);

        public int CostAtLevel(int level) => UsesSisterSummoning
            ? (int)Math.Min(int.MaxValue, (long)_baseCost + SisterProgressionTable.SummonCostBonus(level))
            : _baseCost;
        public IReadOnlyList<Selection> Confirmed { get; private set; } = Array.Empty<Selection>();
        public int ConfirmedCount { get; private set; }
        public int ConfirmedCost { get; private set; }
        public string SaveId => "ExpeditionSquad";

        public ExpeditionSquad(ExpeditionAidUnlocks unlocks, IReadOnlyList<Species> species, int maxCount, int maxCost,
            bool sisterSummoning = false, SisterProgression blessing = null)
        {
            _unlocks = unlocks ?? throw new ArgumentNullException(nameof(unlocks));
            if (species == null)
            {
                throw new ArgumentNullException(nameof(species));
            }
            if (maxCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCount));
            }
            if (maxCost < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCost));
            }

            UsesSisterSummoning = sisterSummoning;
            _blessing = blessing;
            _maxCount = maxCount;
            _baseCost = maxCost;
            _species = new Species[species.Count];
            for (int index = 0; index < species.Count; index++)
            {
                Species entry = species[index];
                if (string.IsNullOrWhiteSpace(entry.SpeciesId) || entry.CostPerUnit <= 0
                    || !_costBySpecies.TryAdd(entry.SpeciesId, entry.CostPerUnit))
                {
                    throw new ArgumentException("Each squad species needs a unique ID and a positive cost.", nameof(species));
                }
                _species[index] = entry.Normalize();
            }
        }

        /// <summary>現在解放されている種を、設定アセットの順番で返す。</summary>
        public IEnumerable<Species> GetUnlockedSpecies()
        {
            foreach (Species entry in _species)
            {
                if (_unlocks.IsUnlocked(entry.SpeciesId))
                {
                    yield return entry;
                }
            }
        }

        /// <summary>設定アセットに登録された種別定義を解放有無によらず取得する。</summary>
        public bool TryGetSpecies(string speciesId, out Species species)
        {
            if (!string.IsNullOrEmpty(speciesId))
            {
                for (int i = 0; i < _species.Length; i++)
                {
                    if (string.Equals(_species[i].SpeciesId, speciesId, StringComparison.Ordinal))
                    {
                        species = _species[i];
                        return true;
                    }
                }
            }
            species = default;
            return false;
        }

        /// <summary>候補の合計を計算する。上限を超える編成も、確定前の表示用に計算できる。</summary>
        public bool TryMeasure(IReadOnlyList<Selection> selections, out int totalCount, out int totalCost)
        {
            totalCount = 0;
            totalCost = 0;
            if (selections == null)
            {
                return false;
            }

            HashSet<(string species, int team)> seen = new();
            long count = 0;
            long cost = 0;
            foreach (Selection selection in selections)
            {
                string speciesId = selection.SpeciesId;
                if (selection.Count <= 0 || string.IsNullOrWhiteSpace(speciesId)
                    || !_costBySpecies.TryGetValue(speciesId, out int costPerUnit)
                    || !_unlocks.IsUnlocked(speciesId) || selection.Team < 0 || selection.Team >= k_TeamCount
                    || !seen.Add((speciesId, selection.Team)))
                {
                    return false;
                }

                count += selection.Count;
                cost += (long)costPerUnit * selection.Count;
                if (count > int.MaxValue || cost > int.MaxValue)
                {
                    return false;
                }
            }

            totalCount = (int)count;
            totalCost = (int)cost;
            return true;
        }

        public bool FitsBudget(int count, int cost) => (UsesSisterSummoning || count <= MaxCount) && cost <= MaxCost;

        /// <summary>出撃先の予算に収まる場合だけ確定値を入れ替える。</summary>
        public bool TryConfirm(IReadOnlyList<Selection> selections)
        {
            if (selections == null)
            {
                return false;
            }

            Selection[] snapshot = selections.ToArray();
            if (!TryMeasure(snapshot, out int count, out int cost) || !FitsBudget(count, cost))
            {
                return false;
            }

            Confirmed = Array.AsReadOnly(snapshot);
            ConfirmedCount = count;
            ConfirmedCost = cost;
            return true;
        }

        object ISaveable.Serialize() => Confirmed.ToArray();

        void ISaveable.Deserialize(object data)
        {
            Selection[] saved = data as Selection[];
            if (data is JArray json)
            {
                try
                {
                    saved = json.ToObject<Selection[]>();
                }
                catch (JsonException)
                {
                    // 読めない編成は、別スロットの確定値を引き継がずに初期化する。
                }
            }
            if (!TryConfirm(saved))
            {
                ClearConfirmedSelection();
            }
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry() => ClearConfirmedSelection();

        private void ClearConfirmedSelection()
        {
            Confirmed = Array.Empty<Selection>();
            ConfirmedCount = 0;
            ConfirmedCost = 0;
        }
    }
}
