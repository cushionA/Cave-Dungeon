using System.Collections.Generic;
using Game.Core;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>召喚種や敵の作戦を設定し、遭遇の固定更新から身体を動かす。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed class EncounterCombatant3D : MonoBehaviour
    {
        [SerializeField] private AttackInfo attack;
        [SerializeField, Min(0.1f)] private float attackRange = 1.8f;
        [SerializeField] private bool prefersFrontStation;
        [SerializeField] private int assignmentPriority;
        [SerializeField] private Transform home;
        [SerializeField] private bool canUseJumpLinks;
        [SerializeField, Min(0f), Tooltip("可視の脅威に反応してガードする時間。0なら反応ガードを無効にする。")]
        private float projectileGuardDuration;
        [SerializeField, Tooltip("自己の観測値に基づく飛翔体ガードのルール。行動が未設定なら上の反応時間を使う。")]
        private AIMode projectileGuardPolicy;
        [SerializeField, Tooltip("自身を明示標的にした可視の近接予備動作にも反応する。")]
        private bool guardVisibleMeleeWindup;

        private CharacterActor3D _actor;
        private GameActionRuntime _reactiveGuardActions;
        private long _reactiveGuard;
        private AIObservedActionPolicy _guardPolicy;
        private AIObservationContext _guardObservation;

        internal CharacterActor3D Actor => _actor != null ? _actor : _actor = GetComponent<CharacterActor3D>();
        internal AttackInfo Attack => attack;
        internal float AttackRange => attackRange;
        internal bool PrefersFrontStation => prefersFrontStation;
        internal int AssignmentPriority => assignmentPriority;
        internal Transform Home => home;
        internal bool CanUseJumpLinks => canUseJumpLinks;

        internal bool ObservesMeleeWindup => guardVisibleMeleeWindup
            && projectileGuardDuration > 0f && float.IsFinite(projectileGuardDuration);

        internal bool HoldReactiveGuard(GameActionRuntime actions, LayerMask sightObstructions,
            IReadOnlyList<(ActorRef target, AIObservedAttackWindup3D windup)> targetedMeleeWindups,
            long observationTick, bool hasOrder)
        {
            bool hasPolicy = projectileGuardPolicy.actions is { Length: > 0 };
            if (_reactiveGuard == 0 && !hasPolicy && !(projectileGuardDuration > 0f)) { return false; }
            ActorRef owner = Actor.Actor;
            if (ReferenceEquals(_reactiveGuardActions, actions) && _reactiveGuard != 0
                && actions.Execution.TryGetInstance(_reactiveGuard, out ActionExecution held) && held.ownerRef == owner)
            {
                return true;
            }

            _reactiveGuardActions = null;
            _reactiveGuard = 0;
            if (!owner.IsValid || GameManager.Data.GetDefenseState(owner.Hash).isGuarding
                || actions.IsPrimaryExecuting(owner.Hash))
            {
                return false;
            }

            float duration = projectileGuardDuration;
            bool projectileAllowed = !hasPolicy || (!hasOrder && TrySelectGuardDuration(owner, observationTick, out duration));
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            bool incoming = projectileAllowed && duration > 0f && projectiles != null
                && projectiles.HasIncomingGuardableShot(Actor, duration, sightObstructions);
            if (!incoming && ObservesMeleeWindup && HasCurrentMeleeWindup(actions, owner, targetedMeleeWindups))
            {
                incoming = true;
                duration = projectileGuardDuration;
            }
            if (!incoming || !actions.TrySetGuarding(owner.Hash, true, out long guard, duration) || guard == 0)
            {
                return false;
            }

            _reactiveGuardActions = actions;
            _reactiveGuard = guard;
            return true;
        }

        private bool TrySelectGuardDuration(ActorRef owner, long observationTick, out float duration)
        {
            duration = 0f;
            if (!GameManager.Actors.IsCurrent(owner)) { return false; }

            _guardPolicy ??= new AIObservedActionPolicy(projectileGuardPolicy);
            _guardObservation ??= new AIObservationContext();
            _guardObservation.BeginSnapshot(observationTick, Time.fixedTime);
            var data = GameManager.Data;
            _guardObservation.AddActor(AIActorObservation.Capture(owner, data.GetVitals(owner.Hash),
                data.GetCombatStats(owner.Hash), data.GetFlags(owner.Hash)));
            if (!_guardPolicy.TryChoose(_guardObservation, owner, out ActionSlot slot)) { return false; }

            ActionCommand command = ActionCommand.FromLegacySlot(slot);
            if (command.kind != ActionCommandKind.Guard) { return false; }
            duration = command.sustained.duration;
            return true;
        }

        private bool HasCurrentMeleeWindup(GameActionRuntime actions, ActorRef owner,
            IReadOnlyList<(ActorRef target, AIObservedAttackWindup3D windup)> targetedMeleeWindups)
        {
            CharacterActor3D receiver = Actor;
            PhysicsScene world = receiver.gameObject.scene.GetPhysicsScene();
            GuardDirection direction = GameManager.Data.GetCombatStats(owner.Hash).guardStats.guardDirection;
            CharacterBelong faction = GameManager.Data.GetFlags(owner.Hash).Belong;
            foreach (var (target, windup) in targetedMeleeWindups)
            {
                if (target != owner || !actions.Execution.TryGetInstance(windup.ExecutionId, out ActionExecution action)
                    || action.ownerRef != windup.Source || action.targetRef != owner || action.phase != AnimationPhase.Anticipation
                    || !MultiLockTargeting3D.TryGetActor(windup.Source, out CharacterActor3D source)
                    || source.gameObject.scene.GetPhysicsScene() != world
                    || AttackTargetRules.GetRelation(faction, GameManager.Data.GetFlags(windup.Source.Hash).Belong, false)
                        != AttackTargetRelation.Hostile)
                {
                    continue;
                }

                Vector3 offset = source.Body.bounds.center - receiver.Body.bounds.center;
                offset.y = 0f;
                if (GuardJudgmentLogic.IsGuardDirectionValid(direction, Vector3.Dot(receiver.Motor.Facing, offset) >= 0f))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
