using System;
using System.Collections.Generic;
using System.IO;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private CombatInputTrace3D _trace;
        private long _attackRequest, _comboRequest, _dodgeRequest;

        [ContextMenu("戦闘診断/記録開始")]
        private void StartInputTrace() => BeginInputTrace(gameObject.scene.name, series: "human");

        internal CombatInputTrace3D BeginInputTrace(string scenario, int capacity = 1024, string series = "unknown")
        {
            StopInputTrace();
            if (_actor == null || !_actor.Actor.IsValid || GameManager.Actions == null || GameManager.Events == null)
                throw new InvalidOperationException("プレイヤーの登録後に記録を開始してください。");
            return _trace = new CombatInputTrace3D(_actor, scenario, capacity, series);
        }

        [ContextMenu("戦闘診断/直前の記録を保存")]
        private void SaveInputTrace() => SaveInputTrace("操作を確認");

        internal void SaveInputTrace(string note)
        {
            if (_trace == null) { return; }
            if (!_trace.IsCurrent) { StopInputTrace(); return; }
            string path = Path.Combine(Application.persistentDataPath, $"combat-{Guid.NewGuid():N}.json");
            File.WriteAllText(path, _trace.Mark(note));
            Debug.Log($"戦闘診断を保存しました {path}", this);
        }

        [ContextMenu("戦闘診断/記録停止")]
        internal void StopInputTrace()
        {
            _trace?.Dispose();
            _trace = null;
            _attackRequest = _comboRequest = _dodgeRequest = 0;
        }

        private long TraceInput(string kind, double time)
            => _trace?.Input(kind, time, _playerInput.currentControlScheme,
                _combatLoadout != null ? _combatLoadout.CurrentWeaponId : 0,
                _combatLoadout != null ? _combatLoadout.CurrentGrip.ToString() : null) ?? 0;
    }

    // One session observes one registered actor. Discarded rows also bound the lifetime of action links.
    internal sealed class CombatInputTrace3D : IDisposable
    {
        [Serializable]
        internal struct Row
        {
            public string kind, reason, phase, scheme, grip, guard;
            public long request, instance, parent, group, tick;
            public double inputTime, simulationTime, realtime, deadline;
            public int frame, definition, weapon, target, hpLost;
            public uint generation, targetGeneration;
            public float mpLost, phaseElapsed;
            public bool canCancel;
        }

        [Serializable]
        private sealed class Recording
        {
            public string session, scenario, series, unity, platform;
            public int actor, dropped;
            public float fixedDeltaTime, timeScale;
            public Row[] rows;
        }

        private readonly string _session = Guid.NewGuid().ToString("N");
        private readonly string _scenario, _series;
        private readonly int _capacity;
        private readonly Queue<Row> _rows = new();
        private readonly Dictionary<long, long> _requests = new();
        private readonly CharacterActor3D _actor;
        private readonly UnityEngine.SceneManagement.Scene _scene;
        private readonly SaveManager _saves;
        private readonly ulong _slotRevision, _loadRevision;
        private readonly ActorRef _owner;
        private readonly ActionExecutionSystem _execution;
        private readonly GameEvents _events;
        private long _next, _starting, _tick;
        internal int Dropped { get; private set; }
        internal IEnumerable<Row> Rows => _rows;

        internal CombatInputTrace3D(CharacterActor3D actor, string scenario, int capacity, string series)
        {
            if (!Debug.isDebugBuild) throw new InvalidOperationException("戦闘診断は開発環境専用です。");
            _actor = actor;
            _scene = actor.gameObject.scene;
            _owner = actor.Actor;
            _saves = GameManager.Saves;
            _slotRevision = _saves.ActiveSlotRevision;
            _loadRevision = _saves.LoadRevision;
            _scenario = scenario;
            _series = series;
            _capacity = Math.Clamp(capacity, 8, 16384);
            _execution = GameManager.Actions.Execution;
            _events = GameManager.Events;
            _execution.Changed += Changed;
            _execution.StartRejected += Rejected;
            _events.OnDamageDealtEvent += Damage;
        }

        public void Dispose()
        {
            _execution.Changed -= Changed;
            _execution.StartRejected -= Rejected;
            _events.OnDamageDealtEvent -= Damage;
        }

        // ロード後も同じ騎士・実行系が残ることがある。固定更新を待たず、通知を記録する時点でも確認する。
        internal bool IsCurrent => _saves == GameManager.Saves && !_saves.IsApplyingLoad
            && _saves.ActiveSlotRevision == _slotRevision && _saves.LoadRevision == _loadRevision
            && _actor != null && _actor.Actor == _owner && _actor.gameObject.scene == _scene
            && GameManager.Actions?.Execution == _execution && GameManager.Events == _events;

        internal bool Tick()
        {
            _tick++;
            return IsCurrent;
        }

        private void Write(Row row)
        {
            if (!IsCurrent) return;
            if (_rows.Count == _capacity)
            {
                Row removed = _rows.Dequeue();
                if (removed.kind == "Started" || removed.kind == "Derived") _requests.Remove(removed.instance);
                Dropped++;
            }
            row.generation = _owner.Generation;
            row.tick = _tick;
            row.frame = Time.frameCount;
            row.realtime = Time.realtimeSinceStartupAsDouble;
            row.simulationTime = Time.fixedTimeAsDouble;
            _rows.Enqueue(row);
        }

        internal long Input(string action, double time, string scheme, int weapon, string grip)
        {
            Write(new Row { request = ++_next, kind = "Input", reason = action, inputTime = time,
                scheme = scheme, weapon = weapon, grip = grip });
            return _next;
        }

        internal void Note(long request, string kind, string reason, double deadline = 0)
        {
            if (request != 0) Write(new Row { request = request, kind = kind, reason = reason, deadline = deadline });
        }

        internal void Attempt(long request) => _starting = request;

        internal void EndAttempt()
        {
            Note(_starting, "Rejected", "NoExecution");
            _starting = 0;
        }

        private void Rejected(ActionRequest request, ActionStartFailure failure)
        {
            if (_starting == 0 || request.ownerRef != _owner) return;
            Note(_starting, "Rejected", failure.ToString());
            _starting = 0;
        }

        private void Changed(ActionExecutionEvent change)
        {
            ActionExecution action = change.execution;
            if (action.ownerRef != _owner || action.definition.motionOnly) return;
            bool derived = false;
            if (change.kind == ActionSignalKind.Started)
            {
                if (_starting != 0 && !action.forced)
                {
                    _requests[action.instanceId] = _starting;
                    _starting = 0;
                }
                else if (_requests.TryGetValue(action.sourceInstanceId, out long parent))
                {
                    _requests[action.instanceId] = parent;
                    derived = true;
                }
            }
            if (!_requests.TryGetValue(action.instanceId, out long request)) return;
            Write(new Row { request = request, kind = derived ? "Derived" : change.kind.ToString(), definition = action.definitionId,
                instance = action.instanceId, parent = action.sourceInstanceId, group = action.groupId,
                target = action.targetRef.Hash, targetGeneration = action.targetRef.Generation,
                phase = action.phase.ToString(), phaseElapsed = action.phaseElapsed, canCancel = action.canCancel,
                reason = change.replacedBy?.ToString() });
        }

        private void Damage(DamageResult hit, int attacker, int defender)
        {
            if (hit.attackerRef != _owner || !_requests.TryGetValue(hit.actionInstanceId, out long request)) return;
            Write(new Row { request = request, kind = "Damage", instance = hit.actionInstanceId,
                target = hit.defenderRef.Hash, targetGeneration = hit.defenderRef.Generation,
                guard = hit.guardResult.ToString(), hpLost = hit.hpLost, mpLost = hit.mpLost });
        }

        internal string Mark(string note)
        {
            Write(new Row { kind = "Marker", reason = note?.Length > 120 ? note.Substring(0, 120) : note });
            return JsonUtility.ToJson(new Recording { session = _session, scenario = _scenario,
                series = _series, unity = Application.unityVersion, platform = Application.platform.ToString(),
                actor = _owner.Hash, fixedDeltaTime = Time.fixedDeltaTime, timeScale = Time.timeScale,
                rows = _rows.ToArray(), dropped = Dropped }, true);
        }
    }
}
