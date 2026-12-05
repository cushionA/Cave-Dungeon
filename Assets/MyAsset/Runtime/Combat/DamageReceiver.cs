using UnityEngine;
using UnityEngine.SceneManagement;
using Game.Core;

namespace Game.Runtime
{
    public class DamageReceiver : MonoBehaviour, IDamageable
    {
        private ManagedCharacter _character;
        private CompanionController3D _companion3D;
        private int _objectHash;
        private SituationalBonusConfig _bonusConfig = SituationalBonusConfig.Default;

        public int ObjectHash => _objectHash;
        public bool IsAlive => _character switch
        {
            BaseCharacter character when character != null => character.IsAlive,
            CharacterActor3D character when character != null => character.IsAlive,
            _ => false,
        };

        private void Awake()
        {
            _objectHash = gameObject.GetHashCode();
            _character = GetComponent<ManagedCharacter>();
        }

        private void Start()
        {
            if (_character == null)
            {
                _character = GetComponent<ManagedCharacter>();
            }
            if (_character is BaseCharacter character && character != null) { character.BindDamageReceiver(this); }
        }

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
            if (!GameManager.IsCharacterValid(hash))
            {
                return;
            }
            HitResolver.TickRecovery(ref GameManager.Data.GetVitals(hash),
                GameManager.Data.GetFlags(hash).ActState,
                ref GameManager.Data.GetDefenseState(hash), deltaTime);
        }

        public DamageResult ReceiveDamage(DamageData attack)
        {
            if (_character is not BaseCharacter character || character == null) { return default; }
            return ResolveDamage(attack, IsAttackFromFront(attack, character));
        }

        /// <summary>3Dで検出した接触から、コライダーと同じ物理ワールドの現行個体へダメージを渡す。</summary>
        internal DamageResult ReceiveDamage3D(DamageData attack, Vector3 origin,
            AttackPresentationCue presentation = default)
        {
            ActorRef attacker = attack.attackContext.Owner;
            if (attack.isProjectile || GameManager.Actors == null || !GameManager.Actors.IsCurrent(attacker)
                || GameManager.Data.GetManaged(attacker.Hash) is not CharacterActor3D source || source == null
                || source.Actor != attacker || !source.IsAlive)
            {
                return default;
            }

            return ResolveDamage3D(attack, origin, source.gameObject.scene.GetPhysicsScene(), presentation);
        }

        /// <summary>射手が消えた後も、発射時の攻撃入力と物理ワールドで飛翔体の命中を処理する。</summary>
        internal DamageResult ReceiveProjectileDamage3D(DamageData attack, Vector3 origin, PhysicsScene world,
            AttackPresentationCue presentation = default)
            => attack.isProjectile ? ResolveDamage3D(attack, origin, world, presentation) : default;

        /// <summary>爆心を攻撃の方向とし、起爆の原因になった個体の世代と陣営で爆風を解決する。</summary>
        internal DamageResult ReceiveExplosionDamage3D(DamageData attack, Vector3 origin, PhysicsScene world)
            => !attack.isProjectile ? ResolveDamage3D(attack, origin, world) : default;

        private DamageResult ResolveDamage3D(DamageData attack, Vector3 origin, PhysicsScene world,
            AttackPresentationCue presentation = default)
        {
            if (!attack.attackContext.IsCaptured || !world.IsValid() || !IsFinite(origin)
                || _character is not CharacterActor3D target || target == null || !target.IsAlive
                || target.Actor != attack.defenderRef || target.gameObject.scene.GetPhysicsScene() != world)
            {
                return default;
            }

            Scene scene = target.gameObject.scene;
            Vector3 hitPosition = target.Body.bounds.center;
            Vector3 toAttacker = origin - hitPosition;
            toAttacker.y = 0f;
            Vector3 facing = target.Motor.Facing;
            Vector2 horizontalAttackOffset = GuardJudgmentLogic.HorizontalAttackOffset3D(facing, toAttacker);
            Vector3 away = toAttacker.sqrMagnitude > 0.0001f ? -toAttacker.normalized
                : -Vector3.ProjectOnPlane(facing, Vector3.up).normalized;
            DamageResult result = ResolveDamage(attack, horizontalAttackOffset.y >= 0f, away, horizontalAttackOffset);
            if (result.defenderRef.IsValid && result.defenderRef == attack.defenderRef && presentation.IsConfigured)
            {
                AttackPresentation3D.Play(scene, hitPosition, Quaternion.identity, presentation);
            }
            return result;
        }

