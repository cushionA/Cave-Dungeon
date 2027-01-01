using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>指定した区画のロードと遭遇の達成後に、同じ遠征スロットを保存する。</summary>
    [DisallowMultipleComponent]
    public sealed class ExpeditionAutosave3D : MonoBehaviour
    {
        [SerializeField] private ExpeditionSavePoint3D savePoint;
        [SerializeField, Tooltip("設定するとオートセーブ対象の区画パスをカタログから自動展開する（areaPaths が空のとき）。")]
        private ExpeditionWorldCatalog worldCatalog;
        [SerializeField, Tooltip("オートセーブするストリーミング先の完全シーンパス。")]
        private string[] areaPaths = Array.Empty<string>();
        [SerializeField] private EncounterSession3D[] encounters = Array.Empty<EncounterSession3D>();

        [SerializeField, Tooltip("区画の到着を保存するとき、野営地と区画の転移先も開放する。")]
        private ExpeditionFastTravel3D arrivalTravel;
        [SerializeField, Tooltip("指定した全体フラグが立った時も保存する。")]
        private string completionFlag;
        [SerializeField, Tooltip("次周解禁後も、後続の各章を踏破するたびに保存する。")]
        private string[] milestoneFlags = Array.Empty<string>();
        [SerializeField, Tooltip("対象区画で番人を倒したときに立つローカルフラグ。")]
        private string victoryFlag;

        private SaveManager _saves;
        private FlagManager _flags;
        private bool _completed;
        private int _milestones;

        private sealed class PendingSave
        {
            public readonly GameManager World;
            public readonly ExpeditionSavePoint3D Point;
            public readonly ActorRef Actor;
            public ExpeditionEntryTiming.Trace Timing;

            public bool RecordsCompletion;
            public bool RecordsVictory;
            public ExpeditionCheckpoint.PendingWrite Captured { get; private set; }
            private readonly int _cycle;
            private ExpeditionCheckpoint.AutosaveTicket _ticket;

            public PendingSave(GameManager world, SaveManager saves, ExpeditionSavePoint3D point, ActorRef actor)
            {
                World = world;
                Point = point;
                Actor = actor;
                _cycle = GameManager.Playthrough.CycleNumber;
                _ticket = new ExpeditionCheckpoint.AutosaveTicket(saves, point.Store);
            }

            public bool IsCurrent() => IsOwnerCurrent() && _ticket.IsCurrent(GameManager.Saves, Point.Store);

            private bool IsOwnerCurrent() => World != null && World == GameManager.Instance && Point != null
                && _cycle == GameManager.Playthrough.CycleNumber
                && ((Point.TryGetKnight(out ActorRef actor) && actor == Actor)
                    || (Captured != null && GameManager.Actors.IsCurrent(Actor) && Point.IsCurrentDefeatedKnight(Actor)));

            public void Capture(ExpeditionCheckpoint.PendingWrite predecessor)
            {
                Captured = Point.BeginAutosave(Actor, _ticket, IsOwnerCurrent, Timing, predecessor: predecessor);
            }

            public void Abandon() => Captured?.Abandon();

            public ExpeditionCheckpoint.PendingWrite Begin(bool capturePreview)
                => Captured ?? (IsCurrent() ? Point.BeginAutosave(Actor, _ticket, IsCurrent, Timing, capturePreview) : null);

            public void AdvanceAfter(ExpeditionCheckpoint.PendingWrite completed)
            {
                _ticket = _ticket.After(completed);
                Captured?.AdvanceAfter(completed);
            }
        }

        private readonly HashSet<EncounterSession3D> _subscribedEncounters = new HashSet<EncounterSession3D>();
        private readonly Dictionary<string, (SaveManager Saves, ulong Slot, ulong Load, ActorRef Actor)> _arrivals = new();
        private LevelStreamingController _controller;
        private LevelStreamingOrchestrator _streaming;
        private readonly Queue<PendingSave> _accepted = new();
        private PendingSave _activeRequest;
        private PendingSave _failedCompletion;
        private PendingSave _failedVictory;
        private float _retryVictoryAt;
        private bool HasPending => _accepted.Count != 0 || _pending != null;
        private PendingSave _pending;
        private ExpeditionCheckpoint.PendingWrite _active;
        private ExpeditionEntryTiming.Trace _activeTiming;
        private GameManager _runnerWorld;
        private CancellationTokenRegistration _worldDestruction;

#if UNITY_INCLUDE_TESTS
        internal void SetWorldCatalogForTest(ExpeditionWorldCatalog catalog)
        {
            worldCatalog = catalog;
            areaPaths = Array.Empty<string>();
            ResolveAreaPathsFromCatalog();
        }

        internal int AreaPathCountForTest => areaPaths != null ? areaPaths.Length : 0;
#endif

        internal void ResolveAreaPathsFromCatalog()
        {
            if (worldCatalog == null || (areaPaths != null && areaPaths.Length > 0)) { return; }
            IReadOnlyList<ExpeditionStageEntry> entries = worldCatalog.Stages;
            List<string> resolved = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                ExpeditionStageEntry entry = entries[i];
                if (entry.isPersistentHub || !entry.autosaveOnArrive || string.IsNullOrWhiteSpace(entry.scenePath)) { continue; }
                resolved.Add(entry.scenePath.Trim());
            }
            areaPaths = resolved.ToArray();
        }

        private void OnEnable()
        {
            ResolveAreaPathsFromCatalog();
            if (encounters != null)
            {
                foreach (EncounterSession3D encounter in encounters)
                {
                    if (encounter != null && _subscribedEncounters.Add(encounter)) { encounter.Ended += OnEncounterEnded; }
                }
            }
            BindStreaming();
        }

        private void Start() => BindStreaming();

        private void OnDisable()
        {
            if (_controller != null) { _controller.OrchestratorChanged -= BindAreaEvents; }
            _controller = null;
            BindAreaEvents(null);
            if (_flags != null)
            {
                _flags.Changed -= CheckCompletion;
                _flags.LocalFlagRaised -= OnLocalFlagRaised;
            }
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
            _flags = null;
            _saves = null;
            foreach (EncounterSession3D encounter in _subscribedEncounters)
            {
                if (encounter != null) { encounter.Ended -= OnEncounterEnded; }
            }
            _subscribedEncounters.Clear();
        }

        /// <summary>遠征シーンのアンロードを始める前に、受理済みの保存処理が終わるまで待つ。</summary>
        public IEnumerator WaitForPendingSave()
        {
            while (_runnerWorld != null && _runnerWorld == GameManager.Instance)
            {
                yield return null;
            }
        }

        private void BindStreaming()
        {
            if (_flags == null && (!string.IsNullOrEmpty(completionFlag) || !string.IsNullOrEmpty(victoryFlag))
                && GameManager.Flags != null && GameManager.Saves != null)
            {
                _flags = GameManager.Flags;
                _saves = GameManager.Saves;
                RestoreCompletion(_saves.LastLoadedSlot?.slotIndex == _saves.ActiveSlotIndex);
                if (!string.IsNullOrEmpty(completionFlag)) { _flags.Changed += CheckCompletion; }
                if (!string.IsNullOrEmpty(victoryFlag)) { _flags.LocalFlagRaised += OnLocalFlagRaised; }
                _saves.Loaded += OnSaveLoaded;
            }
            if (_controller != null || areaPaths == null || areaPaths.Length == 0 || GameManager.LevelStreaming == null) { return; }
            _controller = GameManager.LevelStreaming;
            _controller.OrchestratorChanged += BindAreaEvents;
            BindAreaEvents(_controller.Orchestrator);
        }

        private void BindAreaEvents(LevelStreamingOrchestrator streaming)
        {
            if (_streaming == streaming) { return; }
            if (_streaming != null)
            {
                _streaming.OnAreaLoadQueued -= OnAreaQueued;
                _streaming.OnAreaLoadCompleted -= OnAreaLoaded;
            }
            _arrivals.Clear();
            _streaming = streaming;
            if (_streaming != null)
            {
                _streaming.OnAreaLoadQueued += OnAreaQueued;
                _streaming.OnAreaLoadCompleted += OnAreaLoaded;
            }
        }

        private void OnAreaQueued(string sceneName)
        {
            string path = _controller.GetSceneKey(sceneName);
            if (string.IsNullOrEmpty(path) || Array.IndexOf(areaPaths, path) < 0) { return; }
            // 先読みの破棄や失敗後の再要求では、前回の情報を引き継がない。
            _arrivals.Remove(path);
            SaveManager saves = GameManager.Saves;
            if (saves == null || saves.IsApplyingLoad || savePoint == null || !savePoint.TryGetKnight(out ActorRef actor)) { return; }
            _arrivals[path] = (saves, saves.ActiveSlotRevision, saves.LoadRevision, actor);
        }

        private void OnAreaLoaded(string sceneName)
        {
            string path = _controller.GetSceneKey(sceneName);
            if (string.IsNullOrEmpty(path) || !_arrivals.Remove(path, out var request)
                || request.Saves != GameManager.Saves || request.Saves.IsApplyingLoad
                || request.Saves.ActiveSlotRevision != request.Slot || request.Saves.LoadRevision != request.Load
                || savePoint == null || !savePoint.TryGetKnight(out ActorRef actor) || actor != request.Actor) { return; }
            if (arrivalTravel != null && !arrivalTravel.DiscoverArrival(path, actor)) { return; }
            QueueSave();
            ExpeditionEntryTiming.Trace timing = GameManager.LevelStreaming?.EntryTrace;
            if (_pending != null && timing != null && timing.Path == path)
            {
                _pending.Timing = timing;
                timing.Saving = true;
                timing.Mark("save-queued");
            }
        }

        private void OnSaveLoaded(int _)
        {
            _failedCompletion = _failedVictory = null;
            RestoreCompletion(true);
        }

        private void RestoreCompletion(bool sameSlot)
        {
            _completed = !string.IsNullOrEmpty(completionFlag) && _flags.GetGlobalFlag(completionFlag);
            _milestones = CountMilestones();
            // 旧セーブは鐘の記録だけを持ち、次周の解禁情報がない。
            if (sameSlot && _completed) { GameManager.NextPlaythrough?.MarkCleared(); }
        }

        private void OnLocalFlagRaised(string map, string flag)
        {
            if (flag != victoryFlag || areaPaths == null || Array.IndexOf(areaPaths, map) < 0) { return; }
            QueueSave(victory: true);
        }

        private int CountMilestones()
        {
            int count = 0;
            foreach (string flag in milestoneFlags)
            {
                if (!string.IsNullOrEmpty(flag) && _flags.GetGlobalFlag(flag)) { count++; }
            }
            return count;
        }

        private void CheckCompletion()
        {
            if (_saves.IsApplyingLoad) { return; }
            bool completed = _flags.GetGlobalFlag(completionFlag);
            bool justCompleted = completed && !_completed;
            _completed = completed;
            int milestones = CountMilestones();
            bool newMilestone = milestones > _milestones;
            _milestones = milestones;
            if (!justCompleted && !newMilestone) { return; }
            if (justCompleted) { GameManager.NextPlaythrough?.MarkCleared(); }
            QueueSave(completion: true);
        }

        internal bool HasUnsavedVictory => _failedVictory != null && isActiveAndEnabled
            && _failedVictory.Point == savePoint && _failedVictory.IsCurrent()
            && savePoint.TryGetKnight(out _);

        private void Update()
        {
            if (_failedVictory == null || _runnerWorld != null) { return; }
            if (!HasUnsavedVictory) { _failedVictory = null; return; }
            if (Time.unscaledTime >= _retryVictoryAt) { QueueSave(victory: true); }
        }

        internal bool CanRetryCompletion => _failedCompletion != null && isActiveAndEnabled && (_completed || _milestones > 0)
            && _failedCompletion.Point == savePoint && _failedCompletion.IsCurrent();

        internal void RetryCompletion()
        {
            if (!CanRetryCompletion) { return; }
            _failedCompletion = null;
            QueueSave(completion: true);
        }

        private void OnEncounterEnded(ChallengeState state)
        {
            if (state == ChallengeState.Completed) { QueueSave(); }
        }

        internal void SaveTrainingExit() => QueueSave();

        private void QueueSave(bool completion = false, bool victory = false)
        {
            GameManager world = GameManager.Instance;
            SaveManager saves = GameManager.Saves;
            if (!isActiveAndEnabled || world == null || saves == null || saves.IsApplyingLoad || savePoint == null
                || !savePoint.TryGetKnight(out ActorRef actor)) { return; }

            if (!ReferenceEquals(_runnerWorld, null) && !ReferenceEquals(_runnerWorld, world)) { AbandonRunner(); }
            if (_pending == null || _pending.Point != savePoint || _pending.Actor != actor || !_pending.IsCurrent())
            {
                _pending = new PendingSave(world, saves, savePoint, actor);
            }
            if (victory || completion)
            {
                // 残弾の命中前に取得する。後続の鐘が失敗しても、受理済みの撃破を順に確定する。
                _pending.RecordsVictory = victory;
                _pending.RecordsCompletion = completion;
                _pending.Capture(_active ?? (_accepted.Count > 0 ? _accepted.Peek().Captured : null));
                _accepted.Enqueue(_pending);
                _pending = null;
            }
            if (_runnerWorld == world) { return; }
            _runnerWorld = world;
            Application.quitting += FlushAccepted;
            _worldDestruction = world.destroyCancellationToken.Register(AbandonRunner);
            world.StartCoroutine(SaveOnNextFrame(world));
        }

        private IEnumerator SaveOnNextFrame(GameManager world)
        {
            while (HasPending && ReferenceEquals(_runnerWorld, world))
            {
                yield return null;
                if (!ReferenceEquals(_runnerWorld, world)) { yield break; }
                BeginPending();
                while (_active != null)
                {
                    bool writing = _active.HasStartedWriting;
                    bool done = _active.Poll();
                    if (!writing && _active.HasStartedWriting) { _activeTiming?.Mark("save-writing"); }
                    if (done) { break; }
                    yield return null;
                    if (!ReferenceEquals(_runnerWorld, world)) { yield break; }
                }
                CompleteActive();
            }
            if (ReferenceEquals(_runnerWorld, world)) { StopRunner(); }
        }

        private void BeginPending(bool capturePreview = true)
        {
            PendingSave request;
            if (_accepted.Count > 0) { request = _accepted.Dequeue(); }
            else { request = _pending; _pending = null; }
            _activeRequest = request;
            _activeTiming = request?.Timing;
            _activeTiming?.Mark("save-begin");
            _active = request?.Begin(capturePreview);
            if (_active?.HasStartedWriting == true) { _activeTiming?.Mark("save-writing"); }
        }

        private void CompleteActive()
        {
            if (_activeTiming != null)
            {
                _activeTiming.Mark(_active?.Succeeded == true ? "save-ok" : "save-failed");
                _activeTiming.Saving = false;
                _activeTiming = null;
            }
            if (_active?.Succeeded == true)
            {
                foreach (PendingSave request in _accepted) { request.AdvanceAfter(_active); }
                _pending?.AdvanceAfter(_active);
                _failedCompletion = _failedVictory = null;
            }
            else if (_active?.WriteFailed == true && _activeRequest.IsCurrent())
            {
                if (_activeRequest.RecordsCompletion) { _failedCompletion = _activeRequest; }
                else if (_activeRequest.RecordsVictory)
                {
                    _failedVictory = _activeRequest;
                    _retryVictoryAt = Time.unscaledTime + 3f;
                }
            }
            _activeRequest = null;
            _active = null;
        }

        private void FlushAccepted()
        {
            do
            {
                if (_active == null) { BeginPending(capturePreview: false); }
                _active?.Finish();
                CompleteActive();
            } while (HasPending);
            StopRunner();
        }

        private void OnDestroy() => AbandonRunner();

        private void AbandonRunner()
        {
            _activeRequest = _failedCompletion = _failedVictory = null;
            foreach (PendingSave request in _accepted) { request.Abandon(); }
            _accepted.Clear();
            _pending = null;
            _active?.Abandon();
            _activeTiming = null;
            _active = null;
            StopRunner();
        }

        private void StopRunner()
        {
            Application.quitting -= FlushAccepted;
            _worldDestruction.Dispose();
            _worldDestruction = default;
            _runnerWorld = null;
        }
    }
}
