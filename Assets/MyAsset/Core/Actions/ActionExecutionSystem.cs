using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    public sealed partial class ActionExecutionSystem : IDisposable
    {
        private sealed class Instance
        {
            public ActionExecution execution;
            public float[] armorConsumed;
            public bool[] triggeredTransitions;
            public bool[] pendingTransitions;
            public Vector2? bufferedAttackDirection;
            public bool deferFirstAdvance;
            public double elapsed;
            public double phaseElapsed;
            public bool fromAttackInput;
            public bool hitConfirmed;
        }

        private struct QueuedRequest
        {
            public ActionRequest request;
            public int actorVersion;
            public int definitionVersion;
            public bool allowInterruptedSource;
            public long attackInputSourceId;
            public long waitForInstanceId;
        }

        private readonly IExecutionWorld _world;
        private readonly Dictionary<int, ActionDefinitionSnapshot> _definitions = new Dictionary<int, ActionDefinitionSnapshot>();
        private readonly Dictionary<int, int> _definitionVersions = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _actors = new Dictionary<int, int>();
        private readonly Dictionary<int, List<Instance>> _activeByOwner = new();
        private readonly Dictionary<long, Instance> _instances = new Dictionary<long, Instance>();
        private readonly Dictionary<long, int> _completedSources = new Dictionary<long, int>();
        private readonly HashSet<long> _interruptedSources = new HashSet<long>();
        private readonly HashSet<long> _pendingSourceNotifications = new HashSet<long>();
        private readonly Queue<QueuedRequest> _requests = new Queue<QueuedRequest>();
        private readonly List<QueuedRequest> _tickRequests = new List<QueuedRequest>();
        private readonly List<long> _tickInstances = new List<long>();
        private readonly List<long> _tickActivations = new List<long>();
        private int _nextDefinitionId = 1;
        private int _nextDefinitionVersion = 1;
        private int _nextActorVersion = 1;
        private int _tickRequestIndex;
        private long _nextInstanceId = 1;
        private int _notificationDepth;
        private bool _disposed;

        public event Action<ActionExecutionEvent> Changed;
        public event Action<ActionRequest, ActionStartFailure> StartRejected;

        private bool Reject(in ActionRequest request, ActionStartFailure failure)
        {
            StartRejected?.Invoke(request, failure);
            return false;
        }

        public int DefinitionCount => _definitions.Count;
        public int ActiveCount => _instances.Count;
        public int PendingCount => _requests.Count + _tickRequests.Count - _tickRequestIndex;
        public int RetainedSourceCount => _completedSources.Count;

        public ActionExecutionSystem(IExecutionWorld world, ActorRegistry actors = null)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _actorRegistry = actors;
        }

        public void RegisterActor(int ownerHash)
        {
            if (!_disposed && !_actors.ContainsKey(ownerHash))
            {
                _actors.Add(ownerHash, _nextActorVersion++);
                _activeByOwner.Add(ownerHash, new List<Instance>());
            }
        }

        public void RemoveActor(int ownerHash)
        {
            using GroupMutation mutation = new GroupMutation(this);
            if (!_actors.Remove(ownerHash))
            {
                return;
            }
            CancelActorGroups(ownerHash);
            RemovePendingRequests(request => request.request.ownerHash == ownerHash);
            List<Instance> removed = new List<Instance>();
            foreach (KeyValuePair<long, Instance> pair in _instances)
            {
                if (pair.Value.execution.ownerHash == ownerHash)
                {
                    removed.Add(pair.Value);
                }
            }
            bool hadGameplay = false;
            bool hadStatefulAction = false;
            for (int i = 0; i < removed.Count; i++)
            {
                DetachInstance(removed[i]);
                DetachGroupMember(removed[i], true);
                hadGameplay |= !removed[i].execution.definition.motionOnly;
                hadStatefulAction |= AffectsActState(removed[i].execution.definition);
            }
            _activeByOwner.Remove(ownerHash);
            List<long> sources = new List<long>();
            foreach (KeyValuePair<long, int> pair in _completedSources)
            {
                if (pair.Value == ownerHash)
                {
                    sources.Add(pair.Key);
                }
            }
            for (int i = 0; i < sources.Count; i++)
            {
                _completedSources.Remove(sources[i]);
                _completedSourceGroups.Remove(sources[i]);
                _interruptedSources.Remove(sources[i]);
                _pendingSourceNotifications.Remove(sources[i]);
            }
            if (hadGameplay && _world.TryGetActor(ownerHash, out ActionActorState actor))
            {
                actor.flags.ActState = DeriveState(ownerHash, actor.flags.ActState, actor.resources.currentHp, !hadStatefulAction);
                _world.CommitActor(ownerHash, actor);
            }
            for (int i = 0; i < removed.Count; i++)
            {
                Notify(removed[i], ActionSignalKind.Interrupted);
            }
            PruneCompletedSources();
        }

        public int RegisterDefinition(ActionDefinitionData data)
        {
            if (data.id < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(data));
            }
            int id = data.id;
            if (id == 0)
            {
                while (_definitions.ContainsKey(_nextDefinitionId))
                {
                    _nextDefinitionId++;
                }
                id = _nextDefinitionId++;
            }
            if (_definitions.ContainsKey(id))
            {
                throw new ArgumentException($"Action definition {id} is already registered.", nameof(data));
            }
            data.id = id;
            _definitions.Add(id, SnapshotDefinition(data));
            _definitionVersions.Add(id, _nextDefinitionVersion++);
            return id;
        }

        public bool UnregisterDefinition(int id)
        {
            using GroupMutation mutation = new GroupMutation(this);
            if (!_definitions.Remove(id))
            {
                return false;
            }
            _definitionVersions.Remove(id);
            RemovePendingRequests(request => request.request.definitionId == id);
            PruneCompletedSources();
            return true;
        }

        public void UpdateDefinition(int id, ActionDefinitionData data)
        {
            if (!_definitions.TryGetValue(id, out ActionDefinitionSnapshot current))
            {
                throw new KeyNotFoundException($"Action definition {id} is not registered.");
            }
            if (data.id != 0 && data.id != id)
            {
                throw new ArgumentException("The action definition ID cannot change.", nameof(data));
            }
            data.id = id;
            // 停止入力などの同値更新は、捕捉済みの不変定義とその配列viewを再利用する。
            if (current.Matches(data)) { return; }
            _definitions[id] = SnapshotDefinition(data);
        }

        public bool TryStart(ActionRequest request, out long instanceId)
        {
            return TryStart(request, out instanceId, out _, false);
        }

        public bool TryStart(ActionRequest request, out long instanceId, out long groupId)
        {
            return TryStart(request, out instanceId, out groupId, false);
        }

        private bool TryStart(ActionRequest request, out long instanceId, out long groupId, bool allowInterruptedSource,
            long completedSourceId = 0, Predicate<long> deferForHit = null)
        {
            using GroupMutation mutation = new GroupMutation(this);
            instanceId = 0;
            groupId = 0;
            if (_disposed || (_notificationDepth > 0 && !request.forced) || !PrepareRequestReferences(ref request)
                || !_actors.ContainsKey(request.ownerHash)
                || !_definitions.TryGetValue(request.definitionId, out ActionDefinitionSnapshot definition)
                || !ValidMovementInput(definition, request.direction, request.speedMultiplier == 0f ? 1f : request.speedMultiplier)
                || !_world.TryGetActor(request.ownerHash, out ActionActorState actor)
                || !ValidSource(request.ownerHash, request.sourceInstanceId, allowInterruptedSource))
            {
                return Reject(request, ActionStartFailure.InvalidRequest);
            }
            if (!definition.motionOnly)
            {
                bool dead = actor.resources.currentHp <= 0 || actor.flags.ActState == ActState.Dead;
                if (dead && !(request.forced && definition.actState == ActState.Dead))
                {
                    return Reject(request, ActionStartFailure.Dead);
                }
                if (!request.forced && actor.flags.IsVanished
                    && !IsCostFreeRequiredContinuation(request, definition)) { return Reject(request, ActionStartFailure.Vanished); }
                if (!request.forced && (Blocked(definition, actor.statusEffects) || IsActionBlockingReaction(actor.flags.ActState)))
                {
                    return Reject(request, ActionStartFailure.Blocked);
                }
                if (!request.forced && (actor.resources.currentStamina < definition.staminaCost
                    || actor.resources.currentMp < definition.mpCost))
                {
                    return Reject(request, actor.resources.currentStamina < definition.staminaCost
                        ? ActionStartFailure.Stamina : ActionStartFailure.Mana);
                }
            }

            List<long> conflicts = null;
            foreach (KeyValuePair<long, Instance> pair in _instances)
            {
                ActionExecution existing = CurrentSnapshot(pair.Value);
                if (existing.ownerHash != request.ownerHash || (existing.definition.resources & definition.resources) == 0)
                {
                    continue;
                }
                if (!CanReplace(request, definition, existing))
                {
                    return Reject(request, ActionStartFailure.ResourceConflict);
                }
                conflicts ??= new List<long>();
                conflicts.Add(pair.Key);
            }

            if (completedSourceId != 0)
            {
                if (!_instances.TryGetValue(completedSourceId, out Instance source)
                    || source.execution.ownerHash != request.ownerHash) { return Reject(request, ActionStartFailure.InvalidSource); }
                conflicts ??= new List<long>();
                if (!conflicts.Contains(completedSourceId)) { conflicts.Add(completedSourceId); }
            }
            if (!CollectGroupReplacement(request, definition, ref conflicts, out ExecutionGroup replaced)
                || !ResolveRequestGroup(ref request, out ExecutionGroup group)) { return Reject(request, ActionStartFailure.GroupConflict); }
            groupId = group.id;
            if (replaced != null)
            {
                replaced.cancelRequested = true;
                replaced.wasCancelled = true;
                RemovePendingRequests(queued => queued.request.groupId == replaced.id);
            }
            List<Instance> ended = null;
            if (conflicts != null)
            {
                ended = new List<Instance>(conflicts.Count);
                for (int i = 0; i < conflicts.Count; i++)
                {
                    long id = conflicts[i];
                    Instance previous = _instances[id];
                    DetachInstance(previous);
                    bool completed = id == completedSourceId;
                    DetachGroupMember(previous, !completed && previous.execution.groupId != groupId);
                    _completedSources[id] = request.ownerHash;
                    _completedSourceGroups[id] = previous.execution.groupId;
                    if (!completed) { _interruptedSources.Add(id); }
                    _pendingSourceNotifications.Add(id);
                    ended.Add(previous);
                }
            }

            instanceId = _nextInstanceId++;
            bool holdsCharge = request.holdForCharge && definition.chargeTimeMin > 0f;
            Instance state = new Instance
            {
                execution = new ActionExecution
                {
                    instanceId = instanceId, groupId = groupId,
                    ownerHash = request.ownerHash, ownerRef = request.ownerRef, definitionId = definition.id,
                    targetHash = request.targetHash, targetRef = request.targetRef, direction = request.direction,
                    selectedTargets = request.selectedTargets,
                    techniqueHand = request.techniqueHand,
                    targetPosition = request.targetPosition, speedMultiplier = request.speedMultiplier == 0f ? 1f : request.speedMultiplier,
                    chargeMultiplier = holdsCharge ? 1f : request.chargeMultiplier,
                    holdForCharge = holdsCharge,
                    forced = request.forced, sourceInstanceId = request.sourceInstanceId, definition = definition,
                    phase = definition.anticipationDuration > 0f ? AnimationPhase.Anticipation
                        : holdsCharge ? AnimationPhase.Charging : AnimationPhase.Active,
                },
                armorConsumed = definition.effects.Count > 0 ? new float[definition.effects.Count] : Array.Empty<float>(),
                triggeredTransitions = definition.transitions.Count > 0 ? new bool[definition.transitions.Count] : Array.Empty<bool>(),
                pendingTransitions = definition.transitions.Count > 0 ? new bool[definition.transitions.Count] : Array.Empty<bool>(),
            };
            _instances.Add(instanceId, state);
            _activeByOwner[request.ownerHash].Add(state);
            group.members.Add(instanceId);
            if (!definition.motionOnly)
            {
                actor.resources.currentStamina = Math.Max(0f, actor.resources.currentStamina - definition.staminaCost);
                actor.resources.currentMp = Math.Max(0, actor.resources.currentMp - definition.mpCost);
                actor.flags.ActState = DeriveState(request.ownerHash, actor.flags.ActState, actor.resources.currentHp,
                    !AffectsActState(definition));
                _world.CommitActor(request.ownerHash, actor);
            }
            if (ended != null)
            {
                for (int i = 0; i < ended.Count; i++)
                {
                    Instance previous = ended[i];
                    if (previous.execution.instanceId == completedSourceId)
                    {
                        _completionBarriers[completedSourceId] = instanceId;
                        try { Notify(previous, ActionSignalKind.Completed); }
                        finally { _completionBarriers.Remove(completedSourceId); }
                    }
                    else { Notify(previous, ActionSignalKind.Interrupted, replacedBy: definition.actState); }
                }
            }
            if (!_instances.ContainsKey(instanceId))
            {
                return true;
            }
            Notify(state, ActionSignalKind.Started);
            if (!_instances.ContainsKey(instanceId))
            {
                return true;
            }
            Notify(state, ActionSignalKind.PhaseChanged);
            Advance(instanceId, 0f, deferForHit: deferForHit);
            return true;
        }

        public void Queue(ActionRequest request)
        {
            using GroupMutation mutation = new GroupMutation(this);
            Queue(request, false);
        }

        private void Queue(ActionRequest request, bool allowInterruptedSource, long attackInputSourceId = 0)
        {
            long barrier = 0;
            if (!request.detached && _completionBarriers.TryGetValue(request.sourceInstanceId, out barrier))
            {
                request.sourceInstanceId = barrier;
            }
            if (!_disposed && PrepareRequestReferences(ref request)
                && _actors.TryGetValue(request.ownerHash, out int version)
                && _definitionVersions.TryGetValue(request.definitionId, out int definitionVersion)
                && _definitions.TryGetValue(request.definitionId, out ActionDefinitionSnapshot definition)
                && ValidMovementInput(definition, request.direction, request.speedMultiplier == 0f ? 1f : request.speedMultiplier)
                && ValidSource(request.ownerHash, request.sourceInstanceId, allowInterruptedSource)
                && ResolveRequestGroup(ref request, out ExecutionGroup group))
            {
                _requests.Enqueue(new QueuedRequest
                {
                    request = request, actorVersion = version, definitionVersion = definitionVersion,
                    allowInterruptedSource = allowInterruptedSource, waitForInstanceId = barrier,
                    attackInputSourceId = attackInputSourceId,
                });
                group.pending++;
            }
        }

        public bool HasPendingFrom(long sourceId) => HasPendingFrom(sourceId, null);

        private bool HasPendingFrom(long sourceId, ActorRef? attackInputOwner)
        {
            if (sourceId <= 0)
            {
                return false;
            }
            foreach (QueuedRequest request in _requests)
            {
                if (Matches(request))
                {
                    return true;
                }
            }
            for (int i = _tickRequestIndex; i < _tickRequests.Count; i++)
            {
                if (Matches(_tickRequests[i]))
                {
                    return true;
                }
            }
            return false;

            bool Matches(in QueuedRequest queued) => attackInputOwner.HasValue
                ? queued.attackInputSourceId == sourceId && queued.request.ownerRef == attackInputOwner.Value
                : queued.request.sourceInstanceId == sourceId;
        }

        public int CancelPendingFrom(long sourceId)
        {
            using GroupMutation mutation = new GroupMutation(this);
            if (sourceId <= 0)
            {
                return 0;
            }
            int removed = RemovePendingRequests(request => request.request.sourceInstanceId == sourceId);
            PruneCompletedSources();
            return removed;
        }

        public void Tick(float deltaTime) => Tick(deltaTime, null);

        /// <summary>同じ更新内に命中判定が残る技は、呼び出し側が判定直後に Complete する。</summary>
        public void Tick(float deltaTime, Predicate<long> deferForHit)
        {
            if (_disposed || !Finite(deltaTime) || deltaTime < 0f || _notificationDepth > 0)
            {
                return;
            }
            using GroupMutation mutation = new GroupMutation(this);
            while (_requests.Count > 0)
            {
                _tickRequests.Add(_requests.Dequeue());
            }
            while (_tickRequestIndex < _tickRequests.Count)
            {
                QueuedRequest queued = _tickRequests[_tickRequestIndex++];
                bool current = _actors.TryGetValue(queued.request.ownerHash, out int version) && version == queued.actorVersion
                    && _definitionVersions.TryGetValue(queued.request.definitionId, out int definitionVersion)
                    && definitionVersion == queued.definitionVersion;
                if (current && queued.waitForInstanceId != 0 && _instances.ContainsKey(queued.waitForInstanceId))
                {
                    _requests.Enqueue(queued);
                    continue;
                }
                bool accepted = false;
                try
                {
                    if (current)
                    {
                        accepted = TryStart(queued.request, out long id, out _, queued.allowInterruptedSource,
                            deferForHit: deferForHit);
                        if (accepted && queued.attackInputSourceId != 0 && _instances.TryGetValue(id, out Instance started))
                        {
                            // 移動処理は Tick の前。派生が移動できる最初の固定ステップまで経過を進めない。
                            started.fromAttackInput = true;
                            started.deferFirstAdvance = true;
                        }
                    }
                }
                finally { ReleaseQueuedGroup(queued, !accepted); }
            }
            _tickRequests.Clear();
            _tickRequestIndex = 0;
            _tickInstances.Clear();
            foreach (KeyValuePair<long, Instance> pair in _instances)
            {
                if (pair.Value.deferFirstAdvance) { pair.Value.deferFirstAdvance = false; }
                else { _tickInstances.Add(pair.Key); }
            }
            // 同じ更新内の判定と自然終了からの派生予約は、辞書の空き位置に依存せず開始ID順にする。
            if (_tickInstances.Count > 1) { _tickInstances.Sort(); }
            // 攻撃の判定開始を通知する前に、他の行動の防御時間・無敵時間も同じ時点まで進める。
            _tickActivations.Clear();
            for (int i = 0; i < _tickInstances.Count; i++)
            {
                Advance(_tickInstances[i], deltaTime, _tickActivations, deferForHit);
            }
            for (int i = 0; i < _tickActivations.Count; i++)
            {
                long id = _tickActivations[i];
                if (!_instances.TryGetValue(id, out Instance state) || state.execution.phase != AnimationPhase.Active
                    || !CanApplyExecutionEffects(id)) { continue; }
                Notify(state, ActionSignalKind.PhaseChanged);
                Advance(id, 0f, deferForHit: deferForHit);
            }
            PruneCompletedSources();
        }

        public bool ReleaseAuthoredCharge(long instanceId, ActorRef owner)
        {
            if (!owner.IsValid || !_instances.TryGetValue(instanceId, out Instance state)
                || !state.execution.holdForCharge || state.execution.ownerRef != owner
                || !IsCurrentExecutionOwner(state.execution)) { return false; }
            return Release(instanceId);
        }

        public bool Release(long instanceId) => Release(instanceId, null);

        private bool Release(long instanceId, List<long> pendingActivations)
        {
            using GroupMutation mutation = new GroupMutation(this);
            if (!_instances.TryGetValue(instanceId, out Instance state) || state.execution.released)
            {
                return false;
            }
            state.execution.released = true;
            Notify(state, ActionSignalKind.Released);
            if (_instances.ContainsKey(instanceId) && state.execution.definition.endMode == ActionEndMode.Held)
            {
                ChangePhase(state, AnimationPhase.Recovery, 0f);
                Advance(instanceId, 0f);
            }
            else if (state.execution.phase == AnimationPhase.Charging) { Advance(instanceId, 0f, pendingActivations); }
            return true;
        }

        public bool Complete(long instanceId) => End(instanceId, ActionSignalKind.Completed);

        public bool Cancel(long instanceId, bool force = false)
        {
            if (!_instances.TryGetValue(instanceId, out Instance state) || (!force && !CurrentSnapshot(state).canCancel))
            {
                return false;
            }
            return End(instanceId, ActionSignalKind.Interrupted);
        }

        internal void InterruptBlocked(ActorRef owner, in CharacterStatusEffects effects)
        {
            if (!effects.BlocksCasting || _actorRegistry?.IsCurrent(owner) != true
                || !_activeByOwner.TryGetValue(owner.Hash, out List<Instance> active)) { return; }

            // 中断通知の購読者が開始する行動や同一ハッシュの再登録先を巻き込まない。
            Span<long> blocked = active.Count <= 16 ? stackalloc long[active.Count] : new long[active.Count];
            int count = 0;
            foreach (Instance state in active)
            {
                ref readonly ActionExecution current = ref state.execution;
                if (current.ownerRef == owner && !current.forced && !current.definition.motionOnly
                    && Blocked(current.definition, effects)) { blocked[count++] = current.instanceId; }
            }
            using GroupMutation mutation = new GroupMutation(this);
            for (int i = 0; i < count && _actorRegistry.IsCurrent(owner); i++)
            {
                End(blocked[i], ActionSignalKind.Interrupted);
            }
        }

        public bool Signal(long instanceId, ActionSignalKind kind, int signalId = 0)
        {
            // フェーズや終了の再送で、判定・消費・派生を重複させない。
            if (kind != ActionSignalKind.HitConfirmed && kind != ActionSignalKind.Custom) { return false; }
            using GroupMutation mutation = new GroupMutation(this);
            if (!_instances.TryGetValue(instanceId, out Instance state) || !CanApplyExecutionEffects(instanceId))
            {
                return false;
            }
            if (kind == ActionSignalKind.HitConfirmed)
            {
                if (!_world.TryGetActor(state.execution.ownerHash, out ActionActorState actor)
                    || actor.resources.currentHp <= 0 || actor.flags.ActState == ActState.Dead)
                {
                    return false;
                }
                state.hitConfirmed = true;
            }
            Notify(state, kind, signalId);
            return true;
        }

        public bool UpdateInput(long instanceId, Vector2 direction, float speedMultiplier = 1f)
        {
            if (!_instances.TryGetValue(instanceId, out Instance state)
                || !state.execution.definition.movementUsesInput
                || !ValidMovementInput(state.execution.definition, direction, speedMultiplier))
            {
                return false;
            }
            state.execution.direction = direction;
            state.execution.speedMultiplier = speedMultiplier;
            return true;
        }

        public bool TryGetAttackInputFollowUp(ActorRef owner, long sourceId, out ActionExecution follow)
            => GetPrimary(owner.Hash, out follow) && follow.ownerRef == owner && follow.sourceInstanceId == sourceId
                && _instances.TryGetValue(follow.instanceId, out Instance state) && state.fromAttackInput;

        /// <summary>転移先で、進行中の攻撃の踏み込みも着地時の正面にそろえる。</summary>
        public void AlignAttackAfterWarp(ActorRef owner, Vector3 facing)
        {
            if (!owner.IsValid || !TryGetMovementAction(owner.Hash, true, out ActionExecution action)
                || action.ownerRef != owner || action.forced || action.definition.movementUsesInput
                || (action.definition.gameplay & ActionGameplayFlags.Attack) == 0
                || action.phase is not (AnimationPhase.Anticipation or AnimationPhase.Charging or AnimationPhase.Active)
                || !_instances.TryGetValue(action.instanceId, out Instance state)) { return; }

            Vector2 heading = new Vector2(facing.x, facing.z).normalized;
            if (heading != Vector2.zero && ValidMovementInput(action.definition, heading, action.speedMultiplier))
            {
                state.execution.direction = heading;
            }
        }

        /// <summary>踏み込みの速さと区間は変えず、予備動作中の攻撃方向だけを更新する。</summary>
        public bool TryTurnAttackWindup(long instanceId, Vector2 direction)
        {
            if (!_instances.TryGetValue(instanceId, out Instance state)) { return false; }
            ref ActionExecution action = ref state.execution;
            if (action.phase != AnimationPhase.Anticipation || action.forced || !IsCurrentExecutionOwner(action)
                || (action.definition.gameplay & ActionGameplayFlags.Attack) == 0
                || action.definition.movementUsesInput || !Finite(direction)) { return false; }

            // 短いアーマーが切れた後も向き直しを再開しない。
            IReadOnlyList<ActionEffect> effects = action.definition.effects;
            for (int i = 0; i < effects.Count; i++)
            {
                ActionEffect effect = effects[i];
                if ((effect.type == ActionEffectType.Armor || effect.type == ActionEffectType.SuperArmor)
                    && effect.duration > 0f && action.elapsed >= effect.startTime) { return false; }
            }
            Vector2 heading = direction.normalized;
            if (heading == Vector2.zero || !ValidMovementInput(action.definition, heading, action.speedMultiplier)) { return false; }
            action.direction = heading;
            return true;
        }

        public bool TryGetInstance(long instanceId, out ActionExecution execution)
        {
            if (_instances.TryGetValue(instanceId, out Instance state))
            {
                execution = CurrentSnapshot(state);
                return true;
            }
            execution = default;
            return false;
        }

        public void CopyActive(int ownerHash, List<ActionExecution> output)
        {
            output.Clear();
            if (!_activeByOwner.TryGetValue(ownerHash, out List<Instance> active)) { return; }
            foreach (Instance state in active)
            {
                output.Add(CurrentSnapshot(state));
            }
        }

        public void CopyActiveAttackTargets(ActorRef owner, List<ActorRef> output)
        {
            output.Clear();
            if (!owner.IsValid || !_activeByOwner.TryGetValue(owner.Hash, out List<Instance> active)) { return; }
            foreach (Instance state in active)
            {
                ref readonly ActionExecution action = ref state.execution;
                if (action.ownerRef == owner && action.targetRef.IsValid && !action.definition.motionOnly
                    && (action.definition.gameplay & (ActionGameplayFlags.Attack | ActionGameplayFlags.Cast)) != 0)
                {
                    output.Add(action.targetRef);
                }
            }
        }

        public bool IsGameplayActive(int ownerHash)
        {
            foreach (Instance state in _instances.Values)
            {
                if (state.execution.ownerHash == ownerHash && !state.execution.definition.motionOnly)
                {
                    return true;
                }
            }
            return false;
        }

        public bool IsResourceOccupied(int ownerHash, ActionResources resource)
        {
            foreach (Instance state in _instances.Values)
            {
                if (state.execution.ownerHash == ownerHash && (state.execution.definition.resources & resource) != 0)
                {
                    return true;
                }
            }
            return false;
        }

        public bool GetPrimary(int ownerHash, out ActionExecution execution)
        {
            execution = default;
            if (!_activeByOwner.TryGetValue(ownerHash, out List<Instance> active)) { return false; }
            Instance selected = null;
            foreach (Instance state in active)
            {
                if (AffectsActState(state.execution.definition)
                    && (selected == null || HigherPrimary(state.execution, selected.execution)))
                {
                    selected = state;
                }
            }
            if (selected == null) { return false; }
            execution = CurrentSnapshot(selected);
            return true;
        }

        public bool TryGetMovementAction(int ownerHash, bool horizontal, out ActionExecution execution)
        {
            ActionResources resource = horizontal ? ActionResources.HorizontalMovement : ActionResources.VerticalMovement;
            Instance selected = null;
            foreach (Instance state in _instances.Values)
            {
                ref readonly ActionExecution current = ref state.execution;
                if (current.ownerHash == ownerHash && !current.definition.motionOnly
                    && (current.definition.resources & resource) != 0
                    && (selected == null || HigherPriority(current, selected.execution)))
                {
                    selected = state;
                }
            }
            execution = selected != null ? CurrentSnapshot(selected) : default;
            return selected != null;
        }

        public bool TryGetMovement(int ownerHash, bool horizontal, out Vector2 velocity)
        {
            velocity = default;
            if (!TryGetMovementAction(ownerHash, horizontal, out ActionExecution active))
            {
                return false;
            }
            ref readonly ActionDefinitionSnapshot definition = ref active.definition;
            if ((definition.gameplay & ActionGameplayFlags.Move) != 0 && active.elapsed >= definition.moveStartTime
                && (definition.moveDuration <= 0f || active.elapsed < definition.moveStartTime + definition.moveDuration))
            {
                velocity = active.direction * (definition.moveSpeed * active.speedMultiplier);
            }
            return true;
        }

        public ActionEffectProcessor.EffectState EvaluateEffects(int ownerHash)
        {
            ActionEffectProcessor.EffectState combined = default;
            if (!_activeByOwner.TryGetValue(ownerHash, out List<Instance> active)) { return combined; }
            foreach (Instance state in active)
            {
                if (state.execution.definition.motionOnly)
                {
                    continue;
                }
                ActionEffectProcessor.EffectState value = ActionEffectProcessor.Evaluate(state.execution.definition.effects, state.execution.elapsed);
                combined.isInvincible |= value.isInvincible;
                combined.hasSuperArmor |= value.hasSuperArmor;
                combined.guardPoints |= value.guardPoints;
                combined.hasGuardAttackEffect |= value.hasGuardAttackEffect;
                combined.hasKnockbackImmunity |= value.hasKnockbackImmunity;
                combined.damageReduction = Math.Max(combined.damageReduction, value.damageReduction);
                IReadOnlyList<ActionEffect> effects = state.execution.definition.effects;
                for (int i = 0; i < effects.Count; i++)
                {
                    if (effects[i].type == ActionEffectType.Armor && effects[i].IsActive(state.execution.elapsed))
                    {
                        combined.actionArmorValue += Math.Max(0f, effects[i].value - state.armorConsumed[i]);
                    }
                }
            }
            return combined;
        }

        public void ConsumeArmor(int ownerHash, float damage)
        {
            if (damage <= 0f)
            {
                return;
            }
            foreach (Instance state in _instances.Values)
            {
                if (state.execution.ownerHash != ownerHash || state.execution.definition.motionOnly)
                {
                    continue;
                }
                IReadOnlyList<ActionEffect> effects = state.execution.definition.effects;
                for (int i = 0; i < effects.Count; i++)
                {
                    if (effects[i].type == ActionEffectType.Armor && effects[i].IsActive(state.execution.elapsed))
                    {
                        float consumed = Math.Min(damage, Math.Max(0f, effects[i].value - state.armorConsumed[i]));
                        state.armorConsumed[i] += consumed;
                        damage -= consumed;
                        if (damage <= 0f)
                        {
                            return;
                        }
                    }
                }
            }
        }

        public float GetConsumedArmor(int ownerHash)
        {
            float consumed = 0f;
            foreach (Instance state in _instances.Values)
            {
                if (state.execution.ownerHash == ownerHash && !state.execution.definition.motionOnly)
                {
                    AccumulateConsumedArmor(state, ref consumed);
                }
            }
            return consumed;
        }

        private static void AccumulateConsumedArmor(Instance state, ref float consumed)
        {
            IReadOnlyList<ActionEffect> effects = state.execution.definition.effects;
            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i].type == ActionEffectType.Armor && effects[i].IsActive(state.execution.elapsed))
                {
                    consumed += state.armorConsumed[i];
                }
            }
        }

        /// <summary>実行中の行動が決めるガード・アーマー消費・主行動の経過時間を更新する。</summary>
        public void SyncDefense(int ownerHash, ref CharacterDefenseState defense)
        {
            defense.guardElapsedTime = 0f;
            defense.isGuarding = false;
            defense.actionArmorConsumed = 0f;
            defense.actionElapsedTime = 0f;
            if (!_activeByOwner.TryGetValue(ownerHash, out List<Instance> active)) { return; }
            Instance primary = null;
            foreach (Instance state in active)
            {
                ref readonly ActionExecution current = ref state.execution;
                if (AffectsActState(current.definition) && (primary == null || HigherPrimary(current, primary.execution)))
                {
                    primary = state;
                }
                if (current.definition.motionOnly) { continue; }
                AccumulateConsumedArmor(state, ref defense.actionArmorConsumed);
                if (current.phase == AnimationPhase.Active && (current.definition.gameplay & ActionGameplayFlags.Guard) != 0)
                {
                    defense.isGuarding = true;
                    defense.guardElapsedTime = Math.Max(defense.guardElapsedTime, current.phaseElapsed);
                }
            }
            if (primary != null) { defense.actionElapsedTime = primary.execution.elapsed; }
        }

        private void DetachInstance(Instance state)
        {
            _instances.Remove(state.execution.instanceId);
            _activeByOwner[state.execution.ownerHash].Remove(state);
        }

        public void Dispose()
        {
            using GroupMutation mutation = new GroupMutation(this);
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            foreach (ExecutionGroup group in _groups.Values)
            {
                group.cancelRequested = true;
                group.wasCancelled = true;
            }
            List<long> active = new List<long>(_instances.Keys);
            for (int i = 0; i < active.Count; i++)
            {
                End(active[i], ActionSignalKind.Interrupted);
            }
            RemovePendingRequests(_ => true);
            _completedSources.Clear();
            _completedSourceGroups.Clear();
            _interruptedSources.Clear();
            _pendingSourceNotifications.Clear();
            _actors.Clear();
            _activeByOwner.Clear();
            _definitions.Clear();
            _definitionVersions.Clear();
            _tickRequests.Clear();
            _tickRequestIndex = 0;
            _tickInstances.Clear();
            _tickActivations.Clear();
        }

        private bool BeginActive(Instance state, double elapsed, List<long> pendingActivations)
        {
            var definition = state.execution.definition;
            bool defer = pendingActivations != null && !definition.motionOnly
                && (definition.gameplay & (ActionGameplayFlags.Attack | ActionGameplayFlags.Cast)) != 0;
            ChangePhase(state, AnimationPhase.Active, elapsed, notify: !defer);
            if (defer) { pendingActivations.Add(state.execution.instanceId); }
            return defer;
        }

        private void Advance(long id, float deltaTime, List<long> pendingActivations = null,
            Predicate<long> deferForHit = null)
        {
            if (!_instances.TryGetValue(id, out Instance state))
            {
                return;
            }
            ActionExecution active = state.execution;
            if (!IsCurrentExecutionOwner(active))
            {
                CancelGroup(active.groupId);
                return;
            }
            if (!active.definition.motionOnly)
            {
                if (!_world.TryGetActor(active.ownerHash, out ActionActorState actor)
                    || ((actor.resources.currentHp <= 0 || actor.flags.ActState == ActState.Dead)
                        && active.definition.actState != ActState.Dead)
                    || (!active.forced && Blocked(active.definition, actor.statusEffects)))
                {
                    End(id, ActionSignalKind.Interrupted);
                    return;
                }
                if (active.definition.staminaPerSecond > 0f)
                {
                    float duration = deltaTime;
                    if (active.definition.endMode == ActionEndMode.Timed)
                    {
                        float total = active.definition.anticipationDuration + active.definition.activeDuration + active.definition.recoveryDuration;
                        if (active.definition.durationMode == ActionDurationMode.Fixed)
                        {
                            total = active.definition.duration;
                        }
                        duration = Math.Min(duration, Math.Max(0f, total - active.elapsed));
                    }
                    float cost = active.definition.staminaPerSecond * duration;
                    bool exhausted = actor.resources.currentStamina <= cost;
                    actor.resources.currentStamina = Math.Max(0f, actor.resources.currentStamina - cost);
                    _world.CommitActor(active.ownerHash, actor);
                    if (exhausted && cost > 0f)
                    {
                        End(id, ActionSignalKind.Interrupted);
                        return;
                    }
                }
            }
            // 効果とモーションの境界を同じ時刻で判定する。相の残りも丸めずに次の相へ渡す。
            double step = SimulationTime.EffectSeconds(deltaTime);
            bool charging = active.phase == AnimationPhase.Charging;
            if (!charging)
            {
                if (active.definition.endMode == ActionEndMode.Timed && active.definition.durationMode == ActionDurationMode.Fixed)
                {
                    double duration = SimulationTime.EffectSeconds(active.definition.duration);
                    step = Math.Min(step, Math.Max(0d, duration - state.elapsed));
                }
                state.elapsed += step;
                state.execution.elapsed = (float)state.elapsed;
            }
            state.phaseElapsed += step;
            state.execution.phaseElapsed = (float)state.phaseElapsed;
            while (_instances.TryGetValue(id, out state))
            {
                active = state.execution;
                float duration;
                switch (active.phase)
                {
                    case AnimationPhase.Anticipation:
                        duration = active.definition.anticipationDuration;
                        if (active.phaseElapsed < duration)
                        {
                            CompleteFixedIfExpired(state, deferForHit);
                            return;
                        }
                        double remaining = Math.Max(0d, state.phaseElapsed - SimulationTime.EffectSeconds(duration));
                        if (active.holdForCharge && !active.released)
                        {
                            state.elapsed -= remaining;
                            state.execution.elapsed = (float)state.elapsed;
                            ChangePhase(state, AnimationPhase.Charging, remaining);
                        }
                        else if (BeginActive(state, remaining, pendingActivations)) { return; }
                        break;
                    case AnimationPhase.Charging:
                        if (!active.released)
                        {
                            duration = active.definition.chargeTimeMax;
                            if (!active.fullyCharged && (active.phaseElapsed >= duration || Mathf.Approximately(active.phaseElapsed, duration)))
                            {
                                // 溜め切った瞬間だけ、振り抜きと威力を一緒に切り替える。
                                state.phaseElapsed = SimulationTime.EffectSeconds(duration);
                                state.execution.phaseElapsed = duration;
                                state.execution.fullyCharged = true;
                                state.execution.chargeMultiplier = active.definition.chargeDamageMultiplier;
                                Notify(state, ActionSignalKind.ChargeReady);
                                Release(id, pendingActivations);
                            }
                            return;
                        }
                        if (BeginActive(state, 0f, pendingActivations)) { return; }
                        break;
                    case AnimationPhase.Active:
                        if (active.definition.endMode != ActionEndMode.Timed)
                        {
                            return;
                        }
                        if (active.definition.durationMode == ActionDurationMode.Fixed
                            && active.definition.anticipationDuration + active.definition.activeDuration + active.definition.recoveryDuration <= 0f)
                        {
                            CompleteFixedIfExpired(state, deferForHit);
                            return;
                        }
                        duration = active.definition.activeDuration;
                        if (active.phaseElapsed < duration)
                        {
                            CompleteFixedIfExpired(state, deferForHit);
                            return;
                        }
                        ChangePhase(state, AnimationPhase.Recovery,
                            Math.Max(0d, state.phaseElapsed - SimulationTime.EffectSeconds(duration)));
                        break;
                    case AnimationPhase.Recovery:
                        if (active.definition.endMode == ActionEndMode.Timed
                            && active.definition.durationMode == ActionDurationMode.Fixed)
                        {
                            CompleteFixedIfExpired(state, deferForHit);
                            return;
                        }
                        if (active.phaseElapsed < active.definition.recoveryDuration)
                        {
                            return;
                        }
                        FinishTimed(state, deferForHit);
                        return;
                    default:
                        return;
                }
            }
        }

        private void CompleteFixedIfExpired(Instance state, Predicate<long> deferForHit)
        {
            ActionDefinitionSnapshot definition = state.execution.definition;
            if (definition.endMode == ActionEndMode.Timed && definition.durationMode == ActionDurationMode.Fixed
                && state.execution.elapsed >= definition.duration)
            {
                FinishTimed(state, deferForHit);
            }
        }

        private void FinishTimed(Instance state, Predicate<long> deferForHit)
        {
            long id = state.execution.instanceId;
            if (deferForHit != null)
            {
                var transitions = state.execution.definition.transitions;
                for (int i = 0; i < transitions.Count; ++i)
                {
                    ActionTransition transition = transitions[i];
                    // 命中が確定した近接技の完了順を、残った追加弾の有無で入れ替えない。
                    if (state.triggeredTransitions[i] || state.pendingTransitions[i]) { continue; }
                    if (transition.trigger != ActionSignalKind.HitConfirmed
                        && !(transition.trigger == ActionSignalKind.Completed && transition.requiresHit && !state.hitConfirmed))
                    {
                        continue;
                    }
                    if (deferForHit(id)) { return; }
                    break;
                }
            }
            End(id, ActionSignalKind.Completed);
        }

        private void ChangePhase(Instance state, AnimationPhase phase, double elapsed, bool notify = true)
        {
            state.execution.phase = phase;
            state.phaseElapsed = elapsed;
            state.execution.phaseElapsed = (float)elapsed;
            if (!state.execution.definition.motionOnly && IsCurrentExecutionOwner(state.execution))
            {
                CommitDerivedState(state.execution.ownerHash, !AffectsActState(state.execution.definition));
            }
            if (notify) { Notify(state, ActionSignalKind.PhaseChanged); }
        }

        private bool End(long id, ActionSignalKind kind)
        {
            using GroupMutation mutation = new GroupMutation(this);
            if (!_instances.TryGetValue(id, out Instance state))
            {
                return false;
            }
            DetachInstance(state);
            DetachGroupMember(state, kind == ActionSignalKind.Interrupted);
            if (_actors.ContainsKey(state.execution.ownerHash))
            {
                _completedSources[id] = state.execution.ownerHash;
                _completedSourceGroups[id] = state.execution.groupId;
                _pendingSourceNotifications.Add(id);
                if (kind == ActionSignalKind.Interrupted)
                {
                    _interruptedSources.Add(id);
                }
            }
            if (!state.execution.definition.motionOnly && IsCurrentExecutionOwner(state.execution))
            {
                CommitDerivedState(state.execution.ownerHash, !AffectsActState(state.execution.definition));
            }
            Notify(state, kind);
            return true;
        }

        private void Notify(Instance state, ActionSignalKind kind, int signalId = 0, ActState? replacedBy = null)
        {
            try
            {
                ProcessTransitions(state, kind, signalId);
                Emit(new ActionExecutionEvent { kind = kind, execution = CurrentSnapshot(state), signalId = signalId, replacedBy = replacedBy });
            }
            finally
            {
                if (kind == ActionSignalKind.Completed || kind == ActionSignalKind.Interrupted)
                {
                    _pendingSourceNotifications.Remove(state.execution.instanceId);
                    PruneCompletedSources();
                }
            }
        }

        private void Emit(ActionExecutionEvent change)
        {
            _notificationDepth++;
            try
            {
                Changed?.Invoke(change);
            }
            finally
            {
                _notificationDepth--;
            }
        }

        private static bool IsAttackInput(ActionSignalKind kind) =>
            kind == ActionSignalKind.LightAttackInput || kind == ActionSignalKind.HeavyAttackInput;

        private static bool MatchesTransition(Instance state, in ActionTransition transition, ActionSignalKind kind, int signalId) =>
            transition.trigger == kind && (transition.signalId == 0 || transition.signalId == signalId)
            && state.execution.elapsed >= transition.minElapsed && (!transition.requiresHit || state.hitConfirmed);

        // 最初に条件を満たした一段だけを予約する。発動・消費は通常の完了遷移と同じ経路を通す。
        public bool HandleAttackInput(long id, ActorRef owner, ActionSignalKind kind, Vector2 facing)
        {
            if (!IsAttackInput(kind) || !Finite(facing)) { return false; }
            if (!_instances.TryGetValue(id, out Instance state)) { return HasPendingFrom(id, owner); }
            if (state.execution.ownerRef != owner) { return false; }
            if (state.bufferedAttackDirection.HasValue) { return true; }
            IReadOnlyList<ActionTransition> transitions = state.execution.definition.transitions;
            bool configured = false;
            for (int i = 0; i < transitions.Count; i++)
            {
                ActionTransition transition = transitions[i];
                if (transition.trigger != kind || !transition.onCompletion || transition.signalId != 0) { continue; }
                // 予備動作中や条件未成立の入力は通常攻撃に化けさせない。
                if (state.execution.phase != AnimationPhase.Active && state.execution.phase != AnimationPhase.Recovery) { return true; }
                configured = true;
                if (!MatchesTransition(state, transition, kind, 0)) { continue; }
                // 前段に踏み込みがなくても、次段の移動は追加入力時の正面へ向ける。
                state.bufferedAttackDirection = facing.normalized;
                state.pendingTransitions[i] = true;
                break;
            }
            return configured;
        }

        public void ClearBufferedAttackInput(long id)
        {
            if (id <= 0) { return; }
            if (_instances.TryGetValue(id, out Instance state))
            {
                state.bufferedAttackDirection = null;
                for (int i = 0; i < state.pendingTransitions.Length; i++)
                {
                    if (IsAttackInput(state.execution.definition.transitions[i].trigger)) { state.pendingTransitions[i] = false; }
                }
                return;
            }
            // 完了通知と次の Tick の間でも、通常の自動派生は残す。
            using GroupMutation mutation = new GroupMutation(this);
            RemovePendingRequests(queued => queued.attackInputSourceId == id);
            PruneCompletedSources();
        }

        private void ProcessTransitions(Instance state, ActionSignalKind kind, int signalId)
        {
            IReadOnlyList<ActionTransition> transitions = state.execution.definition.transitions;
            for (int i = 0; i < transitions.Count; i++)
            {
                if (state.triggeredTransitions[i])
                {
                    continue;
                }
                ActionTransition transition = transitions[i];
                bool matches = MatchesTransition(state, transition, kind, signalId);
                if (matches && transition.onCompletion && kind != ActionSignalKind.Completed)
                {
                    state.pendingTransitions[i] = true;
                    continue;
                }
                if ((!matches && !(kind == ActionSignalKind.Completed && state.pendingTransitions[i]))
                    || transition.nextDefinitionId <= 0)
                {
                    continue;
                }
                state.triggeredTransitions[i] = true;
                bool fromAttackInput = IsAttackInput(transition.trigger);
                Queue(new ActionRequest
                {
                    ownerHash = state.execution.ownerHash, definitionId = transition.nextDefinitionId,
                    ownerRef = state.execution.ownerRef,
                    targetHash = state.execution.targetHash, targetRef = state.execution.targetRef,
                    targetPosition = state.execution.targetPosition,
                    direction = fromAttackInput ? state.bufferedAttackDirection ?? state.execution.direction : state.execution.direction,
                    speedMultiplier = state.execution.speedMultiplier,
                    chargeMultiplier = state.execution.chargeMultiplier,
                    sourceInstanceId = state.execution.instanceId,
                    techniqueHand = fromAttackInput ? state.execution.techniqueHand : null,
                    detached = transition.detached,
                }, kind == ActionSignalKind.Interrupted, fromAttackInput ? state.execution.instanceId : 0);
                return;
            }
        }

        private bool ValidSource(int ownerHash, long source, bool allowInterruptedSource = false)
        {
            return source == 0 || (_instances.TryGetValue(source, out Instance active) && active.execution.ownerHash == ownerHash)
                || (_completedSources.TryGetValue(source, out int owner) && owner == ownerHash
                    && (allowInterruptedSource || !_interruptedSources.Contains(source)));
        }

        private static bool CanReplace(in ActionRequest request, ActionDefinitionSnapshot definition, in ActionExecution existing)
        {
            if (definition.motionOnly && !existing.definition.motionOnly)
            {
                return false;
            }
            if (!definition.motionOnly && existing.definition.motionOnly)
            {
                return true;
            }
            if (request.forced || request.sourceInstanceId == existing.instanceId)
            {
                return true;
            }
            return !existing.forced && definition.priority >= existing.definition.priority && existing.canCancel;
        }

        private static bool Blocked(ActionDefinitionSnapshot definition, in CharacterStatusEffects effects)
        {
            return effects.BlocksActions
                || ((definition.gameplay & ActionGameplayFlags.Cast) != 0 && effects.BlocksCasting)
                || ((definition.gameplay & ActionGameplayFlags.Move) != 0 && effects.BlocksMovement);
        }

        /// <summary>被弾や起き上がりの最中は任意の新規行動を開始できない。</summary>
        public static bool IsActionBlockingReaction(ActState state)
        {
            return HitReactionLogic.IsArmorResetStun(state) || state == ActState.WakeUp;
        }

        private static bool HigherPriority(in ActionExecution candidate, in ActionExecution current)
        {
            if (candidate.forced != current.forced)
            {
                return candidate.forced;
            }
            return candidate.definition.priority != current.definition.priority
                ? candidate.definition.priority > current.definition.priority : candidate.instanceId > current.instanceId;
        }

        private static bool HigherPrimary(in ActionExecution candidate, in ActionExecution current)
        {
            if (candidate.definition.motionOnly != current.definition.motionOnly)
            {
                return !candidate.definition.motionOnly;
            }
            if (candidate.forced != current.forced)
            {
                return candidate.forced;
            }
            bool candidateMove = (candidate.definition.gameplay & ActionGameplayFlags.Move) != 0;
            bool currentMove = (current.definition.gameplay & ActionGameplayFlags.Move) != 0;
            if (candidateMove != currentMove)
            {
                return !candidateMove;
            }
            return HigherPriority(candidate, current);
        }

        private static bool AffectsActState(ActionDefinitionSnapshot definition)
        {
            return !definition.motionOnly
                && (definition.resources != ActionResources.None || definition.actState != ActState.Neutral);
        }

        private ActState DeriveState(int ownerHash, ActState current, int hp, bool preserveWhenNoPrimary = false)
        {
            if (current == ActState.Dead || hp <= 0)
            {
                return ActState.Dead;
            }
            if (!GetPrimary(ownerHash, out ActionExecution primary) || primary.definition.motionOnly)
            {
                return preserveWhenNoPrimary ? current : ActState.Neutral;
            }
            ActState state = primary.definition.actState;
            if (state == ActState.Attacking || state == ActState.AttackPrep || state == ActState.AttackRecovery)
            {
                return primary.phase == AnimationPhase.Anticipation || primary.phase == AnimationPhase.Charging ? ActState.AttackPrep
                    : primary.phase == AnimationPhase.Recovery ? ActState.AttackRecovery : ActState.Attacking;
            }
            return state;
        }

        private void CommitDerivedState(int ownerHash, bool preserveWhenNoPrimary = false)
        {
            if (_actors.ContainsKey(ownerHash) && _world.TryGetActor(ownerHash, out ActionActorState actor))
            {
                actor.flags.ActState = DeriveState(ownerHash, actor.flags.ActState, actor.resources.currentHp, preserveWhenNoPrimary);
                _world.CommitActor(ownerHash, actor);
            }
        }

        private static ActionExecution CurrentSnapshot(Instance state)
        {
            ActionExecution execution = state.execution;
            float duration = execution.phase == AnimationPhase.Anticipation ? execution.definition.anticipationDuration
                : execution.phase == AnimationPhase.Charging ? execution.definition.chargeTimeMax
                : execution.phase == AnimationPhase.Recovery ? execution.definition.recoveryDuration : execution.definition.activeDuration;
            execution.normalizedTime = duration > 0f ? Math.Min(1f, execution.phaseElapsed / duration) : 0f;
            execution.canCancel = execution.definition.cancelPoint >= 0f
                ? execution.phase == AnimationPhase.Recovery && execution.normalizedTime >= execution.definition.cancelPoint
                : execution.definition.cancelAfter >= 0f && execution.elapsed >= execution.definition.cancelAfter;
            return execution;
        }

        private void PruneCompletedSources()
        {
            List<long> removed = null;
            foreach (long source in _completedSources.Keys)
            {
                if (_pendingSourceNotifications.Contains(source))
                {
                    continue;
                }
                bool queued = false;
                foreach (QueuedRequest request in _requests)
                {
                    if (request.request.sourceInstanceId == source)
                    {
                        queued = true;
                        break;
                    }
                }
                for (int i = _tickRequestIndex; !queued && i < _tickRequests.Count; i++)
                {
                    queued = _tickRequests[i].request.sourceInstanceId == source;
                }
                if (!queued)
                {
                    removed ??= new List<long>();
                    removed.Add(source);
                }
            }
            if (removed != null)
            {
                for (int i = 0; i < removed.Count; i++)
                {
                    _completedSources.Remove(removed[i]);
                    _completedSourceGroups.Remove(removed[i]);
                    _interruptedSources.Remove(removed[i]);
                }
            }
        }

        private int RemovePendingRequests(Predicate<QueuedRequest> matches)
        {
            int removed = 0;
            int count = _requests.Count;
            for (int i = 0; i < count; i++)
            {
                QueuedRequest request = _requests.Dequeue();
                if (!matches(request))
                {
                    _requests.Enqueue(request);
                }
                else
                {
                    ReleaseQueuedGroup(request, true);
                    removed++;
                }
            }
            for (int i = _tickRequests.Count - 1; i >= _tickRequestIndex; i--)
            {
                if (matches(_tickRequests[i]))
                {
                    ReleaseQueuedGroup(_tickRequests[i], true);
                    _tickRequests.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        private static ActionDefinitionSnapshot SnapshotDefinition(in ActionDefinitionData data)
        {
            ActionDefinitionValidator.Validate(data);
            return new ActionDefinitionSnapshot(data);
        }
    }
}
