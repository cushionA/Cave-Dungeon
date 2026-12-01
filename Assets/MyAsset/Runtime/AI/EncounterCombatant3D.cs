using Game.Core;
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
        [SerializeField, Min(0f), Tooltip("可視の直進弾に反応してガードする時間。0なら反応ガードを無効にする。")]
        private float projectileGuardDuration;
        [SerializeField, Tooltip("自己の観測値に基づく飛翔体ガードのルール。行動が未設定なら上の反応時間を使う。")]
        private AIMode projectileGuardPolicy;

        private CharacterActor3D _actor;
        private GameActionRuntime _projectileGuardActions;
        private long _projectileGuard;
        private AIObservedActionPolicy _guardPolicy;
        private AIObservationContext _guardObservation;

        internal CharacterActor3D Actor => _actor != null ? _actor : _actor = GetComponent<CharacterActor3D>();
        internal AttackInfo Attack => attack;
        internal float AttackRange => attackRange;
        internal bool PrefersFrontStation => prefersFrontStation;
        internal int AssignmentPriority => assignmentPriority;
        internal Transform Home => home;
        internal bool CanUseJumpLinks => canUseJumpLinks;

        internal bool HoldProjectileGuard(GameActionRuntime actions, LayerMask sightObstructions,
            long observationTick, bool hasOrder)
        {
            bool hasPolicy = projectileGuardPolicy.actions is { Length: > 0 };
            if (_projectileGuard == 0 && !hasPolicy && !(projectileGuardDuration > 0f)) { return false; }
            ActorRef owner = Actor.Actor;
            if (ReferenceEquals(_projectileGuardActions, actions) && _projectileGuard != 0
                && actions.Execution.TryGetInstance(_projectileGuard, out ActionExecution held) && held.ownerRef == owner)
            {
                return true;
            }

            _projectileGuardActions = null;
            _projectileGuard = 0;
            if (!owner.IsValid || GameManager.Data.GetDefenseState(owner.Hash).isGuarding
                || actions.IsPrimaryExecuting(owner.Hash))
            {
                return false;
            }

            float duration = projectileGuardDuration;
            if (hasPolicy && (hasOrder || !TrySelectGuardDuration(owner, observationTick, out duration))) { return false; }
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            if (!(duration > 0f) || projectiles == null
                || !projectiles.HasIncomingGuardableShot(Actor, duration, sightObstructions)
                || !actions.TrySetGuarding(owner.Hash, true, out long guard, duration) || guard == 0)
            {
                return false;
            }

            _projectileGuardActions = actions;
            _projectileGuard = guard;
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
    }
}
