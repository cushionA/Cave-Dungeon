using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class GameActionRuntime
    {
        // 視認済みのスナップショットに予備動作を足す。攻撃は Hands を占有するため同じ個体に同時に1件。
        internal void CaptureObservedAttackWindups3D(AIObservationContext observation, ActorRef observer)
        {
            if (!observation.TryGetActor(observer.Hash, out AIActorObservation self) || self.actor != observer) { return; }

            foreach (KeyValuePair<long, CombatExecution> pair in _combat)
            {
                if (!TryGetNativeAttackWindup3D(pair, out ActionExecution execution)
                    || !observation.TryGetActor(execution.ownerRef.Hash, out AIActorObservation source)
                    || source.actor != execution.ownerRef
                    || AttackTargetRules.GetRelation(self.flags.Belong, source.flags.Belong, source.actor == observer)
                        != AttackTargetRelation.Hostile) { continue; }

                observation.SetObservedAttackWindup3D(observer, new AIObservedAttackWindup3D(source.actor,
                    execution.instanceId, execution.definitionId, execution.phaseElapsed));
            }
        }

        internal void CaptureTargetedMeleeWindups3D(EncounterObservation3D observation,
            List<(ActorRef target, AIObservedAttackWindup3D windup)> windups)
        {
            foreach (KeyValuePair<long, CombatExecution> pair in _combat)
            {
                if (pair.Value.attack3D.shape != AttackShape3D.Melee
                    || (pair.Value.attack.feature & AttackFeature.Unguardable) != 0
                    || !TryGetNativeAttackWindup3D(pair, out ActionExecution action)
                    || !action.targetRef.IsValid || !observation.KnowsTarget(action.targetRef, action.ownerRef))
                {
                    continue;
                }

                windups.Add((action.targetRef, new AIObservedAttackWindup3D(action.ownerRef,
                    action.instanceId, action.definitionId, action.phaseElapsed)));
            }
        }

        private bool TryGetNativeAttackWindup3D(KeyValuePair<long, CombatExecution> pair, out ActionExecution execution)
            => Execution.TryGetInstance(pair.Key, out execution) && execution.phase == AnimationPhase.Anticipation
                && pair.Value.attack3D.shape != AttackShape3D.None;

        private Collider[] _spatialOverlaps = new Collider[16];
        private readonly MultiLockTargeting3D _spatialTargeting = new MultiLockTargeting3D();

        /// <summary>3Dの個体と攻撃形状を共通の行動実行へ渡す。</summary>
        public bool Execute3D(CharacterActor3D owner, AttackInfo definition, out long instanceId)
            => Execute3D(owner, definition, default, default, out instanceId);

        /// <summary>AIや単体指定から、主標的付きの3D攻撃を受け付ける。</summary>
        public bool Execute3D(CharacterActor3D owner, AttackInfo definition, ActorRef primaryTarget, out long instanceId)
            => Execute3D(owner, definition, primaryTarget, default, out instanceId);

        internal bool Execute3DWithoutDetonation(CharacterActor3D owner, AttackInfo definition, ActorRef primaryTarget,
            out long instanceId)
            => Execute3D(owner, definition, primaryTarget, default, out instanceId, allowDetonation: false);

        /// <summary>長押し中に選んだ世代付きの順序を、この攻撃の要求へコピーする。</summary>
        public bool Execute3D(CharacterActor3D owner, AttackInfo definition, IReadOnlyList<ActorRef> targets, out long instanceId)
            => ExecuteMarked3D(owner, definition, targets, out instanceId, null);

        private bool ExecuteMarked3D(CharacterActor3D owner, AttackInfo definition, IReadOnlyList<ActorRef> targets,
            out long instanceId, AttackEquipmentSource? techniqueHand)
        {
            instanceId = 0;
            if (targets == null) { return false; }
            ActionTargetSelection selected = default;
            for (int i = 0; i < targets.Count && selected.Count < ActionTargetSelection.MaxTargets; i++)
            {
                selected.TryAdd(targets[i]);
            }
            return selected.Count > 0 && Execute3D(owner, definition, default, selected, out instanceId, techniqueHand: techniqueHand);
        }

        private (ActorRef actor, int definition, Vector3? point)? _startingAim;

        internal bool ExecuteAimed3D(CharacterActor3D owner, AttackInfo attack, Vector3? point,
            IReadOnlyList<ActorRef> marks, out long instance, AttackEquipmentSource? techniqueHand)
        {
            instance = 0;
            if (_startingAim.HasValue) { return false; }
            _startingAim = (owner.Actor, _catalog.Register(attack, owner.Actor), point);
            try
            {
                return point.HasValue ? Execute3D(owner, attack, default, default, out instance, techniqueHand: techniqueHand)
                    : ExecuteMarked3D(owner, attack, marks, out instance, techniqueHand);
            }
            finally { _startingAim = null; }
        }

        internal void AimCharge(long instance, Vector3 point)
        {
            if (!_combat.TryGetValue(instance, out CombatExecution combat)) { return; }
            combat.aimPoint = point;
            if (combat.magic.groundImpactRange > 0f)
            {
                ClearGroundWarning(combat);
                combat.groundAttack3D = default;
                if (Execution.TryGetInstance(instance, out ActionExecution execution)
                    && MultiLockTargeting3D.TryGetActor(execution.ownerRef, out CharacterActor3D owner))
                {
                    CaptureGroundProjectile3D(owner, default, combat);
                }
            }
        }

        internal bool ExecutePlayerAttack3D(CharacterActor3D owner, AttackInfo definition, bool canHoldCharge,
            out long instanceId, ActionVariant airborne = ActionVariant.Default,
            bool isLightOpener = false, AttackEquipmentSource? techniqueHand = null)
        {
            if (!Execute3D(owner, definition, default, default, out instanceId, holdForCharge: canHoldCharge,
                airborne: airborne, techniqueHand: techniqueHand)) { return false; }
            if (isLightOpener && _combat.TryGetValue(instanceId, out CombatExecution combat)
                && combat.attack3D.shape == AttackShape3D.Melee
                && TryGetAttackSettings(instanceId, out AttackExecutionSettings settings))
            {
                float extra = owner.Motor.LightOpenerExtraTime(owner.Actor, settings);
                combat.forwardStepEnd += extra;
                if (extra > 0f && owner.Motor.HasRunUp(owner.Actor))
                {
                    combat.runningSpeed = Vector3.Dot(owner.Motor.Velocity, owner.Motor.Facing);
                }
            }
            return true;
        }

        private bool Execute3D(CharacterActor3D owner, AttackInfo definition, ActorRef primaryTarget,
            ActionTargetSelection selected, out long instanceId, bool allowDetonation = true, bool holdForCharge = false,
            ActionVariant airborne = ActionVariant.Default,
            AttackEquipmentSource? techniqueHand = null)
        {
            instanceId = 0;
            if (owner == null || definition == null || !owner.IsAlive)
            {
                return false;
            }

            ActorRef actor = owner.Actor;
            int definitionId = _catalog.Register(definition, actor);
            if (!_catalog.TryGet(definitionId, out ActionCatalog.Entry entry)
                || entry.attack3D.shape == AttackShape3D.None
                || (entry.attack3D.shape == AttackShape3D.Projectile
                    && (GameManager.Projectiles3D == null || GameManager.Projectiles3D.IsLaunchingVolley(actor)))
                || (selected.Count > 0 && (entry.multiLockRange <= 0f || !MultiLockTargeting3D.SupportsLock(entry.attack3D.shape)))
                || (entry.attack3D.shape == AttackShape3D.GroundArea && !owner.Motor.IsGrounded))
            {
                return false;
            }

            if (!allowDetonation && entry.attack3D.shape == AttackShape3D.Projectile)
            {
                return ExecuteRestrictedShot3D(actor, definitionId, primaryTarget, selected, null, out instanceId);
            }

            Vector2 forward = default;
            if (airborne != ActionVariant.Default && entry.attack3D.shape == AttackShape3D.Melee && !owner.Motor.IsGrounded)
            {
                definitionId = _catalog.Register(definition, airborne, actor);
                holdForCharge = false;
            }
            else if (entry.attack3D.shape == AttackShape3D.Melee
                && entry.definition.moveSpeed > 0f && !entry.definition.movementUsesInput
                && (entry.definition.resources & ActionResources.HorizontalMovement) != 0)
            {
                Vector3 facing = owner.Motor.Facing;
                forward = new Vector2(facing.x, facing.z).normalized;
            }
            return ExecuteSpatialRequest(actor, definitionId, primaryTarget, selected, out instanceId, forward,
                holdForCharge && entry.multiLockRange <= 0f, techniqueHand);
        }

        private bool ExecuteSpatialRequest(ActorRef actor, int definitionId, ActorRef primaryTarget,
            ActionTargetSelection selected, out long instanceId, Vector2 forward = default, bool holdForCharge = false,
            AttackEquipmentSource? techniqueHand = null)
            => Execution.TryStart(new ActionRequest
            {
                ownerHash = actor.Hash,
                ownerRef = actor,
                targetHash = primaryTarget.Hash,
                targetRef = primaryTarget,
                selectedTargets = selected,
                definitionId = definitionId,
                direction = forward,
                speedMultiplier = 1f,
                chargeMultiplier = 1f,
                holdForCharge = holdForCharge,
                techniqueHand = techniqueHand,
            }, out instanceId, out _);

        internal bool TryTurnMeleeWindup3D(ActorRef owner, long instanceId, Vector3 heading, bool requireStep)
            => _combat.TryGetValue(instanceId, out CombatExecution combat)
                && combat.attack3D.shape == AttackShape3D.Melee
                && Execution.TryGetInstance(instanceId, out ActionExecution action) && action.ownerRef == owner
                && (!requireStep || (action.definition.moveSpeed > 0f && !action.definition.movementUsesInput))
                && _catalog.TryGet(action.definitionId, out ActionCatalog.Entry entry) && entry.variant == ActionVariant.Default
                && !_data.GetStatusEffects(owner.Hash).BlocksMovement
                && Execution.TryTurnAttackWindup(instanceId, new Vector2(heading.x, heading.z));

        internal bool TryGetForwardAttackMotion3D(ActorRef owner, float deltaTime, out Vector3 velocity)
        {
            velocity = Vector3.zero;
            if (!owner.IsValid || deltaTime <= 0f || !float.IsFinite(deltaTime)
                || !Execution.TryGetMovementAction(owner.Hash, true, out ActionExecution current)
                || current.ownerRef != owner || current.direction == Vector2.zero || current.phase == AnimationPhase.Charging
                || current.definition.moveSpeed <= 0f || current.definition.movementUsesInput
                || !_catalog.TryGet(current.definitionId, out ActionCatalog.Entry entry)
                || entry.variant != ActionVariant.Default || entry.attack3D.shape != AttackShape3D.Melee
                || !_combat.TryGetValue(current.instanceId, out CombatExecution combat)
                || _data.GetStatusEffects(owner.Hash).BlocksMovement)
            {
                return false;
            }

            ref readonly ActionDefinitionSnapshot definition = ref current.definition;
            float stepEnd = current.elapsed + deltaTime;
            if (current.holdForCharge && !current.released && current.phase == AnimationPhase.Anticipation)
            {
                stepEnd = Mathf.Min(stepEnd, definition.anticipationDuration);
            }
            if (definition.endMode == ActionEndMode.Timed)
            {
                float actionEnd = definition.durationMode == ActionDurationMode.Fixed ? definition.duration
                    : definition.anticipationDuration + definition.activeDuration + definition.recoveryDuration;
                stepEnd = Mathf.Min(stepEnd, actionEnd);
            }
            if (definition.moveDuration > 0f)
            {
                stepEnd = Mathf.Min(stepEnd, combat.forwardStepEnd);
            }

            // 共通行動の経過時間が進む前に、移動区間とこの固定ステップが重なる秒数だけを適用する。
            float movingSeconds = stepEnd - Mathf.Max(current.elapsed, definition.moveStartTime);
            if (movingSeconds <= 0f) { return false; }

            float speed = combat.runningSpeed > 0f ? combat.runningSpeed : definition.moveSpeed * current.speedMultiplier;
            if (entry.attackSettings.Retreat) { speed = -speed; }
            speed *= Mathf.Clamp01(movingSeconds / deltaTime);
            velocity = new Vector3(current.direction.x, 0f, current.direction.y) * speed;
            return true;
        }

        private void HandleSpatialExecution(in ActionExecutionEvent notification, CharacterActor3D owner)
        {
            ref readonly ActionExecution current = ref notification.execution;
            if (notification.kind == ActionSignalKind.Completed || notification.kind == ActionSignalKind.Interrupted)
            {
                if (notification.kind == ActionSignalKind.Interrupted
                    && _combat.TryGetValue(current.instanceId, out CombatExecution interrupted)
                    && interrupted.multiLockRange > 0f && interrupted.attack3D.shape == AttackShape3D.Projectile)
                {
                    ProjectileManager3D projectiles = GameManager.Projectiles3D;
                    if (projectiles != null) { projectiles.SuppressExecutionLockWarnings(current.ownerRef, current.instanceId); }
                }
                RemoveCombat(current.instanceId);
                return;
            }
            if (!owner.IsAlive || owner.Actor != current.ownerRef)
            {
                return;
            }
            _consumableUses.TryGetValue(current.instanceId, out ConsumableUse consumable);

            if (notification.kind == ActionSignalKind.Started
                && _catalog.TryGet(current.definitionId, out ActionCatalog.Entry entry)
                && entry.attack3D.shape != AttackShape3D.None)
            {
                AttackMotionData attack = entry.CreateAttack();
                attack.actionInstanceId = current.instanceId;
                if (consumable != null) { attack.motionValue = 1f; }
                // 回復・支援には技で指定した効果だけを乗せ、武器の攻撃時の毒などは持ち込まない。
                attack.equipmentStatusEffects = consumable != null || entry.MagicType != MagicType.Attack ? null
                    : GameManager.Equipment.GetOnHitEffects(owner.ObjectHash, current.techniqueHand ?? entry.equipmentSource);
                if (consumable != null) { attack.hitPresentation3D = default; }
                StartingExplosiveShot? explosiveShot = TakeStartingExplosiveShot(current);
                CombatExecution capture = new CombatExecution
                {
                    attack = attack,
                    forwardStepEnd = current.definition.moveStartTime + current.definition.moveDuration,
                    authoredBaseDamage = entry.authoredBaseDamage,
                    authoredEquipmentDamageSource = entry.authoredEquipmentDamageSource,
                    authoredAttributeScaling = entry.authoredAttributeScaling,
                    attack3D = entry.attack3D,
                    multiLockRange = MultiLockTargeting3D.SupportsLock(entry.attack3D.shape) ? entry.multiLockRange : 0f,
                    multiLockTargets = current.selectedTargets,
                    explosiveAim3D = explosiveShot?.selection,
                    explosiveContact3D = explosiveShot.HasValue
                        ? new ProjectileManager3D.ExplosiveContact(explosiveShot.Value.selection?.HitCollider,
                            explosiveShot.Value.selection?.Prop, explosiveShot.Value.selection?.PropGeneration ?? 0,
                            explosiveShot.Value.selection?.ConfirmAssignedDetonation) : default,
                };
                if (_startingAim is { } aim && aim.actor == current.ownerRef && aim.definition == current.definitionId)
                {
                    capture.aimPoint = aim.point;
                    capture.ringSelection = !aim.point.HasValue;
                    _startingAim = null;
                }
                if (capture.multiLockRange > 0f && capture.multiLockTargets.Count == 0)
                {
                    capture.avoidOverlappingShots = capture.attack3D.shape == AttackShape3D.Projectile
                        && owner.TryGetComponent(out EncounterCombatant3D member) && member.isActiveAndEnabled
                        && member.AvoidOverlappingShots;
                    capture.multiLockTargets = _spatialTargeting.SelectForAI(owner, current.targetRef,
                        capture.attack3D, capture.multiLockRange);
                }
                if (capture.attack3D.shape == AttackShape3D.Projectile)
                {
                    capture.magic = entry.CreateMagic();
                    if (capture.magic.groundImpactRange > 0f)
                    {
                        CaptureGroundProjectile3D(owner, current.targetRef, capture);
                    }
                }
                else if (capture.attack3D.shape == AttackShape3D.GroundArea
                    && GroundAttack3D.TryCreate(owner, capture.attack3D.radius, out GroundAttack3D area))
                {
                    CaptureGroundAttack3D(owner, capture, area);
                }
                _combat.Add(current.instanceId, capture);
                if (current.sourceInstanceId != 0 && owner.PlayerControls != null)
                {
                    capture.counterTarget = owner.PlayerControls.OnCounterStarted(this, current);
                }
                if (entry.variant != ActionVariant.Default && entry.attack3D.shape == AttackShape3D.Melee)
                {
                    owner.Motor.BeginAerialAttack(this, current, entry.variant, entry.attackSettings);
                }
                if (entry.attack3D.shape == AttackShape3D.Melee && current.phase == AnimationPhase.Anticipation
                    && (attack.feature & AttackFeature.JustGuardImmune) != 0
                    && WarnsPlayer3D(owner, attack.targetPolicy.Resolve()))
                {
                    _attackWarnings.PlayDangerousMelee(entry.attackSettings.GuardWarningSound);
                }
            }

            if (current.phase == AnimationPhase.Charging && !current.released && consumable == null
                && (notification.kind == ActionSignalKind.PhaseChanged || notification.kind == ActionSignalKind.ChargeReady)
                && _combat.ContainsKey(current.instanceId) && Execution.CanApplyExecutionEffects(current.instanceId)
                && _catalog.TryGet(current.definitionId, out ActionCatalog.Entry charging))
            {
                AudioClip sound = notification.kind == ActionSignalKind.ChargeReady
                    ? charging.attackSettings.ChargeReadySound : charging.attackSettings.ChargeStartSound;
                if (sound != null)
                {
                    AttackPresentation3D.Play(owner.gameObject.scene, owner.Body.bounds.center, owner.transform.rotation,
                        new AttackPresentationCue(null, sound));
                }
            }

            if (notification.kind != ActionSignalKind.PhaseChanged) { return; }
            _combat.TryGetValue(current.instanceId, out CombatExecution combat);
            if (current.phase != AnimationPhase.Active)
            {
                PresentLegacyConsumablePhase(consumable, current);
                if (current.phase == AnimationPhase.Recovery && combat?.repeat3D != null)
                {
                    EndSpatialRepeat(current.instanceId, combat);
                }
                return;
            }

            // 落下中に発生フレームを過ぎても、命中判定は支持床への接地まで待つ。
            if (_catalog.TryGet(current.definitionId, out ActionCatalog.Entry active)
                && active.variant == ActionVariant.Diving) { return; }
            ActivateSpatialAttack3D(owner, current, combat, consumable);
        }

        internal void LandDivingAttack3D(CharacterActor3D owner, in ActionExecution dive)
        {
            if (owner == null || !owner.IsAlive || owner.Actor != dive.ownerRef || !owner.Motor.IsGrounded
                || !Execution.TryGetInstance(dive.instanceId, out ActionExecution current)
                || current.phase != AnimationPhase.Active || current.ownerRef != dive.ownerRef
                || !_catalog.TryGet(current.definitionId, out ActionCatalog.Entry entry)
                || entry.variant != ActionVariant.Diving || !_combat.TryGetValue(current.instanceId, out CombatExecution combat))
            {
                return;
            }
            ActivateSpatialAttack3D(owner, current, combat, null);
            // 命中通知で中断された技を復活させない。後続の受理失敗時も手動終了の占有を残さない。
            if (!Execution.TryGetInstance(current.instanceId, out _)) { return; }
            if (!NotifyGrounded(current.ownerHash, current.groupId, out _))
            {
                Execution.Cancel(current.instanceId, force: true);
                return;
            }
            if (entry.attackSettings.LandingSound != null && owner != null)
            {
                AttackPresentation3D.Play(owner.gameObject.scene, owner.Body.bounds.center, owner.transform.rotation,
                    new AttackPresentationCue(null, entry.attackSettings.LandingSound));
            }
        }

        private void ActivateSpatialAttack3D(CharacterActor3D owner, in ActionExecution current, CombatExecution combat,
            ConsumableUse consumable)
        {
            AttackContext context;
            if (consumable != null)
            {
                if (!TryCommitConsumable(consumable, owner, current, combat, out context))
                {
                    if (combat != null) { ClearGroundWarning(combat); }
                    return;
                }
                PresentLegacyConsumablePhase(consumable, current);
                if (combat == null)
                {
                    ShowConsumableEffect(consumable, owner, null);
                    return;
                }
            }
            else
            {
                if (combat == null) { return; }
                combat.attack.motionValue *= current.chargeMultiplier;
                if ((current.definition.gameplay & ActionGameplayFlags.Cast) != 0 && combat.magic.magicType == MagicType.Attack)
                {
                    // 発射後の成長で飛行中の弾の威力は変えない。
                    combat.attack.motionValue *= _data.GetGrowth(owner.ObjectHash).MagicMultiplier;
                }
                if (!CombatDataHelper.TryCaptureAttack(owner.ObjectHash, combat.attack, combat.authoredBaseDamage, _data,
                    GameManager.Actors, out context, GameManager.Equipment, combat.authoredEquipmentDamageSource,
                    combat.authoredAttributeScaling, current.techniqueHand)
                    || context.Owner != current.ownerRef)
                {
                    ClearGroundWarning(combat);
                    return;
                }
            }

            _catalog.TryGet(current.definitionId, out ActionCatalog.Entry activeEntry);
            if (consumable == null && activeEntry != null)
            {
                if (activeEntry.counterStrikeId != 0) { return; }
                if (activeEntry.attackSettings.HeldSweep)
                {
                    // 通常の正面や毎 tick の再判定は使わず、移動した区間を SweepTravel で検査する。
                    combat.repeat3D = new SpatialRepeat(context, owner.gameObject.scene.GetPhysicsScene(),
                        default, int.MaxValue, false, current.phaseElapsed);
                    return;
                }
            }
            AttackPresentationCue activation = default;
            Scene activationScene = default;
            Vector3 activationPosition = default;
            Quaternion activationRotation = default;
            if (consumable == null && activeEntry != null
                && activeEntry.attackSettings.ActivationPresentation.IsConfigured
                && Execution.CanApplyExecutionEffects(current.instanceId))
            {
                activation = activeEntry.attackSettings.ActivationPresentation;
                activationScene = owner.gameObject.scene;
                activationPosition = owner.Body.bounds.center;
                activationRotation = owner.transform.rotation;
            }

            if (consumable != null && combat.attack3D.shape == AttackShape3D.Projectile)
            {
                ThrowConsumable(owner, combat, context, consumable);
                return;
            }
            if (combat.magic.groundImpactRange > 0f)
            {
                ReleaseGroundProjectile3D(owner, current.targetRef, combat, context);
            }
            else if (combat.attack3D.shape == AttackShape3D.Projectile)
            {
                ClearGroundWarning(combat);
                if (combat.explosiveAim3D is EncounterExplosiveAim3D.Selection explosiveAim)
                {
                    ReleaseExplosiveShot3D(owner, current, combat, context, explosiveAim);
                }
                else
                {
                    ReleaseProjectiles3D(owner, current, combat, context, EntrySpread(current.definitionId));
                }
            }
            else
            {
                if (consumable == null && _catalog.TryGet(current.definitionId, out ActionCatalog.Entry melee)
                    && melee.companionProjectile != null)
                {
                    LaunchCompanionProjectile(owner, current, melee);
                    if (owner == null || owner.Actor != current.ownerRef || !_combat.ContainsKey(current.instanceId)) { return; }
                }
                BeginSpatialRepeat(owner, current, combat, context);
                if (combat.repeat3D == null) { ClearGroundWarning(combat); }
                if (combat.attack3D.shape == AttackShape3D.GroundArea)
                {
                    ResolveGroundAttack3D(owner, combat, context, current.phaseElapsed);
                }
                else
                {
                    ResolveMelee3D(owner, combat, context, current.phaseElapsed);
                }
            }

            if (consumable != null) { ShowConsumableEffect(consumable, owner, combat); }
            else if (activation.IsConfigured)
            {
                AttackPresentation3D.Play(activationScene, activationPosition, activationRotation, activation);
            }
        }

        private void CaptureGroundAttack3D(CharacterActor3D owner, CombatExecution combat, in GroundAttack3D area)
        {
            combat.groundAttack3D = area;
            if (WarnsPlayer3D(owner, combat.attack.targetPolicy.Resolve()))
            {
                combat.groundImpactWarning = _attackWarnings.ShowGroundImpact(area);
            }
        }

        private bool WarnsPlayer3D(CharacterActor3D owner, AttackTargetRelation targets)
        {
            if ((targets & AttackTargetRelation.Hostile) == 0) { return false; }

            PhysicsScene world = owner.gameObject.scene.GetPhysicsScene();
            CharacterBelong belong = _data.GetFlags(owner.ObjectHash).Belong;
            foreach (int hash in _owners)
            {
                if (hash == owner.ObjectHash || !_data.TryGetValue(hash, out _)) { continue; }

                ref readonly CharacterFlags flags = ref _data.GetFlags(hash);
                if ((flags.Feature & CharacterFeature.Player) == 0 || flags.IsVanished
                    || AttackTargetRules.GetRelation(belong, flags.Belong, false) != AttackTargetRelation.Hostile)
                {
                    continue;
                }

                if (_data.GetManaged(hash) is CharacterActor3D player && player != null && player.IsAlive
                    && player.gameObject.scene.GetPhysicsScene() == world)
                {
                    return true;
                }
            }

            return false;
        }

        private static void ClearGroundWarning(CombatExecution combat)
        {
            combat.groundImpactWarning.Hide();
            combat.groundImpactWarning = default;
        }

        private void CaptureFallenMark3D(CharacterActor3D actor)
        {
            if (actor.Body == null) { return; }
            PhysicsScene world = actor.gameObject.scene.GetPhysicsScene();
            Vector3 center = actor.Body.transform.TransformPoint(actor.Body.center);
            ProjectileManager3D manager = GameManager.Projectiles3D;
            if (manager != null) { manager.CaptureWaitingMark(actor.Actor, world, center); }

            // 受付済みの手動印のみ。単なる視界外・登録解除やAIの自動選定には適用しない。
            foreach (KeyValuePair<long, CombatExecution> pair in _combat)
            {
                CombatExecution combat = pair.Value;
                if (combat.ringSelection || combat.attack3D.shape != AttackShape3D.Projectile || combat.magic.magicType != MagicType.Attack
                    || !combat.multiLockTargets.Contains(actor.Actor)
                    || !TryGetNativeAttackWindup3D(pair, out ActionExecution action)
                    || !action.selectedTargets.Contains(actor.Actor)
                    || (action.definition.gameplay & ActionGameplayFlags.Cast) == 0) { continue; }

                combat.fallenMarks ??= new Dictionary<ActorRef, (PhysicsScene, Vector3)>();
                combat.fallenMarks.TryAdd(actor.Actor, (world, center));
            }
        }

        // 弾も同じ一振りに属する。独立した行動を開始すると手の占有とスタミナ消費が重複する。
        private void LaunchCompanionProjectile(CharacterActor3D owner, in ActionExecution current, ActionCatalog.Entry melee)
        {
            ActionCatalog.Entry shot = melee.companionProjectile;
            if (GameManager.Projectiles3D == null
                || (melee.projectileChargeThreshold > 0f && !current.fullyCharged)
                || _data.GetResources(owner.ObjectHash).currentMp < melee.projectileExtraMp) { return; }
            AttackMotionData attack = shot.CreateAttack();
            attack.actionInstanceId = current.instanceId;
            attack.equipmentStatusEffects = GameManager.Equipment.GetOnHitEffects(owner.ObjectHash, shot.equipmentSource);
            if (!CombatDataHelper.TryCaptureAttack(owner.ObjectHash, attack, shot.authoredBaseDamage, _data,
                GameManager.Actors, out AttackContext context, GameManager.Equipment, shot.authoredEquipmentDamageSource,
                shot.authoredAttributeScaling, null) || context.Owner != current.ownerRef) { return; }

            _data.GetResources(owner.ObjectHash).currentMp -= melee.projectileExtraMp;
            CombatExecution missile = new CombatExecution { attack = attack, magic = shot.CreateMagic(), attack3D = shot.attack3D };
            ReleaseProjectiles3D(owner, current, missile, context, shot.spreadAngle);
        }

        private void ReleaseProjectiles3D(CharacterActor3D owner, in ActionExecution current, CombatExecution combat,
            in AttackContext context, float spreadAngle)
        {
            ProjectileManager3D manager = GameManager.Projectiles3D;
            if (manager == null) { return; }
            Scene scene = owner.gameObject.scene;
            Vector3 origin = MultiLockTargeting3D.Origin(owner, combat.attack3D);
            Vector3 forward = owner.Motor.Facing;
            if (combat.multiLockRange <= 0f)
            {
                ActorRef primary = current.targetRef;
                Vector3 direction = forward;
                if (combat.aimPoint is Vector3 point)
                {
                    direction = (point - origin).normalized;
                    combat.magic.bulletProfile.homingSearchRadius3D = 0f;
                    if (combat.magic.bulletProfile.explodeRadius > 0f && combat.magic.bulletCount == 1
                        && combat.magic.additionalShots is not { Length: > 0 } && combat.magic.bulletProfile.hitLimit == 1
                        && combat.magic.childBullet.trigger == ChildBulletTrigger.None)
                    {
                        float speed = combat.magic.bulletProfile.speed;
                        combat.magic.bulletProfile.lifeTime = Mathf.Min(combat.magic.bulletProfile.lifeTime,
                            Vector3.Distance(origin, point) / speed);
                        manager.LaunchImpact(owner, origin, direction * speed, false, combat.attack3D, combat.magic,
                            combat.attack, context);
                        return;
                    }
                }
                else if (combat.magic.magicType != MagicType.Attack
                    && (context.TargetRelations & AttackTargetRelation.Self) != 0
                    && (primary == context.Owner || (!primary.IsValid && context.TargetRelations == AttackTargetRelation.Self)))
                {
                    primary = context.Owner;
                    Vector3 offset = owner.Body.bounds.center - origin;
                    if (offset.sqrMagnitude > 0f) { direction = offset.normalized; }
                }
                else if (primary.IsValid)
                {
                    float range = combat.magic.bulletProfile.speed * combat.magic.bulletProfile.lifeTime;
                    if (!_spatialTargeting.TryGetCandidate(owner, primary, combat.attack3D, context.TargetRelations,
                        range, requireSight: false, out Vector3 position))
                    {
                        if (!MultiLockTargeting3D.TryGetActor(primary, out _))
                        {
                            manager.SpawnSpread(scene, origin, forward, spreadAngle, combat.attack3D, combat.magic,
                                combat.attack, context, primary, combat.explosiveContact3D, targetState: ProjectileManager3D.LaunchTargetState.Lost);
                        }
                        return;
                    }
                    Vector3 offset = position - origin;
                    if (offset.sqrMagnitude > 0f) { direction = offset.normalized; }
                }
                else if (context.TargetRelations == AttackTargetRelation.Hostile
                    && (_data.GetFlags(owner.ObjectHash).Feature & CharacterFeature.Player) != 0
                    && owner.TryGetComponent(out PlayerCharacterInput3D input))
                {
                    // 発射時に高低差を含めて狙う。直射弾の軌道・追尾・当たり判定は変更しない。
                    ActorRef focus = input.CameraLockTarget;
                    float range = combat.magic.bulletProfile.speed * combat.magic.bulletProfile.lifeTime;
                    if (input.IsVisibleCameraTarget(focus)
                        && _spatialTargeting.TryGetCandidate(owner, focus, combat.attack3D, context.TargetRelations,
                            range, requireSight: true, out Vector3 aim))
                    {
                        Vector3 offset = aim - origin;
                        if (offset.sqrMagnitude > 0f) { direction = offset.normalized; }
                    }
                }
                manager.SpawnSpread(scene, origin, direction, spreadAngle, combat.attack3D, combat.magic,
                    combat.attack, context, primary, combat.explosiveContact3D, fixedAim: combat.aimPoint.HasValue);
                return;
            }

            AttackTargetRelation relations = context.TargetRelations & AttackTargetRelation.Hostile;
            if (combat.multiLockTargets.Count == 0)
            {
                manager.SpawnSpread(scene, origin, forward, 0f, combat.attack3D, combat.magic, combat.attack,
                    context, default, combat.explosiveContact3D, multiLock: true, targetState: ProjectileManager3D.LaunchTargetState.Lost);
                return;
            }
            ActionTargetSelection firstContacts = default;
            bool manual = !combat.ringSelection && current.selectedTargets.Count > 0 && combat.magic.magicType == MagicType.Attack
                && (current.definition.gameplay & ActionGameplayFlags.Cast) != 0;
            for (int i = 0; i < combat.multiLockTargets.Count; i++)
            {
                if (owner == null || owner.Actor != context.Owner) { break; }
                ActorRef target = combat.multiLockTargets[i];
                if (combat.fallenMarks != null && combat.fallenMarks.TryGetValue(target, out (PhysicsScene world, Vector3 center) fallen))
                {
                    if (fallen.world == scene.GetPhysicsScene() && relations != AttackTargetRelation.None)
                    {
                        Vector3 aim = fallen.center - origin;
                        manager.SpawnSpread(scene, origin, aim.sqrMagnitude > 0f ? aim.normalized : forward, 0f,
                            combat.attack3D, combat.magic, combat.attack, context, target, combat.explosiveContact3D,
                            multiLock: true, targetState: ProjectileManager3D.LaunchTargetState.ManualMark,
                            fallenCenter: fallen.center);
                    }
                    continue;
                }
                if (!_spatialTargeting.TryGetCandidate(owner, target, combat.attack3D, relations,
                    combat.multiLockRange, requireSight: current.selectedTargets.Count > 0, out Vector3 position))
                {
                    continue;
                }
                if (combat.avoidOverlappingShots && combat.multiLockTargets.Count > 1)
                {
                    // 発射時の実弾と同じ太さ・遮蔽・陣営で先に当たる身体を調べる。照準先は変えない。
                    ActorRef first = manager.FirstActorOnShot(scene.GetPhysicsScene(), origin, position,
                        combat.attack3D, context, target, combat.multiLockRange);
                    if (first.IsValid && !firstContacts.TryAdd(first)) { continue; }
                }
                Vector3 offset = position - origin;
                manager.SpawnSpread(scene, origin, offset.sqrMagnitude > 0f ? offset.normalized : forward,
                    0f, combat.attack3D, combat.magic, combat.attack, context, target, combat.explosiveContact3D,
                    multiLock: true, targetState: manual ? ProjectileManager3D.LaunchTargetState.ManualMark
                        : ProjectileManager3D.LaunchTargetState.Normal,
                    requiredLockRange: combat.ringSelection ? combat.multiLockRange : 0f);
            }
        }

        private bool ResolveMelee3D(CharacterActor3D owner, CombatExecution combat, in AttackContext context, float phaseTime)
        {
            AttackProfile3D profile = combat.attack3D;
            Vector3 origin = owner.Body.bounds.center;
            Vector3 center = owner.transform.TransformPoint(profile.localCenter);
            Quaternion orientation = owner.transform.rotation;
            PhysicsScene world = owner.gameObject.scene.GetPhysicsScene();
            bool multiLock = combat.multiLockRange > 0f;
            bool canHitProps = !multiLock && !combat.counterTarget.IsValid;
            bool hitSurfaces = canHitProps && BreakableSurface3D.HasSurfaces;
            // 地形は遮蔽レイヤーに置いたまま、破壊可能なものだけを直接攻撃の候補に加える。
            int layers = profile.targetLayers.value | (hitSurfaces ? profile.obstructionLayers.value : 0);
            int count;
            while (true)
            {
                count = world.OverlapBox(center, profile.halfExtents, _spatialOverlaps, orientation,
                    layers, QueryTriggerInteraction.Ignore);
                if (count < _spatialOverlaps.Length) { break; }
                Array.Resize(ref _spatialOverlaps, _spatialOverlaps.Length * 2);
            }

            CharacterActor3D nearest = null;
            ExplosiveProp3D nearestProp = null;
            BreakableSurface3D nearestSurface = null;
            Collider nearestContact = null;
            float nearestDistance = float.PositiveInfinity;
            ActionTargetSelection hits = default;
            for (int i = 0; i < count; i++)
            {
                Collider hit = _spatialOverlaps[i];
                _spatialOverlaps[i] = null;
                if (hit == null) { continue; }
                bool targetLayer = (profile.targetLayers.value & (1 << hit.gameObject.layer)) != 0;
                ExplosiveProp3D prop = canHitProps && targetLayer ? ExplosiveProp3D.FindLiveContact(hit) : null;
                BreakableSurface3D surface = hitSurfaces && prop == null ? BreakableSurface3D.FindAttackTarget(hit, context) : null;
                if (prop != null || surface != null)
                {
                    Vector3 toProp = (surface != null ? hit.ClosestPoint(origin) : hit.bounds.center) - origin;
                    float propDistance = toProp.sqrMagnitude;
                    if (propDistance > nearestDistance || (propDistance == nearestDistance
                        && (nearest != null || (nearestContact != null
                            && ExplosiveProp3D.CompareContactOrder(hit, nearestContact) >= 0)))) { continue; }
                    // 経路をふさぐ別のコライダーがあれば、その奥の仕掛けには届かない。
                    if (propDistance > 0f && world.Raycast(origin, toProp.normalized, out RaycastHit obstruction,
                        Mathf.Sqrt(propDistance), profile.obstructionLayers, QueryTriggerInteraction.Ignore)
                        && obstruction.collider != hit) { continue; }

                    nearest = null;
                    nearestProp = prop;
                    nearestSurface = surface;
                    nearestContact = hit;
                    nearestDistance = propDistance;
                    continue;
                }

                if (!targetLayer || !GameManager.TryGetCharacterCollider(hit, out ActorRef targetRef) || !GameManager.Actors.IsCurrent(targetRef)
                    || _data.GetManaged(targetRef.Hash) is not CharacterActor3D target
                    || !CanHit3D(target, world, profile.targetLayers, context)
                    || (combat.counterTarget.IsValid && combat.counterTarget != targetRef)
                    || !CanRegisterSpatialHit(combat, targetRef, phaseTime)) { continue; }
                if (multiLock)
                {
                    if (combat.multiLockTargets.Contains(targetRef)
                        && _spatialTargeting.TryGetCandidate(owner, targetRef, profile, AttackTargetRelation.Hostile,
                            combat.multiLockRange, requireSight: true, out _))
                    {
                        hits.TryAdd(targetRef);
                    }
                    continue;
                }

                Vector3 offset = target.Body.bounds.center - origin;
                float distance = offset.sqrMagnitude;
                if (distance > nearestDistance || (distance == nearestDistance && nearest != null
                    && targetRef.Hash >= nearest.Actor.Hash)) { continue; }
                if (distance > 0f && world.Raycast(origin, offset.normalized, Mathf.Sqrt(distance),
                    profile.obstructionLayers, QueryTriggerInteraction.Ignore)) { continue; }

                nearest = target;
                nearestProp = null;
                nearestSurface = null;
                nearestContact = null;
                nearestDistance = distance;
            }
            if (nearest != null)
            {
                return ApplySpatialHit(owner, nearest, combat, context, origin, phaseTime);
            }
            if (nearestContact != null && Execution.CanApplyExecutionEffects(combat.attack.actionInstanceId)
                && Execution.TryGetInstance(combat.attack.actionInstanceId, out ActionExecution current)
                && current.ownerRef == context.Owner && current.phase == AnimationPhase.Active)
            {
                bool activated = nearestProp != null ? nearestProp.TryDetonate(context, world)
                    : nearestSurface != null && nearestSurface.BeginBreak();
                if (activated && combat.repeat3D != null && !combat.attack.repeatHits.IsEnabled)
                {
                    EndSpatialRepeat(current.instanceId, combat);
                }
                return activated;
            }
            if (!multiLock) { return false; }
            bool dispatchedEffects = false;
            for (int i = 0; i < combat.multiLockTargets.Count; i++)
            {
                if (combat.repeat3D != null && !CanContinueSpatialRepeat(owner, combat)) { break; }
                ActorRef mark = combat.multiLockTargets[i];
                if (hits.Contains(mark) && MultiLockTargeting3D.TryGetActor(mark, out CharacterActor3D target))
                {
                    dispatchedEffects |= ApplySpatialHit(owner, target, combat, context, origin, phaseTime);
                }
            }
            return dispatchedEffects;
        }

        private bool ResolveGroundAttack3D(CharacterActor3D owner, CombatExecution combat, in AttackContext context, float phaseTime)
        {
            PhysicsScene world = owner.gameObject.scene.GetPhysicsScene();
            List<int> hashes = combat.repeat3D?.hashes ?? new List<int>();
            hashes.Clear();
            _data.GetAllHashes(hashes);
            List<ActorRef> eligible = combat.repeat3D?.eligible ?? new List<ActorRef>();
            eligible.Clear();
            for (int i = 0; i < hashes.Count; i++)
            {
                if (_data.GetManaged(hashes[i]) is CharacterActor3D target
                    && CanHit3D(target, world, combat.attack3D.targetLayers, context)
                    && combat.groundAttack3D.Contains(target)
                    && CanRegisterSpatialHit(combat, target.Actor, phaseTime))
                {
                    eligible.Add(target.Actor);
                }
            }

            bool dispatchedEffects = false;
            foreach (ActorRef actor in eligible)
            {
                if (combat.repeat3D != null && !CanContinueSpatialRepeat(owner, combat)) { break; }
                if (GameManager.Actors.IsCurrent(actor) && _data.GetManaged(actor.Hash) is CharacterActor3D target
                    && CanHit3D(target, world, combat.attack3D.targetLayers, context)
                    && combat.groundAttack3D.Contains(target))
                {
                    dispatchedEffects |= ApplySpatialHit(owner, target, combat, context, combat.groundAttack3D.Center, phaseTime);
                }
            }
            return dispatchedEffects;
        }

        private bool CanHit3D(CharacterActor3D target, PhysicsScene world, LayerMask layers, in AttackContext context)
        {
            return target != null && target.IsAlive && target.Body.enabled
                && (layers.value & (1 << target.Body.gameObject.layer)) != 0
                && target.gameObject.scene.GetPhysicsScene() == world
                && CombatDataHelper.CanAffectTarget(context, target.Actor, _data, GameManager.Actors);
        }

        private static void ApplyHit3D(CharacterActor3D target, in AttackMotionData attack, in AttackContext context, Vector3 origin,
            bool melee = true)
        {
            DamageReceiver receiver = target.Damageable;
            if (receiver == null) { return; }
            DamageData damage = CombatDataHelper.BuildDamageData(context.Owner.Hash, target.Actor.Hash, attack, context.AttackStats);
            context.ApplyTo(ref damage, target.Actor);
            receiver.ReceiveDamage3D(damage, origin, attack.hitPresentation3D, melee);
        }
    }
}
