using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Game.Core
{
    /// <summary>保存先に依存するデータを、現在の実行状態と区別して取得する。</summary>
    internal interface ISaveableForDestinationSlot : ISaveable
    {
        object SerializeForSlot(int slotIndex);
    }

    /// <summary>次周用の保存に残す項目だけを、実行状態を変更せず取得する。</summary>
    internal interface ISaveableForNextPlaythrough : ISaveable
    {
        object SerializeForNextPlaythrough();
    }

    /// <summary>
    /// セーブデータ管理（スロット制）。
    /// ISaveableを登録し、スロット単位でシリアライズ/デシリアライズを行う。
    /// ディスク永続化は SaveDataStore に分離。保存済み状態の公開と通知は SaveManager が行う。
    /// IGameSubManagerとしてGameManagerCoreに登録可能。
    /// </summary>
    public class SaveManager : IGameSubManager
    {
        public const int k_MaxSlots = 3;
        public const string k_StorySaveId = "PixelCrushers.Story";
        private bool _awaitingStory;
        private const int k_InitOrder = 900;

        private enum Operation { None, Capturing, ApplyingLoad, NotifyingLoaded }

        private readonly struct LoadParticipant
        {
            public readonly ISaveable Saveable;
            public readonly object Original;
            public readonly object Candidate;
            public readonly bool RestoreDefault;

            public LoadParticipant(ISaveable saveable, object original, object candidate, bool restoreDefault)
            {
                Saveable = saveable;
                Original = original;
                Candidate = candidate;
                RestoreDefault = restoreDefault;
            }
        }

        private readonly SaveSlotData[] _slots;
        private readonly SaveDataStore[] _unrestoredStores = new SaveDataStore[k_MaxSlots];
        private readonly ulong[] _slotRevisions = new ulong[k_MaxSlots];
        private readonly List<ISaveable> _saveables;
        private readonly HashSet<string> _registeredIds;
        private readonly HashSet<ISaveable> _detachedProviders = new();
        private object _autosaveGeneration = new object();
        internal object AutosaveGeneration => Volatile.Read(ref _autosaveGeneration);
        private int _activeSlotIndex;
        private Operation _operation;

        public int ActiveSlotIndex => _activeSlotIndex;
        public int InitOrder => k_InitOrder;

        /// <summary>読み込み前の状態を取得してから、候補の確定またはロールバックが終わるまで有効。</summary>
        public bool IsApplyingLoad => _operation == Operation.ApplyingLoad;

        /// <summary>最後に復元されたデータ。保存・スロット選択・ディスク読み込みだけでは変わらない。</summary>
        public SaveSlotData LastLoadedSlot { get; private set; }
        public ulong LoadRevision { get; private set; }
        /// <summary>選択中のスロットが切り替わったときに進む。メニューを開いたスロットを照合するために使う。</summary>
        public ulong ActiveSlotRevision { get; private set; }
        /// <summary>選択中のスロットの保存内容が更新されると進む。先読み中に保存された場合は移動予約を失効させる。</summary>
        public ulong ActiveSlotContentRevision => _slotRevisions[_activeSlotIndex];
        internal ulong GetSlotRevision(int slotIndex) => _slotRevisions[slotIndex];

        /// <summary>登録済みのデータをすべて復元し、アクティブスロットを確定した後に通知する。</summary>
        /// <remarks>保存、ロード、スロット変更は通知終了後に実行する。</remarks>
        public event Action<int> Loaded;

        public SaveManager()
        {
            _slots = new SaveSlotData[k_MaxSlots];
            _saveables = new List<ISaveable>();
            _registeredIds = new HashSet<string>();
            _activeSlotIndex = 0;
        }

        /// <summary>ISaveableを登録。SaveIdの重複は例外。同一インスタンスの再登録は無視。</summary>
        public void Register(ISaveable saveable)
        {
            if (saveable == null)
            {
                return;
            }

            // 同一インスタンスの再登録は無視
            if (_saveables.Contains(saveable))
            {
                return;
            }

            if (_operation == Operation.Capturing || IsApplyingLoad)
            {
                throw new InvalidOperationException("Cannot register a saveable while capturing or applying a slot.");
            }

            // SaveIdの重複チェック
            if (_registeredIds.Contains(saveable.SaveId))
            {
                throw new InvalidOperationException(
                    $"SaveId '{saveable.SaveId}' is already registered. Each ISaveable must have a unique SaveId.");
            }

            _saveables.Add(saveable);
            _registeredIds.Add(saveable.SaveId);
            if (saveable.SaveId == k_StorySaveId) { _awaitingStory = false; }
            if (saveable is ISaveableWithOwnedSnapshot) { _detachedProviders.Add(saveable); }
        }

        // These providers return a new, exclusively owned managed DTO (or an immutable value).
        internal void RegisterDetached(ISaveable saveable)
        {
            Register(saveable);
            _detachedProviders.Add(saveable);
        }

        /// <summary>ISaveableを解除。シーン遷移時などに使用。</summary>
        public void Unregister(ISaveable saveable)
        {
            if (saveable == null)
            {
                return;
            }

            if (_saveables.Remove(saveable))
            {
                _registeredIds.Remove(saveable.SaveId);
                _detachedProviders.Remove(saveable);
            }
        }

        /// <summary>全ISaveableをシリアライズしてスロットに保存（インメモリのみ）。
        /// ディスク永続化が必要な呼び出し側は、返却された SaveSlotData を SaveDataStore に渡す。</summary>
        /// <returns>保存したスロットデータ。スロット番号が範囲外の場合や、保存、ロード、<see cref="Loaded"/> 通知の処理中は <see langword="null"/>。</returns>
        public SaveSlotData Save(int slotIndex)
        {
            SaveSlotData slotData = CaptureSlot(slotIndex);
            if (slotData != null) { ReplaceSlot(slotIndex, slotData); }
            return slotData;
        }

        /// <summary>キャプチャ済みのデータをディスクへ書き込み、成功した時点でスロットに反映する。</summary>
        internal bool TryWriteSlot(int slotIndex, SaveSlotData slotData, SaveDataStore store)
        {
            if (_operation != Operation.None || !IsValidSlot(slotIndex) || slotData?.entries == null
                || slotData.slotIndex != slotIndex || store == null) { return false; }

            _operation = Operation.Capturing;
            try
            {
                if (!store.TryWriteToDisk(slotData)) { return false; }
                ReplaceSlot(slotIndex, slotData);
                return true;
            }
            catch (Exception exception)
            {
                LogFailure("セーブの書き込みに失敗しました", slotIndex, exception);
                return false;
            }
            finally { _operation = Operation.None; }
        }

        /// <summary>スロットを更新せずに状態を取得する。次周用では周回ごとの項目を除く。</summary>
        internal SaveSlotData CaptureSlot(int slotIndex, bool forNextPlaythrough = false, bool forWorker = false,
            CurrencyManager.Checkpoint funds = null)
        {
            if (_operation != Operation.None || !IsValidSlot(slotIndex)) { return null; }

            string captureId = null;
            _operation = Operation.Capturing;
            try
            {
                SaveSlotData slotData = new SaveSlotData(slotIndex);
                foreach (ISaveable saveable in _saveables.ToArray())
                {
                    if (forNextPlaythrough && saveable is IResetOnNextPlaythrough) { continue; }
                    captureId = saveable.SaveId;
                    if (forWorker && saveable is ISaveableWithDetachedJson deferred
                        && deferred.TryCaptureAutosaveJson(out object snapshot))
                    {
                        (slotData.deferredJson ??= new Dictionary<string, object>()).Add(captureId, snapshot);
                        continue;
                    }
                    if (forNextPlaythrough && saveable is ISaveableForNextPlaythrough next)
                    {
                        slotData.entries[captureId] = next.SerializeForNextPlaythrough();
                    }
                    else
                    {
                        object value = saveable is ISaveableForDestinationSlot destination
                            ? destination.SerializeForSlot(slotIndex) : saveable.Serialize();
                        if (saveable is CurrencyManager currency) { funds?.Bind(currency); }
                        slotData.entries[captureId] = forWorker && !_detachedProviders.Contains(saveable)
                            ? SaveDataStore.FreezeExtensionEntry(value) : value;
                    }
                }
                // 物語の登録が最初のフレーム末尾まで遅れる。復元待ちの原文だけを繰り越す。
                if (_awaitingStory && !forNextPlaythrough
                    && LastLoadedSlot.entries.TryGetValue(k_StorySaveId, out object raw))
                {
                    captureId = k_StorySaveId;
                    slotData.entries[k_StorySaveId] = SaveDataStore.FreezeExtensionEntry(raw);
                }
                return slotData;
            }
            catch (Exception ex) when (forWorker)
            {
                throw new InvalidOperationException($"保存項目 '{captureId}' を取得できませんでした: {ex.Message}", ex);
            }
            finally { _operation = Operation.None; }
        }

        /// <summary>スロットからデータをロードして全ISaveableに復元（インメモリのみ）。
        /// ディスクからのロードは SaveDataStore.ReadFromDisk + SetSlotData 経由で行う。</summary>
        public bool Load(int slotIndex) => IsValidSlot(slotIndex) && TryLoadSlot(slotIndex, _slots[slotIndex]);

        /// <summary>候補を復元し、指定した確定処理が成功してからスロット情報を公開する。</summary>
        internal bool TryLoadSlot(int slotIndex, SaveSlotData slotData, Func<bool> commit = null)
        {
            if (_operation != Operation.None || !IsValidSlot(slotIndex) || slotData?.entries == null
                || slotData.slotIndex != slotIndex) { return false; }

            _operation = Operation.ApplyingLoad;
            try
            {
                if (!TryApplySlot(slotIndex, slotData, commit)) { return false; }

                ReplaceSlot(slotIndex, slotData);
                SelectSlot(slotIndex);
                _unrestoredStores[slotIndex] = null;
                LastLoadedSlot = slotData;
                _awaitingStory = !_registeredIds.Contains(k_StorySaveId) && slotData.entries.ContainsKey(k_StorySaveId);
                LoadRevision++;

                _operation = Operation.NotifyingLoaded;
                NotifyLoaded(slotIndex);
                return true;
            }
            finally { _operation = Operation.None; }
        }

        private bool TryApplySlot(int slotIndex, SaveSlotData slotData, Func<bool> commit)
        {
            List<LoadParticipant> participants = new List<LoadParticipant>(_saveables.Count);
            try
            {
                foreach (ISaveable saveable in _saveables.ToArray())
                {
                    bool hasEntry = slotData.entries.TryGetValue(saveable.SaveId, out object candidate);
                    if (!hasEntry && saveable is not ISaveableWithMissingEntry) { continue; }
                    if (hasEntry && saveable is ISaveableLoadPreflight preflight)
                    {
                        try { preflight.ValidateLoad(candidate); }
                        catch (Exception exception)
                        {
                            LogFailure("スロットの事前検証に失敗しました", slotIndex, exception);
                            return false;
                        }
                    }
                    object original = saveable is ISaveableWithLoadRollback live
                        ? live.CaptureLoadRollback() : saveable.Serialize();
                    participants.Add(new LoadParticipant(saveable, original, candidate, !hasEntry));
                }
            }
            catch (Exception exception)
            {
                LogFailure("読み込み前の状態の取得に失敗しました", slotIndex, exception);
                return false;
            }

            int attempted = 0;
            bool accepted = false;
            string failure = "スロットの復元に失敗しました";
            try
            {
                while (attempted < participants.Count)
                {
                    // 途中で例外を投げる参加者にも、読み込み前の値を戻す。
                    LoadParticipant participant = participants[attempted++];
                    if (participant.RestoreDefault)
                    {
                        ((ISaveableWithMissingEntry)participant.Saveable).RestoreMissingEntry();
                    }
                    else { participant.Saveable.Deserialize(participant.Candidate); }
                }

                failure = "スロットの確定に失敗しました";
                accepted = commit == null || commit();
                if (accepted)
                {
                    foreach (LoadParticipant participant in participants)
                    {
                        if (participant.Saveable is CurrencyManager currency) { currency.SetLoadedSource(slotData.source); }
                    }
                }
                return accepted;
            }
            catch (Exception exception)
            {
                LogFailure(failure, slotIndex, exception);
                return false;
            }
            finally
            {
                if (!accepted) { RestoreOriginals(slotIndex, participants, attempted); }
            }
        }

        private static void RestoreOriginals(int slotIndex, List<LoadParticipant> participants, int attempted)
        {
            // 復元でも依存先から先に戻す。例: 所持品から装備、解放状態から編成。
            for (int i = 0; i < attempted; i++)
            {
                LoadParticipant participant = participants[i];
                try
                {
                    if (participant.Saveable is ISaveableWithLoadRollback live) { live.RestoreLoadRollback(participant.Original); }
                    else { participant.Saveable.Deserialize(participant.Original); }
                }
                catch (Exception exception)
                {
                    LogFailure("読み込み前の状態に戻せませんでした", slotIndex, exception);
                }
            }
        }

        private void NotifyLoaded(int slotIndex)
        {
            Action<int> loaded = Loaded;
            if (loaded == null) { return; }
            foreach (Action<int> observer in loaded.GetInvocationList())
            {
                try { observer(slotIndex); }
                catch (Exception exception) { LogFailure("ロード完了通知に失敗しました", slotIndex, exception); }
            }
        }

        private static void LogFailure(string message, int slotIndex, Exception exception)
            => Debug.LogError($"[SaveManager] {message} (slot={slotIndex}): {exception.Message}");

        private static bool IsValidSlot(int slotIndex) => (uint)slotIndex < k_MaxSlots;

        /// <summary>スロットにデータが存在するか（メモリのみ。ディスクの存在確認は SaveDataStore に委譲）</summary>
        public bool HasSaveData(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= k_MaxSlots)
            {
                return false;
            }

            return _slots[slotIndex] != null;
        }

        /// <summary>アクティブスロット切替</summary>
        public void SetActiveSlot(int slotIndex)
        {
            if (_operation != Operation.None || !IsValidSlot(slotIndex))
            {
                return;
            }

            SelectSlot(slotIndex);
        }

        /// <summary>公開済みのスロット。表示には ExpeditionSlotSummary を使い、項目内のオブジェクトは直接変更しない。</summary>
        public SaveSlotData GetSlotData(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= k_MaxSlots)
            {
                return null;
            }

            return _slots[slotIndex];
        }

        /// <summary>スロットデータを外部から設定（SaveDataStoreからのロード時に使用）</summary>
        public void SetSlotData(int slotIndex, SaveSlotData data)
        {
            if (_operation != Operation.None || !IsValidSlot(slotIndex) || (data != null && data.slotIndex != slotIndex))
            {
                return;
            }

            ReplaceSlot(slotIndex, data);
        }

        /// <summary>セーブデータをメモリから削除する。ディスクの削除は SaveDataStore に委譲する。</summary>
        public bool DeleteSaveData(int slotIndex)
        {
            if (_operation != Operation.None || !IsValidSlot(slotIndex))
            {
                return false;
            }

            ReplaceSlot(slotIndex, null);
            return true;
        }

        // The file is already committed. Publish even if a scene callback released the writer
        // during another operation; a later successful manual write/load still supersedes it.
        internal bool PublishCommittedAutosave(int slotIndex, ulong expectedRevision, SaveSlotData candidate)
        {
            if (_slotRevisions[slotIndex] != expectedRevision) { return false; }
            SaveDataStore.UnwrapExtensionEntries(candidate);
            ReplaceSlot(slotIndex, candidate);
            return true;
        }

        private void ReplaceSlot(int slotIndex, SaveSlotData data)
        {
            if (_slots[slotIndex] != null) { _slots[slotIndex].Changed -= OnSlotChanged; }
            _slots[slotIndex] = data;
            if (data != null) { data.Changed += OnSlotChanged; }
            OnSlotChanged(slotIndex);
        }

        internal void ProtectUnrestoredSlot(int slotIndex, SaveDataStore store)
        {
            _unrestoredStores[slotIndex] = store;
            OnSlotChanged(slotIndex);
        }

        // 読み込めなかった本体やバックアップを、空き枠の初回保存で置き換えない。
        internal bool CanWriteCheckpoint(int slotIndex)
        {
            SaveDataStore store = _unrestoredStores[slotIndex];
            if (store == null) { return true; }
            if (store.HasSlotFiles(slotIndex)) { return false; }
            _unrestoredStores[slotIndex] = null;
            return true;
        }

        private void OnSlotChanged(int slotIndex)
        {
            if (slotIndex == _activeSlotIndex) { Volatile.Write(ref _autosaveGeneration, new object()); }
            _slotRevisions[slotIndex]++;
        }

        private void SelectSlot(int slotIndex)
        {
            if (_activeSlotIndex == slotIndex) { return; }
            Volatile.Write(ref _autosaveGeneration, new object());
            _activeSlotIndex = slotIndex;
            ActiveSlotRevision++;
        }

        // ===== IGameSubManager =====

        public void Initialize(SoACharaDataDic data, GameEvents events)
        {
            // SaveManagerはSoAデータに依存しないが、
            // GameEventsのセーブ関連イベントを購読する場所として使用可能
        }

        public void Dispose()
        {
            if (_operation != Operation.None) { throw new InvalidOperationException("Cannot dispose during a save or load."); }
            Loaded = null;
            LastLoadedSlot = null;
            _awaitingStory = false;
            LoadRevision = 0;
            _saveables.Clear();
            _registeredIds.Clear();
            _detachedProviders.Clear();
            Volatile.Write(ref _autosaveGeneration, new object());
            ActiveSlotRevision++;
            for (int i = 0; i < _slots.Length; i++)
            {
                _unrestoredStores[i] = null;
                ReplaceSlot(i, null);
            }
        }
    }
}
