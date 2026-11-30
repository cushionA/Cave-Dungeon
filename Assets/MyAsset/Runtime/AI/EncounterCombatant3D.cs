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

        private CharacterActor3D _actor;
        private GameActionRuntime _projectileGuardActions;
        private long _projectileGuard;

        internal CharacterActor3D Actor => _actor != null ? _actor : _actor = GetComponent<CharacterActor3D>();
        internal AttackInfo Attack => attack;
        internal float AttackRange => attackRange;
        internal bool PrefersFrontStation => prefersFrontStation;
        internal int AssignmentPriority => assignmentPriority;
        internal Transform Home => home;
        internal bool CanUseJumpLinks => canUseJumpLinks;

        internal bool HoldProjectileGuard(GameActionRuntime actions, LayerMask sightObstructions)
        {
            if (_projectileGuard == 0 && !(projectileGuardDuration > 0f)) { return false; }
            ActorRef owner = Actor.Actor;
            if (ReferenceEquals(_projectileGuardActions, actions) && _projectileGuard != 0
                && actions.Execution.TryGetInstance(_projectileGuard, out ActionExecution held) && held.ownerRef == owner)
            {
                return true;
            }

            _projectileGuardActions = null;
            _projectileGuard = 0;
            if (!(projectileGuardDuration > 0f) || !owner.IsValid
                || GameManager.Data.GetDefenseState(owner.Hash).isGuarding || actions.IsPrimaryExecuting(owner.Hash))
            {
                return false;
            }
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            if (projectiles == null || !projectiles.HasIncomingGuardableShot(Actor, projectileGuardDuration, sightObstructions)
                || !actions.TrySetGuarding(owner.Hash, true, out long guard, projectileGuardDuration) || guard == 0)
            {
                return false;
            }

            _projectileGuardActions = actions;
            _projectileGuard = guard;
            return true;
        }
    }
}
