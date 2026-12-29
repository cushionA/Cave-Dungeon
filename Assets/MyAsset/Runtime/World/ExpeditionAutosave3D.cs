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
        [SerializeField, Tooltip("オートセーブするストリーミング先の完全シーンパス。")]
        private string[] areaPaths = Array.Empty<string>();
        [SerializeField] private EncounterSession3D[] encounters = Array.Empty<EncounterSession3D>();

        [SerializeField, Tooltip("区画の到着を保存するとき、野営地と区画の転移先も開放する。")]
        private ExpeditionFastTravel3D arrivalTravel;
        [SerializeField, Tooltip("指定した全体フラグが立った時も保存する。")]
        private string completionFlag;

        private FlagManager _flags;
        private bool _completed;

        private sealed class PendingSave
        {
            public readonly GameManager World;
            public readonly ExpeditionSavePoint3D Point;
            public readonly ActorRef Actor;
            public ExpeditionEntryTiming.Trace Timing;

            private ExpeditionCheckpoint.AutosaveTicket _ticket;

            public PendingSave(GameManager world, SaveManager saves, ExpeditionSavePoint3D point, ActorRef actor)
            {
                World = world;
                Point = point;
                Actor = actor;
                _ticket = new ExpeditionCheckpoint.AutosaveTicket(saves, point.Store);
            }

            public bool IsCurrent() => World != null && World == GameManager.Instance && Point != null
                && _ticket.IsCurrent(GameManager.Saves, Point.Store)
                && Point.TryGetKnight(out ActorRef actor) && actor == Actor;

            public ExpeditionCheckpoint.PendingWrite Begin() => IsCurrent() ? Point.BeginAutosave(Actor, _ticket, IsCurrent, Timing) : null;

            public void AdvanceAfter(ExpeditionCheckpoint.PendingWrite completed) => _ticket = _ticket.After(completed);

        }

        private readonly HashSet<EncounterSession3D> _subscribedEncounters = new HashSet<EncounterSession3D>();
        private LevelStreamingOrchestrator _streaming;
        private PendingSave _pending;
        private ExpeditionCheckpoint.PendingWrite _active;
        private ExpeditionEntryTiming.Trace _activeTiming;
        private GameManager _runnerWorld;
        private CancellationTokenRegistration _worldDestruction;

        private void OnEnable()
        {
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
            if (_streaming != null) { _streaming.OnAreaLoadCompleted -= OnAreaLoaded; }
            _streaming = null;
            if (_flags != null) { _flags.Changed -= CheckCompletion; }
            _flags = null;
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
            LevelStreamingOrchestrator streaming = areaPaths?.Length > 0 ? GameManager.LevelStreaming?.Orchestrator : null;
            if (_flags == null && !string.IsNullOrEmpty(completionFlag) && GameManager.Flags != null)
            {
                _flags = GameManager.Flags;
                _completed = _flags.GetGlobalFlag(completionFlag);
                _flags.Changed += CheckCompletion;
            }
            if (_streaming == streaming) { return; }
            if (_streaming != null) { _streaming.OnAreaLoadCompleted -= OnAreaLoaded; }
            _streaming = streaming;
            if (_streaming != null) { _streaming.OnAreaLoadCompleted += OnAreaLoaded; }
        }

        private void OnAreaLoaded(string path)
        {
            if (areaPaths == null || Array.IndexOf(areaPaths, path) < 0) { return; }
            if (arrivalTravel != null) { arrivalTravel.DiscoverArrival(path); }
            QueueSave();
            ExpeditionEntryTiming.Trace timing = GameManager.LevelStreaming?.EntryTrace;
            if (_pending != null && timing != null && timing.Path == path)
            {
                _pending.Timing = timing;
                timing.Saving = true;
                timing.Mark("save-queued");
            }
        }

        private void CheckCompletion()
        {
            bool completed = _flags.GetGlobalFlag(completionFlag);
            bool justCompleted = completed && !_completed;
            _completed = completed;
            if (justCompleted) { QueueSave(); }
        }

        private void OnEncounterEnded(ChallengeState state)
        {
            if (state == ChallengeState.Completed) { QueueSave(); }
        }

        private void QueueSave()
        {
            GameManager world = GameManager.Instance;
            SaveManager saves = GameManager.Saves;
            if (!isActiveAndEnabled || world == null || saves == null || saves.IsApplyingLoad || savePoint == null
                || !savePoint.TryGetKnight(out ActorRef actor)) { return; }

            if (!ReferenceEquals(_runnerWorld, null) && !ReferenceEquals(_runnerWorld, world)) { AbandonRunner(); }
            if (_pending != null && _pending.Point == savePoint && _pending.Actor == actor && _pending.IsCurrent()) { return; }
            // 撃破・到達の同じフレームの通知を処理し終えるまで待つ。装置の無効化だけでは予約を取り消さない。
            _pending = new PendingSave(world, saves, savePoint, actor);
            if (_runnerWorld == world) { return; }
            _runnerWorld = world;
            Application.quitting += FlushAccepted;
            _worldDestruction = world.destroyCancellationToken.Register(AbandonRunner);
            world.StartCoroutine(SaveOnNextFrame(world));
        }

        private IEnumerator SaveOnNextFrame(GameManager world)
        {
            while (_pending != null && ReferenceEquals(_runnerWorld, world))
            {
                yield return null;
                if (!ReferenceEquals(_runnerWorld, world)) { yield break; }
                BeginPending();
                while (_active != null && !_active.Poll())
                {
                    yield return null;
                    if (!ReferenceEquals(_runnerWorld, world)) { yield break; }
                }
                CompleteActive();
            }
            if (ReferenceEquals(_runnerWorld, world)) { StopRunner(); }
        }

        private void BeginPending()
        {
            PendingSave request = _pending;
            _pending = null;
            _activeTiming = request?.Timing;
            _activeTiming?.Mark("save-begin");
            _active = request?.Begin();
            if (_active != null) { _activeTiming?.Mark("save-writing"); }
        }

        private void CompleteActive()
        {
            if (_activeTiming != null)
            {
                _activeTiming.Mark(_active?.Succeeded == true ? "save-ok" : "save-failed");
                _activeTiming.Saving = false;
                _activeTiming = null;
            }
            if (_active != null) { _pending?.AdvanceAfter(_active); }
            _active = null;
        }

        private void FlushAccepted()
        {
            do
            {
                if (_active == null) { BeginPending(); }
                _active?.Finish();
                CompleteActive();
            } while (_pending != null);
            StopRunner();
        }

        private void OnDestroy() => AbandonRunner();

        private void AbandonRunner()
        {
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
