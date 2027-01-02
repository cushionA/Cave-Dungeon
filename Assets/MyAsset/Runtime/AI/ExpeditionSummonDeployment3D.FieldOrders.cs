using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class ExpeditionSummonDeployment3D
    {
        private const float k_RallyArrival = 1.15f;
        private const float k_DefendArrival = 0.3f;

        [SerializeField] private string dialogueDeploymentModeId;
        [SerializeField, Min(0f), Tooltip("出撃会話の護衛モードを維持する秒数。0 は解除または別の号令に置き換わるまで維持。")]
        private float dialogueDeploymentModeSeconds;

        private struct ExplorationOrder
        {
            public int team;
            public FieldOrder command;
            public FieldOrderDesignations3D designations;
            public Collider surface;
            public Vector3 surfacePoint;
            public long id;
            public GameEvents receiptOrigin;
            public string modeId;
            public double modeDeadline;
            public Dictionary<ActorRef, (CharacterActor3D actor, FieldOrderReceiptStatus status)> recipients;
        }

        internal EncounterCombat3D FindOrderEncounter(CharacterActor3D source)
        {
            foreach (var encounter in encounters)
            {
                if (encounter != null && encounter.CanReceivePlayerOrders(source)) { return encounter; }
            }
            return null;
        }

        public BroadcastAction? ActiveExplorationOrder => _normal != null && _normal.order.command.Source.IsValid
            ? _normal.order.command.Action : null;

        internal bool TryReadExplorationOrder(ActorRef knight, out BroadcastAction? action, out Vector3 point, int team = -1)
        {
            action = null;
            point = default;
            if (_normal == null || !knight.IsValid || team < -1 || team >= ExpeditionSquad.k_TeamCount) { return false; }
            ExplorationOrder order = _normal.OrderFor(team);
            if (order.command.Source != knight
                || order.command.Issuer != FieldOrderIssuer.Player
                || _normal.orderSaves == null || !ReferenceEquals(_normal.orderSaves, GameManager.Saves)
                || _normal.orderLoadRevision != _normal.orderSaves.LoadRevision) { return false; }
            if (order.command.Action == BroadcastAction.DefendPoint)
            {
                if (!IsOrderSurface(order.surface)) { return false; }
                point = order.surface.transform.TransformPoint(order.surfacePoint);
            }
            action = order.command.Action;
            return true;
        }

        internal bool IsFollowingExplorationOrder(ActorRef recipient)
        {
            if (_normal == null || !MultiLockTargeting3D.TryGetActor(recipient, out CharacterActor3D actor)) { return false; }
            ExplorationOrder order = _normal.OrderFor(actor.OrderTeam);
            if (order.recipients == null || !order.recipients.TryGetValue(recipient, out var response)) { return false; }
            return response.status == FieldOrderReceiptStatus.Accepted
                || (order.command.Action == BroadcastAction.DefendPoint
                    && response.status == FieldOrderReceiptStatus.Completed);
        }

        internal bool IsDefenseBreached(Vector3 point, float radius)
        {
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null || explorationLeader == null) { return false; }
            float rangeSquared = radius * radius;
            for (int i = 0; i < spatial.Count; i++)
            {
                ActorRef candidate = spatial.ActorAt(i);
                if (spatial.TryGetSampled(candidate, out ActorPose3D pose, out _, out _)
                    && (pose.feet - point).sqrMagnitude <= rangeSquared
                    && TryGetHostile(explorationLeader, candidate, out CharacterActor3D hostile) && hostile.IsAlive)
                {
                    return true;
                }
            }
            return false;
        }

        internal bool CanReceiveExplorationOrders(CharacterActor3D source) => isActiveAndEnabled && !_changing
            && source != null && source == explorationLeader && source.gameObject.scene == gameObject.scene
            && IsExplorationLeaderAvailable() && FindOrderEncounter(source) == null;

        public bool TryIssueExplorationOrder(CharacterActor3D source, BroadcastAction action, ActorRef target = default,
            Vector3? position = null, Collider surface = null, float aimRange = 20f, int team = -1)
        {
            Deployment group = _normal;
            SaveManager saves = GameManager.Saves;
            GameEvents events = GameManager.Events;
            if (group == null || saves == null || events == null || !CanReceiveExplorationOrders(source)
                || !FieldOrderCatalog.Allows(action, FieldOrderIssuer.Player)) { return false; }

            if (team < -1 || team >= ExpeditionSquad.k_TeamCount) { return false; }
            // 先に応じた隊でだけIDを発行し、後続の隊も同じ号令への応答として集計する。
            long issuedId = 0;
            if (group.teamMask != 0 && team == -1)
            {
                bool issued = false;
                for (int i = 0; i < ExpeditionSquad.k_TeamCount; i++)
                {
                    if ((group.teamMask & (1 << i)) == 0) { continue; }
                    issued |= IssueToTeam(group, saves, events, source, action, target, position, surface,
                        aimRange, i, ref issuedId);
                }
                return issued;
            }
            return IssueToTeam(group, saves, events, source, action, target, position, surface, aimRange, team, ref issuedId);
        }

        private bool IssueToTeam(Deployment group, SaveManager saves, GameEvents events, CharacterActor3D source,
            BroadcastAction action, ActorRef target, Vector3? position, Collider surface, float aimRange, int team, ref long issuedId)
        {
            if (team >= 0 && (group.teamMask == 0 || !HasLivingTeam(team))) { return false; }
            if (action == BroadcastAction.ReleaseOrder)
            {
                EndExplorationOrder(group, FieldOrderReceiptStatus.Cancelled, team);
                return true;
            }
            if (!AnyOrderRecipients(group, action, team)) { return false; }

            ExplorationOrder order = new() { team = team, command = new FieldOrder(action, FieldOrderIssuer.Player, source.Actor, target) };
            switch (action)
            {
                case BroadcastAction.Rally:
                    // 次の固定更新を待つ間も、新しい集合指示の起点を使って到着を判定する。
                    GameManager.SampleCharacterSpatial(source);
                    break;
                case BroadcastAction.DesignateTarget:
                case BroadcastAction.FocusFire:
                    if (!(aimRange > 0f) || !float.IsFinite(aimRange) || !TryGetHostile(source, target, out CharacterActor3D hostile)
                        || !CompanionTactics3D.CanSee(source, hostile, aimRange, followObstructionLayers)) { return false; }
                    if (action == BroadcastAction.DesignateTarget && !TryDesignateIdleSummons(group, ref order)) { return false; }
                    break;
                case BroadcastAction.DefendPoint:
                    if (!(aimRange > 0f) || !float.IsFinite(aimRange) || !position.HasValue
                        || !TryGetOrderFloor(surface, position.Value, out Vector3 point)
                        || (source.Body.bounds.center - point).sqrMagnitude > aimRange * aimRange) { return false; }
                    order.surface = surface;
                    order.surfacePoint = surface.transform.InverseTransformPoint(point);
                    break;
                default:
                    return false;
            }

            if (issuedId == 0) { issuedId = events.AllocateFieldOrderId(); }
            order.id = issuedId;
            BeginExplorationOrder(group, saves, events, order);
            return true;
        }

        private bool TryDesignateIdleSummons(Deployment group, ref ExplorationOrder order)
        {
            ExplorationOrder previous = group.OrderFor(order.team);
            if (previous.command.Action == BroadcastAction.FocusFire
                && TryGetHostile(explorationLeader, previous.command.Target, out _)) { return false; }
            order.designations = new FieldOrderDesignations3D();
            bool received = false;
            foreach ((CharacterActor3D actor, string _) in group.units)
            {
                if (!IsOrderRecipient(actor) || actor.OrderTeam != order.team || !TryGetOrderAttack(actor, out _)) { continue; }
                received |= order.designations.Offer(actor, order.command.Target, false, previous.designations);
            }
            return received;
        }

        public void ApplyConfirmedDialogueMode(bool deployed)
        {
            if (!deployed || string.IsNullOrWhiteSpace(dialogueDeploymentModeId)
                || !float.IsFinite(dialogueDeploymentModeSeconds) || dialogueDeploymentModeSeconds < 0f
                || !TryGetComponent(out CompanionController3D sister)) { return; }
            TryBeginExplorationModeSync(sister, dialogueDeploymentModeId, protectLeader: true,
                duration: dialogueDeploymentModeSeconds);
        }

        internal bool TryIssueExplorationModeSync(CompanionController3D source, string modeId)
            => TryBeginExplorationModeSync(source, modeId, protectLeader: false, duration: 0f);

        private bool TryBeginExplorationModeSync(CompanionController3D source, string modeId, bool protectLeader, float duration)
        {
            Deployment group = _normal;
            SaveManager saves = GameManager.Saves;
            GameEvents events = GameManager.Events;
            if (group == null || saves == null || events == null || !CanReceiveExplorationOrders(explorationLeader)
                || !IsSisterRallyRecipient() || source == null || source.gameObject != _sister.gameObject
                || !source.TryResolveExplorationMode(modeId, out _)) { return false; }

            if (protectLeader && HasCurrentManualExplorationOrder(group, saves)) { return false; }

            ActorRef target = protectLeader ? explorationLeader.Actor : default;
            if (protectLeader && !target.IsValid) { return false; }
            BeginExplorationOrder(group, saves, events, new ExplorationOrder
            {
                team = -1,
                id = events.AllocateFieldOrderId(),
                command = new FieldOrder(BroadcastAction.ModeSync, FieldOrderIssuer.CompanionAI, _sister.Actor, target),
                modeId = modeId,
                modeDeadline = duration > 0f ? Time.fixedTimeAsDouble + duration : 0d,
            });
            return true;
        }

        private bool HasCurrentManualExplorationOrder(Deployment group, SaveManager saves)
        {
            if (!ReferenceEquals(group.orderSaves, saves) || group.orderLoadRevision != saves.LoadRevision) { return false; }
            for (int team = -1; team < ExpeditionSquad.k_TeamCount; team++)
            {
                FieldOrder command = group.OrderFor(team).command;
                if (command.Issuer == FieldOrderIssuer.Player && command.Source == explorationLeader.Actor) { return true; }
            }
            return false;
        }

        private void BeginExplorationOrder(Deployment group, SaveManager saves, GameEvents events, ExplorationOrder order)
        {
            order.receiptOrigin = events;
            order.recipients = new();
            if (group.orderSaves != null && (!ReferenceEquals(group.orderSaves, saves) || group.orderLoadRevision != saves.LoadRevision))
            {
                ClearExplorationOrder(group);
            }
            EndExplorationOrder(group, FieldOrderReceiptStatus.Cancelled, order.team);
            group.OrderFor(order.team) = order;
            group.orderSaves = saves;
            group.orderLoadRevision = saves.LoadRevision;
        }

        internal long GetSisterModeSync(CharacterActor3D sister, out int mode)
        {
            mode = default;
            Deployment group = _normal;
            if (group == null || sister != _sister
                || !CanReceiveExplorationOrders(explorationLeader) || !ReferenceEquals(group.orderSaves, GameManager.Saves)
                || group.orderSaves == null || group.orderLoadRevision != group.orderSaves.LoadRevision) { return 0; }
            ExplorationOrder order = group.order;
            if (order.command.Action != BroadcastAction.ModeSync || HasExpiredModeSync(order)
                || !TryResolveCurrentSisterModeSync(order, explorationLeader, out mode)) { return 0; }
            return order.id;
        }

        internal void ReportSisterModeSync(CharacterActor3D sister, long attempt, bool accepted)
        {
            Deployment group = _normal;
            if (group == null || sister != _sister || group.order.id != attempt
                || group.order.command.Source != sister.Actor) { return; }
            RecordExplorationOrderReceipt(group, sister,
                accepted ? FieldOrderReceiptStatus.Accepted : FieldOrderReceiptStatus.Pending);
        }

        private bool TryResolveCurrentSisterModeSync(in ExplorationOrder order, CharacterActor3D leader, out int mode)
        {
            mode = default;
            return IsSisterRallyRecipient() && order.command.Source == _sister.Actor
                && (!order.command.Target.IsValid || (leader != null && order.command.Target == leader.Actor))
                && _sister.TryGetComponent(out CompanionController3D controller)
                && controller.TryResolveExplorationMode(order.modeId, out mode);
        }

        private static bool HasExpiredModeSync(in ExplorationOrder order)
            => order.command.Action == BroadcastAction.ModeSync && order.modeDeadline > 0d
                && Time.fixedTimeAsDouble >= order.modeDeadline;

        private void PrepareExplorationOrder(Deployment group, CharacterActor3D leader, ref bool transformsSynced)
        {
            if (leader == null || leader.gameObject.scene != gameObject.scene)
            {
                ClearExplorationOrder(group, FieldOrderReceiptStatus.Failed);
                return;
            }
            if (FindOrderEncounter(leader) != null
                || (group.orderSaves != null && (!ReferenceEquals(group.orderSaves, GameManager.Saves)
                    || group.orderLoadRevision != group.orderSaves.LoadRevision)))
            {
                ClearExplorationOrder(group);
                return;
            }

            group.orderAttackSlots?.Refresh();
            ValidateExplorationOrder(group, leader, ref transformsSynced, -1);
            for (int i = 0; i < ExpeditionSquad.k_TeamCount; i++)
            {
                if ((group.teamMask & (1 << i)) != 0) { ValidateExplorationOrder(group, leader, ref transformsSynced, i); }
            }
        }

        private void ValidateExplorationOrder(Deployment group, CharacterActor3D leader, ref bool transformsSynced, int team)
        {
            ExplorationOrder order = group.OrderFor(team);
            FieldOrder command = order.command;
            if (!command.Source.IsValid) { return; }
            if ((command.Action == BroadcastAction.ModeSync
                    ? !TryResolveCurrentSisterModeSync(order, leader, out _) : command.Source != leader.Actor)
                || order.designations != null && !order.designations.HasLivePair()
                || command.Action == BroadcastAction.FocusFire && !TryGetHostile(leader, command.Target, out _)
                || command.Action == BroadcastAction.DefendPoint && !TryGetDefendGround(order, ref transformsSynced, out _))
            {
                EndExplorationOrder(group, FieldOrderReceiptStatus.Failed, team);
                return;
            }
            if (HasExpiredModeSync(order))
            {
                EndExplorationOrder(group, FieldOrderReceiptStatus.Cancelled, team);
                return;
            }
            FailMissingExplorationOrderRecipients(order);
            if (command.Action == BroadcastAction.Rally && IsRallyComplete(group, leader, team))
            {
                CompleteExplorationRally(group, team);
            }
        }

        private void ClearExplorationOrder(Deployment group, FieldOrderReceiptStatus status = FieldOrderReceiptStatus.Cancelled)
        {
            for (int team = -1; team < ExpeditionSquad.k_TeamCount; team++) { EndExplorationOrder(group, status, team); }
            group.orderSaves = null;
            MissionAttackSlots3D attackSlots = group.orderAttackSlots;
            group.orderAttackSlots = null;
            attackSlots?.Dispose();
        }

        private bool TryDriveExplorationOrder(Deployment group, CharacterActor3D actor, CharacterActor3D leader,
            EncounterApproachRoutes3D routes, GameActionRuntime actions, ref bool transformsSynced, out Vector3 direction)
        {
            direction = Vector3.zero;
            ExplorationOrder order = group.OrderFor(actor.OrderTeam);
            if (leader == null || order.command.Source != leader.Actor || actor.gameObject.scene != leader.gameObject.scene) { return false; }

            switch (order.command.Action)
            {
                case BroadcastAction.Rally:
                    RecordExplorationOrderReceipt(group, actor, FieldOrderReceiptStatus.Accepted);
                    direction = FollowExplorationLeader(actor, leader, Mathf.Min(followDistance, k_RallyArrival), routes, ref transformsSynced);
                    return true;
                case BroadcastAction.DefendPoint:
                    if (!TryGetDefendGround(order, ref transformsSynced, out Vector3 ground))
                    {
                        EndExplorationOrder(group, FieldOrderReceiptStatus.Failed, actor.OrderTeam);
                        return false;
                    }
                    RecordExplorationOrderReceipt(group, actor, FieldOrderReceiptStatus.Accepted);
                    Vector3 offset = actor.Motor.FeetPosition - ground;
                    float arrival = k_DefendArrival + 0.01f;
                    if (actor.Motor.IsGrounded && actor.Motor.Ground.Surface == order.surface
                        && offset.x * offset.x + offset.z * offset.z <= arrival * arrival)
                    {
                        RecordExplorationOrderReceipt(group, actor, FieldOrderReceiptStatus.Completed);
                    }
                    routes?.Remove(actor.Actor);
                    direction = EncounterApproachRoutes3D.WalkStepTowardPoint(actor, ground, k_DefendArrival,
                        followGroundLayers, followObstructionLayers);
                    return true;
                case BroadcastAction.DesignateTarget:
                case BroadcastAction.FocusFire:
                    ActorRef preferred = order.command.Target;
                    if (order.designations != null && !order.designations.TryGetTarget(actor.Actor, out preferred)) { return false; }
                    if (!TryGetOrderAttack(actor, out EncounterCombatant3D combatant)
                        || !TryGetHostile(leader, preferred, out CharacterActor3D target)) { return false; }
                    direction = FocusExplorationAttack(group, combatant, actor, target, routes, actions, ref transformsSynced);
                    return true;
                default:
                    return false;
            }
        }

        private Vector3 FocusExplorationAttack(Deployment group, EncounterCombatant3D combatant, CharacterActor3D actor,
            CharacterActor3D target, EncounterApproachRoutes3D routes, GameActionRuntime actions, ref bool transformsSynced)
        {
            ActorRef owner = actor.Actor;
            float range = combatant.AttackRange;
            Vector3 targetFeet = target.Motor.FeetPosition;
            Vector3 offset = targetFeet - actor.Motor.FeetPosition;
            if (actions.IsPrimaryExecuting(owner.Hash) || GameManager.Data.GetStatusEffects(owner.Hash).BlocksActions)
            {
                RecordExplorationOrderReceipt(group, actor, FieldOrderReceiptStatus.Pending);
                return Vector3.zero;
            }
            var geometry = new MissionAttackSlots3D.ObservedGeometry(actor.Motor.Ground.Surface, range, range);
            if (!actor.Motor.IsGuarding && geometry.IsCurrent(actor, target.Actor))
            {
                routes?.Remove(owner);
                offset.y = 0f;
                if (offset.sqrMagnitude > 0.001f) { actor.transform.rotation = Quaternion.LookRotation(offset); }
                group.orderAttackSlots ??= new MissionAttackSlots3D(actions, GameManager.Events);
                long orderId = group.OrderFor(actor.OrderTeam).id;
                bool accepted = group.orderAttackSlots.TryExecute(actor, target.Actor, combatant.Attack, out _,
                    geometry: geometry);
                if (group.OrderFor(actor.OrderTeam).id == orderId)
                {
                    RecordExplorationOrderReceipt(group, actor,
                        accepted ? FieldOrderReceiptStatus.Accepted : FieldOrderReceiptStatus.Pending);
                }
                return Vector3.zero;
            }

            RecordExplorationOrderReceipt(group, actor, FieldOrderReceiptStatus.Pending);
            SyncOrderTransforms(ref transformsSynced);
            var sighting = new EncounterSighting3D(owner, target.Actor, group.followTick, targetFeet, target.Body.bounds.center);
            if (routes != null && routes.TryPrepare(actor, sighting, range, followWaypoints, null, followGroundLayers,
                followObstructionLayers, out EncounterApproachRoutes3D.Decision route))
            {
                if (routes.TryFollow(actor, target.Actor, route, false, followGroundLayers,
                    followObstructionLayers, out Vector3 direction, out _)) { return direction; }
            }
            return EncounterApproachRoutes3D.WalkStepTowardPoint(actor, targetFeet, range * 0.8f,
                followGroundLayers, followObstructionLayers);
        }

        private Vector3 FollowExplorationLeader(CharacterActor3D actor, CharacterActor3D leader, float distance,
            EncounterApproachRoutes3D routes, ref bool transformsSynced)
        {
            if (routes == null) { return CompanionTactics3D.FollowDirection(actor, leader, distance); }
            SyncOrderTransforms(ref transformsSynced);
            return routes.FollowLeader(actor, leader, distance, followWaypoints, followGroundLayers, followObstructionLayers);
        }

        private static void SyncOrderTransforms(ref bool transformsSynced)
        {
            if (transformsSynced) { return; }
            // 固定tickと独立した入力の受付で、号令の候補全体に一度だけ同期する。
            Physics.SyncTransforms();
            transformsSynced = true;
        }

        private static bool TryGetHostile(CharacterActor3D source, ActorRef candidate, out CharacterActor3D target)
            => MultiLockTargeting3D.TryGetActor(candidate, out target) && IsOrderScene(source.gameObject.scene, target.gameObject.scene)
                && AttackTargetRules.CanAffect(source.Actor, GameManager.Data.GetFlags(source.Actor.Hash).Belong,
                    candidate, GameManager.Data.GetFlags(candidate.Hash).Belong, AttackTargetRelation.Hostile);

        private static bool TryGetOrderAttack(CharacterActor3D actor, out EncounterCombatant3D combatant)
            => actor.TryGetComponent(out combatant) && combatant.isActiveAndEnabled && combatant.Attack != null
                && combatant.AttackRange > 0f && float.IsFinite(combatant.AttackRange);

        private bool AnyOrderRecipients(Deployment group, BroadcastAction action, int team)
        {
            if (team < 0 && action == BroadcastAction.Rally && IsSisterRallyRecipient()) { return true; }
            foreach ((CharacterActor3D actor, string _) in group.units)
            {
                if (IsOrderRecipient(actor) && actor.OrderTeam == team && (!FieldOrderCatalog.RequiresTarget(action) || TryGetOrderAttack(actor, out _))) { return true; }
            }
            return false;
        }

        private bool IsRallyComplete(Deployment group, CharacterActor3D leader, int team)
        {
            float range = Mathf.Min(followDistance, k_RallyArrival);
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (!(range > 0f) || !spatial.TryGetSampled(leader.Actor, out ActorPose3D leaderPose, out _, out _)) { return false; }
            if (team < 0 && IsSisterRallyRecipient() && !IsInRange(_sister.Actor))
            {
                return false;
            }
            foreach ((CharacterActor3D actor, string _) in group.units)
            {
                if (IsOrderRecipient(actor) && actor.OrderTeam == team && !IsInRange(actor.Actor))
                {
                    return false;
                }
            }
            return true;

            bool IsInRange(ActorRef actor) => spatial.TryGetSampled(actor, out ActorPose3D pose, out _, out _)
                && (pose.feet - leaderPose.feet).sqrMagnitude <= range * range;
        }

        internal bool TryGetSisterRally(CharacterActor3D sister, CharacterActor3D leader, bool movementBlocked, out float distance)
        {
            distance = Mathf.Min(followDistance, k_RallyArrival);
            Deployment group = _normal;
            if (group == null || distance <= 0f || !float.IsFinite(distance) || sister != _sister || !IsSisterRallyRecipient()
                || !CanReceiveExplorationOrders(leader) || group.orderSaves == null || !ReferenceEquals(group.orderSaves, GameManager.Saves)
                || group.orderSaves.LoadRevision != group.orderLoadRevision) { return false; }
            FieldOrder command = group.order.command;
            if (command.Action != BroadcastAction.Rally || command.Source != leader.Actor) { return false; }
            RecordExplorationOrderReceipt(group, sister,
                movementBlocked ? FieldOrderReceiptStatus.Pending : FieldOrderReceiptStatus.Accepted);
            return !movementBlocked;
        }

        private bool IsSisterRallyRecipient() => IsOrderRecipient(_sister)
            && _sister.TryGetComponent(out CompanionController3D controller) && controller.isActiveAndEnabled;

        private bool IsOrderRecipient(CharacterActor3D actor) => IsLive(actor) && actor.Body.enabled
            && actor.gameObject.scene == gameObject.scene && !IsInEncounter(actor)
            && GameManager.Data.GetFlags(actor.Actor.Hash).Belong == CharacterBelong.Ally
            && !GameManager.Data.GetFlags(actor.Actor.Hash).IsVanished;

        private bool TryGetDefendGround(in ExplorationOrder order, ref bool transformsSynced, out Vector3 floor)
        {
            floor = default;
            if (order.surface == null) { return false; }
            SyncOrderTransforms(ref transformsSynced);
            Vector3 point = order.surface.transform.TransformPoint(order.surfacePoint);
            return TryGetOrderFloor(order.surface, point, out floor);
        }

        private bool TryGetOrderFloor(Collider surface, Vector3 point, out Vector3 floor)
        {
            floor = default;
            if (!IsOrderSurface(surface) || !Finite(point)
                || !surface.Raycast(new Ray(point + Vector3.up * 0.1f, Vector3.down), out RaycastHit hit, 0.2f)
                || hit.normal.y <= 0.5f) { return false; }
            floor = hit.point;
            return true;
        }

        private bool IsOrderSurface(Collider surface) => surface != null && surface.enabled && surface.gameObject.activeInHierarchy
            && !surface.isTrigger && IsOrderScene(gameObject.scene, surface.gameObject.scene)
            && (followGroundLayers.value & (1 << surface.gameObject.layer)) != 0
            && !GameManager.TryGetCharacterCollider(surface, out _);

        private static bool IsOrderScene(Scene persistent, Scene candidate)
            => persistent == candidate || GameManager.LevelStreaming?.IsLoadedAreaOf(persistent, candidate) == true;
    }
}
