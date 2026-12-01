using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>陣営別の観測から任務を割り当て、同じ遭遇の3D個体を一度ずつ進める。</summary>
    [DisallowMultipleComponent]
    public sealed partial class EncounterCombat3D : MonoBehaviour
    {
        private const float StationArrival = 0.32f;
        private const float VerticalArrival = 0.6f;

        private sealed class Order
        {
            internal long id;
            internal GameEvents receiptOrigin;
            internal BroadcastAction action;
            internal FieldOrderIssuer issuer;
            internal ActorRef source;
            internal ActorRef target;
            internal Collider surface;
            internal Vector3 localPoint;
            internal Dictionary<ActorRef, FieldOrderReceiptStatus> rallyReceipts;
            internal bool commanderAnchorsRally;
        }

        [SerializeField] private CharacterActor3D knight;
        [SerializeField] private CharacterActor3D alliedCommander;
        [SerializeField] private CharacterActor3D enemyCommander;
        [SerializeField] private bool enemyRallyOnStart;
        [SerializeField] private EncounterCombatant3D[] initialCombatants;
        [SerializeField] private EncounterSession3D objective;
        [SerializeField, Min(0.1f)] private float sightRange = 16f;
        [SerializeField] private LayerMask obstructionLayers = Physics.DefaultRaycastLayers;
        [SerializeField, Min(1)] private int defendersPerOrder = 1;
        [SerializeField] private Transform alliedFrontStation;
        [SerializeField] private Transform alliedReserveStation;
        [SerializeField] private Transform enemyFrontStation;
        [SerializeField] private Transform enemyReserveStation;
        [SerializeField, Tooltip("戦闘で迂回できる床上の点。最大12点。空の場合は従来どおり直進する。")]
        private Transform[] approachWaypoints;
        [SerializeField, Tooltip("接近経路で歩行床として確認するレイヤー。")]
        private LayerMask approachGroundLayers = Physics.DefaultRaycastLayers;
        [SerializeField, Tooltip("踏切と着地には上の中継点を設定する。最大12本の片方向リンク。")]
        private EncounterJumpLink3D[] approachJumpLinks;
        [SerializeField, Tooltip("目撃した敵に対して直撃弾で起爆できる装置。最大12個。")]
        private ExplosiveProp3D[] explosiveProps;

        private readonly HashSet<EncounterCombatant3D> _combatants = new();
        private readonly List<EncounterCombatant3D> _activeCombatants = new();
        private readonly List<ActorRef> _participants = new();
        private readonly EncounterObservation3D _observation = new();
        private readonly Dictionary<CharacterBelong, Order> _orders = new();
        private readonly Dictionary<ActorRef, Transform> _assignedStations = new();
        private readonly HashSet<Transform> _occupiedStations = new();
        private readonly Dictionary<CharacterBelong, int> _orderAssignments = new();
        private readonly HashSet<Order> _unfinishedRallies = new();
        private readonly Dictionary<ActorRef, (CharacterBelong faction, EncounterSighting3D sighting)> _lastApproachSightings = new();
        private readonly List<ActorRef> _expiredApproachSightings = new();
        private Scene _lastApproachScope;
        private MissionAttackSlots3D _attackSlots;
        private EncounterApproachRoutes3D _approachRoutes;
        private EncounterExplosiveAim3D _explosiveAim;
        private EncounterSession3D _observedObjective;
        private uint _observedAttempt;
        private bool _driving;
        private uint _openingEnemyRallyAttempt;
        private ActorRef _openingEnemyRallyCommander;

        private bool IsRunning => isActiveAndEnabled
            && (ReferenceEquals(objective, null) || (objective != null && objective.IsGroupBattle && objective.IsRunning));
        public int AssignedOrderCount => IsParticipant(knight) && _orderAssignments.TryGetValue(Faction(knight), out int count) ? count : 0;
        public BroadcastAction? ActiveOrder => IsParticipant(knight) && _orders.TryGetValue(Faction(knight), out Order order)
            ? order.action : null;

        private void Awake()
        {
            if (initialCombatants == null) { return; }
            foreach (EncounterCombatant3D combatant in initialCombatants) { Register(combatant); }
        }

        private void OnEnable()
        {
            if (enemyRallyOnStart) { ObserveObjective(); }
        }

        private void OnDisable()
        {
            UnobserveObjective();
            _observedObjective = null;
            _approachRoutes?.HandOffCurrentJumps();
            ClearOrdersAndSlots();
            PublishOrderReceipts();
        }

        public bool Register(EncounterCombatant3D combatant)
            => combatant != null && combatant.gameObject.scene == gameObject.scene
                && combatant.Actor != knight && _combatants.Add(combatant);

        public void Unregister(EncounterCombatant3D combatant)
        {
            if (combatant == null || !_combatants.Remove(combatant)) { return; }
            ActorRef actor = combatant.Actor.Actor;
            ForgetApproachSightingsFor(actor);
            _assignedStations.Remove(actor);
            _attackSlots?.Invalidate(actor);
            _approachRoutes?.Release(actor);
        }

        public Transform GetAssignedStation(CharacterActor3D actor)
            => actor != null && _assignedStations.TryGetValue(actor.Actor, out Transform station) ? station : null;

        internal bool Drives(CharacterActor3D actor) => IsRunning && IsParticipant(actor)
            && actor.TryGetComponent(out EncounterCombatant3D combatant) && combatant.isActiveAndEnabled
            && _combatants.Contains(combatant);

        internal bool CanReceivePlayerOrders(CharacterActor3D source)
            => IsRunning && IsParticipant(source) && IsCommander(source, FieldOrderIssuer.Player);

        public bool TryIssue(CharacterActor3D source, BroadcastAction action, ActorRef target = default,
            Vector3? position = null, Collider surface = null)
            => TryIssue(source, FieldOrderIssuer.Player, action, target, position, surface);

        public bool TryIssue(CharacterActor3D source, FieldOrderIssuer issuer, BroadcastAction action,
            ActorRef target = default, Vector3? position = null, Collider surface = null)
        {
            GameEvents events = GameManager.Events;
            if (!IsRunning || events == null) { return false; }
            ObserveObjective();
            if (!IsRunning || !IsParticipant(source) || !IsCommander(source, issuer)
                || !FieldOrderCatalog.Allows(action, issuer)
                || (action == BroadcastAction.Rally && !source.Body.enabled)) { return false; }

            CharacterBelong faction = Faction(source);
            if (action == BroadcastAction.ReleaseOrder)
            {
                if (_orders.TryGetValue(faction, out Order released))
                {
                    EndOrder(faction, released, FieldOrderReceiptStatus.Cancelled);
                }
                return true;
            }

            Order order = new() { action = action, issuer = issuer, source = source.Actor };
            if (FieldOrderCatalog.RequiresTarget(action))
            {
                if (!_driving) { CaptureFrame(); }
                if (!_observation.CanSee(order.source, target)) { return false; }
                order.target = target;
            }
            else if (action == BroadcastAction.DefendPoint)
            {
                if (!position.HasValue || !TryGetFloorPoint(surface, position.Value, out Vector3 floorPoint)) { return false; }
                order.surface = surface;
                order.localPoint = surface.transform.InverseTransformPoint(floorPoint);
            }
            else if (action != BroadcastAction.Rally)
            {
                return false;
            }

            order.id = events.AllocateFieldOrderId();
            order.receiptOrigin = events;
            if (_orders.TryGetValue(faction, out Order previous))
            {
                EndOrder(faction, previous, FieldOrderReceiptStatus.Cancelled);
            }
            _orders[faction] = order;
            _orderAssignments.Remove(faction);
            return true;
        }

        private void FixedUpdate()
        {
            ObserveObjective();
            GameActionRuntime actions = GameManager.Actions;
            if (!IsRunning || actions == null)
            {
                ClearOrdersAndSlots();
                _approachRoutes?.HandOffCurrentJumps();
                PublishOrderReceipts();
                return;
            }

            MissionAttackSlots3D attackSlots = _attackSlots ??= new MissionAttackSlots3D(actions, GameManager.Events);
            attackSlots.Refresh();
            if (!CanDriveAttempt(attackSlots)) { PublishOrderReceipts(); return; }
            CaptureFrame();
            _assignedStations.Clear();
            _occupiedStations.Clear();
            _orderAssignments.Clear();
            _unfinishedRallies.Clear();
            ExpireOrder(CharacterBelong.Ally);
            ExpireOrder(CharacterBelong.Enemy);
            IssueOpeningEnemyRally();

            _driving = true;
            try
            {
                foreach (EncounterCombatant3D member in _activeCombatants)
                {
                    if (!CanDriveAttempt(attackSlots)) { break; }
                    if (member == null || !_combatants.Contains(member) || !IsParticipant(member.Actor)) { continue; }
                    CharacterActor3D actor = member.Actor;
                    CharacterBelong faction = Faction(actor);
                    if (faction == CharacterBelong.Ally || faction == CharacterBelong.Enemy)
                    {
                        Drive(member, actor, faction, actions);
                    }
                }
            }
            finally { _driving = false; }
            if (CanDriveAttempt(attackSlots))
            {
                FinishRally(CharacterBelong.Ally);
                FinishRally(CharacterBelong.Enemy);
            }
            PublishOrderReceipts();
        }

        private bool CanDriveAttempt(MissionAttackSlots3D attackSlots) => IsRunning && ReferenceEquals(_attackSlots, attackSlots);

        private void ObserveObjective()
        {
            if (ReferenceEquals(_observedObjective, objective))
            {
                if (_observedObjective != null && _observedAttempt != _observedObjective.AttemptVersion)
                {
                    _observedAttempt = _observedObjective.AttemptVersion;
                    CloseEncounterAttempt();
                }
                return;
            }
            UnobserveObjective();
            _approachRoutes?.HandOffCurrentJumps();
            _lastApproachSightings.Clear();
            _observedObjective = objective;
            if (_observedObjective != null)
            {
                _observedAttempt = _observedObjective.AttemptVersion;
                if (enemyRallyOnStart) { _observedObjective.Started += OnEncounterStarted; }
                _observedObjective.Ended += OnEncounterEnded;
            }
        }

        private void UnobserveObjective()
        {
            _openingEnemyRallyAttempt = 0;
            if (_observedObjective == null) { return; }
            _observedObjective.Started -= OnEncounterStarted;
            _observedObjective.Ended -= OnEncounterEnded;
        }

        private void OnEncounterStarted()
        {
            if (!enemyRallyOnStart || !_observedObjective.IsGroupBattle || enemyCommander == null) { return; }
            _openingEnemyRallyAttempt = _observedObjective.AttemptVersion;
            _openingEnemyRallyCommander = enemyCommander.Actor;
        }

        private void IssueOpeningEnemyRally()
        {
            if (_openingEnemyRallyAttempt == 0 || _openingEnemyRallyAttempt != _observedAttempt
                || _orders.ContainsKey(CharacterBelong.Enemy))
            {
                _openingEnemyRallyAttempt = 0;
                return;
            }

            ActorRef commander = enemyCommander != null ? enemyCommander.Actor : default;
            if (!commander.IsValid) { return; }
            if (_openingEnemyRallyCommander.IsValid && _openingEnemyRallyCommander != commander)
            {
                _openingEnemyRallyAttempt = 0;
                return;
            }

            if (TryIssue(enemyCommander, FieldOrderIssuer.EnemyCommander, BroadcastAction.Rally))
            {
                _orders[CharacterBelong.Enemy].commanderAnchorsRally = true;
                _openingEnemyRallyAttempt = 0;
            }
        }

        private void OnEncounterEnded(ChallengeState _)
        {
            // 先に呼ばれた終了購読者が次の試行を開始し、発令している場合がある。
            if (_observedObjective != null && _observedObjective.IsRunning) { ObserveObjective(); }
            else
            {
                _openingEnemyRallyAttempt = 0;
                CloseEncounterAttempt();
            }
        }

        private void CloseEncounterAttempt()
        {
            _approachRoutes?.HandOffCurrentJumps();
            ClearOrdersAndSlots();
        }

        private void CaptureFrame()
        {
            _participants.Clear();
            _activeCombatants.Clear();
            if (IsParticipant(knight)) { _participants.Add(knight.Actor); }
            _combatants.RemoveWhere(member => member == null);
            foreach (EncounterCombatant3D member in _combatants)
            {
                if (!member.isActiveAndEnabled || !IsParticipant(member.Actor)) { continue; }
                _activeCombatants.Add(member);
                _participants.Add(member.Actor.Actor);
            }
            _activeCombatants.Sort(CompareAssignmentPriority);
            _observation.Capture(_participants, sightRange, obstructionLayers, gameObject.scene);
            PruneApproachSightings();
            if (approachWaypoints?.Length > 0) { _approachRoutes ??= new EncounterApproachRoutes3D(); }
            _approachRoutes?.BeginObservation(_observation.Tick, _participants);
        }

        private static bool CanReceiveRally(Order order, ActorRef owner)
            => (!order.commanderAnchorsRally || order.source != owner) && !HasFailedRally(order, owner);

        private void Drive(EncounterCombatant3D member, CharacterActor3D actor, CharacterBelong faction,
            GameActionRuntime actions)
        {
            ActorRef owner = actor.Actor;
            bool movementBlocked = IsMovementBlocked(owner, actions);
            bool detachedJump = actor.Motor.IsFinishingEncounterJump;
            Vector3 airborne = Vector3.zero;
            if (detachedJump || _approachRoutes != null && _approachRoutes.TryContinueJump(actor, movementBlocked, out airborne))
            {
                if (_orders.TryGetValue(faction, out Order crossingOrder) && crossingOrder.action == BroadcastAction.Rally
                    && CanReceiveRally(crossingOrder, owner))
                {
                    _unfinishedRallies.Add(crossingOrder);
                    RecordRallyReceipt(crossingOrder, actor, FieldOrderReceiptStatus.Pending);
                }
                if (!detachedJump) { actor.Motor.SimulateFixedStep(airborne, false, Time.fixedDeltaTime); }
                return;
            }
            if (movementBlocked)
            {
                if (_orders.TryGetValue(faction, out Order pending) && pending.action == BroadcastAction.Rally
                    && CanReceiveRally(pending, owner))
                {
                    _unfinishedRallies.Add(pending);
                    RecordRallyReceipt(pending, actor, FieldOrderReceiptStatus.Pending);
                }
                else if (actions.IsPrimaryExecuting(owner.Hash))
                {
                    AssignStation(member, owner, faction);
                }
                actor.Motor.SimulateFixedStep(Vector3.zero, false, Time.fixedDeltaTime);
                return;
            }

            bool hasSighting = _observation.TryChooseSighting(owner, default, out EncounterSighting3D sighting);
            Vector3? destination = null;
            bool canAttack = true;
            bool approachesTarget = false;
            if (_orders.TryGetValue(faction, out Order order))
            {
                int assigned = _orderAssignments.TryGetValue(faction, out int count) ? count : 0;
                switch (order.action)
                {
                    case BroadcastAction.Rally:
                        if (CanReceiveRally(order, owner)
                            && MultiLockTargeting3D.TryGetActor(order.source, out CharacterActor3D leader))
                        {
                            destination = RallyPosition(leader, assigned);
                            canAttack = false;
                            RecordRallyReceipt(order, actor, FieldOrderReceiptStatus.Accepted);
                            if (!CloseTo(actor.Motor.FeetPosition, destination.Value)) { _unfinishedRallies.Add(order); }
                        }
                        break;
                    case BroadcastAction.DefendPoint:
                        if (assigned < defendersPerOrder)
                        {
                            Vector3 point = order.surface.transform.TransformPoint(order.localPoint);
                            if (ReserveDefendStation(owner, faction, point))
                            {
                                destination = point;
                                canAttack = CloseTo(actor.Motor.FeetPosition, point) && actor.Motor.Ground.Surface == order.surface;
                            }
                        }
                        break;
                    case BroadcastAction.FocusFire:
                        hasSighting = _observation.TryChooseSighting(owner, order.target, out sighting);
                        if (hasSighting)
                        {
                            destination = sighting.Position;
                            approachesTarget = true;
                        }
                        else { canAttack = false; }
                        break;
                    case BroadcastAction.DesignateTarget when !hasSighting:
                        if (_observation.TryChooseSighting(owner, order.target, out EncounterSighting3D ordered))
                        {
                            hasSighting = true;
                            sighting = ordered;
                            destination = ordered.Position;
                            approachesTarget = true;
                        }
                        break;
                }
                if (destination.HasValue) { _orderAssignments[faction] = assigned + 1; }
            }

            if (!destination.HasValue)
            {
                Transform station = AssignStation(member, owner, faction);
                if (station != null)
                {
                    destination = station.position;
                    canAttack &= CloseTo(actor.Motor.FeetPosition, station.position);
                }
                else if (member.Home != null) { destination = member.Home.position; }
                else if (hasSighting && !member.PrefersFrontStation)
                {
                    destination = sighting.Position;
                    approachesTarget = true;
                }
            }

            bool autonomousPursuit = member.Attack != null && !member.PrefersFrontStation && !_orders.ContainsKey(faction);
            bool followsReport = false;
            if (autonomousPursuit && approachesTarget) { _lastApproachSightings[owner] = (faction, sighting); }
            else if (autonomousPursuit && !hasSighting && !destination.HasValue
                && TryGetApproachReport(owner, out EncounterSighting3D report)
                && !CloseTo(actor.Motor.FeetPosition, report.Position))
            {
                destination = report.Position;
                followsReport = true;
            }
            else { _lastApproachSightings.Remove(owner); }

            Vector3 move = Vector3.zero;
            bool jumpPressed = false;
            if (canAttack && hasSighting && member.Attack != null && actor.Motor.IsGrounded
                && sighting.Observer == owner)
            {
                Vector3 offset = sighting.Position - actor.Motor.FeetPosition;
                if (offset.sqrMagnitude <= member.AttackRange * member.AttackRange)
                {
                    if (!TryShootExplosive(actor, sighting, member.Attack, actions))
                    {
                        Vector3 facing = Horizontal(offset);
                        if (facing.sqrMagnitude > 0.001f) { actor.transform.rotation = Quaternion.LookRotation(facing); }
                        _attackSlots.TryExecute(actor, sighting.Target, member.Attack, out _,
                            allowDetonation: explosiveProps == null || explosiveProps.Length == 0);
                    }
                    _approachRoutes?.Remove(owner);
                    actor.Motor.SimulateFixedStep(Vector3.zero, false, Time.fixedDeltaTime);
                    return;
                }
            }

            if (approachesTarget && canAttack && member.Attack != null && approachWaypoints?.Length > 0)
            {
                EncounterJumpLink3D[] links = member.CanUseJumpLinks ? approachJumpLinks : null;
                if (_approachRoutes.TryPrepare(actor, sighting, member.AttackRange, approachWaypoints, links,
                    approachGroundLayers, obstructionLayers, out EncounterApproachRoutes3D.Decision approach))
                {
                    // この観測で選んだ相手と経路を受け取り、移動前に区間を再確認する。
                    _approachRoutes.TryFollow(actor, sighting.Target, approach, links != null,
                        approachGroundLayers, obstructionLayers, out move, out jumpPressed);
                }
            }
            else
            {
                _approachRoutes?.Remove(owner);
                if (followsReport)
                {
                    // 古い報告では座標だけを使い、現在の床と遮蔽を確認して進む。
                    if (Mathf.Abs(actor.Motor.FeetPosition.y - destination.Value.y) <= VerticalArrival)
                    {
                        move = EncounterApproachRoutes3D.WalkStepTowardPoint(actor, destination.Value, 0f,
                            approachGroundLayers, obstructionLayers);
                    }
                }
                else if (destination.HasValue && !CloseTo(actor.Motor.FeetPosition, destination.Value))
                {
                    move = Horizontal(destination.Value - actor.Motor.FeetPosition).normalized;
                }
            }
            actor.Motor.SimulateFixedStep(move, jumpPressed, Time.fixedDeltaTime);
        }

        private bool TryShootExplosive(CharacterActor3D actor, in EncounterSighting3D sighting, AttackInfo attack,
            GameActionRuntime actions)
        {
            if (explosiveProps == null || explosiveProps.Length == 0 || attack.attack3D.shape != AttackShape3D.Projectile)
            {
                return false;
            }
            _explosiveAim ??= new EncounterExplosiveAim3D();
            if (!_explosiveAim.TrySelect(actor, sighting, attack, explosiveProps, sightRange, obstructionLayers,
                actions, out EncounterExplosiveAim3D.Selection selection)) { return false; }

            Vector3 facing = Horizontal(selection.HitCollider.bounds.center - actor.Motor.FeetPosition);
            if (facing.sqrMagnitude > 0.001f) { actor.transform.rotation = Quaternion.LookRotation(facing); }
            return _attackSlots.TryExecuteExplosive(actor, attack, selection, out _);
        }

        private Transform AssignStation(EncounterCombatant3D member, ActorRef owner, CharacterBelong faction)
        {
            if (!member.PrefersFrontStation) { return null; }
            Transform front = faction == CharacterBelong.Ally ? alliedFrontStation : enemyFrontStation;
            Transform reserve = faction == CharacterBelong.Ally ? alliedReserveStation : enemyReserveStation;
            Transform assigned = front != null && _occupiedStations.Add(front) ? front
                : reserve != null && _occupiedStations.Add(reserve) ? reserve : null;
            if (assigned != null) { _assignedStations.Add(owner, assigned); }
            return assigned;
        }

        private bool ReserveDefendStation(ActorRef owner, CharacterBelong faction, Vector3 destination)
        {
            Transform front = faction == CharacterBelong.Ally ? alliedFrontStation : enemyFrontStation;
            Transform reserve = faction == CharacterBelong.Ally ? alliedReserveStation : enemyReserveStation;
            Transform station = front != null && CloseTo(front.position, destination) ? front
                : reserve != null && CloseTo(reserve.position, destination) ? reserve : null;
            if (station == null) { return true; }
            if (!_occupiedStations.Add(station)) { return false; }
            _assignedStations.Add(owner, station);
            return true;
        }

        private void ExpireOrder(CharacterBelong faction)
        {
            if (!_orders.TryGetValue(faction, out Order order)) { return; }
            if (!MultiLockTargeting3D.TryGetActor(order.source, out CharacterActor3D leader) || Faction(leader) != faction
                || (order.action == BroadcastAction.Rally
                    ? !IsParticipant(leader) || !IsCommander(leader, order.issuer)
                    : !_participants.Contains(order.source))
                || (order.target.IsValid && (!_participants.Contains(order.target)
                    || !MultiLockTargeting3D.TryGetActor(order.target, out CharacterActor3D target)
                    || Faction(target) != (faction == CharacterBelong.Ally ? CharacterBelong.Enemy : CharacterBelong.Ally)))
                || (order.action == BroadcastAction.DefendPoint && !IsValidSurface(order.surface)))
            {
                EndOrder(faction, order, FieldOrderReceiptStatus.Failed);
                return;
            }
            DropMissingRallyRecipients(faction, order);
        }

        private void ClearOrdersAndSlots()
        {
            _lastApproachSightings.Clear();
            MissionAttackSlots3D attackSlots = _attackSlots;
            _attackSlots = null;
            foreach (Order order in _orders.Values) { CloseRallyReceipts(order, FieldOrderReceiptStatus.Cancelled); }
            _orders.Clear();
            _orderAssignments.Clear();
            _unfinishedRallies.Clear();
            _assignedStations.Clear();
            attackSlots?.Dispose();
        }

        private void PruneApproachSightings()
        {
            Scene scope = gameObject.scene;
            if (scope != _lastApproachScope)
            {
                _lastApproachSightings.Clear();
                _lastApproachScope = scope;
            }
            foreach (var item in _lastApproachSightings)
            {
                if (!_observation.CanRetainSighting(item.Key, item.Value.faction, item.Value.sighting))
                {
                    _expiredApproachSightings.Add(item.Key);
                }
            }
            RemoveExpiredApproachSightings();
        }

        private void ForgetApproachSightingsFor(ActorRef actor)
        {
            _lastApproachSightings.Remove(actor);
            foreach (var item in _lastApproachSightings)
            {
                EncounterSighting3D report = item.Value.sighting;
                if (report.Observer == actor || report.Target == actor) { _expiredApproachSightings.Add(item.Key); }
            }
            RemoveExpiredApproachSightings();
        }

        private void RemoveExpiredApproachSightings()
        {
            foreach (ActorRef owner in _expiredApproachSightings) { _lastApproachSightings.Remove(owner); }
            _expiredApproachSightings.Clear();
        }

        private bool TryGetApproachReport(ActorRef owner, out EncounterSighting3D report)
        {
            report = default;
            if (!_lastApproachSightings.TryGetValue(owner, out var remembered)
                || !MultiLockTargeting3D.TryGetActor(remembered.sighting.Target, out CharacterActor3D target)
                || !IsParticipant(target) || target.gameObject.scene.GetPhysicsScene() != remembered.sighting.World) { return false; }
            report = remembered.sighting;
            return true;
        }

        private static bool IsMovementBlocked(ActorRef actor, GameActionRuntime actions)
            => actions.IsMovementBlocked(actor.Hash) || GameManager.Data.GetStatusEffects(actor.Hash).BlocksActions;

        private void FinishRally(CharacterBelong faction)
        {
            if (_orders.TryGetValue(faction, out Order order) && order.action == BroadcastAction.Rally
                && _orderAssignments.ContainsKey(faction) && !_unfinishedRallies.Contains(order))
            {
                ExpireOrder(faction);
                EndOrder(faction, order, FieldOrderReceiptStatus.Completed);
            }
        }

        private bool IsParticipant(CharacterActor3D actor) => actor != null && actor.isActiveAndEnabled && actor.IsAlive
            && actor.gameObject.scene == gameObject.scene
            && !GameManager.Data.GetFlags(actor.Actor.Hash).IsVanished;

        private bool IsCommander(CharacterActor3D source, FieldOrderIssuer issuer) => issuer switch
        {
            FieldOrderIssuer.Player => source == knight && (GameManager.Data.GetFlags(source.Actor.Hash).Feature & CharacterFeature.Player) != 0,
            FieldOrderIssuer.CompanionAI => source == alliedCommander && Faction(source) == CharacterBelong.Ally,
            FieldOrderIssuer.EnemyCommander => source == enemyCommander && Faction(source) == CharacterBelong.Enemy,
            _ => false,
        };

        private bool TryGetFloorPoint(Collider surface, Vector3 point, out Vector3 floorPoint)
        {
            floorPoint = default;
            if (!IsValidSurface(surface) || !float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z)
                || !surface.Raycast(new Ray(point + Vector3.up * 0.10f, Vector3.down), out RaycastHit hit, 0.20f)
                || hit.normal.y <= 0.5f) { return false; }
            floorPoint = hit.point;
            return true;
        }

        private bool IsValidSurface(Collider surface) => surface != null && surface.enabled && surface.gameObject.activeInHierarchy
            && !surface.isTrigger && surface.gameObject.scene == gameObject.scene
            && surface.GetComponentInParent<CharacterActor3D>() == null;

        private static CharacterBelong Faction(CharacterActor3D actor)
            => GameManager.Data.GetFlags(actor.Actor.Hash).Belong & (CharacterBelong.Ally | CharacterBelong.Enemy);

        private static Vector3 RallyPosition(CharacterActor3D leader, int index)
        {
            float side = index % 2 == 0 ? -1f : 1f;
            float row = 1f + index / 2;
            return leader.Motor.FeetPosition + (side * leader.transform.right - leader.Motor.Facing * row) * 0.85f;
        }

        private static int CompareAssignmentPriority(EncounterCombatant3D left, EncounterCombatant3D right)
        {
            int order = left.AssignmentPriority.CompareTo(right.AssignmentPriority);
            return order != 0 ? order : left.Actor.Actor.Hash.CompareTo(right.Actor.Actor.Hash);
        }

        private static bool CloseTo(Vector3 origin, Vector3 destination)
        {
            Vector3 offset = destination - origin;
            return Mathf.Abs(offset.y) <= VerticalArrival && Horizontal(offset).sqrMagnitude <= StationArrival * StationArrival;
        }

        private static Vector3 Horizontal(Vector3 vector) => new(vector.x, 0f, vector.z);
    }
}
