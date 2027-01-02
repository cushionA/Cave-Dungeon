using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class EncounterCombat3D
    {
        private struct InterruptRequest
        {
            public ActorRef requester;
            public ActorRef guard;
            public ActorRef threat;
            public long incoming;
            public long strike;
            public double deadline;
            public bool hit;
            public bool takenOver;

            public readonly bool Holds(ActorRef actor)
                => incoming != 0 && (actor == guard || actor == requester && !takenOver);
        }

        private InterruptRequest _interrupt;
        private bool HasInterruptPair => interruptRequester != null && interruptGuard != null && interruptRequester != interruptGuard;

        private void PreferReachableStun(EncounterCombatant3D member, CharacterBelong faction, GameActionRuntime actions,
            ref EncounterSighting3D best)
        {
            CharacterActor3D actor = member.Actor;
            ActorRef owner = actor.Actor;
            AttackInfo attack = member.Attack;
            float recovery = actions.FirstStrikeDelay(owner.Hash);
            float windup = attack.GetMotion().preMotionDuration;
            float earliest = float.PositiveInfinity;
            foreach (EncounterSighting3D report in _observation.KnownTargetsFor(faction))
            {
                float window = _observation.StunRemaining(report.Target) - Time.fixedDeltaTime;
                if (report.ObservationTick != _observation.Tick || !(window > recovery + windup)
                    || !_observation.CanUseReport(owner, report) || !TargetAtReport(report)
                    || _attackSlots.IsTargetReservedByOther(report.Target, owner)) { continue; }

                float distance = Vector3.Distance(actor.Motor.FeetPosition, report.Position);
                float approach = 0f;
                if (distance > member.AttackRange)
                {
                    approach = approachWaypoints?.Length > 0
                        ? _approachRoutes.EstimateTravel(actor, report, member.AttackRange, approachWaypoints,
                            ApproachLinks(member), approachGroundLayers, obstructionLayers)
                        : (distance - member.AttackRange) / actor.Motor.MoveSpeed;
                }
                float flight = 0f;
                if (attack.attack3D.shape == AttackShape3D.Projectile)
                {
                    if (!attack.projectileInfo.spawnAtTarget)
                    {
                        flight = Mathf.Min(distance, member.AttackRange) / attack.projectileInfo.speed;
                    }
                    if (!(flight <= attack.projectileInfo.lifetime)) { continue; }
                    flight += attack.projectileInfo.appearDelay + attack.projectileInfo.moveStartDelay;
                }
                if (AIFirstStrikeTiming.CanLandBefore(recovery, approach, windup, flight, window, out float strike)
                    && strike < earliest)
                {
                    earliest = strike;
                    best = report;
                }
            }
        }

        private void UpdateInterrupt(GameActionRuntime actions, MissionAttackSlots3D slots)
        {
            if (!HasInterruptPair || !_activeCombatants.Contains(interruptRequester)
                || _orders.ContainsKey((Faction(interruptRequester.Actor), interruptRequester.Actor.OrderTeam)))
            {
                _interrupt = default;
                return;
            }

            ActorRef caller = interruptRequester.Actor.Actor;
            if (_interrupt.incoming != 0)
            {
                if (_interrupt.requester == caller && actions.Execution.TryGetInstance(_interrupt.incoming, out ActionExecution incoming)
                    && incoming.phase == AnimationPhase.Anticipation && incoming.ownerRef == _interrupt.threat
                    && incoming.targetRef == caller && _observation.KnowsTarget(caller, _interrupt.threat))
                {
                    ContinueInterrupt(actions, slots, incoming);
                    return;
                }
                _interrupt = default;
            }

            if (!_activeCombatants.Contains(interruptGuard) || Faction(interruptRequester.Actor) != Faction(interruptGuard.Actor)
                || interruptRequester.Attack == null || interruptGuard.Attack == null || !(interruptTimeout > 0f)) { return; }
            foreach (var (target, windup) in _targetedMeleeWindups)
            {
                if (target != caller || !actions.Execution.TryGetInstance(windup.ExecutionId, out ActionExecution incoming)
                    || incoming.ownerRef != windup.Source || incoming.targetRef != caller
                    || incoming.phase != AnimationPhase.Anticipation) { continue; }

                float remaining = incoming.definition.anticipationDuration - incoming.phaseElapsed;
                float takeover = remaining - interruptRequester.Attack.GetMotion().preMotionDuration - 2f * Time.fixedDeltaTime;
                ActorRef guard = interruptGuard.Actor.Actor;
                if (!(takeover > 0f) || interruptGuard.Attack.GetMotion().preMotionDuration >= remaining
                    || !TryInterruptStrike(interruptGuard, windup.Source, actions, slots, out long strike)
                    || !CanDriveAttempt(slots)) { continue; }
                _interrupt = new InterruptRequest
                {
                    requester = caller, guard = guard, threat = windup.Source,
                    incoming = windup.ExecutionId, strike = strike,
                    deadline = Time.fixedTimeAsDouble + Mathf.Min(interruptTimeout, takeover),
                };
                return;
            }
        }

        private void ContinueInterrupt(GameActionRuntime actions, MissionAttackSlots3D slots, in ActionExecution incoming)
        {
            if (_interrupt.hit || _interrupt.takenOver) { return; }
            if (actions.Execution.TryGetInstance(_interrupt.strike, out ActionExecution guardAction)
                && guardAction.ownerRef == _interrupt.guard && guardAction.targetRef == _interrupt.threat)
            {
                if (guardAction.phase == AnimationPhase.Recovery)
                {
                    slots.ReleaseMissedInterrupt(guardAction);
                }
                else
                {
                    if (Time.fixedTimeAsDouble < _interrupt.deadline && _activeCombatants.Contains(interruptGuard)
                        && interruptGuard.Actor.Actor == _interrupt.guard) { return; }
                    actions.Execution.Cancel(_interrupt.strike, true);
                }
            }
            if (!CanDriveAttempt(slots) || _interrupt.incoming != incoming.instanceId
                || interruptRequester.Attack == null || _orders.ContainsKey((Faction(interruptRequester.Actor), interruptRequester.Actor.OrderTeam))) { return; }
            float remaining = incoming.definition.anticipationDuration - incoming.phaseElapsed;
            if (remaining <= interruptRequester.Attack.GetMotion().preMotionDuration + Time.fixedDeltaTime)
            {
                _interrupt = default;
                return;
            }
            if (TryInterruptStrike(interruptRequester, _interrupt.threat, actions, slots, out _)
                && _interrupt.incoming == incoming.instanceId) { _interrupt.takenOver = true; }
        }

        private bool TryInterruptStrike(EncounterCombatant3D member, ActorRef threat, GameActionRuntime actions,
            MissionAttackSlots3D slots, out long strike)
        {
            strike = 0;
            CharacterActor3D actor = member.Actor;
            ActorRef owner = actor.Actor;
            if (member.Attack == null || member.Attack.attack3D.shape != AttackShape3D.Melee
                || !actor.Motor.IsGrounded || actor.Motor.IsGuarding || IsMovementBlocked(owner, actions)
                || actions.IsPrimaryExecuting(owner.Hash) || slots.IsTargetReserved(threat)
                || !_observation.TryChooseSighting(owner, threat, out EncounterSighting3D report)
                || report.ObservationTick != _observation.Tick || !TargetAtReport(report)) { return false; }
            var geometry = new MissionAttackSlots3D.ObservedGeometry(actor.Motor.Ground.Surface, member.AttackRange, sightRange);
            if (!geometry.IsCurrent(actor, threat)) { return false; }
            Vector3 facing = Horizontal(report.Position - actor.Motor.FeetPosition);
            if (facing.sqrMagnitude > 0.001f) { actor.transform.rotation = Quaternion.LookRotation(facing); }
            return slots.TryExecute(actor, threat, member.Attack, out strike, allowDetonation: false, geometry: geometry);
        }
    }
}