        private DamageResult ResolveDamage(DamageData attack, bool isAttackFromFront, Vector3 away = default,
            Vector2 horizontalAttackOffset = default)
        {
            int hash = ObjectHash;
            if (!GameManager.IsCharacterValid(hash))
            {
                return default;
            }
            ActorRegistry actors = GameManager.Actors;
            ActorRef targetRef = default;
            if (actors != null) { actors.TryGet(hash, out targetRef); }
            if (attack.defenderRef.IsValid && (actors == null || attack.defenderRef != targetRef)) { return default; }
            if (attack.attackerRef.IsValid && !attack.attackContext.IsCaptured
                && (actors == null || !actors.IsCurrent(attack.attackerRef))) { return default; }
            if (attack.attackContext.IsCaptured)
            {
                if (!CombatDataHelper.CanAffectTarget(attack.attackContext, targetRef,
                    GameManager.Data, actors)) { return default; }
                attack.attackContext.ApplyTo(ref attack, targetRef);
            }
            else if (attack.targetPolicy.overrideTargets)
            {
                // Explicit conditions on the legacy direct API must not bypass the shared rule.
                if (actors == null || !actors.TryGet(attack.attackerHash, out ActorRef source)
                    || !GameManager.IsCharacterValid(source.Hash)
                    || !AttackTargetRules.CanAffect(source, GameManager.Data.GetFlags(source.Hash).Belong,
                        targetRef, GameManager.Data.GetFlags(hash).Belong, attack.targetPolicy.Resolve()))
                { return default; }
            }

            SoACharaDataDic data = GameManager.Data;
            CompanionMpManager barrier = GetDamageBarrier(targetRef, data.GetFlags(hash).Feature);
            CharacterDefenseState defense = data.GetDefenseState(hash);
            defense.actionArmorConsumed = 0f;
            ActState previousState = data.GetFlags(hash).ActState;
            HitContext context = new HitContext
            {
                actionEffects = GameManager.Actions.Execution.EvaluateEffects(hash),
                targetEffects = data.GetStatusEffects(hash),
                attackerAttackMultiplier = attack.attackContext.IsCaptured ? attack.attackContext.AttackMultiplier
                    : GameManager.IsCharacterValid(attack.attackerHash)
                    ? data.GetStatusEffects(attack.attackerHash).AttackMultiplier : 1f,
                isAttackFromFront = isAttackFromFront,
                horizontalAttackOffset = horizontalAttackOffset,
                usesMpBarrier = barrier != null,
                currentTime = Time.time,
                bonusConfig = _bonusConfig,
            };

            float guardStatusCut;
            HitResolution resolution;
            {
                ref readonly CombatStats combat = ref data.GetCombatStats(hash);
                guardStatusCut = combat.guardStats.statusCut;
                resolution = HitResolver.Resolve(attack,
                    ref data.GetVitals(hash), in combat, ref data.GetFlags(hash),
                    ref defense, context);
            }
            if (resolution.ignored)
            {
                return resolution.result;
            }

            DamageResult result = resolution.result;
            result.attackerRef = attack.attackContext.IsCaptured ? attack.attackContext.Owner : attack.attackerRef;
            if (!result.attackerRef.IsValid && actors != null) { actors.TryGet(attack.attackerHash, out result.attackerRef); }
            result.defenderRef = targetRef;
            if (result.totalDamage > 0 && !result.isKill && _character is CharacterActor3D defender)
            {
                EncounterCombat3D.ReportReceivedDamage(defender, result.attackerRef);
            }
            GameManager.Actions.Execution.ConsumeArmor(hash, result.actionArmorDamage);
            defense.actionArmorConsumed = GameManager.Actions.Execution.GetConsumedArmor(hash);
            data.GetDefenseState(hash) = defense;
            if (result.totalDamage > 0)
            {
                barrier?.ApplyBarrierDamage(result.totalDamage);
            }
            if (!result.isKill && (!targetRef.IsValid || (actors != null && actors.IsCurrent(targetRef)))
                && !(previousState == ActState.Flinch && result.hitReaction == HitReaction.Flinch))
            {
                if (_character is CharacterActor3D spatial && result.hitReaction == HitReaction.Knockback)
                {
                    Vector3 velocity = away * Mathf.Abs(resolution.knockback.x) + Vector3.up * resolution.knockback.y;
                    GameManager.Actions.ReactKnockback3D(spatial, targetRef, velocity);
                }
                else { GameManager.Actions.React(hash, result.hitReaction); }
            }
            bool sameTarget = !targetRef.IsValid || (actors != null && actors.IsCurrent(targetRef));
            if (sameTarget && attack.attackContext.IsCaptured)
            {
                result.appliedEffect = GameManager.StatusEffects.ApplyApplications(
                    attack.attackContext, hash, result.guardResult, guardStatusCut);
            }
            else if (sameTarget)
            {
                result.appliedEffect = GameManager.StatusEffects.ApplyApplications(
                    attack.statusEffects, attack.attackerHash, hash, result.guardResult,
                    guardStatusCut, attack.equipmentStatusEffects);
            }

            GameEvents events = GameManager.Events;
            if (events != null)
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
                    if (targetRef.IsValid) { events.FireCharacterDeath(targetRef, result.attackerRef); }
                    else { events.FireCharacterDeath(hash, attack.attackerHash); }
                }
            }
            if (_character is BaseCharacter character && character != null && resolution.knockback.sqrMagnitude > 0f
                && (!targetRef.IsValid || (actors != null && actors.IsCurrent(targetRef))))
            {
                character.ApplyPhysicsImpulse(resolution.knockback);
            }
            return result;
        }

        internal static CompanionMpManager GetPeriodicDamageBarrier3D(ActorRef target)
        {
            SoACharaDataDic data = GameManager.Data;
            if (!target.IsValid || GameManager.Actors?.IsCurrent(target) != true
                || data == null || !data.TryGetValue(target.Hash, out _)
                || data.GetManaged(target.Hash) is not CharacterActor3D actor || actor == null || actor.Actor != target
                || actor.Damageable is not DamageReceiver receiver || receiver == null || receiver._character != actor)
            {
                return null;
            }

            return receiver.GetDamageBarrier(target, data.GetFlags(target.Hash).Feature);
        }

        private CompanionMpManager GetDamageBarrier(ActorRef target, CharacterFeature feature)
        {
            if (!target.IsValid) { return null; }
            if (_character is CompanionCharacter companion && companion != null)
            {
                return companion.AIController?.MpManager;
            }
            return _companion3D != null && (feature & CharacterFeature.Companion) != 0
                ? _companion3D.GetDamageBarrier(target) : null;
        }

        private static bool IsAttackFromFront(in DamageData attack, BaseCharacter character)
        {
            if (attack.knockbackForce.sqrMagnitude < 0.001f)
            {
                return true;
            }
            float facingX = character.transform.localScale.x >= 0f ? 1f : -1f;
            return facingX > 0f ? attack.knockbackForce.x < 0f : attack.knockbackForce.x > 0f;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
