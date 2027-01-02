using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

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
            PhysicsScene world = actor.gameObject.scene.GetPhysicsScene();
            GameManager.Actions.Execution.CopyActive(recipient.Hash, _executions);
            foreach (ActionExecution execution in _executions)
            {
                if (execution.ownerRef == recipient && (execution.definition.gameplay & (ActionGameplayFlags.Attack | ActionGameplayFlags.Cast)) != 0
                    && IsLiveOpponent(recipient, world, execution.targetRef)) { return false; }
            }
            _targets.Add(recipient, target);
            return true;
        }

        internal bool TryGetTarget(ActorRef recipient, out ActorRef target) =>
            _targets.TryGetValue(recipient, out target)
            && GameManager.TryGetTargetSpatial(recipient, out _, out ActorMotion3D motion, out _)
            && GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene world)
            && IsLiveOpponent(recipient, world, target);

        internal int CountLiveFor(ActorRef target)
        {
            int count = 0;
            foreach (ActorRef recipient in _targets.Keys)
            {
                if (TryGetTarget(recipient, out ActorRef assigned) && assigned == target) { count++; }
            }
            return count;
        }

        internal bool ExceedsTargetLimit(ActorRef target, int limit)
        {
            int count = 0;
            foreach (ActorRef assigned in _targets.Values)
            {
                if (assigned == target && ++count > limit) { return true; }
            }
            return false;
        }

        private static bool IsLiveOpponent(ActorRef actor, PhysicsScene world, ActorRef target) =>
            GameManager.TryGetTargetSpatial(target, out _, out ActorMotion3D motion, out _)
            && GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene targetWorld)
            && world == targetWorld
            && AttackTargetRules.CanAffect(actor, GameManager.Data.GetFlags(actor.Hash).Belong,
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
