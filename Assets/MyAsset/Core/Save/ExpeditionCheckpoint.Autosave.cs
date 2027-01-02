using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Game.Core
{
    public static partial class ExpeditionCheckpoint
    {
        public readonly partial struct AutosaveTicket
        {
            public PendingWrite Begin(string scenePath, string savePointId, in CharacterVitals vitals, Func<bool> canCommit = null, byte[] screenshot = null)
                => BeginWithPreview(scenePath, savePointId, vitals.Resources, canCommit, screenshot == null ? null : Task.FromResult(screenshot));

            /// <summary>保存内容はこの呼び出しで固定する。画像だけを後のフレームで受け取れる。</summary>
            public PendingWrite BeginWithPreview(string scenePath, string savePointId, CharacterResources resources,
                Func<bool> canCommit, Task<byte[]> preview, PendingWrite predecessor = null)
            {
                if (!CanCapture(predecessor) || canCommit?.Invoke() == false
                    || !CanUse(_saves, _store, scenePath, savePointId) || resources.currentHp <= 0
                    || !ValidResource(resources.currentMp) || !ValidResource(resources.currentStamina) || !ValidResource(resources.currentArmor))
                {
                    return null;
                }

                CurrencyManager.Checkpoint funds = new();
                try
                {
                    SaveSlotData candidate = _saves.CaptureSlot(_slot, forWorker: true, funds: funds);
                    if (candidate == null || !CanCapture(predecessor) || canCommit?.Invoke() == false) { return null; }
                    candidate.entries[k_SaveId] = new Snapshot
                    {
                        scenePath = scenePath, savePointId = savePointId, hp = resources.currentHp,
                        mp = resources.currentMp, stamina = resources.currentStamina, armor = resources.currentArmor,
                    };
                    PendingWrite pending = new PendingWrite(this, _saves, _store, candidate, _diskRevision, canCommit, funds, preview, predecessor);
                    funds = null;
                    return pending;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[ExpeditionCheckpoint] オートセーブの取得に失敗しました: {ex.Message}");
                    return PendingWrite.CaptureFailure();
                }
                finally { funds?.Dispose(); }
            }

            private bool CanCapture(PendingWrite predecessor)
            {
                if (!MatchesSelection(_saves, _store)) { return false; }
                ulong disk = _store.GetSlotRevision(_slot);
                // 先行分がファイル置換済みで、反映待ちの間も内容を取得する。書き込み前に After で成功を照合する。
                return disk == _diskRevision || (predecessor != null && predecessor.Saves == _saves
                    && predecessor.Store == _store && predecessor.Slot == _slot
                    && predecessor.DiskRevision == _diskRevision && disk == _diskRevision + 1);
            }

            internal bool PublishCommittedSlot(SaveSlotData candidate)
                => _saves.PublishCommittedAutosave(_slot, _slotRevision, candidate);

            // Only the immediately preceding successful autosave may advance a queued request.
            // A manual save, selection round-trip, deletion or load still invalidates it.
            public AutosaveTicket After(PendingWrite previous)
            {
                if (previous == null || !previous.Succeeded || _saves != previous.Saves || _store != previous.Store
                    || previous.Slot != _slot || _saves.ActiveSlotIndex != _slot
                    || _saves.LoadRevision != _loadRevision || _saves.ActiveSlotRevision != _selectionRevision
                    || _saves.GetSlotRevision(_slot) != _slotRevision + 1
                    || (_diskRevision != previous.DiskRevision && _diskRevision != previous.DiskRevision + 1)
                    || _store.GetSlotRevision(_slot) != previous.DiskRevision + 1) { return this; }
                return new AutosaveTicket(_saves, _store);
            }
        }

        public sealed class PendingWrite
        {
            private AutosaveTicket _ticket;
            private PendingWrite _predecessor;
            private SaveDataStore.CheckpointSource _source;
            private readonly SaveSlotData _candidate;
            private readonly CurrencyManager.Checkpoint _funds;
            private readonly Func<bool> _canCommit;
            // 描画が進まなくても後続の保存と再挑戦を待たせ続けない。
            private const int k_MaxPreviewPolls = 30;
            private int _previewPolls;
            private Task<byte[]> _preview;
            private Task<SaveDataStore.StagedAutosave> _prepared;
            private Task<bool> _completion;
            private bool _finished;
            private volatile bool _abandoned;
            private object _generation;
            private readonly SynchronizationContext _ownerContext;

            internal readonly SaveManager Saves;
            internal readonly SaveDataStore Store;
            internal ulong DiskRevision { get; private set; }
            internal int Slot => _candidate.slotIndex;
            public bool HasStartedWriting => _prepared != null;
            public bool Succeeded { get; private set; }
            /// <summary>保存先の変更や予約の取り消しではなく、保存データの取得または書き込みで例外が発生した。</summary>
            public bool WriteFailed { get; private set; }

            // 取り消しは null、取得例外は完了済みの失敗として待機側へ返す。
            private PendingWrite()
            {
                _finished = true;
                WriteFailed = true;
            }

            internal static PendingWrite CaptureFailure() => new PendingWrite();

            internal PendingWrite(AutosaveTicket ticket, SaveManager saves, SaveDataStore store,
                SaveSlotData candidate, ulong diskRevision, Func<bool> canCommit, CurrencyManager.Checkpoint funds, Task<byte[]> preview, PendingWrite predecessor)
            {
                _ticket = ticket;
                _generation = saves.AutosaveGeneration;
                _ownerContext = SynchronizationContext.Current;
                Saves = saves;
                Store = store;
                _candidate = candidate;
                _funds = funds;
                DiskRevision = diskRevision;
                _canCommit = canCommit;
                _preview = preview;
                _source = funds.Source;
                _predecessor = predecessor;
                if (predecessor == null && (preview == null || preview.IsCompleted)) { StartWriting(); }
            }

            private void StartWriting()
            {
                if (_preview?.Status == TaskStatus.RanToCompletion)
                {
                    byte[] pixels = _preview.Result;
                    if (pixels?.Length == SaveDataStore.k_ScreenshotBytes)
                    {
                        _candidate.pendingScreenshot = (byte[])pixels.Clone();
                    }
                }
                else if (_preview?.IsFaulted == true) { _ = _preview.Exception; }
                _preview = null;
                SaveDataStore.CheckpointSource source = _source;
                _prepared = Task.Run(() => Store.PrepareAutosave(_candidate, source));
            }

            /// <summary>ゲームループから呼ぶ。通常のフレームはワーカーを待たない。</summary>
            public bool Poll() => Advance(false);

            /// <summary>終了時だけ、受理済みの書き込みが確定するまで待つ。</summary>
            public void Finish() => Advance(true);

            public void Abandon()
            {
                if (_finished || _abandoned) { return; }
                _abandoned = true;
                if (_completion == null)
                {
                    _finished = true;
                    _funds.Dispose();
                    _preview = null;
                    if (_prepared == null) { return; }
                    _prepared.ContinueWith(task =>
                    {
                        if (task.Status == TaskStatus.RanToCompletion)
                        {
                            Store.CompleteAutosave(Slot, task.Result, DiskRevision, null);
                        }
                        else { _ = task.Exception; }
                    }, TaskScheduler.Default);
                    return;
                }
                // A file already promoted by the worker still belongs to the surviving save manager.
                // The Unity context outlives the scene component that used to poll this operation.
                if (_completion.IsCompleted) { Advance(false); }
                else if (_ownerContext != null && _ownerContext.GetType() != typeof(SynchronizationContext))
                {
                    _completion.ContinueWith(_ => _ownerContext.Post(__ => Advance(false), null), TaskScheduler.Default);
                }
                else { Finish(); } // A standalone caller without an owning scheduler completes the hand-off here.
            }

            /// <summary>取得済みの内容は変えず、同じ枠の先行保存が確定するたびに保存元を更新する。</summary>
            public void AdvanceAfter(PendingWrite previous)
            {
                if (_finished || _prepared != null || previous?.Succeeded != true || _ticket.IsCurrent(Saves, Store)) { return; }
                _ticket = _ticket.After(previous);
                if (!_ticket.IsCurrent(Saves, Store)) { Abandon(); return; }
                DiskRevision = previous.DiskRevision + 1;
                _generation = Saves.AutosaveGeneration;
                _source = previous._candidate.source;
            }

            private bool Advance(bool wait)
            {
                if (_finished) { return true; }
                try
                {
                    if (_predecessor != null)
                    {
                        // 撃破時の内容と通貨は取得済み。直前の書き込みが確定してから保存元を照合する。
                        if (!_predecessor._finished)
                        {
                            if (!wait) { return false; }
                            _predecessor.Finish();
                        }
                        AdvanceAfter(_predecessor);
                        if (_finished) { return true; }
                        _predecessor = null;
                    }
                    if (_completion == null)
                    {
                        if (_prepared == null)
                        {
                            if (!_ticket.IsCurrent(Saves, Store))
                            {
                                Abandon();
                                return true;
                            }
                            // 終了時にメインスレッドを待つ GPU コールバックと相互待ちにしない。
                            if (!wait && _preview != null && !_preview.IsCompleted && ++_previewPolls < k_MaxPreviewPolls) { return false; }
                            StartWriting();
                        }
                        if (!wait && !_prepared.IsCompleted) { return false; }
                        var stage = _prepared.GetAwaiter().GetResult();
                        Func<bool> commit = null;
                        try
                        {
                            if (_ticket.IsCurrent(Saves, Store) && _canCommit?.Invoke() != false)
                            {
                                commit = () => !_abandoned && ReferenceEquals(_generation, Saves.AutosaveGeneration);
                            }
                        }
                        catch (Exception ex) { Debug.LogError($"[ExpeditionCheckpoint] 保存予約の検証に失敗しました: {ex.Message}"); }
                        _completion = Task.Run(() => Store.CompleteAutosave(Slot, stage, DiskRevision, commit));
                    }
                    if (!wait && !_completion.IsCompleted) { return false; }
                    if (_completion.GetAwaiter().GetResult() && Store.GetSlotRevision(Slot) == DiskRevision + 1)
                    {
                        Succeeded = _ticket.PublishCommittedSlot(_candidate);
                        if (Succeeded)
                        {
                            _candidate.source = _prepared.GetAwaiter().GetResult().Source;
                            _funds.Commit(_candidate.source);
                        }
                    }
                }
                catch (Exception ex)
                {
                    WriteFailed = true;
                    Debug.LogError($"[ExpeditionCheckpoint] オートセーブに失敗しました (slot={Slot}): {ex.Message}");
                }
                _funds.Dispose();
                _finished = true;
                return true;
            }
        }
    }
}
