using System;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class GameActionRuntime
    {
        private readonly CoopWarpLanding3D _counterLanding = new CoopWarpLanding3D();

        // 命中通知の中で新しい行動を再入させず、成立した一段だけを次の固定更新へ渡す。
        internal bool TryCounterMelee(CharacterActor3D player, CharacterActor3D attacker, long stanceId)
        {
            ActorRef actor = player.Actor;
            if (stanceId == 0 || !Execution.TryGetInstance(stanceId, out ActionExecution stance)
                || stance.ownerRef != actor || stance.phase != AnimationPhase.Active
                || !Execution.CanApplyExecutionEffects(stanceId)
                || !_catalog.TryGet(stance.definitionId, out ActionCatalog.Entry entry)
                || entry.counterStrikeId == 0 || player.Motor.HasPendingPlayerJump
                || !player.Motor.IsGrounded || _data.GetStatusEffects(actor.Hash).BlocksActions
                || _data.GetStatusEffects(actor.Hash).BlocksMovement
                || AttackTargetRules.GetRelation(_data.GetFlags(actor.Hash).Belong,
                    _data.GetFlags(attacker.Actor.Hash).Belong, actor == attacker.Actor) != AttackTargetRelation.Hostile
                || !_counterLanding.TryFind(player, attacker, true, out Pose pose)) { return false; }

            Execution.Queue(new ActionRequest
            {
                ownerHash = actor.Hash, ownerRef = actor, definitionId = entry.counterStrikeId,
                sourceInstanceId = stanceId, targetHash = attacker.Actor.Hash, targetRef = attacker.Actor,
                speedMultiplier = 1f, chargeMultiplier = 1f, techniqueHand = stance.techniqueHand,
            });
            if (!Execution.HasPendingFrom(stanceId)) { return false; }
            if (!Execution.Complete(stanceId))
            {
                Execution.CancelPendingFrom(stanceId);
                return false;
            }
            ExpeditionSavePoint3D.PlaceKnight(player, pose.position, pose.rotation);
            return true;
        }

        // 実際に足が通った区間だけを一度ずつ斬る。向き・距離はロック対象や予定移動量に依存しない。
        internal void SweepTravel(CharacterActor3D owner, in ActionExecution action, Vector3 start)
        {
            if (!_combat.TryGetValue(action.instanceId, out CombatExecution combat)
                || combat.repeat3D == null || owner.Actor != action.ownerRef) { return; }
            SpatialRepeat sweep = combat.repeat3D;
            Vector3 end = owner.Body.bounds.center;
            Vector3 step = Vector3.ProjectOnPlane(end - start, Vector3.up);
            float distance = step.magnitude;
            if (distance < 0.0001f) { return; }

            Vector3 forward = step / distance;
            AttackProfile3D profile = combat.attack3D;
            Vector3 half = profile.halfExtents;
            half.z = distance * .5f;
            Vector3 center = (start + end) * .5f;
            PhysicsScene world = sweep.world;
            int count;
            while (true)
            {
                count = world.OverlapBox(center, half, _spatialOverlaps, Quaternion.LookRotation(forward),
                    profile.targetLayers, QueryTriggerInteraction.Ignore);
                if (count < _spatialOverlaps.Length) { break; }
                Array.Resize(ref _spatialOverlaps, _spatialOverlaps.Length * 2);
            }
            for (int i = 0; i < count; i++)
            {
                if (!Execution.CanApplyExecutionEffects(action.instanceId) || owner == null
                    || owner.Actor != sweep.context.Owner || !owner.IsAlive) { break; }
                Collider hit = _spatialOverlaps[i];
                _spatialOverlaps[i] = null;
                if (hit == null || !GameManager.TryGetCharacterCollider(hit, out ActorRef id)
                    || !GameManager.TryGetTargetSpatial(id, out _, out _, out ActorBody3D body)
                    || _data.GetManaged(id.Hash) is not CharacterActor3D target
                    || !CanHit3D(target, world, profile.targetLayers, sweep.context)) { continue; }
                Vector3 offset = body.center - start;
                float along = Vector3.Dot(offset, forward);
                if (along < 0f || along > distance) { continue; }
                Vector3 origin = start + forward * along;
                Vector3 toTarget = body.center - origin;
                if (toTarget.sqrMagnitude > 0f && world.Raycast(origin, toTarget.normalized, toTarget.magnitude,
                    profile.obstructionLayers, QueryTriggerInteraction.Ignore)) { continue; }
                if (sweep.hits.TryRegisterHit(id, action.phaseElapsed))
                {
                    ApplyHit3D(target, combat.attack, sweep.context, origin);
                }
            }
        }
    }
}
