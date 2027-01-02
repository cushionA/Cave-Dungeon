using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Game.Core;

namespace Game.Runtime
{
    public class DamageReceiver : MonoBehaviour
    {
        private CharacterActor3D _character;
        private CompanionController3D _companion3D;
        private EntityId _objectId;
        private int _objectHash;
        private SituationalBonusConfig _bonusConfig = SituationalBonusConfig.Default;

        internal BossEncounter3D ArenaEncounter { get; set; }
        public int ObjectHash => _objectHash;
        public bool IsAlive => _character != null && _character.IsAlive;

        private void Awake()
        {
            _objectId = gameObject.GetEntityId();
            _objectHash = ActorObjectKeys.Acquire(_objectId);
            _character = GetComponent<CharacterActor3D>();
        }

        private void Start()
        {
            if (_character == null)
            {
                _character = GetComponent<CharacterActor3D>();
            }
        }

        private void OnDestroy() => ActorObjectKeys.Release(_objectId);

        internal void BindCompanion(CompanionController3D companion) => _companion3D = companion;

        public void SetGuarding(bool isGuarding)
        {
            GameManager.Actions?.SetGuarding(ObjectHash, isGuarding);
        }

        public void SetActionEffects(ActionEffect[] effects)
        {
            GameManager.Actions?.SetActionEffects(ObjectHash, effects);
        }

        public void ClearActionEffects()
        {
            GameManager.Actions?.SetActionEffects(ObjectHash, null);
        }

        public void SetArmorRecoveryParams(float recoveryRate, float recoveryDelay)
        {
            if (!GameManager.IsCharacterValid(ObjectHash))
            {
                return;
            }
            ref CharacterDefenseState state = ref GameManager.Data.GetDefenseState(ObjectHash);
            state.armorRecoveryRate = recoveryRate;
            state.armorRecoveryDelay = recoveryDelay;
        }

        public void ResetInternalState()
        {
            GameManager.Actions?.StopActor(ObjectHash);
            if (!GameManager.IsCharacterValid(ObjectHash))
            {
                return;
            }
            ref CharacterDefenseState state = ref GameManager.Data.GetDefenseState(ObjectHash);
            state = new CharacterDefenseState
            {
                armorRecoveryRate = state.armorRecoveryRate,
                armorRecoveryDelay = state.armorRecoveryDelay,
                continuousJustGuardUntil = -1f,
                previousActState = ActState.Neutral,
            };
        }

        public void SetBonusConfig(SituationalBonusConfig config)
        {
            _bonusConfig = config;
        }

        public void TickRecovery(float deltaTime)
        {
            int hash = ObjectHash;
            SoACharaDataDic data = GameManager.Data;
            if (data == null || !data.TryGetValue(hash, out int index))
            {
                return;
            }
            HitResolver.TickRecovery(ref data.GetCharacterResourcesByIndex(index), data.GetCharacterVitalLimitsByIndex(index).maxArmor,
                data.GetCharacterFlagsByIndex(index).ActState, ref data.GetDefenseState(hash), deltaTime,
                data.GetStatusEffects(hash).IsActive(StatusEffectId.Stun));
        }

        /// <summary>3Dで検出した接触から、コライダーと同じ物理ワールドの現行個体へダメージを渡す。</summary>
        internal DamageResult ReceiveDamage3D(DamageData attack, Vector3 origin,
            AttackPresentationCue presentation = default, bool melee = true)
        {
            ActorRef attacker = attack.attackContext.Owner;
            if (attack.isProjectile || GameManager.Actors == null || !GameManager.Actors.IsCurrent(attacker)
                || GameManager.Data.GetManaged(attacker.Hash) is not CharacterActor3D source || source == null
                || source.Actor != attacker || !source.IsAlive)
            {
                return default;
            }

            return ResolveDamage3D(attack, origin, source.gameObject.scene.GetPhysicsScene(), presentation,
                meleeSource: melee ? source : null);
        }

        /// <summary>射手が消えた後も、発射時の攻撃入力と物理ワールドで飛翔体の命中を処理する。</summary>
        internal DamageResult ReceiveProjectileDamage3D(DamageData attack, Vector3 origin, PhysicsScene world,
            AttackPresentationCue presentation = default, Vector3? incoming = null,
            in PlayerProgression3D.ProjectileCredit reward = default)
            => attack.isProjectile ? ResolveDamage3D(attack, origin, world, presentation, incoming, reward) : default;

