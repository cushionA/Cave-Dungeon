using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class EncounterCombat3D
    {
        internal enum ManeuverKind { Search, Escort, Flank, AbandonFlank }

        internal readonly struct Maneuver
        {
            internal readonly ManeuverKind kind;
            internal readonly ActorRef ally;
            internal readonly EncounterSighting3D report;
            internal readonly Vector3 destination;
            internal readonly double deadline;

            internal Maneuver(ManeuverKind kind, ActorRef ally, in EncounterSighting3D report,
                Vector3 destination, double deadline)
            {
                this.kind = kind;
                this.ally = ally;
                this.report = report;
                this.destination = destination;
                this.deadline = deadline;
            }
        }

        private readonly Dictionary<ActorRef, Maneuver> _maneuvers = new();

        internal bool TryGetManeuver(ActorRef owner, out Maneuver plan) => _maneuvers.TryGetValue(owner, out plan);

        private bool TryManeuver(EncounterCombatant3D member, CharacterActor3D actor,
            bool observed, EncounterSighting3D report, GameActionRuntime actions, out Vector3 step, out bool leap)
        {
            step = Vector3.zero;
            leap = false;
            ActorRef owner = actor.Actor;
            if (actions.IsPrimaryExecuting(owner.Hash) || actor.Motor.IsGuarding) { return false; }
            _maneuvers.TryGetValue(owner, out Maneuver previous);
            CharacterActor3D leader = member.EscortTarget;
            if (leader != null && leader != actor && IsRegisteredParticipant(leader)
                && _observation.CanShareSquad(owner, leader.Actor))
            {
                if (!observed) { observed = TryGetApproachReport(owner, out report); }
                bool confirmed = observed && report.ObservationTick == _observation.Tick
                    && report.Evidence != EncounterEvidence3D.Sound;
                if (!confirmed)
                {
                    DriveSearchOrReturn(member, leader, observed, report, previous, out step, out leap);
                    return true;
                }
            }

            if (observed && report.ObservationTick == _observation.Tick && report.Evidence != EncounterEvidence3D.Sound
                && member.FlankSeconds > 0f && member.Attack != null && member.Attack.attack3D.shape == AttackShape3D.Melee
                && member.Home == null && !member.PrefersFrontStation && actor.Motor.IsGrounded
                && _observation.TryFindGuardFocus(owner, report, out ActorRef ally, out Vector3 facing))
            {
                return TryFlank(member, report, previous, ally, facing, out step);
            }
            _maneuvers.Remove(owner);
            return false;
        }

        private void DriveSearchOrReturn(EncounterCombatant3D member, CharacterActor3D leader,
            bool observed, in EncounterSighting3D report, in Maneuver previous, out Vector3 step, out bool leap)
        {
            CharacterActor3D actor = member.Actor;
            ActorRef owner = actor.Actor;
            step = Vector3.zero;
            leap = false;
            bool continuing = previous.ally == leader.Actor && previous.report.Target == report.Target;
            bool continuousSound = report.Evidence == EncounterEvidence3D.Sound
                && report.ObservationTick <= previous.report.ObservationTick + 1;
            bool completed = previous.kind == ManeuverKind.Escort && previous.ally == leader.Actor
                && ((continuing && (previous.report.ObservationTick >= report.ObservationTick || continuousSound))
                    || (actor.Motor.FeetPosition - leader.Motor.FeetPosition).sqrMagnitude > 1.5f * 1.5f);
            double now = Time.fixedTimeAsDouble;
            double deadline = continuing && previous.kind == ManeuverKind.Search ? previous.deadline : now + member.SearchSeconds;
            EncounterJumpLink3D[] links = ApproachLinks(member);
            if (observed && !completed && now < deadline && !CloseTo(actor.Motor.FeetPosition, report.Position))
            {
                _maneuvers[owner] = new Maneuver(ManeuverKind.Search, leader.Actor, report, report.Position, deadline);
                if (approachWaypoints?.Length > 0)
                {
                    if (_approachRoutes.TryPrepare(actor, report, 0.4f, approachWaypoints, links, approachGroundLayers,
                        obstructionLayers, out EncounterApproachRoutes3D.Decision path, investigateReport: true))
                    {
                        _approachRoutes.TryFollow(actor, report.Target, path, links != null, approachGroundLayers,
                            obstructionLayers, out step, out leap);
                    }
                }
                else
                {
                    step = EncounterApproachRoutes3D.WalkStepTowardPoint(actor, report.Position, 0f, approachGroundLayers, obstructionLayers);
                }
                return;
            }

            _maneuvers[owner] = new Maneuver(ManeuverKind.Escort, leader.Actor, report, leader.Motor.FeetPosition, 0d);
            step = _approachRoutes.ReturnToEscort(actor, leader, 1.5f, approachWaypoints ?? Array.Empty<Transform>(),
                links, approachGroundLayers, obstructionLayers, out leap);
        }

        private bool TryFlank(EncounterCombatant3D member, in EncounterSighting3D report, in Maneuver previous,
            ActorRef ally, Vector3 facing, out Vector3 step)
        {
            step = Vector3.zero;
            CharacterActor3D actor = member.Actor;
            ActorRef owner = actor.Actor;
            Vector3 offset = Horizontal(actor.Motor.FeetPosition - report.Position);
            GuardStats guard = GameManager.Data.GetCombatValues(report.Target.Hash).guardStats;
            if (guard.guardDirection != GuardDirection.Front || offset.sqrMagnitude > 25f
                || !GuardJudgmentLogic.CanGuardFrom3D(guard, facing, offset))
            {
                _maneuvers.Remove(owner);
                return false;
            }
            bool continuing = previous.ally == ally && previous.report.Target == report.Target
                && previous.kind is ManeuverKind.Flank or ManeuverKind.AbandonFlank;
            double now = Time.fixedTimeAsDouble;
            double deadline = continuing ? previous.deadline : now + member.FlankSeconds;
            Vector3 side = new(-facing.z, 0f, facing.x);
            if (Vector3.Dot(offset, side) < 0f) { side = -side; }
            Vector3 destination = report.Position + (side * 0.78f - facing * 0.4f) * member.AttackRange;
            if (now >= deadline || continuing && previous.kind == ManeuverKind.AbandonFlank
                || GuardJudgmentLogic.CanGuardFrom3D(guard, facing, destination - report.Position)
                || !EncounterApproachRoutes3D.TryGetDirectWalkDestination(actor, destination, approachGroundLayers,
                    obstructionLayers, out Vector3 floor))
            {
                _maneuvers[owner] = new Maneuver(ManeuverKind.AbandonFlank, ally, report, report.Position, deadline);
                return false;
            }
            _maneuvers[owner] = new Maneuver(ManeuverKind.Flank, ally, report, floor, deadline);
            step = EncounterApproachRoutes3D.WalkStepTowardPoint(actor, floor, 0f, approachGroundLayers, obstructionLayers);
            return true;
        }
    }
}
