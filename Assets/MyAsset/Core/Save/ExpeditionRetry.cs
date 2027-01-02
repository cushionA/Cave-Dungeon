using System;

namespace Game.Core
{
    /// <summary>明示の再挑戦で読み込むチェックポイントと、敗北時に確定した残高を保持する。</summary>
    public sealed class ExpeditionRetry
    {
        private readonly SaveDataStore _store;
        private readonly ExpeditionSlot _checkpoint;
        private readonly ulong _diskRevision;
        private readonly int _remainingBalance;
        private bool _applying;
        private bool _completed;

        public int Slot => _checkpoint.Data.slotIndex;
        public string ScenePath => _checkpoint.ScenePath;
        public string SavePointId => _checkpoint.SavePointId;

        public bool IsCheckpointCurrent() => !_applying && !_completed && HasUnchangedCheckpoint();

        private ExpeditionRetry(SaveDataStore store, ExpeditionSlot checkpoint, ulong diskRevision, int defeatedBalance)
        {
            _store = store;
            _checkpoint = checkpoint;
            _diskRevision = diskRevision;
            _remainingBalance = defeatedBalance - CurrencyManager.CalculateDeathPenalty(defeatedBalance);
        }

        /// <summary>敗北時の基準と採用中の保存本文が異なれば、ペナルティを書き込まず枠選択に戻す。</summary>
        public static bool TryPrepare(SaveDataStore store, int slot, CurrencyManager.DefeatBalance defeat,
            Func<string, bool> isSupportedScene, out ExpeditionRetry retry, out bool returnToTitle)
        {
            retry = null;
            returnToTitle = false;
            if (!defeat.TryResolve(out int balance, out SaveDataStore.CheckpointSource source)
                || !TryPrepare(store, slot, balance, isSupportedScene, out retry, out returnToTitle)) { return false; }
            if (source != null && source.Matches(retry._checkpoint.Data.source)) { return true; }
            retry = null;
            returnToTitle = true;
            return false;
        }

        public static bool TryPrepare(SaveDataStore store, int slot, int defeatedBalance,
            Func<string, bool> isSupportedScene, out ExpeditionRetry retry)
        {
            return TryPrepare(store, slot, defeatedBalance, isSupportedScene, out retry, out _);
        }

        public static bool TryPrepare(SaveDataStore store, int slot, int defeatedBalance,
            Func<string, bool> isSupportedScene, out ExpeditionRetry retry, out bool hasNoCheckpoint)
        {
            retry = null;
            hasNoCheckpoint = false;
            if (store == null || (uint)slot >= SaveManager.k_MaxSlots || defeatedBalance < 0) { return false; }

            ulong revision = store.GetSlotRevision(slot);
            ExpeditionSlot checkpoint = ExpeditionLaunch.ReadSlot(store, slot, isSupportedScene);
            if (store.GetSlotRevision(slot) != revision) { return false; }
            hasNoCheckpoint = checkpoint.Status == ExpeditionSlotStatus.Empty
                || (checkpoint.Status == ExpeditionSlotStatus.Ready && checkpoint.SavePointId == null);
            if (checkpoint.Status != ExpeditionSlotStatus.Ready || hasNoCheckpoint) { return false; }

            retry = new ExpeditionRetry(store, checkpoint, revision, defeatedBalance);
            return true;
        }

        public bool TryRestoreCheckpoint(SaveManager saves, string scenePath, string savePointId,
            out ExpeditionCheckpoint.Resources resources, Func<ExpeditionCheckpoint.Resources, bool> placeKnight)
        {
            resources = default;
            if (_applying || _completed || saves == null || saves.ActiveSlotIndex != Slot || placeKnight == null
                || !string.Equals(ScenePath, scenePath, StringComparison.Ordinal)
                || !string.Equals(SavePointId, savePointId, StringComparison.Ordinal) || !HasUnchangedCheckpoint()) { return false; }

            SaveSlotData candidate = new SaveSlotData(Slot, _checkpoint.Data.entries) { timestamp = _checkpoint.Timestamp };
            ExpeditionCheckpoint.ResetFieldLocationForRetry(candidate);
            candidate.entries[CurrencyManager.k_SaveId] = _remainingBalance;

            _applying = true;
            try
            {
                _completed = ExpeditionCheckpoint.TryRestoreSlot(saves, Slot, candidate, scenePath, savePointId,
                    out resources, placeKnight, () => _store.TryWriteToDisk(candidate, HasUnchangedCheckpoint));
                return _completed;
            }
            finally { _applying = false; }
        }

        private bool HasUnchangedCheckpoint() => _store.GetSlotRevision(Slot) == _diskRevision
            && ExpeditionLaunch.TryReadUnchangedSlot(_store, Slot, path => path == ScenePath, _checkpoint, out ExpeditionSlot current)
            && _checkpoint.Data.source.Matches(current.Data.source);
    }
}