        /// <summary>爆心を攻撃の方向とし、起爆の原因になった個体の世代と陣営で爆風を解決する。</summary>
        internal DamageResult ReceiveExplosionDamage3D(DamageData attack, Vector3 origin, PhysicsScene world)
            => !attack.isProjectile ? ResolveDamage3D(attack, origin, world) : default;

        /// <summary>罠は対象の世代だけに命中する。攻撃者を持たず、無敵・防御値・仲間のバリアを通常通り解決する。</summary>
        internal DamageResult ReceiveHazardDamage3D(ActorRef target, int amount, PhysicsScene world, bool poison)
        {
            if (!target.IsValid || amount <= 0) { return default; }
            ElementalStatus power = poison ? new ElementalStatus { dark = amount } : new ElementalStatus { fire = amount };
            AttackContext context = AttackContext.Capture(target, power, 1f,
                CharacterBelong.Neutral, null, targetRelations: AttackTargetRelation.Self);
            DamageData damage = new DamageData
            {
                motionValue = 1f,
                attackElement = poison ? Element.Dark : Element.Fire,
                feature = AttackFeature.Unguardable | AttackFeature.JustGuardImmune,
            };
            context.ApplyTo(ref damage, target);
            return ResolveDamage3D(damage, transform.position, world, fromHazard: true);
        }

        private DamageResult ResolveDamage3D(DamageData attack, Vector3 origin, PhysicsScene world,
            AttackPresentationCue presentation = default, Vector3? incoming = null,
            in PlayerProgression3D.ProjectileCredit reward = default, bool fromHazard = false,
            CharacterActor3D meleeSource = null)
        {
            CharacterActor3D target = _character;
            if (!attack.attackContext.IsCaptured || !world.IsValid() || !IsFinite(origin)
                || target == null || !target.IsAlive || (ArenaEncounter != null && !ArenaEncounter.IsRunning)
                || target.Actor != attack.defenderRef || target.gameObject.scene.GetPhysicsScene() != world)
            {
                return default;
            }

            if (meleeSource != null && target.PlayerControls != null
                && CombatDataHelper.CanAffectTarget(attack.attackContext, target.Actor, GameManager.Data, GameManager.Actors)
                && target.PlayerControls.TryCounterMelee(meleeSource)) { return default; }

            Scene scene = target.gameObject.scene;
            Vector3 hitPosition = target.Body.bounds.center;
            bool player = target.Definition != null && (target.Definition.feature & CharacterFeature.Player) != 0;
            // 直撃は入射方向、爆風と近接は発生位置を基準にする。
            Vector3 toAttacker = incoming.HasValue ? -incoming.Value : origin - hitPosition;
            toAttacker.y = 0f;
            Vector3 facing = target.Motor.Facing;
            Vector2 horizontalAttackOffset = GuardJudgmentLogic.HorizontalAttackOffset3D(facing, toAttacker);
            Vector3 away = toAttacker.sqrMagnitude > 0.0001f ? -toAttacker.normalized
                : -Vector3.ProjectOnPlane(facing, Vector3.up).normalized;
            DamageResult result = ResolveDamage(attack, horizontalAttackOffset.y >= 0f, away, horizontalAttackOffset,
                reward, ref presentation, ref hitPosition, fromHazard);
            if (result.defenderRef.IsValid && result.defenderRef == attack.defenderRef)
            {
                float hitStop = player && result.guardResult == GuardResult.JustGuard
                    ? GuardFeedbackLogic.k_JustGuardHitStop : 0f;
                AttackPresentation3D.Play(scene, hitPosition, Quaternion.identity, presentation, hitStop);
            }
            return result;
        }

        private AttackPresentationCue SelectContactCue(in DamageResult hit, in AttackPresentationCue attack,
            ref Vector3 position)
        {
            Game.Core.CharacterInfo info = _character.Definition;
            if (info == null) { return attack; }
            if (hit.guardResult == GuardResult.JustGuard)
            {
                PlayerCombatLoadout3D loadout = _character.CombatLoadout;
                JustGuardPresentation equipment = loadout != null ? loadout.ResolveJustGuard(ref position) : default;
                AttackPresentationCue deflect = equipment.Resolve(info.justGuard);
                if (deflect.IsConfigured) { return deflect; }
            }
            if (GuardJudgmentLogic.IsGuardSucceeded(hit.guardResult))
            {
                return info.guardSound != null ? new AttackPresentationCue(null, info.guardSound) : attack;
            }
            if (info.damageSound == null || (hit.totalDamage <= 0 && hit.guardResult != GuardResult.GuardBreak))
            {
                return attack;
            }
            return new AttackPresentationCue(attack.Effect, info.damageSound, attack.EffectPrefabGuid);
        }

