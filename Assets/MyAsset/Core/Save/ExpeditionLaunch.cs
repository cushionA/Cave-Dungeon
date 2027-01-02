using System;
using System.Threading;
using System.Threading.Tasks;

namespace Game.Core
{
    public enum ExpeditionSlotStatus { Empty, Ready, Unavailable }

    /// <summary>一覧に必要な情報だけを保持する。ロード用の保存項目には参照を持たない。</summary>
    public readonly struct ExpeditionSlotSummary
    {
        [Newtonsoft.Json.JsonConstructor]
        public ExpeditionSlotSummary(ExpeditionSlotStatus status, int slotIndex = -1, string scenePath = null,
            string savePointId = null, int cycleNumber = 0, string timestamp = null, long playTimeSeconds = -1, string fieldScene = null)
        {
            Status = status;
            SlotIndex = slotIndex;
            ScenePath = scenePath;
            SavePointId = savePointId;
            CycleNumber = cycleNumber;
            Timestamp = timestamp;
            PlayTimeSeconds = playTimeSeconds;
            FieldScene = fieldScene;
            Screenshot = null;
        }

        public ExpeditionSlotStatus Status { get; }
        public int SlotIndex { get; }
        public string ScenePath { get; }
        public string SavePointId { get; }
        public int CycleNumber { get; }
        public string Timestamp { get; }
        /// <summary>累計プレイ時間（秒）。プレイ時間を記録する前のセーブでは -1。</summary>
        // 項目のない旧形式の見出しを 0 秒と読まないよう、欠けている場合は -1 を入れる。
        [System.ComponentModel.DefaultValue(-1L)]
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Populate)]
        public long PlayTimeSeconds { get; }

        /// <summary>現在地で保存した場合の床のシーン。ScenePath と SavePointId は起動先と再挑戦の拠点。</summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string FieldScene { get; }

        [Newtonsoft.Json.JsonIgnore] public byte[] Screenshot { get; }

        internal ExpeditionSlotSummary(ExpeditionSlotSummary summary, byte[] screenshot)
            : this(summary.Status, summary.SlotIndex, summary.ScenePath, summary.SavePointId, summary.CycleNumber,
                summary.Timestamp, summary.PlayTimeSeconds, summary.FieldScene)
        {
            Screenshot = screenshot;
        }
    }

    /// <summary>タイトルから再開するために検証した保存先とスロット。</summary>
    public readonly struct ExpeditionSlot
    {
        internal SaveSlotData Data { get; }
        internal string SourceText { get; }
        public ExpeditionSlotStatus Status { get; }
        public string ScenePath { get; }
        public string SavePointId { get; }
        public int CycleNumber { get; }
        public string Timestamp => Data?.timestamp;

        internal ExpeditionSlot(ExpeditionSlotStatus status, SaveSlotData data = null, string scenePath = null,
            string savePointId = null, int cycleNumber = 0, string sourceText = null)
        {
            Status = status;
            Data = data;
            ScenePath = scenePath;
            SavePointId = savePointId;
            CycleNumber = cycleNumber;
            SourceText = sourceText;
        }
    }

    public static class ExpeditionLaunch
    {
        /// <summary>ディスク検証はワーカーで行う。再開先がビルドに含まれるかは呼び出し元で確認する。</summary>
        public static Task<ExpeditionSlotSummary[]> ReadSlotSummariesAsync(SaveDataStore store, int firstSlot, int count,
            CancellationToken cancellationToken)
        {
            if (store == null) { throw new ArgumentNullException(nameof(store)); }
            if ((uint)firstSlot >= SaveManager.k_MaxSlots || count < 1 || count > SaveManager.k_MaxSlots - firstSlot)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
            return Task.Run(() =>
            {
                var summaries = new ExpeditionSlotSummary[count];
                for (int i = 0; i < count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    summaries[i] = store.ReadExpeditionSummary(firstSlot + i, cancellationToken);
                }
                return summaries;
            }, cancellationToken);
        }

        public static ExpeditionSlotSummary ReadSlotSummary(SaveDataStore store, int slot, Func<string, bool> isSupportedScene)
        {
            var unavailable = new ExpeditionSlotSummary(ExpeditionSlotStatus.Unavailable);
            if (store == null || (uint)slot >= SaveManager.k_MaxSlots || isSupportedScene == null) { return unavailable; }
            ExpeditionSlotSummary summary = store.ReadExpeditionSummary(slot);
            return summary.Status == ExpeditionSlotStatus.Ready && !isSupportedScene(summary.ScenePath)
                ? unavailable : summary;
        }

        public static ExpeditionSlot ReadSlot(SaveDataStore store, int slot, Func<string, bool> isSupportedScene)
        {
            var unavailable = new ExpeditionSlot(ExpeditionSlotStatus.Unavailable);
            if (store == null || (uint)slot >= SaveManager.k_MaxSlots || isSupportedScene == null) { return unavailable; }
            if (!store.HasSlotFiles(slot)) { return new ExpeditionSlot(ExpeditionSlotStatus.Empty); }

            SaveSlotData saved = store.ReadForLaunch(slot, out string sourceText);
            if (saved?.slotIndex != slot) { return unavailable; }
            ExpeditionSlotSummary summary = Describe(saved);
            return summary.Status == ExpeditionSlotStatus.Ready && isSupportedScene(summary.ScenePath)
                ? new ExpeditionSlot(ExpeditionSlotStatus.Ready, saved, summary.ScenePath, summary.SavePointId, summary.CycleNumber, sourceText)
                : unavailable;
        }

        internal static ExpeditionSlotSummary Describe(SaveSlotData saved)
        {
            var unavailable = new ExpeditionSlotSummary(ExpeditionSlotStatus.Unavailable);
            if (saved?.entries == null) { return unavailable; }
            int cycleNumber = 1;
            if (saved.entries.TryGetValue(ExpeditionPlaythrough.k_SaveId, out object cycle)
                && !ExpeditionPlaythrough.TryReadCycle(cycle, out cycleNumber)) { return unavailable; }

            string scenePath;
            string savePointId = null;
            string fieldScene = null;
            bool valid = saved.entries.ContainsKey(ExpeditionCheckpoint.k_SaveId)
                ? ExpeditionCheckpoint.TryReadDestination(saved, out scenePath, out savePointId, out fieldScene)
                : ExpeditionNextPlaythrough.TryReadStartScene(saved, out scenePath) && cycleNumber >= 2;
            long playTimeSeconds = saved.entries.TryGetValue(ExpeditionPlayTime.k_SaveId, out object playTime)
                && ExpeditionPlayTime.TryReadSeconds(playTime, out long seconds) ? seconds : -1;
            return valid
                ? new ExpeditionSlotSummary(ExpeditionSlotStatus.Ready, saved.slotIndex, scenePath, savePointId, cycleNumber,
                    saved.timestamp, playTimeSeconds, fieldScene)
                : unavailable;
        }

        /// <summary>シーンの準備中に保存内容が変わっていない場合だけ、現在のスロットを返す。</summary>
        public static bool TryReadUnchangedSlot(SaveDataStore store, int slot, Func<string, bool> isSupportedScene,
            ExpeditionSlot selected, out ExpeditionSlot current)
        {
            current = ReadSlot(store, slot, isSupportedScene);
            if (selected.Status != current.Status) { return false; }
            return current.Status == ExpeditionSlotStatus.Empty
                || (current.Status == ExpeditionSlotStatus.Ready && selected.Data.slotIndex == slot
                    && string.Equals(current.SourceText, selected.SourceText, StringComparison.Ordinal));
        }

        public static bool TryRestoreCheckpoint(SaveManager saves, ExpeditionSlot launch, string scenePath, string savePointId,
            out ExpeditionCheckpoint.Resources resources, Func<ExpeditionCheckpoint.Resources, bool> placeKnight)
        {
            resources = default;
            return launch.Status == ExpeditionSlotStatus.Ready && saves != null
                && ExpeditionCheckpoint.TryRestoreSlot(saves, saves.ActiveSlotIndex, launch.Data, scenePath, savePointId,
                    out resources, placeKnight);
        }

        public static bool TryRestoreStart(SaveManager saves, ExpeditionSlot launch, string scenePath)
        {
            return launch.Status == ExpeditionSlotStatus.Ready && launch.SavePointId == null && launch.CycleNumber >= 2
                && saves != null && saves.ActiveSlotIndex == launch.Data.slotIndex
                && string.Equals(launch.ScenePath, scenePath, StringComparison.Ordinal)
                && saves.TryLoadSlot(saves.ActiveSlotIndex, launch.Data);
        }
    }
}
