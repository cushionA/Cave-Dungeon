using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.Runtime
{
    /// <summary>編集用SOを検証し、実行と表示が共有する不変定義へ変換する。</summary>
    internal sealed class ActionCatalog
    {
        internal sealed class Entry
        {
            public readonly ActionDefinitionSnapshot definition;
            public readonly MotionPresentationData presentation;
            public readonly AttackExecutionSettings attackSettings;
            public readonly int counterStrikeId;
            public readonly bool isAttack;
            public readonly bool projectile;
            public readonly ActionVariant variant;
            public readonly AttackEquipmentSource equipmentSource;
            public readonly float spreadAngle;
            public readonly float multiLockRange;
            public readonly AttackProfile3D attack3D;
            public readonly ElementalStatus authoredBaseDamage;
            public readonly AttackEquipmentSource? authoredEquipmentDamageSource;
            public readonly AttackAttributeScaling authoredAttributeScaling;
            public readonly Entry companionProjectile;
            public readonly float projectileChargeThreshold;
            public readonly int projectileExtraMp;
            private readonly AttackMotionData _attack;
            private readonly MagicDefinition _magic;

            public Element AttackElement => _attack.attackElement;
            public MagicType MagicType => _magic.magicType;

            public Entry(ActionDefinitionData definition, MotionPresentationData presentation,
                AttackExecutionSettings attackSettings = default, AttackMotionData attack = default,
                MagicDefinition magic = default, bool isAttack = false, bool projectile = false,
                ActionVariant variant = ActionVariant.Default, AttackEquipmentSource equipmentSource = default,
                float spreadAngle = 0f, float multiLockRange = 0f,
                AttackProfile3D attack3D = default, ElementalStatus authoredBaseDamage = default,
                AttackEquipmentSource? authoredEquipmentDamageSource = null,
                AttackAttributeScaling authoredAttributeScaling = default,
                Entry companionProjectile = null, float projectileChargeThreshold = 0f, int projectileExtraMp = 0,
                int counterStrikeId = 0)
            {
                this.counterStrikeId = counterStrikeId;
                this.companionProjectile = companionProjectile;
                this.projectileChargeThreshold = projectileChargeThreshold;
                this.projectileExtraMp = projectileExtraMp;
                this.definition = new ActionDefinitionSnapshot(definition);
                this.presentation = presentation;
                this.attackSettings = attackSettings;
                this.isAttack = isAttack;
                this.projectile = projectile;
                this.variant = variant;
                this.equipmentSource = equipmentSource;
                this.spreadAngle = spreadAngle;
                this.multiLockRange = multiLockRange;
                this.attack3D = attack3D;
                this.authoredBaseDamage = authoredBaseDamage;
                this.authoredEquipmentDamageSource = authoredEquipmentDamageSource;
                this.authoredAttributeScaling = authoredAttributeScaling;
                attack.equipmentStatusEffects = CaptureEquipmentEffects(attack.equipmentStatusEffects);
                magic.equipmentStatusEffects = CaptureEquipmentEffects(magic.equipmentStatusEffects);
                magic.additionalShots = Copy(magic.additionalShots);
                _attack = attack;
                _magic = magic;
            }

            public Entry WithDefinition(ActionDefinitionData data, ActionVariant variant = ActionVariant.Default,
                int? counter = null)
                => new Entry(data, presentation, attackSettings, _attack, _magic, isAttack, projectile,
                    variant, equipmentSource, spreadAngle, multiLockRange, attack3D, authoredBaseDamage,
                    authoredEquipmentDamageSource, authoredAttributeScaling, companionProjectile,
                    projectileChargeThreshold, projectileExtraMp, counter ?? counterStrikeId);

            // packetは実行ごとに書換える。カタログ内部の配列は渡さない。
            public AttackMotionData CreateAttack()
            {
                AttackMotionData packet = _attack;
                packet.statusEffects = Copy(_attack.statusEffects);
                return packet;
            }

            public MagicDefinition CreateMagic()
            {
                MagicDefinition packet = _magic;
                packet.statusEffects = Copy(_magic.statusEffects);
                packet.additionalShots = Copy(_magic.additionalShots);
                return packet;
            }

            private static T[] Copy<T>(T[] values)
                => values != null && values.Length > 0 ? (T[])values.Clone() : Array.Empty<T>();

            private static IReadOnlyList<StatusEffectApplicationData> CaptureEquipmentEffects(
                IReadOnlyList<StatusEffectApplicationData> values)
            {
                if (values == null || values.Count == 0) { return Array.Empty<StatusEffectApplicationData>(); }
                StatusEffectApplicationData[] copy = new StatusEffectApplicationData[values.Count];
                for (int i = 0; i < copy.Length; i++) { copy[i] = values[i]; }
                return Array.AsReadOnly(copy);
            }
        }

        private sealed class Draft
        {
            public ActionDefinition source;
            public Entry entry;
            public ActionTransitionDefinition[] transitions;
        }

        private sealed class Registration
        {
            public readonly UnityEngine.ScriptableObject source;
            public int owners;
            public int landingSource;
            public Registration(UnityEngine.ScriptableObject source) => this.source = source;
        }

        // Explicit registration uses the default owner and lives until this catalog is discarded.
        private readonly Dictionary<ActorRef, HashSet<int>> _ownedDefinitions = new();
        private readonly Dictionary<int, Registration> _registrations = new();
        private readonly ActionExecutionSystem _execution;
        private readonly Dictionary<ActionDefinition, int> _actions = new Dictionary<ActionDefinition, int>();
        private readonly Dictionary<MotionDefinition, int> _motions = new Dictionary<MotionDefinition, int>();
        private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>();
        private readonly Dictionary<(ActionDefinition asset, ActionVariant variant), int> _variants = new();
        private readonly Dictionary<int, int> _landingRecovery = new();

        public ActionCatalog(ActionExecutionSystem execution)
        {
            _execution = execution ?? throw new ArgumentNullException(nameof(execution));
        }

        internal AttackInfo SourceAttack(int id) => _registrations.TryGetValue(id, out Registration registration)
            ? registration.source as AttackInfo : null;

        public bool TryGet(int id, out Entry entry) => _entries.TryGetValue(id, out entry);

        /// <summary>SOは登録済み定義の識別子としてだけ使い、値を再読しない。</summary>
        public bool TryGetRegistered(ActionDefinition asset, ActionVariant variant, out Entry entry)
        {
            entry = null;
            if (ReferenceEquals(asset, null)) { return false; }
            bool found = variant == ActionVariant.Default
                ? _actions.TryGetValue(asset, out int id)
                : _variants.TryGetValue((asset, variant), out id);
            return found && _entries.TryGetValue(id, out entry);
        }

        public int Register(ActionDefinition asset) => Register(asset, default(ActorRef));

        public int Register(ActionDefinition asset, ActorRef owner)
        {
            if (asset == null) { throw new ArgumentNullException(nameof(asset)); }
            int id = _actions.TryGetValue(asset, out int existing) ? existing : RegisterGraph(asset);
            Retain(owner, id);
            return id;
        }

        private int RegisterGraph(ActionDefinition asset)
        {
            // 全到達先を先に検証・捕捉する。失敗したgraphを共有実行器へ途中公開しない。
            Dictionary<ActionDefinition, Draft> drafts = new Dictionary<ActionDefinition, Draft>();
            List<Draft> ordered = new List<Draft>();
            CaptureGraph(asset, drafts, ordered);
            Dictionary<ActionDefinition, int> created = new Dictionary<ActionDefinition, int>();
            try
            {
                for (int i = 0; i < ordered.Count; i++)
                {
                    Draft draft = ordered[i];
                    ActionDefinitionData data = draft.entry.definition.ToData();
                    data.transitions = Array.Empty<ActionTransition>();
                    created.Add(draft.source, _execution.RegisterDefinition(data));
                }
                for (int i = 0; i < ordered.Count; i++)
                {
                    Draft draft = ordered[i];
                    int id = created[draft.source];
                    ActionDefinitionData data = draft.entry.definition.ToData();
                    data.id = id;
                    for (int j = 0; j < draft.transitions.Length; j++)
                    {
                        ActionDefinition destination = draft.transitions[j].next;
                        data.transitions[j].nextDefinitionId = created.TryGetValue(destination, out int next)
                            ? next : _actions[destination];
                    }
                    _execution.UpdateDefinition(id, data);
                    int counter = 0;
                    if (draft.source is AttackInfo stance && stance.counterStrike != null)
                    {
                        if (!created.TryGetValue(stance.counterStrike, out counter)) { counter = _actions[stance.counterStrike]; }
                    }
                    draft.entry = draft.entry.WithDefinition(data, counter: counter);
                }
                for (int i = 0; i < ordered.Count; i++)
                {
                    Draft draft = ordered[i];
                    int id = created[draft.source];
                    _actions.Add(draft.source, id);
                    _entries.Add(id, draft.entry);
                    _registrations.Add(id, new Registration(draft.source));
                }
                return created[asset];
            }
            catch
            {
                foreach (KeyValuePair<ActionDefinition, int> action in created)
                {
                    _execution.UnregisterDefinition(action.Value);
                    _entries.Remove(action.Value);
                    _registrations.Remove(action.Value);
                    _actions.Remove(action.Key);
                }
                throw;
            }
        }

        public void Retain(ActorRef owner, int id)
        {
            if (!_registrations.TryGetValue(id, out Registration registration)) { return; }
            if (!_ownedDefinitions.TryGetValue(owner, out HashSet<int> owned))
            {
                owned = new HashSet<int>();
                _ownedDefinitions.Add(owner, owned);
            }
            RetainGraph(id, registration, owned);
        }

        private void RetainGraph(int id, Registration registration, HashSet<int> owned)
        {
            if (!owned.Add(id)) { return; }
            registration.owners++;
            int counter = _entries[id].counterStrikeId;
            if (counter != 0) { RetainGraph(counter, _registrations[counter], owned); }
            var transitions = _entries[id].definition.transitions;
            for (int i = 0; i < transitions.Count; i++)
            {
                int next = transitions[i].nextDefinitionId;
                RetainGraph(next, _registrations[next], owned);
            }
        }

        public void ReleaseOwner(ActorRef owner)
        {
            if (!owner.IsValid || !_ownedDefinitions.Remove(owner, out HashSet<int> owned)) { return; }
            foreach (int id in owned)
            {
                Registration registration = _registrations[id];
                if (--registration.owners != 0) { continue; }
                if (registration.landingSource != 0) { _landingRecovery.Remove(registration.landingSource); }
                else if (registration.source is ActionDefinition action)
                {
                    ActionVariant variant = _entries[id].variant;
                    if (variant == ActionVariant.Default) { _actions.Remove(action); }
                    else { _variants.Remove((action, variant)); }
                }
                else { _motions.Remove((MotionDefinition)registration.source); }
                _registrations.Remove(id);
                _entries.Remove(id);
            }
            // Unregistering queued requests can notify listeners. Expose the complete catalog change first.
            foreach (int id in owned)
            {
                if (!_registrations.ContainsKey(id)) { _execution.UnregisterDefinition(id); }
            }
        }

        private void CaptureGraph(ActionDefinition asset, Dictionary<ActionDefinition, Draft> drafts, List<Draft> ordered)
        {
            if (_actions.ContainsKey(asset) || drafts.ContainsKey(asset)) { return; }
            ActionTransitionDefinition[] transitions = asset.transitions != null
                ? (ActionTransitionDefinition[])asset.transitions.Clone() : Array.Empty<ActionTransitionDefinition>();
            Draft draft = new Draft { source = asset, entry = Capture(asset, transitions), transitions = transitions };
            drafts.Add(asset, draft);
            ordered.Add(draft);
            if (asset is AttackInfo attack && attack.counterStrike != null)
            {
                CaptureGraph(attack.counterStrike, drafts, ordered);
            }
            for (int i = 0; i < transitions.Length; i++)
            {
                if (transitions[i].next == null) { throw new ArgumentException("An action transition needs a destination.", nameof(asset)); }
                CaptureGraph(transitions[i].next, drafts, ordered);
            }
        }

        private static Entry Capture(ActionDefinition asset, ActionTransitionDefinition[] transitions)
        {
            MotionInfo motion = asset.GetMotion();
            ValidatePresentation(asset.motion);
            ActionDefinitionData data = new ActionDefinitionData
            {
                resources = asset.resources, priority = asset.priority,
                staminaCost = asset.staminaCost, mpCost = asset.mpCost, staminaPerSecond = asset.staminaPerSecond,
                anticipationDuration = motion.preMotionDuration, activeDuration = motion.activeMotionDuration,
                recoveryDuration = motion.recoveryDuration, cancelAfter = asset.cancelAfter,
                chargeTimeMin = asset.chargeTimeMin, chargeTimeMax = asset.chargeTimeMax,
                chargeDamageMultiplier = asset.chargeDamageMultiplier,
                cancelPoint = asset.cancelPoint, endMode = asset.endMode, actState = asset.actState,
                durationMode = asset.durationMode, duration = asset.duration, gameplay = asset.gameplay,
                effects = asset.actionEffects, moveSpeed = asset.movement.speed, moveStartTime = asset.movement.startTime,
                moveDuration = asset.movement.duration, movementUsesInput = asset.movement.usesInput,
                transitions = new ActionTransition[transitions.Length],
            };
            for (int i = 0; i < transitions.Length; i++)
            {
                ActionTransitionDefinition transition = transitions[i];
                data.transitions[i] = new ActionTransition
                {
                    trigger = transition.trigger, nextDefinitionId = 1, signalId = transition.signalId,
                    requiresHit = transition.requiresHit, minElapsed = transition.minElapsed,
                    onCompletion = transition.onCompletion, detached = transition.detached,
                };
            }
            if (asset.movement.speed != 0f) { data.gameplay |= ActionGameplayFlags.Move; }
            MotionPresentationData presentation = MotionPresentationData.Capture(asset.motion, motion);
            if (!(asset is AttackInfo attack))
            {
                ActionDefinitionValidator.Validate(data);
                return new Entry(data, presentation);
            }

            ValidateAttack(attack);
            data.resources |= ActionResources.Hands;
            bool projectile = attack.projectileInfo.hasProjectile;
            // 沈黙の対象は魔法。弾を出さない範囲魔法と、弾を出す物理射撃の両方がある。
            data.gameplay |= attack.category == AttackCategory.Magic ? ActionGameplayFlags.Cast : ActionGameplayFlags.Attack;
            ActionDefinitionValidator.Validate(data);
            AttackMotionData hit = CombatDataHelper.BuildMotionData(attack);
            if (attack.attack3D.shape != AttackShape3D.None)
            {
                hit.hitPresentation3D = new AttackPresentationCue(attack.effectSoundInfo.hitEffect,
                    attack.effectSoundInfo.hitSound, attack.effectSoundInfo.hitEffectReference?.AssetGUID);
            }
            // 命中値は hit、装備元は Entry が保持する。MagicDefinition の旧欄には転記しない。
            MagicDefinition magic = new MagicDefinition
            {
                magicType = attack.magicType,
                targetPolicy = hit.targetPolicy,
                statusEffects = hit.statusEffects,
                healAmount = attack.healAmount, bulletCount = Math.Max(1, attack.projectileInfo.projectileCount),
                projectilePrefab = attack.projectileInfo.projectilePrefab,
                projectilePrefabGuid = attack.projectileInfo.ProjectilePrefabGuid,
                groundImpactRange = attack.projectileInfo.groundImpactRange,
                additionalShots = attack.projectileInfo.additionalShots,
                childBullet = attack.projectileInfo.childBullet,
                bulletProfile = new BulletProfile
                {
                    moveType = attack.projectileInfo.trajectory, speed = attack.projectileInfo.speed,
                    lifeTime = attack.projectileInfo.lifetime, hitLimit = Math.Max(1, attack.projectileInfo.pierceCount + 1),
                    explodeRadius = attack.projectileInfo.aoeRadius, homingStrength = attack.projectileInfo.homingStrength,
                    homingAcceleration = attack.projectileInfo.homingAcceleration,
                    homingSearchRadius3D = attack.projectileInfo.homingSearchRadius3D,
                    appearDelay = attack.projectileInfo.appearDelay,
                    moveStartDelay = attack.projectileInfo.moveStartDelay,
                    spawnAtTarget = attack.projectileInfo.spawnAtTarget,
                    features = attack.projectileInfo.aoeRadius > 0f ? BulletFeature.Explode : BulletFeature.None,
                },
            };
            Entry attached = null;
            if (attack.companionProjectile != null)
            {
                AttackInfo shot = attack.companionProjectile;
                if (attack.attack3D.shape != AttackShape3D.Melee || shot.attack3D.shape != AttackShape3D.Projectile
                    || shot.companionProjectile != null || shot.projectileInfo.groundImpactRange > 0f
                    || shot.magicType != MagicType.Attack || shot.multiLockRange > 0f
                    || !NonNegative(attack.projectileChargeThreshold) || attack.projectileChargeThreshold > 1f
                    || attack.projectileExtraMp < 0 || (attack.projectileChargeThreshold > 0f && attack.chargeTimeMin <= 0f))
                {
                    throw new ArgumentException("近接技には独立した直射攻撃を1つ指定してください。", nameof(attack));
                }
                attached = Capture(shot, Array.Empty<ActionTransitionDefinition>());
            }
            return new Entry(data, presentation, AttackExecutionSettings.Capture(attack), hit, magic,
                true, projectile, equipmentSource: attack.equipmentSource,
                spreadAngle: attack.projectileInfo.spreadAngle, multiLockRange: attack.multiLockRange, attack3D: attack.attack3D,
                authoredBaseDamage: attack.baseDamage,
                authoredEquipmentDamageSource: attack.useEquipmentDamageSource ? attack.equipmentSource : null,
                authoredAttributeScaling: attack.attributeScaling, companionProjectile: attached,
                projectileChargeThreshold: attack.projectileChargeThreshold, projectileExtraMp: attack.projectileExtraMp);
        }

        public int Register(ActionDefinition asset, ActionVariant variant, ActorRef owner = default)
        {
            if (variant is not (ActionVariant.Default or ActionVariant.Aerial or ActionVariant.Diving))
            {
                throw new ArgumentOutOfRangeException(nameof(variant));
            }
            int source = Register(asset, owner);
            if (variant == ActionVariant.Default) { return source; }
            if (_variants.TryGetValue((asset, variant), out int existing))
            {
                Retain(owner, existing);
                return existing;
            }
            Entry original = _entries[source];
            ActionDefinitionData data = original.definition.ToData();
            data.id = 0;
            data.gameplay |= ActionGameplayFlags.Move;
            if (original.attack3D.shape == AttackShape3D.Melee) { data.resources |= ActionResources.HorizontalMovement; }
            if (variant == ActionVariant.Diving)
            {
                data.endMode = ActionEndMode.Manual;
                // 地上の強攻撃から独立した派生。溜めの解放ではなく接地が終端になる。
                data.chargeTimeMin = 0f;
                data.chargeTimeMax = 0f;
                data.chargeDamageMultiplier = 1f;
                data.resources |= ActionResources.HorizontalMovement | ActionResources.VerticalMovement | ActionResources.Hands;
            }
            int id = _execution.RegisterDefinition(data);
            data.id = id;
            _entries.Add(id, original.WithDefinition(data, variant));
            _variants.Add((asset, variant), id);
            _registrations.Add(id, new Registration(asset));
            Retain(owner, id);
            return id;
        }

        public int RegisterLandingRecovery(int sourceDefinition, ActorRef owner = default)
        {
            if (_landingRecovery.TryGetValue(sourceDefinition, out int existing))
            {
                Retain(owner, existing);
                return existing;
            }
            Entry source = _entries[sourceDefinition];
            ActionDefinitionData data = new ActionDefinitionData
            {
                resources = ActionResources.All, priority = source.definition.priority,
                actState = ActState.Attacking, gameplay = ActionGameplayFlags.Move,
                endMode = ActionEndMode.Timed, durationMode = ActionDurationMode.Motion,
                recoveryDuration = source.attackSettings.DivingLandingRecoveryDuration, cancelAfter = -1f, cancelPoint = -1f,
            };
            int id = _execution.RegisterDefinition(data);
            data.id = id;
            _entries.Add(id, new Entry(data, source.presentation));
            _landingRecovery.Add(sourceDefinition, id);
            _registrations.Add(id, new Registration(_registrations[sourceDefinition].source) { landingSource = sourceDefinition });
            Retain(owner, id);
            return id;
        }

        public int Register(MotionDefinition asset) => Register(asset, default(ActorRef));

        public int Register(MotionDefinition asset, ActorRef owner)
        {
            if (asset == null) { throw new ArgumentNullException(nameof(asset)); }
            if (_motions.TryGetValue(asset, out int existing))
            {
                Retain(owner, existing);
                return existing;
            }
            ValidatePresentation(asset);
            MotionInfo motion = asset.info;
            if (asset.Duration <= 0f && motion.activeClip != null) { motion.activeMotionDuration = motion.activeClip.length; }
            ActionDefinitionData data = new ActionDefinitionData
            {
                motionOnly = true, resources = asset.resources,
                anticipationDuration = motion.preMotionDuration, activeDuration = motion.activeMotionDuration,
                recoveryDuration = motion.recoveryDuration, cancelAfter = 0f, cancelPoint = -1f,
                endMode = asset.loop ? ActionEndMode.Held : ActionEndMode.Timed,
            };
            int id = _execution.RegisterDefinition(data);
            data.id = id;
            _motions.Add(asset, id);
            _entries.Add(id, new Entry(data, MotionPresentationData.Capture(asset, motion)));
            _registrations.Add(id, new Registration(asset));
            Retain(owner, id);
            return id;
        }

        private static void ValidatePresentation(MotionDefinition motion)
        {
            if (motion != null && (motion.animatorLayer < 0 || !NonNegative(motion.blendDuration)
                || !NonNegative(motion.info.preMotionDuration) || !NonNegative(motion.info.activeMotionDuration)
                || !NonNegative(motion.info.recoveryDuration) || !Finite(motion.Duration)))
            {
                throw new ArgumentException("Motion requires a nonnegative layer and finite nonnegative timing.", nameof(motion));
            }
        }

        private static void ValidateAttack(AttackInfo attack)
        {
            AttackTargetRules.Validate(attack.targetPolicy);
            AttackInfo counter = attack.counterStrike;
            if (counter != null && (attack.attack3D.shape != AttackShape3D.Melee || attack.heldSweep
                || counter.counterStrike != null || counter.heldSweep || counter.attack3D.shape != AttackShape3D.Melee))
            {
                throw new ArgumentException("当身からは単独の近接攻撃を指定してください。", nameof(attack));
            }
            if (attack.heldSweep && (attack.attack3D.shape != AttackShape3D.Melee || !attack.movement.usesInput
                || attack.movement.speed <= 0f))
            {
                throw new ArgumentException("すれ違い斬りには移動入力と正の速度が必要です。", nameof(attack));
            }
            if (!NonNegative(attack.damageMultiplier)
                || (attack.chargeTimeMin > 0f && !Finite(attack.damageMultiplier * Math.Max(1f, attack.chargeDamageMultiplier)))
                || !NonNegative(attack.guardDamage)
                || !NonNegative(attack.armorBreakValue) || !NonNegative(attack.justGuardResistance)
                || attack.justGuardResistance > 100f || attack.healAmount < 0
                || !NonNegative(attack.inputWindow) || !NonNegative(attack.airHangDuration)
                || !NonNegative(attack.airHangGravityScale) || !NonNegative(attack.aerialMoveSpeedDefault)
                || !NonNegative(attack.divingGravityMultiplier) || !NonNegative(attack.divingForwardSpeed)
                || !NonNegative(attack.divingLandingRecoveryDuration)
                || !Finite(GameConstants.k_GravityScale * attack.divingGravityMultiplier)
                || !NonNegative(attack.forwardLightExtraTime) || !NonNegative(attack.sprintLightExtraTime)
                || !NonNegative(attack.dodgeBufferBeforeRecovery)
                || !Finite(attack.movement.speed * (attack.movement.duration
                    + Math.Max(attack.forwardLightExtraTime, attack.sprintLightExtraTime)))
                || !Finite(attack.aerialMoveDirection.x) || !Finite(attack.aerialMoveDirection.y)
                || !Finite(attack.knockbackInfo.force.x) || !Finite(attack.knockbackInfo.force.y)
                || !Enum.IsDefined(typeof(AttackEquipmentSource), attack.equipmentSource)
                || !Enum.IsDefined(typeof(MagicType), attack.magicType))
            {
                throw new ArgumentException("Invalid attack timing, damage or movement settings.", nameof(attack));
            }
            ProjectileInfo projectile = attack.projectileInfo;
            ValidateAttack3D(attack, projectile);
            HitRepeatSettings repeat = attack.repeatHits;
            if (repeat.maxHitsPerTarget < 0 || !NonNegative(repeat.interval)
                || (repeat.maxHitsPerTarget > 1 && (repeat.interval <= 0f || projectile.hasProjectile)))
            {
                throw new ArgumentException("Repeated hits require a contact or ground area attack with a positive interval.", nameof(attack));
            }
            if (!NonNegative(attack.multiLockRange)
                || (attack.multiLockRange > 0f && MultiLockTargeting3D.GetRange(attack) == 0f))
            {
                throw new ArgumentException("Multi-lock requires hostile targets and a contact attack or directional projectile.", nameof(attack));
            }
            if (projectile.hasProjectile && (!NonNegative(projectile.speed) || !NonNegative(projectile.lifetime)
                || !NonNegative(projectile.aoeRadius) || !Finite(projectile.aoeRadius * projectile.aoeRadius)
                || !NonNegative(projectile.homingStrength) || !Finite(projectile.homingAcceleration)
                || !NonNegative(projectile.homingSearchRadius3D)
                || !NonNegative(projectile.appearDelay) || !NonNegative(projectile.moveStartDelay)
                || !NonNegative(projectile.groundImpactRange)
                || (projectile.groundImpactRange > 0f && (projectile.speed <= 0f
                    || projectile.aoeRadius <= 0f || projectile.projectileCount > 1 || projectile.pierceCount != 0))
                || !NonNegative(projectile.spreadAngle) || projectile.spreadAngle > 360f
                || projectile.pierceCount < 0 || projectile.pierceCount == int.MaxValue || projectile.projectileCount < 0
                || !Enum.IsDefined(typeof(BulletMoveType), projectile.trajectory)))
            {
                throw new ArgumentException("Invalid projectile settings.", nameof(attack));
            }
            if (projectile.childBullet.trigger != ChildBulletTrigger.None
                && (!projectile.hasProjectile
                    || !projectile.childBullet.IsValid3D(attack.magicType, projectile.groundImpactRange > 0f)))
            {
                throw new ArgumentException("Invalid child projectile settings.", nameof(attack));
            }
            if (projectile.hasProjectile && projectile.additionalShots is { Length: > 0 })
            {
                if (projectile.groundImpactRange > 0f)
                {
                    throw new ArgumentException("Ground impact requires a single projectile.", nameof(attack));
                }
                foreach (BulletProfile shot in projectile.additionalShots)
                {
                    if (!shot.IsValidFlight3D() || shot.homingStrength < 0f || shot.features != BulletFeature.None
                        || (shot.explodeRadius > 0f && attack.magicType != MagicType.Attack))
                    {
                        throw new ArgumentException("Invalid additional projectile settings.", nameof(attack));
                    }
                }
            }
        }

        private static void ValidateAttack3D(AttackInfo definition, in ProjectileInfo projectile)
        {
            AttackProfile3D attack = definition.attack3D;
            if (attack.shape == AttackShape3D.None) { return; }
            bool finiteCenter = Finite(attack.localCenter.x) && Finite(attack.localCenter.y)
                && Finite(attack.localCenter.z);
            bool straight = projectile.trajectory == BulletMoveType.Straight;
            bool directProjectile = projectile.groundImpactRange == 0f
                && (projectile.aoeRadius == 0f || definition.magicType == MagicType.Attack)
                && (straight || projectile.trajectory == BulletMoveType.Homing);
            bool groundProjectile = straight && Positive(projectile.aoeRadius) && Positive(projectile.groundImpactRange);
            bool valid = attack.shape switch
            {
                AttackShape3D.Melee => finiteCenter && Positive(attack.halfExtents.x)
                    && Positive(attack.halfExtents.y) && Positive(attack.halfExtents.z),
                AttackShape3D.GroundArea => Positive(attack.radius),
                AttackShape3D.Projectile => finiteCenter && Positive(attack.projectileRadius)
                    && projectile.hasProjectile && Positive(projectile.speed) && Positive(projectile.lifetime)
                    && (directProjectile || groundProjectile),
                _ => false,
            };
            bool supported = attack.shape == AttackShape3D.Projectile
                ? ProjectileManager3D.SupportsImpact(definition.magicType, definition.healAmount,
                    definition.statusEffects is { Length: > 0 }, groundProjectile)
                : definition.magicType == MagicType.Attack;
            if (!valid || !supported)
            {
                throw new ArgumentException("3D attacks require a valid shape and impact effect.", nameof(attack));
            }
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool NonNegative(float value) => value >= 0f && !float.IsInfinity(value);
        private static bool Positive(float value) => value > 0f && !float.IsInfinity(value);
    }
}