        private DamageResult ResolveDamage(DamageData attack, bool isAttackFromFront, Vector3 away,
            Vector2 horizontalAttackOffset, in PlayerProgression3D.ProjectileCredit reward,
            ref AttackPresentationCue presentation, ref Vector3 hitPosition, bool fromHazard)
        {
            int hash = ObjectHash;
            SoACharaDataDic data = GameManager.Data;
            if (data == null || !data.TryGetValue(hash, out int index))
            {
                return default;
            }
            ActorRegistry actors = GameManager.Actors;
            ActorRef targetRef = default;
            if (actors != null) { actors.TryGet(hash, out targetRef); }
            if ((attack.defenderRef.IsValid && attack.defenderRef != targetRef)
                || !CombatDataHelper.CanAffectTarget(attack.attackContext, targetRef, data, actors))
            {
                return default;
            }
            attack.attackContext.ApplyTo(ref attack, targetRef);

            CompanionMpManager barrier = GetDamageBarrier(targetRef, data.GetCharacterFlagsByIndex(index).Feature);
            CharacterDefenseState defense = data.GetDefenseState(hash);
            GameManager.Actions.Execution.SyncDefense(hash, ref defense);
            defense.actionArmorConsumed = 0f;
            ActState previousState = data.GetCharacterFlagsByIndex(index).ActState;
            HitContext context = new HitContext
            {
                actionEffects = GameManager.Actions.Execution.EvaluateEffects(hash),
                targetEffects = data.GetStatusEffects(hash),
                attackerAttackMultiplier = attack.attackContext.AttackMultiplier,
                isAttackFromFront = isAttackFromFront,
                horizontalAttackOffset = horizontalAttackOffset,
                usesMpBarrier = barrier != null,
                currentTime = GameManager.Instance.CombatTime,
                bonusConfig = fromHazard ? default : _bonusConfig,
            };

            float guardStatusCut;
            HitResolution resolution;
            {
                ref readonly CombatValues combat = ref data.GetCombatValuesByIndex(index);
                guardStatusCut = combat.guardStats.statusCut;
                resolution = HitResolver.Resolve(attack,
                    ref data.GetCharacterResourcesByIndex(index), data.GetCharacterVitalLimitsByIndex(index),
                    in combat, ref data.GetCharacterFlagsByIndex(index),
                    ref defense, context);
            }
            if (resolution.ignored)
            {
                return resolution.result;
            }

            DamageResult result = resolution.result;
            // 発症させた最初の一撃は誤爆に含めない。発射済みの弾は発射時の所属で判定する。
            bool friendlyHit = result.totalDamage > 0 && !result.isKill && data.GetFlags(hash).IsConfusedEnemy
                && AttackTargetRules.GetRelation(attack.attackContext.Belong, CharacterBelong.Ally,
                    attack.attackContext.Owner == targetRef) == AttackTargetRelation.Friendly;
            // 罠の Self は対象を限定するための指定。被害者を攻撃者や撃破報酬の受取人にしない。
            if (fromHazard) { attack.attackerHash = 0; }
            result.attackerRef = fromHazard ? default : attack.attackContext.Owner;
            result.defenderRef = targetRef;
            // 攻撃者とその行動が通知で入れ替わる前に、弾いた一撃の削りを確定する。
            if (resolution.attackerArmorBreak > 0f && result.attackerRef != targetRef
                && actors != null && actors.IsCurrent(result.attackerRef))
            {
                ApplyJustGuardArmorBreak(data, result.attackerRef.Hash, resolution.attackerArmorBreak);
            }
            presentation = SelectContactCue(result, presentation, ref hitPosition);
            IReadOnlyList<StatusEffectApplicationData> guardEffects = result.guardResult == GuardResult.JustGuard
                ? GameManager.Equipment.GetJustGuardEffects(hash) : null;
            if (result.totalDamage > 0 && !result.isKill)
            {
                EncounterCombat3D.ReportReceivedDamage(_character, result.attackerRef);
            }
            GameManager.Actions.Execution.ConsumeArmor(hash, result.actionArmorDamage);
            defense.actionArmorConsumed = GameManager.Actions.Execution.GetConsumedArmor(hash);
            data.GetDefenseState(hash) = defense;
            if (resolution.barrierDamage > 0f)
            {
                result.mpLost = barrier?.ApplyBarrierDamage(resolution.barrierDamage) ?? 0f;
            }
            if (!result.isKill && (!targetRef.IsValid || (actors != null && actors.IsCurrent(targetRef)))
                && !(previousState == ActState.Flinch && result.hitReaction == HitReaction.Flinch))
            {
                if (result.hitReaction == HitReaction.Knockback)
                {
                    Vector3 velocity = away * Mathf.Abs(resolution.knockback.x) + Vector3.up * resolution.knockback.y;
                    GameManager.Actions.ReactKnockback3D(_character, targetRef, velocity);
                }
                else { GameManager.Actions.React(hash, result.hitReaction); }
            }
            bool sameTarget = !targetRef.IsValid || (actors != null && actors.IsCurrent(targetRef));
            GameEvents events = GameManager.Events;
            GameEvents.ResolvedDeath death = default;
            // 失効した弾も非飛翔体（null）とは区別し、現在の部隊から再判定しない。
            ProjectileReward? party = attack.isProjectile ? reward.ForSource(result.attackerRef) : null;
            if (result.isKill && targetRef.IsValid)
            {
                death = events.ResolveDefeat(targetRef, result.attackerRef, party?.Owner);
                if (actors.IsCurrent(targetRef)) { GameManager.StatusEffects.ClearAll(hash); }
            }
            else if (sameTarget)
            {
                result.appliedEffect = GameManager.StatusEffects.ApplyApplications(
                    attack.attackContext, hash, result.guardResult, guardStatusCut, party);
                if (guardEffects != null && guardEffects.Count > 0)
                {
                    StatusEffectId applied = GameManager.StatusEffects.ApplyJustGuardEffects(
                        guardEffects, targetRef, result.attackerRef);
                    if (result.appliedEffect == StatusEffectId.None) { result.appliedEffect = applied; }
                }
                if (friendlyHit && _character != null && _character.Definition != null)
                {
                    GameManager.StatusEffects.RecordConfusionFriendlyDamage(targetRef, result.totalDamage,
                        _character.Definition.confusionBreakDamage);
                }
            }
            if (events != null && events == GameManager.Events)
            {
                events.FireDamageDealt(result, attack.attackerHash, hash);
                if (result.guardResult != GuardResult.NoGuard
                    && (actors == null || actors.IsCurrent(targetRef)))
                {
                    int liveAttackerHash = actors == null ? attack.attackerHash
                        : actors.IsCurrent(result.attackerRef) ? result.attackerRef.Hash : 0;
                    events.FireGuardEvent(hash, liveAttackerHash, result.guardResult);
                }
                if (result.isKill)
                {
                    if (targetRef.IsValid) { events.FireResolvedDeath(death); }
                    else { events.FireCharacterDeath(hash, attack.attackerHash); }
                }
            }
            return result;
        }

