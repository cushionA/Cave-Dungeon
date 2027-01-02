using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class GameActionRuntime : IDisposable
    {
        private enum Builtin { Dodge, Jump, Guard, Flinch, GuardBreak, Knockback, WakeUp, Effects }
        private const float k_MaxKnockback3DSeconds = 4f;
        private sealed class CombatExecution
        {
            public AttackMotionData attack;
            public ElementalStatus authoredBaseDamage;
            public AttackEquipmentSource? authoredEquipmentDamageSource;
            public AttackAttributeScaling authoredAttributeScaling;
            public MagicDefinition magic;
            public Vector3? aimPoint;
            public bool ringSelection;
            public float multiLockRange;
            public ActionTargetSelection multiLockTargets;
            public ActorRef counterTarget;
            public Dictionary<ActorRef, (PhysicsScene world, Vector3 center)> fallenMarks;
            public bool avoidOverlappingShots;
            public GroundAttackWarning3D.Lease groundImpactWarning;
            public AttackProfile3D attack3D;
            public float forwardStepEnd;
            public float runningSpeed;
            public GroundAttack3D groundAttack3D;
            public SpatialRepeat repeat3D;
            public EncounterExplosiveAim3D.Selection? explosiveAim3D;
            public ProjectileManager3D.ExplosiveContact explosiveContact3D;
        }

        private readonly SoACharaDataDic _data;
        private readonly GameEvents _events;
        private readonly ActionCatalog _catalog;
        private readonly AttackWarningPresentation _attackWarnings = new AttackWarningPresentation();
        private readonly Dictionary<(int owner, Builtin kind), int> _definitions = new();
        private readonly Dictionary<(int owner, Builtin kind), long> _held = new();
        private readonly Dictionary<long, CombatExecution> _combat = new();
        private readonly HashSet<int> _owners = new();
        private readonly List<int> _ownerBuffer = new();
        private readonly List<ActionExecution> _active = new();
        private readonly IDisposable _registered;
        private readonly IDisposable _removed;
        private readonly IDisposable _damage;
        private readonly IDisposable _requested;
        private readonly IDisposable _death;
        private readonly IDisposable _deathPose;
        private readonly IDisposable _factionChange;
        private readonly Dictionary<int, AnimationClip> _castPoses = new();

        public ActionExecutionSystem Execution { get; }

        public GameActionRuntime(SoACharaDataDic data, GameEvents events, ActionExecutionSystem execution)
        {
            _data = data;
            _events = events;
            Execution = execution;
            _catalog = new ActionCatalog(execution);
            Execution.Changed += HandleExecution;
            _factionChange = events.OnCombatFactionChanged.Subscribe(InterruptOffenseOnFactionChange);
            _requested = events.OnActionRequested.Subscribe(request => Execution.Queue(request));
            _death = events.OnCharacterDeath.Subscribe(death => StopActor(death.deadHash));
            _deathPose = events.OnCharacterDeathResolved.Subscribe(death =>
            {
                if (_data.TryGetValue(death.Dead.Hash, out _) && _data.GetManaged(death.Dead.Hash) is CharacterActor3D actor
                    && actor.Actor == death.Dead && !actor.IsAlive)
                {
                    CaptureFallenMark3D(actor);
                    actor.SyncDeathCollision(true);
                    actor.PresentDeathPose(death.Dead);
                }
            });
            _registered = events.OnCharacterRegistered.Subscribe(hash => _owners.Add(hash));
            _removed = events.OnCharacterRemoved.Subscribe(RemoveOwner);
            _damage = events.OnDamageDealt.Subscribe(hit =>
            {
                if (hit.result.actionInstanceId != 0 && hit.result.totalDamage > 0
                    && !GuardJudgmentLogic.IsGuardSucceeded(hit.result.guardResult))
                {
                    Execution.Signal(hit.result.actionInstanceId, ActionSignalKind.HitConfirmed);
                }
            });
        }

        private void InterruptOffenseOnFactionChange(ActorRef owner)
        {
            // 旧陣営の構え・持続判定だけを打ち切る。被弾反応と発射済みの弾はそのまま進める。
            using UnityEngine.Pool.PooledObject<List<ActionExecution>> lease =
                UnityEngine.Pool.ListPool<ActionExecution>.Get(out List<ActionExecution> active);
            Execution.CopyActive(owner.Hash, active);
            foreach (ActionExecution action in active)
            {
                if (action.ownerRef == owner && _combat.ContainsKey(action.instanceId))
                {
                    Execution.Cancel(action.instanceId, force: true);
                }
            }
        }

        public int RegisterDefinition(ActionDefinition definition) => _catalog.Register(definition);
        public int RegisterMotion(MotionDefinition motion) => _catalog.Register(motion);
        internal void ReleaseDefinitions(ActorRef owner) => _catalog.ReleaseOwner(owner);
        public bool IsGroupActive(long groupId) => Execution.IsGroupActive(groupId);
        public bool TryGetGroupPrimary(long groupId, out ActionExecution execution) => Execution.GetGroupPrimary(groupId, out execution);

        public bool TryGetAttackSettings(long instanceId, out AttackExecutionSettings settings)
        {
            settings = default;
            if (!Execution.TryGetInstance(instanceId, out ActionExecution current)
                || !_catalog.TryGet(current.definitionId, out ActionCatalog.Entry entry) || !entry.isAttack) { return false; }
            settings = entry.attackSettings;
            return true;
        }

        /// <summary>即時完了した技も、受理時に登録済みの設定を取得できる。</summary>
        public bool TryGetAttackSettings(ActionDefinition definition, ActionVariant variant, out AttackExecutionSettings settings)
        {
            settings = default;
            if (!_catalog.TryGetRegistered(definition, variant, out ActionCatalog.Entry entry) || !entry.isAttack) { return false; }
            settings = entry.attackSettings;
            return true;
        }

        /// <summary>接地を共通実行へ反映し、同一groupの着地硬直を占有の切れ目なしで開始する。</summary>
        public bool NotifyGrounded(int owner, long groupId, out long recoveryInstanceId)
        {
            recoveryInstanceId = 0;
            if (!Execution.GetGroupPrimary(groupId, out ActionExecution source) || source.ownerHash != owner
                || !_catalog.TryGet(source.definitionId, out ActionCatalog.Entry entry)
                || entry.variant != ActionVariant.Diving) { return false; }
            return Execution.TryCompleteAndContinue(source.instanceId, new ActionRequest
            {
                ownerHash = owner, ownerRef = source.ownerRef,
                definitionId = _catalog.RegisterLandingRecovery(source.definitionId, source.ownerRef), sourceInstanceId = source.instanceId,
                groupId = groupId, direction = source.direction, speedMultiplier = 1f,
                chargeMultiplier = source.chargeMultiplier,
            }, out recoveryInstanceId, out _);
        }

        public bool PlayMotion(int owner, MotionDefinition motion, out long instanceId)
        {
            instanceId = 0;
            if (GameManager.Actors == null || !GameManager.Actors.TryGet(owner, out ActorRef ownerRef)) { return false; }
            return Execution.TryStart(new ActionRequest
            {
                ownerHash = owner, ownerRef = ownerRef, definitionId = _catalog.Register(motion, ownerRef), speedMultiplier = 1f,
            }, out instanceId);
        }

        /// <summary>ループするモーションを後隙へ進める。持ち主が違う実行や、時間で終わる実行は止めない。</summary>
        public bool StopMotion(int owner, long instanceId)
        {
            if (!Execution.TryGetInstance(instanceId, out ActionExecution action) || action.ownerHash != owner
                || !action.definition.motionOnly || action.definition.endMode != ActionEndMode.Held) { return false; }
            return Execution.Release(instanceId);
        }

        public bool TryDodge(int owner, Vector2 direction, out long instanceId, long replaceGroupId = 0)
        {
            bool accepted = StartBuiltin(owner, Builtin.Dodge, direction.normalized, replaceGroupId: replaceGroupId);
            instanceId = 0;
            if (accepted) { _held.TryGetValue((owner, Builtin.Dodge), out instanceId); }
            return accepted;
        }
        internal bool TryBeginJump3D(ActorRef owner, out long instance)
        {
            instance = 0;
            if (GameManager.Actors == null || !GameManager.Actors.IsCurrent(owner)
                || Execution.IsResourceOccupied(owner.Hash, ActionResources.VerticalMovement)) { return false; }

            float cost = _data.GetMoveParams(owner.Hash).jumpStaminaCost;
            return cost >= 0f && Finite(cost) && Finite(_data.GetResources(owner.Hash).currentStamina)
                && StartBuiltin(owner.Hash, Builtin.Jump, Vector2.up, out instance);
        }

        internal void EndJump3D(ActorRef owner, long instance)
        {
            if (_held.TryGetValue((owner.Hash, Builtin.Jump), out long held) && held == instance)
            {
                _held.Remove((owner.Hash, Builtin.Jump));
            }
            if (!Execution.TryGetInstance(instance, out ActionExecution action) || action.ownerRef != owner) { return; }
            Execution.Release(instance);
            Execution.Complete(instance);
        }

        public bool IsDodging(int owner) => IsHeld(owner, Builtin.Dodge);
        public void SetGuarding(int owner, bool guarding)
        {
            TrySetGuarding(owner, guarding, out _);
        }

        /// <summary>入力が保持しているガードを終了する。</summary>
        public void ReleaseHeldInputs(int owner)
        {
            ReleaseHeld(owner, Builtin.Guard);
            SyncDefense(owner);
        }

        public bool TrySetGuarding(int owner, bool guarding, out long instanceId, float duration = 0f, long replaceGroupId = 0,
            Vector2 direction3D = default)
        {
            instanceId = 0;
            if (!GameManager.IsCharacterValid(owner)) { return false; }
            if (guarding && _data.GetCombatValues(owner).guardStats.guardDirection == GuardDirection.None)
            {
                ReleaseHeld(owner, Builtin.Guard);
                SyncDefense(owner);
                return false;
            }
            bool reuse = duration <= 0f && _held.TryGetValue((owner, Builtin.Guard), out long active)
                && Execution.TryGetInstance(active, out ActionExecution existing) && existing.definition.endMode == ActionEndMode.Held
                && (replaceGroupId == 0 || existing.groupId == replaceGroupId);
            if (guarding && !reuse && !StartBuiltin(owner, Builtin.Guard, direction3D, duration: duration, replaceGroupId: replaceGroupId)) { return false; }
            if (!guarding) { ReleaseHeld(owner, Builtin.Guard); }
            if (guarding) { _held.TryGetValue((owner, Builtin.Guard), out instanceId); }
            SyncDefense(owner);
            return true;
        }

        public void SetActionEffects(int owner, ActionEffect[] effects)
        {
            ReleaseHeld(owner, Builtin.Effects);
            if (effects == null || effects.Length == 0) { SyncDefense(owner); return; }
            int id = Definition(owner, Builtin.Effects);
            ActionDefinitionData definition = BaseDefinition(owner, Builtin.Effects);
            definition.id = id;
            definition.effects = effects;
            definition.resources = ActionResources.None;
            definition.endMode = ActionEndMode.Manual;
            definition.actState = ActState.Neutral;
            Execution.UpdateDefinition(id, definition);
            StartBuiltin(owner, Builtin.Effects, default);
            SyncDefense(owner);
        }

        public bool IsPrimaryExecuting(int owner)
        {
            Execution.CopyActive(owner, _active);
            for (int i = 0; i < _active.Count; i++)
            {
                ActionExecution current = _active[i];
                if (!current.definition.motionOnly && (current.definition.resources & ActionResources.Hands) != 0
                    && (current.definition.gameplay & ActionGameplayFlags.Guard) == 0) { return true; }
            }
            return false;
        }

        internal float FirstStrikeDelay(int owner)
        {
            Execution.CopyActive(owner, _active);
            float delay = 0f;
            foreach (ActionExecution current in _active)
            {
                ActionDefinitionSnapshot action = current.definition;
                if (action.motionOnly || (action.resources & (ActionResources.Hands | ActionResources.HorizontalMovement)) == 0)
                { continue; }
                if (action.endMode != ActionEndMode.Timed || (current.holdForCharge && !current.released))
                { return float.PositiveInfinity; }
                float duration = action.durationMode == ActionDurationMode.Fixed ? action.duration
                    : action.anticipationDuration + action.activeDuration + action.recoveryDuration;
                delay = Mathf.Max(delay, duration - current.elapsed);
            }
            return delay;
        }

        public bool IsMovementBlocked(int owner)
        {
            Execution.CopyActive(owner, _active);
            for (int i = 0; i < _active.Count; i++)
            {
                ActionExecution current = _active[i];
                if (!current.definition.motionOnly && (current.definition.resources & ActionResources.HorizontalMovement) != 0
                    && !(current.definition.movementUsesInput && current.definition.endMode == ActionEndMode.Held))
                {
                    return true;
                }
            }
            return false;
        }

        public void React(int owner, HitReaction reaction)
        {
            if (reaction == HitReaction.None || !GameManager.IsCharacterValid(owner)) { return; }
            if (reaction == HitReaction.Knockback && _data.GetManaged(owner) is CharacterActor3D spatial)
            {
                ReactKnockback3D(spatial, spatial.Actor, Vector3.zero);
                return;
            }
            Builtin kind = reaction == HitReaction.GuardBreak ? Builtin.GuardBreak
                : reaction == HitReaction.Knockback ? Builtin.Knockback : Builtin.Flinch;
            StartBuiltin(owner, kind, default, 1f, true);
        }

        internal void ReactKnockback3D(CharacterActor3D actor, ActorRef owner, Vector3 velocity)
        {
            if (actor == null || !owner.IsValid || actor.Actor != owner || !actor.IsAlive) { return; }
            if (actor.Motor == null || !actor.Motor.CanReceiveKnockback
                || !Finite(velocity.x) || !Finite(velocity.y) || !Finite(velocity.z))
            {
                React(owner.Hash, HitReaction.Flinch);
                return;
            }
            if (StartBuiltin(owner.Hash, Builtin.Knockback, default, out long instanceId, forced: true)
                && actor != null && actor.Actor == owner
                && Execution.TryGetInstance(instanceId, out _))
            {
                actor.Motor.BeginKnockback(actor, owner, instanceId, velocity);
            }
        }

        public void StopActor(int owner)
        {
            Execution.RemoveActor(owner);
            if (GameManager.IsCharacterValid(owner)) { Execution.RegisterActor(owner); SyncDefense(owner); }
        }

        public void Tick() => TickSimulationActions();

        internal bool TickSimulationActions()
        {
            _ownerBuffer.Clear();
            foreach (int owner in _owners) { _ownerBuffer.Add(owner); }
            for (int i = 0; i < _ownerBuffer.Count; i++)
            {
                int owner = _ownerBuffer[i];
                if (!GameManager.IsCharacterValid(owner)) { continue; }
                if (_held.TryGetValue((owner, Builtin.Knockback), out long instanceId)
                    && Execution.TryGetInstance(instanceId, out ActionExecution knockback)
                    && CanWakeUpFromKnockback(owner, knockback))
                {
                    ReleaseHeld(owner, Builtin.Knockback);
                    StartBuiltin(owner, Builtin.WakeUp, default, 1f, true);
                }
                SyncDefense(owner);
            }
            return TickSpatialRepeats();
        }

        private bool CanWakeUpFromKnockback(int owner, in ActionExecution knockback)
        {
            ManagedCharacter actor = _data.GetManaged(owner);
            if (actor is CharacterActor3D spatial)
            {
                if (spatial.Motor != null && spatial.Motor.TryGetKnockbackLanding(knockback.instanceId, out bool landed))
                {
                    if (landed) { return true; }
                    // 接地と制限時間が同じ固定更新に重なれば、実際の接地を優先する。
                    if (knockback.elapsed >= k_MaxKnockback3DSeconds)
                    {
                        _held.Remove((owner, Builtin.Knockback));
                        Execution.Complete(knockback.instanceId);
                    }
                    return false;
                }
                ReleaseHeld(owner, Builtin.Knockback);
            }
            return false;
        }

        internal int RegisterCooperationCast(ActionDefinitionData definition, AnimationClip pose)
        {
            int id = Execution.RegisterDefinition(definition);
            if (pose != null) { _castPoses.Add(id, pose); }
            return id;
        }

        internal void UnregisterCooperationCast(int id)
        {
            _castPoses.Remove(id);
            Execution.UnregisterDefinition(id);
        }

        public void Present()
        {
            _ownerBuffer.Clear();
            foreach (int owner in _owners) { _ownerBuffer.Add(owner); }
            for (int i = 0; i < _ownerBuffer.Count; i++)
            {
                int owner = _ownerBuffer[i];
                if (!GameManager.IsCharacterValid(owner)) { continue; }
                if (_data.GetManaged(owner) is not CharacterActor3D body || body == null) { continue; }
                CharacterAnimationController animator = body.AnimationController;
                ActorRef spatialActor = body.Actor;
                if (animator == null || !spatialActor.IsValid || body.PresentDeathPose(spatialActor)) { continue; }

                Execution.CopyActive(owner, _active);
                for (int j = 0; j < _active.Count; j++)
                {
                    ActionExecution current = _active[j];
                    bool authored = _catalog.TryGet(current.definitionId, out ActionCatalog.Entry entry);
                    if (current.ownerRef != spatialActor || !CanPresentSharedMotion(current))
                    {
                        animator.EndExecution(current.instanceId);
                    }
                    else if (authored)
                    {
                        animator.Present3D(current, body.BodyAttackMotion(_catalog, current.definitionId, entry));
                    }
                    else
                    {
                        if (!_castPoses.TryGetValue(current.definitionId, out AnimationClip clip))
                        {
                            clip = body.ReactionPose(current.definition.actState);
                        }
                        if (clip != null) { animator.PresentBodyClip(current, clip); }
                    }
                }
                AnimationStateData animation = default;
                if (Execution.GetPrimary(owner, out ActionExecution primary))
                {
                    animation.currentPhase = primary.phase;
                    animation.normalizedTime = primary.normalizedTime;
                    animation.isCancelable = primary.canCancel;
                    animation.isCommitted = !primary.canCancel;
                    animation.currentMoveId = (byte)(primary.definitionId % 256);
                }
                animator.SetExecutionState(animation);
            }
        }

        private void HandleExecution(ActionExecutionEvent notification)
        {
            ref readonly ActionExecution current = ref notification.execution;
            TrackConsumableExecution(notification);
            int owner = current.ownerHash;
            CharacterActor3D spatial = _data.TryGetValue(owner, out _) ? _data.GetManaged(owner) as CharacterActor3D : null;
            if (spatial != null && (notification.kind == ActionSignalKind.Completed || notification.kind == ActionSignalKind.Interrupted))
            {
                if (spatial.AnimationController != null) { spatial.AnimationController.EndExecution(current.instanceId); }
                if (spatial.Motor != null) { spatial.Motor.EndKnockback(current.instanceId); }
            }
            if (current.ownerRef.IsValid && (GameManager.Actors == null || !GameManager.Actors.IsCurrent(current.ownerRef)))
            {
                RemoveCombat(current.instanceId);
                return;
            }
            if (spatial != null)
            {
                if (notification.kind == ActionSignalKind.Started && current.ownerRef.IsValid)
                {
                    _catalog.Retain(current.ownerRef, current.definitionId);
                }
                if (notification.kind == ActionSignalKind.Started && (current.definition.gameplay & ActionGameplayFlags.Guard) != 0
                    && current.direction.sqrMagnitude > 0.001f)
                {
                    spatial.transform.rotation = Quaternion.LookRotation(new Vector3(current.direction.x, 0f, current.direction.y));
                    GameManager.SampleCharacterSpatial(spatial);
                }
                if (notification.kind == ActionSignalKind.PhaseChanged && current.phase == AnimationPhase.Active
                    && _combat.ContainsKey(current.instanceId))
                {
                    // Active を命中より先に公開。同期購読で中断・世代交代された判定は開始しない。
                    SyncDefense(owner);
                    _events.FireActionExecution(notification);
                    if (spatial != null && Execution.CanApplyExecutionEffects(current.instanceId)
                        && Execution.TryGetInstance(current.instanceId, out ActionExecution live)
                        && live.phase == AnimationPhase.Active) { HandleSpatialExecution(notification, spatial); }
                    return;
                }
                HandleSpatialExecution(notification, spatial);
            }
            SyncDefense(owner);
            _events.FireActionExecution(notification);
        }

        private bool RemoveCombat(long instanceId)
        {
            if (!_combat.Remove(instanceId, out CombatExecution combat)) { return false; }
            _repeatingSpatialActions.Remove(instanceId);
            combat.groundImpactWarning.Hide();
            return true;
        }

        private float EntrySpread(int id) => _catalog.TryGet(id, out ActionCatalog.Entry entry) ? entry.spreadAngle : 0f;

        private void SyncDefense(int owner)
        {
            if (!GameManager.IsCharacterValid(owner)) { return; }
            ref CharacterDefenseState defense = ref _data.GetDefenseState(owner);
            bool wasGuarding = defense.isGuarding;
            Execution.SyncDefense(owner, ref defense);
            if (!defense.isGuarding) { return; }
            if (!wasGuarding) { GuardJudgmentLogic.BeginGuard(ref defense, GameManager.Instance.CombatTime); }

            // 長押しでも毎回ここを通る。発生待ちのある武器では、判定が開くまで合図を保留する。
            if (defense.justGuardReadySignaled) { return; }
            ref readonly GuardStats stats = ref _data.GetCombatValues(owner).guardStats;
            if (stats.guardDirection == GuardDirection.None
                || !GuardJudgmentLogic.IsJustGuardWindow(defense.guardElapsedTime, defense.skipJustGuardStartup, stats))
            {
                return;
            }
            defense.justGuardReadySignaled = true;
            if (_data.GetManaged(owner) is CharacterActor3D actor && actor != null && actor.Definition != null
                && (actor.Definition.feature & CharacterFeature.Player) != 0)
            {
                AttackPresentationCue ready = actor.Definition.justGuardReady.Resolve(default);
                AttackPresentation3D.Play(actor.gameObject.scene, actor.Body.bounds.center, Quaternion.identity, ready);
            }
        }

        private bool StartBuiltin(int owner, Builtin kind, Vector2 direction, float speedMultiplier = 1f,
            bool forced = false, float duration = 0f, ActorRef targetRef = default, long replaceGroupId = 0)
            => StartBuiltin(owner, kind, direction, out _, speedMultiplier, forced, duration, targetRef, replaceGroupId);

        private bool StartBuiltin(int owner, Builtin kind, Vector2 direction, out long instanceId, float speedMultiplier = 1f,
            bool forced = false, float duration = 0f, ActorRef targetRef = default, long replaceGroupId = 0,
            long sourceInstanceId = 0)
        {
            instanceId = 0;
            if (!GameManager.IsCharacterValid(owner) || !Finite(direction) || !Finite(speedMultiplier)
                || speedMultiplier < 0f || !Finite(duration) || duration < 0f) { return false; }
            int definitionId = Definition(owner, kind);
            if (kind != Builtin.Effects)
            {
                ActionDefinitionData current = BaseDefinition(owner, kind);
                current.id = definitionId;
                if (duration > 0f) { current.endMode = ActionEndMode.Timed; current.duration = duration; }
                Execution.UpdateDefinition(definitionId, current);
            }
            ActorRef ownerRef = default;
            GameManager.Actors?.TryGet(owner, out ownerRef);
            bool accepted = Execution.TryStart(new ActionRequest
            {
                ownerHash = owner, ownerRef = ownerRef, targetHash = targetRef.Hash, targetRef = targetRef,
                definitionId = definitionId, direction = direction,
                speedMultiplier = speedMultiplier, forced = forced, replaceGroupId = replaceGroupId,
                sourceInstanceId = sourceInstanceId,
            }, out instanceId);
            if (accepted && Execution.TryGetInstance(instanceId, out _)) { _held[(owner, kind)] = instanceId; }
            return accepted;
        }

        private bool IsHeld(int owner, Builtin kind) => _held.TryGetValue((owner, kind), out long id)
            && Execution.TryGetInstance(id, out _);

        private void ReleaseHeld(int owner, Builtin kind)
        {
            if (_held.TryGetValue((owner, kind), out long id)) { Execution.Release(id); Execution.Complete(id); _held.Remove((owner, kind)); }
        }

        private int Definition(int owner, Builtin kind)
        {
            if (_definitions.TryGetValue((owner, kind), out int existing)) { return existing; }
            int id = Execution.RegisterDefinition(BaseDefinition(owner, kind));
            _definitions.Add((owner, kind), id);
            return id;
        }

        private ActionDefinitionData BaseDefinition(int owner, Builtin kind)
        {
            ref readonly MoveParams move = ref _data.GetMoveParams(owner);
            ActionDefinitionData value = new ActionDefinitionData
            {
                cancelAfter = 0f, cancelPoint = -1f, endMode = ActionEndMode.Held,
                durationMode = ActionDurationMode.Fixed, priority = 1,
                actState = ActState.Neutral,
            };
            if (kind == Builtin.Jump) { value.staminaCost = move.jumpStaminaCost; value.endMode = ActionEndMode.Manual; value.actState = ActState.Jumping; return value; }
            if (kind == Builtin.Guard) { value.gameplay = ActionGameplayFlags.Guard; value.resources = ActionResources.Hands; value.priority = 5; value.actState = ActState.Guarding; return value; }
            if (kind == Builtin.Effects) { value.endMode = ActionEndMode.Manual; return value; }
            value.endMode = ActionEndMode.Timed;
            value.resources = ActionResources.All;
            value.priority = kind == Builtin.Dodge ? 20 : 100;
            value.cancelAfter = -1f;
            if (kind == Builtin.Dodge)
            {
                value.duration = move.dodgeDuration > 0f ? move.dodgeDuration : 0.3f;
                value.moveDuration = value.duration;
                value.moveSpeed = (move.dashSpeed > 0f ? move.dashSpeed
                    : move.moveSpeed * (move.dodgeSpeedMultiplier > 0f ? move.dodgeSpeedMultiplier : 2f))
                    * _data.GetStatusEffects(owner).MoveSpeedMultiplier
                    * WeightBasedDodgeSpeedMultiplier(owner);
                value.resources &= ~ActionResources.VerticalMovement;
                value.gameplay = ActionGameplayFlags.Move;
                value.staminaCost = move.dodgeStaminaCost;
                value.effects = new[] { new ActionEffect { type = ActionEffectType.Invincible, duration = value.duration } };
                return value;
            }
            value.duration = kind == Builtin.GuardBreak ? HitReactionLogic.k_GuardBreakStunDuration : HitReactionLogic.k_FlinchDuration;
            value.actState = kind == Builtin.GuardBreak ? ActState.GuardBroken : ActState.Flinch;
            if (kind == Builtin.Knockback) { value.endMode = ActionEndMode.Manual; value.actState = ActState.Knockbacked; value.gameplay = ActionGameplayFlags.PreserveVelocity; }
            if (kind == Builtin.WakeUp)
            {
                value.duration = WakeUpLogic.k_DefaultWakeUpDuration; value.actState = ActState.WakeUp;
                value.effects = new[] { new ActionEffect { type = ActionEffectType.Invincible, duration = value.duration } };
            }
            return value;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector2 value) => Finite(value.x) && Finite(value.y);

        private void RemoveOwner(int owner)
        {
            _owners.Remove(owner);
            foreach (Builtin kind in Enum.GetValues(typeof(Builtin)))
            {
                _held.Remove((owner, kind));
                if (_definitions.TryGetValue((owner, kind), out int id)) { Execution.UnregisterDefinition(id); }
                _definitions.Remove((owner, kind));
            }
        }

        public void Dispose()
        {
            _registered.Dispose(); _removed.Dispose(); _damage.Dispose(); _requested.Dispose(); _death.Dispose(); _deathPose.Dispose();
            _castPoses.Clear();
            Execution.Changed -= HandleExecution;
            _factionChange.Dispose();
            foreach (int owner in _owners)
            {
                if (_data.GetManaged(owner) is CharacterActor3D actor && actor != null) { actor.ReleaseAnimation(); }
            }
            foreach (CombatExecution combat in _combat.Values)
            {
                combat.groundImpactWarning.Hide();
            }
            _attackWarnings.Dispose();
            _repeatingSpatialActions.Clear();
            ClearAddressableConsumableEffects();
            _consumableUses.Clear();
            _combat.Clear(); _held.Clear(); _definitions.Clear(); _owners.Clear();
        }
    }
}
