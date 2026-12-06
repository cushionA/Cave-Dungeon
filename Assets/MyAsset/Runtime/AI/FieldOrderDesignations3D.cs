using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>ターゲット指示を受けた個体と敵の登録世代を保持する。</summary>
    internal sealed class FieldOrderDesignations3D
    {
        private readonly Dictionary<ActorRef, ActorRef> _targets = new();
        private readonly List<ActionExecution> _executions = new();

        internal bool Offer(CharacterActor3D actor, ActorRef target, bool pursuing, FieldOrderDesignations3D previous)
            => !Retain(actor.Actor, previous).IsValid && Offer(actor, target, pursuing);

        internal ActorRef Retain(ActorRef recipient, FieldOrderDesignations3D previous)
        {
            if (_targets.TryGetValue(recipient, out ActorRef retained)) { return retained; }
            if (previous != null && previous.TryGetTarget(recipient, out ActorRef current))
            {
                _targets.Add(recipient, current);
                return current;
            }
            return default;
        }

        internal bool Offer(CharacterActor3D actor, ActorRef target, bool pursuing)
        {
            ActorRef recipient = actor.Actor;
            if (pursuing || _targets.ContainsKey(recipient)) { return false; }
            GameManager.Actions.Execution.CopyActive(recipient.Hash, _executions);
            foreach (ActionExecution execution in _executions)
            {
                if (execution.ownerRef == recipient && (execution.definition.gameplay & (ActionGameplayFlags.Attack | ActionGameplayFlags.Cast)) != 0
                    && IsLiveOpponent(actor, execution.targetRef)) { return false; }
            }
            _targets.Add(recipient, target);
            return true;
        }

        internal bool TryGetTarget(ActorRef recipient, out ActorRef target) =>
            _targets.TryGetValue(recipient, out target) && MultiLockTargeting3D.TryGetActor(recipient, out var actor) && IsLiveOpponent(actor, target);

        internal bool ExceedsTargetLimit(ActorRef target, int limit)
        {
            int count = 0;
            foreach (ActorRef assigned in _targets.Values)
            {
                if (assigned == target && ++count > limit) { return true; }
            }
            return false;
        }

        private static bool IsLiveOpponent(CharacterActor3D actor, ActorRef target) =>
            MultiLockTargeting3D.TryGetActor(target, out var enemy)
            && actor.gameObject.scene.GetPhysicsScene() == enemy.gameObject.scene.GetPhysicsScene()
            && AttackTargetRules.CanAffect(actor.Actor, GameManager.Data.GetFlags(actor.Actor.Hash).Belong,
                target, GameManager.Data.GetFlags(target.Hash).Belong, AttackTargetRelation.Hostile);

        internal bool HasLivePair()
        {
            foreach (ActorRef recipient in _targets.Keys)
            {
                if (TryGetTarget(recipient, out _))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
