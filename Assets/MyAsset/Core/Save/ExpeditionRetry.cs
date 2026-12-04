using System;
using System.Collections.Generic;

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

            var candidate = new SaveSlotData(Slot)
            {
                timestamp = _checkpoint.Timestamp,
                entries = new Dictionary<string, object>(_checkpoint.Data.entries),
            };
            candidate.entries[CurrencyManager.k_SaveId] = _remainingBalance;

            _applying = true;
            try
            {
                _completed = ExpeditionCheckpoint.TryRestoreSlot(saves, Slot, candidate, scenePath, savePointId,
                    out resources, placeKnight, () => HasUnchangedCheckpoint() && _store.TryWriteToDisk(candidate));
                return _completed;
            }
            finally { _applying = false; }
        }

        private bool HasUnchangedCheckpoint() => _store.GetSlotRevision(Slot) == _diskRevision
            && ExpeditionLaunch.TryReadUnchangedSlot(_store, Slot, path => path == ScenePath, _checkpoint, out _);
    }
}
