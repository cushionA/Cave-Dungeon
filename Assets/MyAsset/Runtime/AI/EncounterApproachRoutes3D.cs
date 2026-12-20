using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>対象に近づくため、既存の歩行モーターで到達できる範囲内の地点を選ぶ。</summary>
    internal sealed class EncounterApproachRoutes3D
    {
        internal const int k_MaxWaypoints = 12;
        private const float k_MaxSegment = 12f;
        private const float k_MaxDirectApproach = 16f;
        private const float k_DirectFollowProbeDistance = 1f;
        private const float k_FloorTolerance = 0.2f;
        private const float k_FloorProbeSpacing = 0.3f;
        private const float k_WaypointArrival = 0.12f;
        private const float k_TargetDrift = 0.35f;
        private const float k_RetryDelay = 0.25f;
        private const float k_StallTime = 0.5f;
        private const int k_MaxJumpLinks = 12;
        private const int k_JumpArcSamples = 16;
        private const float k_LandingTolerance = 0.24f;
        private const float k_FailedJumpCooldown = 1f;
        private const float k_ClimbClearance = 0.12f;
        private const float k_MaxClimbReach = 1.4f;

        internal readonly struct Decision
        {
            public ActorRef Owner { get; }
            public ActorRef Target { get; }
            public long ObservationTick { get; }
            public Vector3 ObservedTargetPosition { get; }
            public ulong RouteId { get; }
            public Vector3 ArrivalPoint { get; }
            public float TravelSeconds { get; }
            internal bool InvestigatesReport { get; }
            internal Collider ReportedGround { get; }

            internal Decision(ActorRef owner, ActorRef target, long observationTick, Vector3 observedTargetPosition, ulong routeId,
                Vector3 arrivalPoint, float travelSeconds, bool investigatesReport, Collider reportedGround)
            {
                Owner = owner;
                Target = target;
                ObservationTick = observationTick;
                ObservedTargetPosition = observedTargetPosition;
                RouteId = routeId;
                ArrivalPoint = arrivalPoint;
                TravelSeconds = travelSeconds;
                InvestigatesReport = investigatesReport;
                ReportedGround = reportedGround;
            }
        }

        private readonly struct ObservedTarget
        {
            public readonly ActorRef actor;
            public readonly long tick;
            public readonly Vector3 feet;
            public readonly Vector3 center;
            public readonly bool investigatesReport;
            public readonly Collider reportedGround;

            public ObservedTarget(ActorRef actor, long tick, Vector3 feet, Vector3 center, bool investigatesReport = false, Collider reportedGround = null)
            {
                this.actor = actor;
                this.tick = tick;
                this.feet = feet;
                this.center = center;
                this.investigatesReport = investigatesReport;
                this.reportedGround = reportedGround;
            }
        }

        private readonly struct JumpArc
        {
            public readonly Vector3 landing;
            public readonly float duration;
            public readonly float groundSpeed;

            public JumpArc(Vector3 landing, float duration, float groundSpeed)
            {
                this.landing = landing;
                this.duration = duration;
                this.groundSpeed = groundSpeed;
            }
        }

        private sealed class Route
        {
            public readonly Vector3[] steps = new Vector3[k_MaxWaypoints + 1];
            public readonly EncounterJumpLink3D[] jumpSteps = new EncounterJumpLink3D[k_MaxWaypoints + 1];
            public readonly float[] remainingCost = new float[k_MaxWaypoints + 1];
            public ulong id;
            public Scene scene;
            public ActorRef target;
            public AttackTargetRelation relation;
            public Vector3 plannedTargetPosition;
            public int next = -1;
            public float retryAt;
            public float stalledTime;
            public float bestDistance;
            public EncounterJumpLink3D failedJump;
            public float failedJumpUntil;
            public JumpArc arc;
            public float flightDeadline;
            public bool airborne;
            public bool interrupted;
            public bool unreachable;
            public bool operation;
            public Route candidate;
            public Dictionary<ActorRef, (Vector3 position, float retryAt)> failedCandidates;

            public void ResetProgress()
            {
                stalledTime = 0f;
                bestDistance = float.PositiveInfinity;
            }
        }

        private readonly Dictionary<ActorRef, Route> _routes = new();
        private readonly List<ActorRef> _retired = new();
        private readonly List<ActorRef> _retiredCandidates = new();
        private readonly Vector3[] _nodes = new Vector3[k_MaxWaypoints + 1];
        private readonly Transform[] _markers = new Transform[k_MaxWaypoints + 1];
        private readonly EncounterJumpLink3D[] _jumps = new EncounterJumpLink3D[k_MaxWaypoints + 1];
        private readonly float[] _costs = new float[k_MaxWaypoints + 1];
        private readonly int[] _previous = new int[k_MaxWaypoints + 1];
        private readonly bool[] _settled = new bool[k_MaxWaypoints + 1];
        private readonly Collider[] _overlaps = new Collider[8];
        private RaycastHit[] _landingArcHits = new RaycastHit[8];
        private long _observationTick;
        private bool _generateTraversalLinks;
        private Route _forecast;
        private ActorRef _observedExternalKnight;
        private ulong _nextRouteId;

        internal void Remove(ActorRef owner) => _routes.Remove(owner);

        /// <summary>操作地点へ向かう経路だけを捨てる。跳躍中は着地まで残す。</summary>
        internal void DropOperationRoute(ActorRef owner)
        {
            if (_routes.TryGetValue(owner, out Route route) && route.operation && !route.airborne) { _routes.Remove(owner); }
        }

        internal void Release(ActorRef owner)
        {
            if (_routes.TryGetValue(owner, out Route route)) { HandOffJump(owner, route); }
            _routes.Remove(owner);
        }

        internal void HandOffCurrentJumps()
        {
            foreach (KeyValuePair<ActorRef, Route> item in _routes) { HandOffJump(item.Key, item.Value); }
            _routes.Clear();
        }

        private static void HandOffJump(ActorRef owner, Route route)
        {
            if (route.airborne && MultiLockTargeting3D.TryGetActor(owner, out CharacterActor3D actor))
            {
                CharacterMotor3D motor = actor.Motor;
                if (motor != null)
                {
                    motor.FinishDetachedEncounterJump(actor, route.arc.landing, route.arc.groundSpeed,
                        route.flightDeadline, route.interrupted || route.jumpSteps[route.next].ClimbOnly || !HasActiveLandingSurface(route));
                }
            }
        }

        internal void BeginObservation(long tick, List<ActorRef> participants, ActorRef externalKnight = default,
            bool generateTraversalLinks = false)
        {
            _generateTraversalLinks = generateTraversalLinks;
            _observationTick = tick;
            _observedExternalKnight = externalKnight.IsValid && participants.Contains(externalKnight) ? externalKnight : default;
            foreach (var item in _routes)
            {
                if (!participants.Contains(item.Key)) { _retired.Add(item.Key); }
                else if (item.Value.failedCandidates is { } failures)
                {
                    foreach (ActorRef target in failures.Keys)
                    {
                        if (!participants.Contains(target)) { _retiredCandidates.Add(target); }
                    }
                    foreach (ActorRef target in _retiredCandidates) { failures.Remove(target); }
                    _retiredCandidates.Clear();
                }
            }
            foreach (ActorRef owner in _retired) { Release(owner); }
            _retired.Clear();
        }

        internal bool TryPrepare(CharacterActor3D actor, in EncounterSighting3D sighting, float attackRange,
            Transform[] waypoints, EncounterJumpLink3D[] jumpLinks, LayerMask groundLayers, LayerMask blockers, out Decision decision,
            bool investigateReport = false)
            => TryPrepare(actor, Observed(sighting, investigateReport),
                AttackTargetRelation.Hostile, attackRange, waypoints, jumpLinks, groundLayers, blockers, null, false, out decision, out _);

        internal float EstimateTravel(CharacterActor3D actor, in EncounterSighting3D sighting, float attackRange,
            Transform[] waypoints, EncounterJumpLink3D[] jumpLinks, LayerMask groundLayers, LayerMask blockers)
        {
            // Comparing targets must not commit a path or change the active route's retry timer.
            _forecast ??= new Route();
            _forecast.target = default;
            return TryPrepare(actor, Observed(sighting, false), AttackTargetRelation.Hostile, attackRange,
                waypoints, jumpLinks, groundLayers, blockers, _forecast, false, out Decision decision, out _)
                ? decision.TravelSeconds : float.PositiveInfinity;
        }

        internal bool TryPrepareCandidate(CharacterActor3D actor, in EncounterSighting3D sighting, float attackRange,
            Transform[] waypoints, EncounterJumpLink3D[] jumpLinks, LayerMask groundLayers, LayerMask blockers,
            out Decision decision, out bool unreachable, bool investigateReport = false)
        {
            ActorRef owner = actor.Actor;
            _routes.TryGetValue(owner, out Route active);
            if (active != null && active.scene != actor.gameObject.scene) { active.failedCandidates?.Clear(); }
            Route route = active == null || active.target == sighting.Target ? active : (active.candidate ??= new Route());
            var observation = Observed(sighting, investigateReport);
            if (!TryPrepare(actor, observation, AttackTargetRelation.Hostile, attackRange, waypoints, jumpLinks,
                groundLayers, blockers, route, true, out decision, out unreachable)) { return false; }

            if (active != null && route != active)
            {
                // 検査できた候補だけを採用し、再試行時刻と進行状態は相手ごとに保つ。
                active.candidate = null;
                route.candidate = active;
                route.failedCandidates = active.failedCandidates;
                active.failedCandidates = null;
                _routes[owner] = route;
            }
            return true;
        }

        private ObservedTarget Observed(in EncounterSighting3D sighting, bool investigateReport)
        {
            // 過去の地点への経路はこの固定更新で判断する。標的の現在位置や支持床には置き換えない。
            long tick = investigateReport && sighting.ObservationTick > 0 && sighting.ObservationTick < _observationTick
                ? _observationTick : sighting.ObservationTick;
            return new ObservedTarget(sighting.Target, tick, sighting.Position, sighting.TargetCenter, investigateReport, sighting.GroundSurface);
        }

        internal ActorRef GetRetainedAlternative(ActorRef owner, ActorRef preferred)
            => _routes.TryGetValue(owner, out Route route) && route.target != preferred && route.next >= 0
                ? route.target : default;

        internal bool TryGetCandidateRetry(ActorRef owner, ActorRef target, Vector3 position, out float retryAt)
        {
            retryAt = 0f;
            if (!_routes.TryGetValue(owner, out Route route) || route.failedCandidates == null
                || !route.failedCandidates.TryGetValue(target, out var failed)
                || (failed.position - position).sqrMagnitude > k_TargetDrift * k_TargetDrift) { return false; }
            retryAt = failed.retryAt;
            return true;
        }

        internal Vector3 FollowLeader(CharacterActor3D actor, CharacterActor3D leader, float followDistance,
            Transform[] waypoints, LayerMask groundLayers, LayerMask blockers)
            => ReturnToEscort(actor, leader, followDistance, waypoints, null, groundLayers, blockers, out _);

        internal Vector3 ReturnToEscort(CharacterActor3D actor, CharacterActor3D leader, float followDistance,
            Transform[] waypoints, EncounterJumpLink3D[] links, LayerMask groundLayers, LayerMask blockers, out bool jump)
        {
            jump = false;
            Scene scene = actor.gameObject.scene;
            if (leader == null || !CanApproachTarget(scene, leader, false, null)) { Remove(actor.Actor); return Vector3.zero; }

            PhysicsScene world = scene.GetPhysicsScene();
            if (!world.IsValid()) { return Vector3.zero; }
            Vector3 targetFeet = leader.Motor.FeetPosition;
            Vector3 targetCenter = leader.Body.bounds.center;
            if ((actor.Motor.FeetPosition - targetFeet).sqrMagnitude <= followDistance * followDistance
                && HasSight(world, actor.Body.bounds.center, targetCenter, blockers, leader.Body))
            {
                Remove(actor.Actor);
                return Vector3.zero;
            }

            ActorRef target = leader.Actor;
            ObservedTarget observation = new(target, _observationTick, targetFeet, targetCenter);
            if (TryPrepare(actor, observation, AttackTargetRelation.Friendly, followDistance, waypoints, links,
                    groundLayers, blockers, null, false, out Decision route, out _)
                && TryFollow(actor, target, route, links != null, groundLayers, blockers, out Vector3 direction, out jump))
            {
                return direction;
            }
            return ProbeDirectFollow(world, actor, leader, followDistance, groundLayers, blockers);
        }

        private Vector3 ProbeDirectFollow(PhysicsScene world, CharacterActor3D actor, CharacterActor3D leader,
            float followDistance, LayerMask groundLayers, LayerMask blockers)
        {
            ActorRef owner = actor.Actor;
            ActorRef target = leader.Actor;
            if (!owner.IsValid || !actor.IsAlive || !actor.Body.enabled || !actor.Motor.IsGrounded
                || GameManager.Data.GetFlags(owner.Hash).IsVanished || !MultiLockTargeting3D.TryGetActor(target, out _)
                || !HasRelation(owner, target, AttackTargetRelation.Friendly)) { return Vector3.zero; }

            Vector3 feet = actor.Motor.FeetPosition;
            Vector3 offset = Horizontal(leader.Motor.FeetPosition - feet);
            float distance = offset.magnitude;
            float travel = Mathf.Min(distance - followDistance, k_DirectFollowProbeDistance);
            float step = actor.Motor.MoveSpeed * Time.fixedDeltaTime;
            if (!float.IsFinite(distance) || !(travel > 0f) || !float.IsFinite(step) || !(step > 0f)) { return Vector3.zero; }

            Bounds bounds = actor.Body.bounds;
            float radius = Mathf.Min(bounds.extents.x, bounds.extents.z);
            Vector3 direction = offset / distance;
            // 中継点を使えない時も、遮蔽物に向かわず次の短い床区間だけを進む。
            if (!(radius > 0f) || !(bounds.size.y > 0f)
                || !HasSight(world, bounds.center, leader.Body.bounds.center, blockers, leader.Body)
                || !TryGetGround(world, feet, groundLayers, out _)
                || !TryGetGround(world, feet + direction * travel, groundLayers, out Vector3 end)
                || !CanWalk(world, feet, end, radius, bounds.size.y, groundLayers, blockers)
                || !IsClearAt(world, end, radius, bounds.size.y, blockers, actor.Body)) { return Vector3.zero; }

            return direction * Mathf.Min(1f, travel / step);
        }

        private bool TryPrepare(CharacterActor3D actor, in ObservedTarget observation, AttackTargetRelation relation,
            float approachDistance, Transform[] waypoints, EncounterJumpLink3D[] jumpLinks, LayerMask groundLayers,
            LayerMask blockers, Route candidate, bool rememberFailures, out Decision decision, out bool unreachable)
        {
            decision = default;
            unreachable = false;
            if (observation.tick == 0 || observation.tick != _observationTick) { return false; }
            ActorRef owner = actor.Actor;
            if (!owner.IsValid || !actor.IsAlive || GameManager.Data.GetFlags(owner.Hash).IsVanished) { return false; }
            Scene scene = actor.gameObject.scene;
            float speed = actor.Motor.MoveSpeed;
            if (!actor.Motor.IsGrounded || !(approachDistance > 0f) || !float.IsFinite(approachDistance)
                || !(speed > 0f) || !float.IsFinite(speed)
                || !MultiLockTargeting3D.TryGetActor(observation.actor, out CharacterActor3D target)
                || !CanApproachTarget(scene, target, observation.investigatesReport, observation.reportedGround) || !HasRelation(owner, observation.actor, relation))
            {
                if (candidate == null || (_routes.TryGetValue(owner, out Route active) && candidate == active)) { Remove(owner); }
                return false;
            }

            if (rememberFailures && TryGetCandidateRetry(owner, observation.actor, observation.feet, out float retryAt)
                && Time.fixedTime < retryAt)
            {
                unreachable = true;
                return false;
            }

            Route route = candidate;
            if (route == null && !_routes.TryGetValue(owner, out route))
            {
                route = new Route();
                _routes.Add(owner, route);
            }
            bool changedTarget = route.operation || route.scene != scene || route.target != observation.actor
                || route.relation != relation;
            route.operation = false;
            if (changedTarget) { route.failedJump = default; }
            if (changedTarget || (route.plannedTargetPosition - observation.feet).sqrMagnitude > k_TargetDrift * k_TargetDrift)
            {
                route.scene = scene;
                route.target = observation.actor;
                route.relation = relation;
                route.plannedTargetPosition = observation.feet;
                route.next = -1;
                route.retryAt = 0f;
                route.unreachable = false;
            }

            Vector3 feet = actor.Motor.FeetPosition;
            PhysicsScene world = scene.GetPhysicsScene();
            Bounds body = actor.Body.bounds;
            if (!world.IsValid() || !actor.Body.enabled || !(Mathf.Min(body.extents.x, body.extents.z) > 0f)
                || !(body.size.y > 0f)) { return false; }

            while (route.next >= 0 && route.jumpSteps[route.next].Takeoff == null
                && (route.steps[route.next] - feet).sqrMagnitude <= k_WaypointArrival * k_WaypointArrival)
            {
                route.next--;
                route.ResetProgress();
            }
            if (route.next < 0 && Time.fixedTime >= route.retryAt)
            {
                route.retryAt = Time.fixedTime + k_RetryDelay;
                route.ResetProgress();
                FindRoute(route, actor, world, target.Body, feet, observation, approachDistance, waypoints, jumpLinks, groundLayers, blockers);
                route.unreachable = route.next < 0;
                if (rememberFailures)
                {
                    Route stored = _routes[owner];
                    if (route.unreachable)
                    {
                        stored.failedCandidates ??= new Dictionary<ActorRef, (Vector3, float)>();
                        stored.failedCandidates[observation.actor] = (observation.feet, route.retryAt);
                    }
                    else { stored.failedCandidates?.Remove(observation.actor); }
                }
                if (!route.unreachable) { route.id = ++_nextRouteId; }
            }
            if (route.next < 0)
            {
                unreachable = route.unreachable;
                return false;
            }

            // ジャンプは踏切から着地点までの予測時間を、歩行は現在の足元からの残距離を使う。
            float remaining = route.jumpSteps[route.next].Takeoff != null
                ? route.remainingCost[route.next + 1]
                : Vector3.Distance(feet, route.steps[route.next]) + route.remainingCost[route.next];
            float travelSeconds = remaining / speed;
            if (!float.IsFinite(travelSeconds)) { return false; }
            decision = new Decision(owner, observation.actor, observation.tick, observation.feet, route.id, route.steps[0], travelSeconds,
                observation.investigatesReport, observation.reportedGround);
            return true;
        }

        internal bool TryFollow(CharacterActor3D actor, ActorRef target, in Decision decision, bool canJump,
            LayerMask groundLayers, LayerMask blockers, out Vector3 direction, out bool jumpPressed)
        {
            direction = Vector3.zero;
            jumpPressed = false;
            Scene scene = actor.gameObject.scene;
            if (decision.RouteId == 0 || decision.ObservationTick != _observationTick
                || decision.Owner != actor.Actor || decision.Target != target
                || !_routes.TryGetValue(decision.Owner, out Route route) || route.id != decision.RouteId
                || route.scene != scene || route.target != target || route.next < 0 || route.airborne
                || !actor.IsAlive || GameManager.Data.GetFlags(decision.Owner.Hash).IsVanished
                || !actor.Motor.IsGrounded || !actor.Body.enabled
                || !MultiLockTargeting3D.TryGetActor(target, out CharacterActor3D liveTarget)
                || !CanApproachTarget(scene, liveTarget, decision.InvestigatesReport, decision.ReportedGround)
                || !HasRelation(decision.Owner, target, route.relation) || (!decision.InvestigatesReport
                    && (liveTarget.Motor.FeetPosition - decision.ObservedTargetPosition).sqrMagnitude > k_TargetDrift * k_TargetDrift))
            {
                return false;
            }
            return FollowRoute(route, actor, canJump, groundLayers, blockers, out direction, out jumpPressed);
        }

        /// <summary>
        /// 作者が置いた操作地点（レバーなど）へ、中継点とジャンプリンクを使って向かう。
        /// 着いたら <paramref name="arrived"/> を立てて経路を捨てる。経路がなければ false。
        /// </summary>
        internal bool TryMoveToOperationPoint(CharacterActor3D actor, Vector3 point, float reach, Transform[] waypoints,
            EncounterJumpLink3D[] jumpLinks, LayerMask groundLayers, LayerMask blockers, out Vector3 direction,
            out bool jumpPressed, out bool arrived)
        {
            direction = Vector3.zero;
            jumpPressed = false;
            arrived = false;
            ActorRef owner = actor.Actor;
            Scene scene = actor.gameObject.scene;
            if (!owner.IsValid || !actor.IsAlive || GameManager.Data.GetFlags(owner.Hash).IsVanished || !actor.Body.enabled
                || !(reach > 0f) || !float.IsFinite(reach) || !float.IsFinite(point.x) || !float.IsFinite(point.y)
                || !float.IsFinite(point.z)) { return false; }
            Vector3 feet = actor.Motor.FeetPosition;
            if (LeverUseLogic.IsWithinReach(feet, point, reach))
            {
                if (_routes.TryGetValue(owner, out Route reached) && reached.operation && !reached.airborne) { Remove(owner); }
                arrived = true;
                return true;
            }
            // 段差から落ちている間などは、着地まで経路を保って待つ。
            if (!actor.Motor.IsGrounded) { return true; }
            float speed = actor.Motor.MoveSpeed;
            PhysicsScene world = scene.GetPhysicsScene();
            Bounds body = actor.Body.bounds;
            if (!(speed > 0f) || !float.IsFinite(speed) || !world.IsValid()
                || !(Mathf.Min(body.extents.x, body.extents.z) > 0f) || !(body.size.y > 0f)) { return false; }

            if (!_routes.TryGetValue(owner, out Route route))
            {
                route = new Route();
                _routes.Add(owner, route);
            }
            if (!route.operation || route.scene != scene || (route.plannedTargetPosition - point).sqrMagnitude > k_TargetDrift * k_TargetDrift)
            {
                route.operation = true;
                route.scene = scene;
                route.target = default;
                route.relation = AttackTargetRelation.Hostile;
                route.plannedTargetPosition = point;
                route.failedJump = default;
                route.candidate = null;
                route.next = -1;
                route.retryAt = 0f;
                route.unreachable = false;
            }
            while (route.next >= 0 && route.jumpSteps[route.next].Takeoff == null
                && (route.steps[route.next] - feet).sqrMagnitude <= k_WaypointArrival * k_WaypointArrival)
            {
                route.next--;
                route.ResetProgress();
            }
            if (route.next < 0 && Time.fixedTime >= route.retryAt)
            {
                route.retryAt = Time.fixedTime + k_RetryDelay;
                route.ResetProgress();
                ObservedTarget goal = new(default, _observationTick, point, point);
                FindRoute(route, actor, world, null, feet, goal, reach, waypoints ?? Array.Empty<Transform>(), jumpLinks,
                    groundLayers, blockers);
                route.unreachable = route.next < 0;
                if (!route.unreachable) { route.id = ++_nextRouteId; }
            }
            return route.next >= 0
                && FollowRoute(route, actor, jumpLinks != null, groundLayers, blockers, out direction, out jumpPressed);
        }

        private bool FollowRoute(Route route, CharacterActor3D actor, bool canJump, LayerMask groundLayers, LayerMask blockers,
            out Vector3 direction, out bool jumpPressed)
        {
            direction = Vector3.zero;
            jumpPressed = false;
            Vector3 feet = actor.Motor.FeetPosition;
            PhysicsScene world = route.scene.GetPhysicsScene();
            if (!world.IsValid()) { return false; }
            EncounterJumpLink3D jump = route.jumpSteps[route.next];
            if (jump.Takeoff == null)
            {
                Vector3 offset = route.steps[route.next] - feet;
                float distance = offset.sqrMagnitude;
                if (distance < route.bestDistance - 0.0025f) { route.ResetProgress(); route.bestDistance = distance; }
                else { route.stalledTime += Time.fixedDeltaTime; }
                Bounds body = actor.Body.bounds;
                float radius = Mathf.Min(body.extents.x, body.extents.z);
                float segmentLimit = route.next == 0 ? k_MaxDirectApproach : k_MaxSegment;
                if (route.stalledTime >= k_StallTime || !CanWalk(world, feet, route.steps[route.next], radius,
                    body.size.y, groundLayers, blockers, segmentLimit))
                {
                    route.next = -1;
                    route.retryAt = 0f;
                    return false;
                }
                direction = Horizontal(offset).normalized;
                return true;
            }

            // グラフ探索から踏切に着くまでに、床や頭上の遮蔽が変わることがある。
            if (!canJump || !TryGetSupport(world, jump.Takeoff.position, groundLayers, out RaycastHit support)
                || actor.Motor.Ground.Surface != support.collider
                || !TryGetJumpArc(actor, world, feet, jump, groundLayers, blockers, out route.arc))
            {
                RejectJump(route, jump);
                return false;
            }
            route.airborne = true;
            route.interrupted = false;
            route.flightDeadline = Time.fixedTime + route.arc.duration + k_RetryDelay;
            if (jump.ClimbOnly)
            {
                actor.Motor.SimulateClimbStep(route.arc.landing + Vector3.up * k_ClimbClearance);
                return true;
            }
            jumpPressed = true;
            direction = actor.Motor.EncounterJumpDirection(route.arc.landing, route.arc.groundSpeed, Time.fixedDeltaTime);
            return true;
        }

        private static bool HasRelation(ActorRef owner, ActorRef target, AttackTargetRelation relation)
        {
            SoACharaDataDic data = GameManager.Data;
            return AttackTargetRules.CanAffect(owner, data.GetFlags(owner.Hash).Belong, target,
                data.GetFlags(target.Hash).Belong, relation);
        }

        private static bool HasActiveLandingSurface(Route route)
        {
            Collider surface = route.jumpSteps[route.next].LandingSurface;
            return surface != null && surface.enabled && surface.gameObject.activeInHierarchy
                && surface.gameObject.scene == route.scene;
        }

        internal bool TryContinueJump(CharacterActor3D actor, bool movementBlocked, out Vector3 direction)
        {
            direction = Vector3.zero;
            if (!_routes.TryGetValue(actor.Actor, out Route route) || !route.airborne) { return false; }

            CharacterMotor3D motor = actor.Motor;
            if (motor.IsGrounded)
            {
                EncounterJumpLink3D jump = route.jumpSteps[route.next];
                route.airborne = false;
                if (motor.Ground.Surface == jump.LandingSurface
                    && (motor.FeetPosition - route.arc.landing).sqrMagnitude <= k_LandingTolerance * k_LandingTolerance)
                {
                    route.next--;
                    route.ResetProgress();
                }
                else { RejectJump(route, jump); }
                return false;
            }

            // 指定床を失った後は、未確認の場所へ誘導せず鉛直移動だけを続ける。
            route.interrupted |= movementBlocked || !HasActiveLandingSurface(route) || Time.fixedTime >= route.flightDeadline
                || (motor.Collisions & (CollisionFlags.Above | CollisionFlags.Sides)) != 0;
            if (route.jumpSteps[route.next].ClimbOnly)
            {
                route.interrupted |= motor.ClimbSpeed <= 0f;
                if (!route.interrupted) { motor.SimulateClimbStep(route.arc.landing + Vector3.up * k_ClimbClearance); }
            }
            else if (!route.interrupted)
            {
                direction = motor.EncounterJumpDirection(route.arc.landing, route.arc.groundSpeed, Time.fixedDeltaTime);
            }
            return true;
        }

        private static void RejectJump(Route route, in EncounterJumpLink3D jump)
        {
            route.failedJump = jump;
            route.failedJumpUntil = Time.fixedTime + k_FailedJumpCooldown;
            route.next = -1;
            route.retryAt = 0f;
        }

        private void FindRoute(Route route, CharacterActor3D actor, PhysicsScene world, CharacterController target,
            Vector3 feet, in ObservedTarget observation, float approachDistance, Transform[] waypoints,
            EncounterJumpLink3D[] jumpLinks, LayerMask groundLayers, LayerMask blockers)
        {
            Scene scene = actor.gameObject.scene;
            CharacterController body = actor.Body;
            _nodes[0] = feet;
            int count = 1;
            for (int i = 0; i < Mathf.Min(waypoints.Length, k_MaxWaypoints); i++)
            {
                Transform marker = waypoints[i];
                if (marker != null && marker.gameObject.activeInHierarchy && marker.gameObject.scene == scene
                    && TryGetGround(world, marker.position, groundLayers, out Vector3 point))
                {
                    _markers[count] = marker;
                    _nodes[count++] = point;
                }
            }
            for (int i = 0; i < count; i++)
            {
                _costs[i] = float.PositiveInfinity;
                _previous[i] = -1;
                _settled[i] = false;
                _jumps[i] = default;
            }
            _costs[0] = 0f;
            Bounds bounds = body.bounds;
            float radius = Mathf.Min(bounds.extents.x, bounds.extents.z);
            float height = bounds.size.y;
            Vector3 aimOffset = bounds.center - feet;
            int goalNode = -1;
            float goalCost = float.PositiveInfinity;
            Vector3 goal = default;
            for (int i = 0; i < count; i++)
            {
                int current = -1;
                float currentCost = goalCost;
                for (int candidate = 0; candidate < count; candidate++)
                {
                    if (_settled[candidate] || _costs[candidate] >= currentCost) { continue; }
                    current = candidate;
                    currentCost = _costs[candidate];
                }
                if (current < 0) { break; }
                _settled[current] = true;
                Vector3 start = _nodes[current];

                Vector3 targetOffset = start - observation.feet;
                targetOffset.y = 0f;
                Vector3 proposed = observation.feet + Vector3.ClampMagnitude(targetOffset, approachDistance * 0.75f);
                if (TryGetGround(world, proposed, groundLayers, out Vector3 landing)
                    && (landing - observation.feet).sqrMagnitude <= approachDistance * approachDistance
                    && currentCost + Vector3.Distance(start, landing) < goalCost
                    && CanWalk(world, start, landing, radius, height, groundLayers, blockers,
                        current == 0 ? k_MaxDirectApproach : k_MaxSegment)
                    && IsClearAt(world, landing, radius, height, blockers, body)
                    && (route.relation != AttackTargetRelation.Friendly
                        || HasSight(world, landing + aimOffset, observation.center, blockers, target)))
                {
                    goalNode = current;
                    goalCost = currentCost + Vector3.Distance(start, landing);
                    goal = landing;
                }

                for (int neighbor = 1; neighbor < count; neighbor++)
                {
                    if (_settled[neighbor]) { continue; }
                    Vector3 end = _nodes[neighbor];
                    float cost = currentCost + Vector3.Distance(start, end);
                    if (cost >= _costs[neighbor] || cost >= goalCost) { continue; }
                    EncounterJumpLink3D jump = default;
                    if (!CanWalk(world, start, end, radius, height, groundLayers, blockers))
                    {
                        if (current == 0 || !TryGetJumpLink(route, actor, world, current, neighbor, jumpLinks,
                            groundLayers, blockers, out jump, out float jumpCost)) { continue; }
                        cost = currentCost + jumpCost;
                        if (cost >= _costs[neighbor] || cost >= goalCost) { continue; }
                    }
                    _costs[neighbor] = cost;
                    _previous[neighbor] = current;
                    _jumps[neighbor] = jump;
                }
            }

            if (goalNode < 0) { return; }
            route.steps[++route.next] = goal;
            route.jumpSteps[route.next] = default;
            route.remainingCost[route.next] = 0f;
            for (int node = goalNode; node > 0; node = _previous[node])
            {
                route.steps[++route.next] = _nodes[node];
                route.jumpSteps[route.next] = _jumps[node];
                route.remainingCost[route.next] = goalCost - _costs[node];
            }
        }

        private bool TryGetJumpLink(Route route, CharacterActor3D actor, PhysicsScene world, int from, int to,
            EncounterJumpLink3D[] links, LayerMask groundLayers, LayerMask blockers, out EncounterJumpLink3D jump, out float cost)
        {
            jump = default;
            cost = 0f;
            if (links == null || (Time.fixedTime < route.failedJumpUntil
                && _markers[from] == route.failedJump.Takeoff && _markers[to] == route.failedJump.Landing)) { return false; }
            bool allowJump = !_generateTraversalLinks || actor.TryGetComponent(out EncounterCombatant3D member) && member.CanUseJumpLinks;
            bool authored = false;
            for (int i = 0; i < Mathf.Min(links.Length, k_MaxJumpLinks); i++)
            {
                EncounterJumpLink3D link = links[i];
                if (link.Takeoff != _markers[from] || link.Landing != _markers[to]) { continue; }
                authored = true;
                if (!allowJump && !link.ClimbOnly) { continue; }
                if (!TryGetJumpArc(actor, world, _nodes[from], link, groundLayers, blockers, out JumpArc arc)) { continue; }
                jump = link;
                cost = arc.duration * actor.Motor.MoveSpeed;
                return true;
            }
            if (authored || !_generateTraversalLinks
                || !TryGetSupport(world, _markers[to].position, groundLayers, out RaycastHit floor)) { return false; }
            const float maxHeight = 2f;
            for (int i = allowJump ? 0 : 1; i < 2; i++)
            {
                bool climb = i == 1;
                if (climb && actor.Motor.ClimbSpeed <= 0f) { break; }
                var inferred = new EncounterJumpLink3D(_markers[from], _markers[to], floor.collider,
                    maxDescent: maxHeight, maxAscent: maxHeight, climbOnly: climb, generated: true);
                if (!TryGetJumpArc(actor, world, _nodes[from], inferred, groundLayers, blockers,
                    out JumpArc arc)) { continue; }
                jump = inferred;
                cost = arc.duration * actor.Motor.MoveSpeed;
                return true;
            }
            return false;
        }

        private bool TryGetJumpArc(CharacterActor3D actor, PhysicsScene world, Vector3 start, in EncounterJumpLink3D link,
            LayerMask groundLayers, LayerMask blockers, out JumpArc arc)
        {
            arc = default;
            Scene scene = actor.gameObject.scene;
            if (link.Takeoff == null || link.Landing == null || link.LandingSurface == null
                || !link.Takeoff.gameObject.activeInHierarchy || !link.Landing.gameObject.activeInHierarchy
                || link.Takeoff.gameObject.scene != scene || link.Landing.gameObject.scene != scene || link.LandingSurface.gameObject.scene != scene
                || !TryGetGround(world, link.Takeoff.position, groundLayers, out Vector3 takeoff)
                || (start - takeoff).sqrMagnitude > k_LandingTolerance * k_LandingTolerance
                || !TryGetSupport(world, link.Landing.position, groundLayers, out RaycastHit landing)
                || landing.collider != link.LandingSurface)
            {
                return false;
            }

            float rise = landing.point.y - takeoff.y;
            float heightDifference = Mathf.Abs(rise);
            float heightLimit = rise > 0f ? link.MaxAscent : link.MaxDescent;
            if (heightDifference > k_FloorTolerance
                && (!float.IsFinite(heightLimit) || heightDifference > heightLimit)) { return false; }

            // 上段の縁は、着地床のレイヤーが遮蔽の設定に含まれていない場合も検査する。
            if (link.Generated) { blockers = blockers.value | groundLayers.value; }
            int landingLayer = 1 << landing.collider.gameObject.layer;
            bool checkLandingSurface = rise > k_FloorTolerance && (blockers.value & landingLayer) == 0;

            CharacterMotor3D motor = actor.Motor;
            float speed = motor.MoveSpeed;
            float gravity = motor.Gravity;
            float launch = motor.JumpLaunchSpeed;
            Vector3 horizontal = Horizontal(landing.point - start);
            float distance = horizontal.magnitude;
            if (link.ClimbOnly)
            {
                return TryClimb(actor, world, start, landing, horizontal, distance, groundLayers | blockers, out arc);
            }
            float discriminant = launch * launch - 2f * gravity * (landing.point.y - start.y);
            if (!(speed > 0f) || !(gravity > 0f) || !(launch > 0f) || !(distance > 0f) || !(discriminant > 0f)) { return false; }
            float duration = (launch + Mathf.Sqrt(discriminant)) / gravity;
            float travelTime = duration - Time.fixedDeltaTime;
            if (!(travelTime > 0f) || duration > 2f || distance > speed * travelTime) { return false; }

            Bounds body = actor.Body.bounds;
            float radius = Mathf.Min(body.extents.x, body.extents.z);
            float height = body.size.y;
            if (!IsClearAt(world, landing.point, radius, height, blockers, actor.Body)) { return false; }
            Vector3 previous = start;
            for (int i = 1; i <= k_JumpArcSamples; i++)
            {
                float time = duration * i / k_JumpArcSamples;
                Vector3 point = start + horizontal * Mathf.Min(time / travelTime, 1f)
                    + Vector3.up * (launch * time - 0.5f * gravity * time * time);
                Vector3 delta = point - previous;
                float length = delta.magnitude;
                Capsule(previous, radius, height, out Vector3 bottom, out Vector3 top);
                if (length > 0.001f)
                {
                    Vector3 direction = delta / length;
                    if (world.CapsuleCast(bottom, top, radius, direction, out _, length, blockers, QueryTriggerInteraction.Ignore)
                        || (checkLandingSurface && ArcHitsLandingSurface(world, bottom, top, radius, direction, length,
                            landingLayer, landing.collider))) { return false; }
                }
                previous = point;
            }
            arc = new JumpArc(landing.point, duration, distance / travelTime);
            return true;
        }

        private bool TryClimb(CharacterActor3D actor, PhysicsScene world, Vector3 start, RaycastHit landing,
            Vector3 horizontal, float distance, LayerMask obstacles, out JumpArc arc)
        {
            arc = default;
            float speed = actor.Motor.ClimbSpeed;
            float rise = landing.point.y - start.y;
            if (speed <= 0f || rise <= k_FloorTolerance || distance <= 0f || distance > k_MaxClimbReach) { return false; }
            Vector3 direction = horizontal / distance;
            Vector3 grip = start + Vector3.up * (rise - k_ClimbClearance);
            if (!world.Raycast(grip, direction, out RaycastHit rim, distance, obstacles, QueryTriggerInteraction.Ignore)
                || rim.collider != landing.collider) { return false; }

            Bounds body = actor.Body.bounds;
            float radius = Mathf.Min(body.extents.x, body.extents.z);
            float lift = rise + k_ClimbClearance;
            Capsule(start, radius, body.size.y, out Vector3 bottom, out Vector3 top);
            Vector3 up = Vector3.up * lift;
            if (world.CapsuleCast(bottom, top, radius, Vector3.up, out _, lift, obstacles, QueryTriggerInteraction.Ignore)
                || world.CapsuleCast(bottom + up, top + up, radius, direction, out _, distance, obstacles, QueryTriggerInteraction.Ignore)
                || !IsClearAt(world, landing.point, radius, body.size.y, obstacles, actor.Body)) { return false; }
            float seconds = (lift + distance) / speed + Mathf.Sqrt(2f * k_ClimbClearance / actor.Motor.Gravity);
            if (!float.IsFinite(seconds)) { return false; }
            arc = new JumpArc(landing.point, seconds, 0f);
            return true;
        }

        private bool ArcHitsLandingSurface(PhysicsScene world, Vector3 bottom, Vector3 top, float radius,
            Vector3 direction, float length, int landingLayer, Collider landingSurface)
        {
            while (true)
            {
                int count = world.CapsuleCast(bottom, top, radius, direction, _landingArcHits, length, landingLayer,
                    QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    if (_landingArcHits[i].collider == landingSurface) { return true; }
                }
                if (count < _landingArcHits.Length) { return false; }
                Array.Resize(ref _landingArcHits, _landingArcHits.Length * 2);
            }
        }

        internal static Vector3 WalkStepTowardPoint(CharacterActor3D actor, Vector3 goal, float stopDistance,
            LayerMask groundLayers, LayerMask blockers)
        {
            if (!actor.Motor.IsGrounded) { return Vector3.zero; }
            Vector3 feet = actor.Motor.FeetPosition;
            Vector3 offset = Horizontal(goal - feet);
            float distance = offset.magnitude;
            float travel = Mathf.Min(distance - stopDistance, k_DirectFollowProbeDistance);
            float step = actor.Motor.MoveSpeed * Time.fixedDeltaTime;
            if (!(travel > 0f) || !float.IsFinite(distance) || !(step > 0f) || !float.IsFinite(step)) { return Vector3.zero; }

            PhysicsScene world = actor.gameObject.scene.GetPhysicsScene();
            Vector3 direction = offset / distance;
            Bounds body = actor.Body.bounds;
            float radius = Mathf.Min(body.extents.x, body.extents.z);
            if (!(radius > 0f) || !(body.size.y > 0f) || !world.IsValid()
                || !TryGetGround(world, feet, groundLayers, out _)
                || !TryGetGround(world, feet + direction * travel, groundLayers, out Vector3 end)
                || !CanWalk(world, feet, end, radius, body.size.y, groundLayers, blockers)) { return Vector3.zero; }
            return direction * Mathf.Min(1f, travel / step);
        }

        internal static bool TryGetDirectWalkDestination(CharacterActor3D actor, Vector3 point,
            LayerMask groundLayers, LayerMask blockers, out Vector3 destination)
        {
            destination = default;
            PhysicsScene world = actor.gameObject.scene.GetPhysicsScene();
            Bounds body = actor.Body.bounds;
            float radius = Mathf.Min(body.extents.x, body.extents.z);
            Vector3 feet = actor.Motor.FeetPosition;
            return radius > 0f && body.size.y > 0f && world.IsValid()
                && TryGetGround(world, feet, groundLayers, out _)
                && TryGetGround(world, point, groundLayers, out destination)
                && CanWalk(world, feet, destination, radius, body.size.y, groundLayers, blockers);
        }

        private static bool CanWalk(PhysicsScene world, Vector3 start, Vector3 end, float radius, float height,
            LayerMask groundLayers, LayerMask blockers, float maxLength = k_MaxSegment)
        {
            Vector3 offset = end - start;
            float length = offset.magnitude;
            if (!float.IsFinite(length) || length > maxLength || Mathf.Abs(offset.y) > k_FloorTolerance) { return false; }
            if (length <= 0.001f) { return true; }

            Capsule(start, radius, height, out Vector3 bottom, out Vector3 top);
            if (world.CapsuleCast(bottom, top, radius, offset / length, out _, length, blockers, QueryTriggerInteraction.Ignore)) { return false; }
            int samples = Mathf.CeilToInt(length / k_FloorProbeSpacing);
            for (int i = 1; i <= samples; i++)
            {
                if (!TryGetGround(world, Vector3.Lerp(start, end, (float)i / samples), groundLayers, out _)) { return false; }
            }
            return true;
        }

        private bool CanApproachTarget(Scene encounterScene, CharacterActor3D target, bool investigateReport, Collider reportedGround)
        {
            Scene targetScene = target.gameObject.scene;
            if (targetScene == encounterScene) { return true; }
            if (target.Actor != _observedExternalKnight || targetScene.GetPhysicsScene() != encounterScene.GetPhysicsScene()) { return false; }

            Collider support = investigateReport ? reportedGround : target.Motor.Ground.Surface;
            return support != null && support.enabled && support.gameObject.activeInHierarchy
                && support.gameObject.scene == encounterScene;
        }

        private static bool TryGetGround(PhysicsScene world, Vector3 point, LayerMask groundLayers, out Vector3 ground)
        {
            bool found = TryGetSupport(world, point, groundLayers, out RaycastHit hit);
            ground = found ? hit.point : default;
            return found;
        }

        private static bool TryGetSupport(PhysicsScene world, Vector3 point, LayerMask groundLayers, out RaycastHit hit)
        {
            hit = default;
            return float.IsFinite(point.sqrMagnitude) && world.Raycast(point + Vector3.up * k_FloorTolerance, Vector3.down,
                out hit, 2f * k_FloorTolerance, groundLayers, QueryTriggerInteraction.Ignore) && hit.normal.y >= 0.9f;
        }

        private static Vector3 Horizontal(Vector3 vector) => new(vector.x, 0f, vector.z);

        private bool IsClearAt(PhysicsScene world, Vector3 point, float radius, float height, LayerMask blockers, Collider owner)
        {
            Capsule(point, radius, height, out Vector3 bottom, out Vector3 top);
            int count = world.OverlapCapsule(bottom, top, radius, _overlaps, blockers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (_overlaps[i] != owner) { return false; }
            }
            return count < _overlaps.Length;
        }

        private static void Capsule(Vector3 feet, float radius, float height, out Vector3 bottom, out Vector3 top)
        {
            const float floorClearance = 0.06f;
            bottom = feet + Vector3.up * (radius + floorClearance);
            top = feet + Vector3.up * (Mathf.Max(radius, height - radius) + floorClearance);
        }

        private static bool HasSight(PhysicsScene world, Vector3 from, Vector3 to, LayerMask blockers, Collider target)
        {
            Vector3 offset = to - from;
            float distance = offset.magnitude;
            return distance <= 0.001f || !world.Raycast(from, offset / distance, out RaycastHit hit, distance,
                blockers, QueryTriggerInteraction.Ignore) || hit.collider == target;
        }
    }
}