        private static void ApplyJustGuardArmorBreak(SoACharaDataDic data, int attacker, float amount)
        {
            ref CharacterResources resources = ref data.GetResources(attacker);
            if (resources.currentHp <= 0) { return; }
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            float actionArmor = execution.EvaluateEffects(attacker).actionArmorValue;
            float before = actionArmor;
            float baseBefore = resources.currentArmor;
            HpArmorLogic.ApplyArmorBreak(ref resources.currentArmor, ref actionArmor, amount);
            ref CharacterDefenseState defense = ref data.GetDefenseState(attacker);
            if (actionArmor < before)
            {
                execution.ConsumeArmor(attacker, before - actionArmor);
                defense.actionArmorConsumed = execution.GetConsumedArmor(attacker);
            }
            if (resources.currentArmor < baseBefore) { defense.armorRecoveryTimer = defense.armorRecoveryDelay; }
        }

        internal static CompanionMpManager GetPeriodicDamageBarrier3D(ActorRef target)
        {
            SoACharaDataDic data = GameManager.Data;
            if (!target.IsValid || GameManager.Actors?.IsCurrent(target) != true
                || data == null || !data.TryGetValue(target.Hash, out _)
                || data.GetManaged(target.Hash) is not CharacterActor3D actor || actor == null || actor.Actor != target)
            {
                return null;
            }
            DamageReceiver receiver = actor.Damageable;
            if (receiver == null || receiver._character != actor)
            {
                return null;
            }

            return receiver.GetDamageBarrier(target, data.GetFlags(target.Hash).Feature);
        }

        private CompanionMpManager GetDamageBarrier(ActorRef target, CharacterFeature feature)
        {
            if (!target.IsValid) { return null; }
            return _companion3D != null && (feature & CharacterFeature.Companion) != 0
                ? _companion3D.GetDamageBarrier(target) : null;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
