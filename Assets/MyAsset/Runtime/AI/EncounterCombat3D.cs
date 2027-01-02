using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using Unity.Profiling;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>陣営別の観測から任務を割り当て、同じ遭遇の3D個体を一度ずつ進める。</summary>
    [DisallowMultipleComponent]
    public sealed partial class EncounterCombat3D : MonoBehaviour
    {
        private static readonly ProfilerMarker s_FixedUpdateMarker = new("EncounterCombat3D.FixedUpdate");
        private static readonly ProfilerMarker s_CaptureFrameMarker = new("EncounterCombat3D.CaptureFrame");
        private static readonly ProfilerMarker s_DriveMarker = new("EncounterCombat3D.Drive");

        private const float StationArrival = 0.32f;
        private const float VerticalArrival = 0.6f;
        [NoAutoStaticsCleanup]
        private static readonly Comparison<EncounterCombatant3D> s_CompareAssignmentPriority = CompareAssignmentPriority;

        private sealed class Order
        {
            private readonly FieldOrder _command;
            internal Order(in FieldOrder command) { _command = command; }

            internal BroadcastAction action => _command.Action;
            internal FieldOrderIssuer issuer => _command.Issuer;
            internal ActorRef source => _command.Source;
            internal ActorRef target => _command.Target;
            internal long id;
            internal int team = -1;
            internal long sharedAttackId;
            internal GameEvents receiptOrigin;
            internal FieldOrderDesignations3D designations;
            internal int focusRecipientLimit;
            internal Dictionary<ActorRef, EncounterCombatant3D> focusRecipients;
            internal Collider surface;
            internal Vector3 localPoint;
            internal Dictionary<ActorRef, FieldOrderReceiptStatus> recipientReceipts;
            internal Dictionary<ActorRef, EncounterCombatant3D.GuardMode> guardModes;
            internal bool commanderAnchorsRally;
            internal ActorRef hitLeader;
            internal ActorRef hitFollower;
            internal double assignedHitDeadline;
            internal float assignedHitExecutionSeconds;
            internal long leadInstance;
            internal long leadGroup;
            internal bool leadCompleted;
            internal ExplosiveProp3D directExplosive;
            internal ulong directExplosiveGeneration;
            internal bool confirmedHit;
            internal bool followerReady;
            internal bool sequenceEnded;
        }

        [SerializeField] private CharacterActor3D knight;
        [SerializeField] private CharacterActor3D alliedCommander;
        [SerializeField] private CharacterActor3D enemyCommander;
        [SerializeField, Min(0), Tooltip("0以外なら味方指揮官は地点防衛を部隊に任せ、この距離を超えたら射撃より騎士との合流を優先する。")]
        private float escortRegroupDistance;
        [SerializeField] private EncounterCombatant3D interruptRequester;
        [SerializeField] private EncounterCombatant3D interruptGuard;
        [SerializeField, Min(0f)] private float interruptTimeout = 0.6f;
        [SerializeField] private bool enemyRallyOnStart;
        [SerializeField] private CharacterActor3D enemyOpeningRallyReporter;
        [SerializeField, Tooltip("開始時に騎士の位置を知らされる敵。待ち伏せ等で明示した個体だけが初期報告を受け取る。")]
        private CharacterActor3D openingKnightObserver;
        private bool _openingKnightReported;
        [SerializeField] private EncounterCombatant3D[] initialCombatants;
        [SerializeField, Tooltip("別の制御で行動する観測対象。遭遇の号令や移動で上書きしない。")]
        private CharacterActor3D[] independentActors = Array.Empty<CharacterActor3D>();
        [SerializeField] private EncounterSession3D objective;
        [SerializeField, Min(0.1f)] private float sightRange = 16f;
        [SerializeField, Range(1, ActionTargetSelection.MaxTargets), Tooltip("シスターが一度に目視して報告する敵の上限。近くて射線の通る相手から選ぶ。")]
        private int sisterSightLimit = 1;
        [SerializeField, Min(0), Tooltip("騎士とシスターがともに敵の射程内にいるとき、騎士を優先する距離差（m）。0で無効。")]
        private float knightCoverDistance;
        [SerializeField] private LayerMask obstructionLayers = Physics.DefaultRaycastLayers;
        internal LayerMask ObstructionLayers => obstructionLayers;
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
        [SerializeField, Tooltip("歩いて渡れない中継点間で、手動リンクのない場合に跳躍か登攀を試す。")]
        private bool generateTraversalLinks;
        [SerializeField, Tooltip("味方が目撃した敵に対して直撃弾で起爆できる装置。最大12個。")]
        private ExplosiveProp3D[] explosiveProps;

        [SerializeField, Tooltip("集中攻撃を開始する先行役。後続役と両方を設定した遭遇だけで有効。")]
        private EncounterCombatant3D assignedHitLeader;
        [SerializeField, Tooltip("先行役が指定対象に命中し、攻撃枠を解放してから攻撃する。")]
        private EncounterCombatant3D assignedHitFollower;
        [SerializeField, Tooltip("任意。先行役の直撃弾でこの装置を起爆した場合だけ後続へ合図する。有限の実行期限が必要。")]
        private ExplosiveProp3D assignedDirectExplosive;
        [SerializeField, Min(0f), Tooltip("集中攻撃の発令から先行攻撃が受理されるまでの秒数。0は期限なし。")]
        private float assignedHitPreparationSeconds;
        [SerializeField, Min(0f), Tooltip("先行攻撃の受理から後続攻撃が受理されるまでの秒数。0は期限なし。")]
        private float assignedHitExecutionSeconds;

        internal readonly struct FocusAttackAdmission
        {
            private readonly EncounterCombat3D _encounter;
            private readonly long _orderId;

            internal FocusAttackAdmission(EncounterCombat3D encounter, long orderId)
            {
                _encounter = encounter;
                _orderId = orderId;
            }

            internal bool TryAdmit(ActorRef owner, ActorRef target, out long sharedOrder)
            {
                sharedOrder = 0;
                if (ReferenceEquals(_encounter, null)) { return true; }
                return _encounter != null && _encounter.CanStartFocusAttack(_orderId, owner, target, out sharedOrder);
            }
        }

        private GameEvents _orderDamageEvents;
        private ActionExecutionSystem _assignedHitExecution;

        private readonly HashSet<EncounterCombatant3D> _combatants = new();
        private EncounterJumpLink3D[] _climbLinks;
        private EncounterJumpLink3D[] _climbSource;
        private readonly List<EncounterCombatant3D> _activeCombatants = new();
        private readonly List<(ActorRef target, AIObservedAttackWindup3D windup)> _targetedMeleeWindups = new();
        private readonly List<ActorRef> _participants = new();
        private readonly EncounterObservation3D _observation = new();
        internal Func<EncounterSighting3D, Vector3, Vector3?> FocusApproach { private get; set; }
        private readonly Dictionary<(CharacterBelong faction, int team), Order> _orders = new();
        private Dictionary<CharacterBelong, Order> _guardModeOrders;
        private readonly Dictionary<ActorRef, Transform> _assignedStations = new();
        private readonly HashSet<Transform> _occupiedStations = new();
        private (ActorRef actor, Transform station) _alliedDefaultFront;
        private (ActorRef actor, Transform station) _enemyDefaultFront;
        private (ActorRef actor, Transform station) _alliedDefaultReserve;
        private (ActorRef actor, Transform station) _enemyDefaultReserve;
        private readonly Dictionary<(CharacterBelong faction, int team), int> _orderAssignments = new();
        private readonly HashSet<Order> _unfinishedRallies = new();
        private readonly Dictionary<ActorRef, (CharacterBelong faction, EncounterSighting3D sighting)> _lastApproachSightings = new();
        private readonly List<ActorRef> _expiredApproachSightings = new();
        private Scene _lastApproachScope;
        private MissionAttackSlots3D _attackSlots;
        private IDisposable _factionChange;
        private EncounterApproachRoutes3D _approachRoutes;
        private EncounterExplosiveAim3D _explosiveAim;
        private EncounterSession3D _observedObjective;
        private uint _observedAttempt;
        private (GameEvents world, EncounterSession3D objective, uint version) _knowledgeAttempt;
        private bool _driving;
        private uint _openingEnemyRallyAttempt;
        private ActorRef _openingEnemyRallyCommander;

        // 入力元の騎士は永続シーンにいるため、加算区画の戦闘をInspectorで参照できない。
        [AutoStaticsCleanup]
        private static readonly HashSet<EncounterCombat3D> s_EnabledEncounters = new();
        internal static bool HasEnabledEncounters => s_EnabledEncounters.Count != 0;
        internal EncounterSession3D OrderSession => objective;

        internal static bool TryCollectKnownLockTargets(CharacterActor3D actor, List<int> hashes)
        {
            EncounterCombat3D source = null;
            bool ambiguous = false;
            foreach (EncounterCombat3D encounter in s_EnabledEncounters)
            {
                if (!encounter.Drives(actor)) { continue; }
                ambiguous = source != null && !encounter._driving;
                source = encounter;
                if (encounter._driving) { break; }
            }
            if (source == null) { return false; }
            // 複数の遭遇に登録された個体で、どこからも駆動されていない場合は副標的を足さない。
            if (ambiguous) { return true; }
            source.SyncKnowledgeAttempt();
            foreach (EncounterSighting3D report in source._observation.KnownTargetsFor(Faction(actor)))
            {
                if (source._observation.CanUseReport(actor.Actor, report) && TargetAtReport(report))
                {
                    hashes.Add(report.Target.Hash);
                }
            }
            return true;
        }

        internal static void ReportBodyContact(CharacterActor3D mover, ActorRef other)
        {
            if (s_EnabledEncounters.Count == 0 || !MultiLockTargeting3D.TryGetLiveActor(other, out CharacterActor3D touched)) { return; }
            foreach (EncounterCombat3D encounter in s_EnabledEncounters)
            {
                encounter.ReportContact(mover, touched);
                encounter.ReportContact(touched, mover);
            }
        }

        internal static BossEncounter3D.ShotOutcome CaptureBossShots(CharacterActor3D shooter)
        {
            foreach (EncounterCombat3D encounter in s_EnabledEncounters)
            {
                if (encounter.objective is BossEncounter3D boss && boss != null && boss.CurrentShots != null
                    && encounter.Drives(shooter)) { return boss.CurrentShots; }
            }
            return null;
        }

        internal static void ReportReceivedDamage(CharacterActor3D defender, ActorRef source)
        {
            if (s_EnabledEncounters.Count == 0 || !MultiLockTargeting3D.TryGetLiveActor(source, out CharacterActor3D attacker)) { return; }
            foreach (EncounterCombat3D encounter in s_EnabledEncounters)
            {
                encounter.ReportContact(defender, attacker);
            }
        }

        internal static EncounterCombat3D FindStreamedOrderReceiver(CharacterActor3D knight)
        {
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (streaming == null || !streaming.IsPersistentScene(knight.gameObject.scene)) { return null; }
            EncounterCombat3D receiver = null;
            foreach (EncounterCombat3D candidate in s_EnabledEncounters)
            {
                if (candidate.objective == null || !streaming.IsLoadedAreaOf(knight.gameObject.scene,
                    candidate.gameObject.scene, requireActive: true) || !candidate.CanReceivePlayerOrders(knight)) { continue; }
                if (receiver != null) { return null; }
                receiver = candidate;
            }
            return receiver;
        }

        private bool IsRunning => isActiveAndEnabled
            && (ReferenceEquals(objective, null) || (objective != null && objective.gameObject.scene == gameObject.scene
                && objective.IsGroupBattle && objective.IsRunning));
        private CharacterActor3D CurrentKnight => ReferenceEquals(objective, null) ? knight
            : IsRunning ? objective.ActiveKnight : null;
        public int AssignedOrderCount => CurrentKnight is { } current && IsParticipant(current)
            && _orderAssignments.TryGetValue((Faction(current), -1), out int count) ? count : 0;
        public BroadcastAction? ActiveOrder => CurrentKnight is { } current && IsParticipant(current)
            && _orders.TryGetValue((Faction(current), -1), out Order order) ? order.action : null;

        internal bool TryGetPlayerOrderInfo(out BroadcastAction? action, out Vector3 defendWorldPoint, out bool hasDefendPoint, int team = -1)
        {
            action = null;
            defendWorldPoint = Vector3.zero;
            hasDefendPoint = false;
            CharacterActor3D current = CurrentKnight;
            if (current == null || !IsParticipant(current)) { return false; }
            if (!_orders.TryGetValue((Faction(current), team), out Order order) || order.issuer != FieldOrderIssuer.Player) { return false; }
            action = order.action;
            if (order.action == BroadcastAction.DefendPoint && order.surface != null)
            {
                defendWorldPoint = order.surface.transform.TransformPoint(order.localPoint);
                hasDefendPoint = true;
            }
            return true;
        }

        internal bool IsTeamAttacking(int team, ActorRef target)
            => target.IsValid && _orders.TryGetValue((CharacterBelong.Ally, team), out Order order)
                && order.issuer == FieldOrderIssuer.Player && order.target == target;

        internal bool HasAcceptedPlayerOrder(ActorRef recipient)
        {
            CharacterActor3D current = CurrentKnight;
            if (current == null || !IsParticipant(current)) { return false; }
            if (!_orders.TryGetValue((Faction(current), TeamOf(recipient)), out Order order) || order.issuer != FieldOrderIssuer.Player
                || order.recipientReceipts == null) { return false; }
            return order.recipientReceipts.TryGetValue(recipient, out FieldOrderReceiptStatus status)
                && (status == FieldOrderReceiptStatus.Accepted
                    || (order.action == BroadcastAction.DefendPoint && status == FieldOrderReceiptStatus.Completed));
        }

        private readonly List<CharacterActor3D> _routBuffer = new List<CharacterActor3D>(32);

        /// <summary>重要目標の達成に伴う敵軍統率崩壊として、指定陣営の生存残党を即時霧散させる。</summary>
        internal int RoutEnemiesOfFaction(CharacterBelong enemyFaction)
        {
            if (enemyFaction != CharacterBelong.Ally && enemyFaction != CharacterBelong.Enemy) { return 0; }
            _routBuffer.Clear();
            foreach (EncounterCombatant3D member in _combatants)
            {
                if (member == null || !member.isActiveAndEnabled) { continue; }
                CharacterActor3D actor = member.Actor;
                if (!IsParticipant(actor) || OriginalFaction(actor) != enemyFaction) { continue; }
                _routBuffer.Add(actor);
            }

            if (_orders.TryGetValue((enemyFaction, -1), out Order activeOrder))
            {
                EndOrder(enemyFaction, activeOrder, FieldOrderReceiptStatus.Cancelled);
            }
            EndGuardModeOrder(enemyFaction, FieldOrderReceiptStatus.Cancelled);

            int routed = 0;
            for (int i = 0; i < _routBuffer.Count; i++)
            {
                CharacterActor3D actor = _routBuffer[i];
                if (actor != null && actor.gameObject.activeSelf)
                {
                    actor.gameObject.SetActive(false);
                    routed++;
                }
            }
            _routBuffer.Clear();
            PublishOrderReceipts();
            return routed;
        }

        /// <summary>指定陣営の生存個体が指定座標の半径内にいるか判定する。</summary>
        internal bool HasLiveFactionWithin(CharacterBelong faction, Vector3 center, float radius)
        {
            if ((faction != CharacterBelong.Ally && faction != CharacterBelong.Enemy)
                || !float.IsFinite(radius) || radius <= 0f) { return false; }
            float radiusSq = radius * radius;
            CharacterSpatialTable spatial = GameManager.Spatial;
            bool Within(CharacterActor3D actor)
            {
                if (!IsParticipant(actor) || Faction(actor) != faction) { return false; }
                Vector3 position = spatial != null && spatial.TryGetSampled(actor.Actor, out ActorPose3D pose, out _, out _)
                    ? pose.feet : actor.transform.position;
                return (position - center).sqrMagnitude <= radiusSq;
            }
            if (Within(CurrentKnight)) { return true; }
            foreach (CharacterActor3D independent in independentActors)
            {
                if (Within(independent)) { return true; }
            }
            foreach (EncounterCombatant3D member in _combatants)
            {
                if (member != null && member.isActiveAndEnabled && Within(member.Actor)) { return true; }
            }
            return false;
        }

        private static CharacterBelong OriginalFaction(CharacterActor3D actor)
            => GameManager.Data.GetFlags(actor.Actor.Hash).OriginalBelong & (CharacterBelong.Ally | CharacterBelong.Enemy);

        private void Awake()
        {
            if (initialCombatants == null) { return; }
            foreach (EncounterCombatant3D combatant in initialCombatants) { Register(combatant); }
        }

        private void OnEnable()
        {
            s_EnabledEncounters.Add(this);
            if (enemyRallyOnStart) { ObserveObjective(); }
        }

        private void OnDisable()
        {
            s_EnabledEncounters.Remove(this);
            UnobserveObjective();
            _observedObjective = null;
            _knowledgeAttempt = default;
            _approachRoutes?.HandOffCurrentJumps();
            ClearKnowledge();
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
            ForgetCombatIntent(combatant);
            _attackSlots?.Invalidate(actor);
        }

        private void ForgetFormerFaction(ActorRef actor)
        {
            if (!GameManager.Actors.IsCurrent(actor)
                || GameManager.Data.GetManaged(actor.Hash) is not CharacterActor3D body || body == null
                || !body.TryGetComponent(out EncounterCombatant3D member) || !_combatants.Contains(member)) { return; }
            // 被弾の解決中は、他の攻撃者の予約の取消を次の Refresh に任せる。
            _commandSummary.Clear();
            ForgetCombatIntent(member);
        }

        private void ForgetCombatIntent(EncounterCombatant3D combatant)
        {
            ActorRef actor = combatant.Actor.Actor;
            combatant.ResetGuardMode(this);
            if (combatant.ProjectileBlocked.Encounter == this) { combatant.ProjectileBlocked = default; }
            _observation.Forget(actor);
            _maneuvers.Remove(actor);
            ForgetApproachSightingsFor(actor);
            if (_alliedDefaultFront.actor == actor) { ReleaseDefaultStation(ref _alliedDefaultFront); }
            if (_enemyDefaultFront.actor == actor) { ReleaseDefaultStation(ref _enemyDefaultFront); }
            if (_alliedDefaultReserve.actor == actor) { ReleaseDefaultStation(ref _alliedDefaultReserve); }
            if (_enemyDefaultReserve.actor == actor) { ReleaseDefaultStation(ref _enemyDefaultReserve); }
            _assignedStations.Remove(actor);
            _approachRoutes?.Release(actor);
            _leverRetryAt.Remove(actor);
            if (_abandonedTraps.Count > 0 && levers != null)
            {
                foreach (Lever3D lever in levers) { _abandonedTraps.Remove((actor, lever)); }
            }
            ReleaseLeversOf(actor);
        }

        public Transform GetAssignedStation(CharacterActor3D actor)
            => actor != null && _assignedStations.TryGetValue(actor.Actor, out Transform station) ? station : null;

        internal bool Drives(CharacterActor3D actor) => IsRunning && IsParticipant(actor)
            && actor != CurrentKnight && actor.TryGetComponent(out EncounterCombatant3D combatant) && combatant.isActiveAndEnabled
            && _combatants.Contains(combatant);

        internal bool IsRegisteredParticipant(CharacterActor3D actor)
            => IsParticipant(actor) && (actor == CurrentKnight || Array.IndexOf(independentActors, actor) >= 0 || Drives(actor));

        internal bool ReportContact(CharacterActor3D observer, CharacterActor3D target)
        {
            if (!IsRunning || !IsRegisteredParticipant(observer) || !IsRegisteredParticipant(target)) { return false; }
            SyncKnowledgeAttempt();
            return _observation.ReportContact(observer, target, gameObject.scene);
        }

        // 接触・被弾の解決中には行動枠をキャンセルしない。ここでは報告を試行単位に区切るだけにする。
        private void SyncKnowledgeAttempt()
        {
            GameEvents world = GameManager.Events;
            uint version = objective != null ? objective.AttemptVersion : 0;
            if (ReferenceEquals(_knowledgeAttempt.world, world) && ReferenceEquals(_knowledgeAttempt.objective, objective)
                && _knowledgeAttempt.version == version) { return; }
            _knowledgeAttempt = (world, objective, version);
            ClearKnowledge();
        }

        private void ClearKnowledge()
        {
            _maneuvers.Clear();
            _openingKnightReported = false;
            _projectileFeedbackGeneration++;
            _observation.ClearKnowledge();
            _commandSummary.Clear();
        }

        internal bool CanReceivePlayerOrders(CharacterActor3D source)
            => IsRunning && IsParticipant(source) && IsCommander(source, FieldOrderIssuer.Player);

        private static int TeamOf(ActorRef owner)
            => MultiLockTargeting3D.TryGetActor(owner, out CharacterActor3D actor) ? actor.OrderTeam : -1;

        // -1 は単一編成の従来号令、複数隊のときは生存している各隊への一括発令。
        public bool TryIssue(CharacterActor3D source, BroadcastAction action, ActorRef target = default,
            Vector3? position = null, Collider surface = null, int team = -1)
            => TryIssue(source, FieldOrderIssuer.Player, action, target, position, surface, team: team);

        public bool TryIssue(CharacterActor3D source, FieldOrderIssuer issuer, BroadcastAction action,
            ActorRef target = default, Vector3? position = null, Collider surface = null, string modeId = null, int team = -1)
        {
            if (team < -1 || team >= ExpeditionSquad.k_TeamCount) { return false; }
            // 一度の号令は全隊で同じ通知IDを使う。命令の失効と解除は引き続き隊ごとに扱う。
            long issuedId = 0;
            if (issuer == FieldOrderIssuer.Player)
            {
                int living = 0;
                foreach (EncounterCombatant3D member in _combatants)
                {
                    if (member == null || !IsParticipant(member.Actor) || member.Actor.OrderTeam < 0
                        || Faction(member.Actor) != CharacterBelong.Ally) { continue; }
                    living |= 1 << member.Actor.OrderTeam;
                }
                if (team >= 0 && (living & (1 << team)) == 0) { return false; }
                if (team < 0 && living != 0)
                {
                    bool issued = false;
                    for (int i = 0; i < ExpeditionSquad.k_TeamCount; i++)
                    {
                        if ((living & (1 << i)) != 0)
                        {
                            issued |= IssueTo(source, issuer, action, target, position, surface, modeId, i, ref issuedId);
                        }
                    }
                    return issued;
                }
            }
            else if (team >= 0) { return false; }
            return IssueTo(source, issuer, action, target, position, surface, modeId, team, ref issuedId);
        }

        private bool IssueTo(CharacterActor3D source, FieldOrderIssuer issuer, BroadcastAction action,
            ActorRef target, Vector3? position, Collider surface, string modeId, int team, ref long issuedId)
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
                if (_orders.TryGetValue((faction, team), out Order released))
                {
                    EndOrder(faction, released, FieldOrderReceiptStatus.Cancelled);
                }
                if (team < 0) { EndGuardModeOrder(faction, FieldOrderReceiptStatus.Cancelled); }
                return true;
            }

            bool requiresTarget = FieldOrderCatalog.RequiresTarget(action);
            Vector2? orderPosition = action == BroadcastAction.DefendPoint && position is Vector3 point
                ? new Vector2(point.x, point.z) : null;
            Order order = new(new FieldOrder(action, issuer, source.Actor, requiresTarget ? target : default, orderPosition)) { team = team };
            if (action == BroadcastAction.ModeSync)
            {
                if (!IsRegisteredParticipant(source) || string.IsNullOrWhiteSpace(modeId) || target.IsValid
                    || position.HasValue || surface != null || !TryFindGuardModeRecipients(order, faction, modeId)) { return false; }

                order.id = events.AllocateFieldOrderId();
                order.receiptOrigin = events;
                EndGuardModeOrder(faction, FieldOrderReceiptStatus.Cancelled);
                _guardModeOrders ??= new Dictionary<CharacterBelong, Order>();
                _guardModeOrders[faction] = order;
                return true;
            }

            CharacterActor3D designatedTarget = null;
            if (requiresTarget)
            {
                if (!_driving) { CaptureFrame(); }
                if (!MultiLockTargeting3D.TryGetLiveActor(target, out designatedTarget) || !IsRegisteredParticipant(designatedTarget)
                    || !source.Body.enabled || !designatedTarget.Body.enabled
                    || !AttackTargetRules.CanAffect(source.Actor, faction, target, Faction(designatedTarget), AttackTargetRelation.Hostile)
                    || (issuer != FieldOrderIssuer.Player && !_observation.KnowsTarget(order.source, target))) { return false; }
                Game.Core.CharacterInfo definition = designatedTarget.Definition;
                int targetingLimit = definition != null ? definition.targetingLimit : 0;
                if (action == BroadcastAction.DesignateTarget)
                {
                    if (!TryDesignateIdleMembers(order, faction, targetingLimit)) { return false; }
                }
                else if (targetingLimit > 0)
                {
                    AssignLimitedFocusRecipients(order, faction, targetingLimit);
                    if (team >= 0 && order.focusRecipients.Count == 0) { return false; }
                }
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

            if (issuedId == 0) { issuedId = events.AllocateFieldOrderId(); }
            order.id = issuedId;
            order.receiptOrigin = events;
            order.sharedAttackId = order.id;
            if (team >= 0 && action == BroadcastAction.FocusFire)
            {
                // 同じ標的への明示的な集中攻撃だけ攻撃枠を共有する。受領・解除は隊ごと。
                foreach (Order other in _orders.Values)
                {
                    if (other.team >= 0 && other.team != team && other.action == action && other.target == target)
                    {
                        order.sharedAttackId = other.sharedAttackId;
                        break;
                    }
                }
            }
            if (action == BroadcastAction.FocusFire && issuer == FieldOrderIssuer.Player
                && team < 0 && assignedHitLeader != assignedHitFollower
                && IsAssignedHitMember(assignedHitLeader) && IsAssignedHitMember(assignedHitFollower)
                && ReceivesFocus(order, assignedHitLeader.Actor.Actor) && ReceivesFocus(order, assignedHitFollower.Actor.Actor))
            {
                order.hitLeader = assignedHitLeader.Actor.Actor;
                order.hitFollower = assignedHitFollower.Actor.Actor;
                order.assignedHitDeadline = AssignedHitDeadline(assignedHitPreparationSeconds);
                order.assignedHitExecutionSeconds = assignedHitExecutionSeconds;
                if (assignedDirectExplosive != null)
                {
                    order.directExplosive = assignedDirectExplosive;
                    order.directExplosiveGeneration = assignedDirectExplosive.Generation;
                    if (order.directExplosiveGeneration == 0 || !(assignedHitExecutionSeconds > 0f)
                        || !float.IsFinite(assignedHitExecutionSeconds))
                    {
                        EndAssignedHit(order);
                    }
                }
            }
            if (_orders.TryGetValue((faction, team), out Order previous))
            {
                EndOrder(faction, previous, FieldOrderReceiptStatus.Cancelled);
            }
            if (faction == CharacterBelong.Ally)
            {
                ReleaseDefaultStationForOrder(order, ref _alliedDefaultFront);
                ReleaseDefaultStationForOrder(order, ref _alliedDefaultReserve);
            }
            else if (faction == CharacterBelong.Enemy)
            {
                ReleaseDefaultStationForOrder(order, ref _enemyDefaultFront);
                ReleaseDefaultStationForOrder(order, ref _enemyDefaultReserve);
            }
            if (designatedTarget != null && issuer == FieldOrderIssuer.Player) { ReportContact(source, designatedTarget); }
            _orders[(faction, team)] = order;
            _orderAssignments.Remove((faction, team));
            if (action == BroadcastAction.FocusFire && GameManager.Actions is GameActionRuntime actions)
            {
                ObserveOrderCombat(actions);
            }
            return true;
        }

        private bool TryFindGuardModeRecipients(Order order, CharacterBelong faction, string modeId)
        {
            foreach (EncounterCombatant3D member in _combatants)
            {
                if (member == null || !member.isActiveAndEnabled) { continue; }
                CharacterActor3D actor = member.Actor;
                if (actor == CurrentKnight || !IsParticipant(actor) || Faction(actor) != faction
                    || !GameManager.Actors.IsCurrent(actor.Actor)
                    || GameManager.Data.GetFlags(actor.Actor.Hash).IsConfusedEnemy
                    || !member.TryResolveGuardMode(modeId, out EncounterCombatant3D.GuardMode mode)) { continue; }

                order.guardModes ??= new Dictionary<ActorRef, EncounterCombatant3D.GuardMode>();
                order.guardModes[actor.Actor] = mode;
            }
            return order.guardModes != null;
        }

        private void EndGuardModeOrder(CharacterBelong faction, FieldOrderReceiptStatus status)
        {
            if (_guardModeOrders != null && _guardModeOrders.Remove(faction, out Order order))
            {
                CloseOrderReceipts(order, status);
            }
        }

        private void ExpireGuardModeOrder(CharacterBelong faction)
        {
            if (_guardModeOrders == null || !_guardModeOrders.TryGetValue(faction, out Order order)) { return; }
            if (!ReferenceEquals(order.receiptOrigin, GameManager.Events)
                || !MultiLockTargeting3D.TryGetActor(order.source, out CharacterActor3D leader)
                || !IsRegisteredParticipant(leader) || Faction(leader) != faction || !IsCommander(leader, order.issuer))
            {
                EndGuardModeOrder(faction, FieldOrderReceiptStatus.Failed);
                return;
            }
            DropMissingOrderRecipients(faction, order);
        }

        private void ApplyGuardModeOrder(EncounterCombatant3D member, CharacterActor3D actor, CharacterBelong faction,
            GameActionRuntime actions, bool jumping, bool hasTacticalOrder)
        {
            if (_guardModeOrders == null) { return; }
            ActorRef owner = actor.Actor;
            EncounterCombatant3D.GuardMode orderedMode = null;
            if (_guardModeOrders.TryGetValue(faction, out Order order) && order.guardModes.TryGetValue(owner, out orderedMode)
                && order.recipientReceipts != null && order.recipientReceipts.TryGetValue(owner, out FieldOrderReceiptStatus status)
                && IsTerminalOrderReceipt(status))
            {
                orderedMode = null;
            }
            if (orderedMode == null && !member.HasGuardMode(this)) { return; }

            bool applied = member.UpdateGuardMode(this, owner, orderedMode, _observation.Tick, actions, jumping, hasTacticalOrder);
            if (orderedMode != null)
            {
                RecordOrderReceipt(order, actor, applied ? FieldOrderReceiptStatus.Accepted : FieldOrderReceiptStatus.Pending);
            }
        }

        private void FixedUpdate()
        {
            using ProfilerMarker.AutoScope sample = s_FixedUpdateMarker.Auto();
            ObserveObjective();
            GameActionRuntime actions = GameManager.Actions;
            bool isRunning = IsRunning;
            if (!isRunning || actions == null)
            {
                if (!isRunning) { ClearOpeningEnemyRally(); }
                ClearKnowledge();
                ClearOrdersAndSlots();
                _approachRoutes?.HandOffCurrentJumps();
                PublishOrderReceipts();
                return;
            }

            if (_attackSlots == null)
            {
                _factionChange = GameManager.Events.OnCombatFactionChanged.Subscribe(ForgetFormerFaction);
                _attackSlots = new MissionAttackSlots3D(actions, GameManager.Events);
            }
            MissionAttackSlots3D attackSlots = _attackSlots;
            if (HasInterruptPair || HasFocusOrder(CharacterBelong.Ally) || HasFocusOrder(CharacterBelong.Enemy)) { ObserveOrderCombat(actions); }
            else { StopObservingOrderCombat(); }
            attackSlots.Refresh();
            if (!CanDriveAttempt(attackSlots)) { PublishOrderReceipts(); return; }
            CaptureFrame();
            _targetedMeleeWindups.Clear();
            if (HasInterruptPair || _activeCombatants.Exists(member => member.ObservesMeleeWindup))
            {
                actions.CaptureTargetedMeleeWindups3D(_observation, _targetedMeleeWindups);
            }
            _assignedStations.Clear();
            _occupiedStations.Clear();
            _orderAssignments.Clear();
            _unfinishedRallies.Clear();
            for (int team = -1; team < ExpeditionSquad.k_TeamCount; team++) { ExpireOrder(CharacterBelong.Ally, team); }
            ExpireOrder(CharacterBelong.Enemy);
            ExpireGuardModeOrder(CharacterBelong.Ally);
            ExpireGuardModeOrder(CharacterBelong.Enemy);
            if (objective != null && objective.IsGroupBattle) { RefreshCommandSummary(actions); }
            EvaluateOpeningEnemyRally();
            ReserveDefaultFront(CharacterBelong.Ally, alliedFrontStation, actions, ref _alliedDefaultFront);
            ReserveDefaultFront(CharacterBelong.Enemy, enemyFrontStation, actions, ref _enemyDefaultFront);
            RestoreDefaultReserve(CharacterBelong.Ally, alliedFrontStation, alliedReserveStation, ref _alliedDefaultReserve);
            RestoreDefaultReserve(CharacterBelong.Enemy, enemyFrontStation, enemyReserveStation, ref _enemyDefaultReserve);

            _driving = true;
            try
            {
                UpdateInterrupt(actions, attackSlots);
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
                for (int team = -1; team < ExpeditionSquad.k_TeamCount; team++) { FinishRally(CharacterBelong.Ally, team); }
                FinishRally(CharacterBelong.Enemy);
            }
            PublishOrderReceipts();
        }

        private bool CanDriveAttempt(MissionAttackSlots3D attackSlots) => IsRunning && ReferenceEquals(_attackSlots, attackSlots);

        private void ObserveObjective()
        {
            SyncKnowledgeAttempt();
            if (ReferenceEquals(_observedObjective, objective))
            {
                if (_observedObjective != null && _observedAttempt != _observedObjective.AttemptVersion)
                {
                    _observedAttempt = _observedObjective.AttemptVersion;
                    if (_openingEnemyRallyAttempt != _observedAttempt) { ClearOpeningEnemyRally(); }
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
            ClearOpeningEnemyRally();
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

        private void OnEncounterEnded(ChallengeState _)
        {
            // 先に呼ばれた終了購読者が次の試行を開始し、発令している場合がある。
            if (_observedObjective != null && _observedObjective.IsRunning) { ObserveObjective(); }
            else
            {
                ClearOpeningEnemyRally();
                ClearKnowledge();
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
            using ProfilerMarker.AutoScope sample = s_CaptureFrameMarker.Auto();
            SyncKnowledgeAttempt();
            _participants.Clear();
            _activeCombatants.Clear();
            CharacterActor3D currentKnight = CurrentKnight;
            ActorRef externalKnight = default;
            if (IsParticipant(currentKnight))
            {
                _participants.Add(currentKnight.Actor);
                if (currentKnight.gameObject.scene != gameObject.scene) { externalKnight = currentKnight.Actor; }
            }
            foreach (CharacterActor3D independent in independentActors)
            {
                if (IsParticipant(independent)) { _participants.Add(independent.Actor); }
            }
            _combatants.RemoveWhere(member => member == null);
            foreach (EncounterCombatant3D member in _combatants)
            {
                if (!member.isActiveAndEnabled || member.Actor == currentKnight || !IsParticipant(member.Actor)) { continue; }
                _activeCombatants.Add(member);
                _participants.Add(member.Actor.Actor);
            }
            if (!_openingKnightReported && openingKnightObserver != null && currentKnight != null)
            {
                _openingKnightReported = ReportContact(openingKnightObserver, currentKnight);
            }
            _activeCombatants.Sort(s_CompareAssignmentPriority);
            ActorRef sister = alliedCommander != null ? alliedCommander.Actor : default;
            _observation.Capture(_participants, sightRange, obstructionLayers, gameObject.scene, sister, sisterSightLimit);
            PruneApproachSightings();
            if (approachWaypoints?.Length > 0 || HasLevers || _activeCombatants.Exists(m => m.EscortTarget != null))
            { _approachRoutes ??= new EncounterApproachRoutes3D(); }
            _approachRoutes?.BeginObservation(_observation.Tick, _participants, externalKnight, generateTraversalLinks);
        }

        private static bool CanReceiveRally(Order order, ActorRef owner)
            => (!order.commanderAnchorsRally || order.source != owner) && !HasFailedRally(order, owner);

        private EncounterJumpLink3D[] ApproachLinks(EncounterCombatant3D member)
        {
            if (!member.CanUseJumpLinks && member.Actor.Motor.ClimbSpeed <= 0f) { return null; }
            if (approachJumpLinks == null) { return generateTraversalLinks ? Array.Empty<EncounterJumpLink3D>() : null; }
            if (generateTraversalLinks || member.CanUseJumpLinks) { return approachJumpLinks; }
            if (_climbSource != approachJumpLinks)
            {
                _climbSource = approachJumpLinks;
                _climbLinks = Array.FindAll(approachJumpLinks, link => link.ClimbOnly);
            }
            return _climbLinks;
        }

        internal bool TryTacticAttack(CharacterActor3D owner, ActorRef target, AttackInfo attack, float range,
            float sightRange, out long instance)
        {
            instance = 0;
            if (_attackSlots == null || !Drives(owner) || owner.Motor.IsGuarding
                || !MultiLockTargeting3D.TryGetActor(target, out CharacterActor3D actor)
                || !IsRegisteredParticipant(actor)) { return false; }
            var geometry = new MissionAttackSlots3D.ObservedGeometry(owner.Motor.Ground.Surface, range, sightRange);
            return _attackSlots.TryExecute(owner, target, attack, out instance,
                allowDetonation: explosiveProps == null || explosiveProps.Length == 0, geometry: geometry);
        }

        private Order GetMovementOrder(CharacterBelong faction, int team, bool autonomous, bool escort)
        {
            if (autonomous || !_orders.TryGetValue((faction, team), out Order order)) { return null; }
            return escort && order.action == BroadcastAction.DefendPoint ? null : order;
        }

        private void Drive(EncounterCombatant3D member, CharacterActor3D actor, CharacterBelong faction,
            GameActionRuntime actions)
        {
            using ProfilerMarker.AutoScope sample = s_DriveMarker.Auto();
            ActorRef owner = actor.Actor;
            // 混乱は戦闘だけの一時的な共闘。どちらの指揮系統にも入れない。
            bool autonomous = GameManager.Data.GetFlags(owner.Hash).IsConfusedEnemy;
            bool escort = escortRegroupDistance > 0f && actor == alliedCommander;
            Order order = GetMovementOrder(faction, actor.OrderTeam, autonomous, escort);
            bool assignedFocus = order != null && order.action == BroadcastAction.FocusFire && ReceivesFocus(order, owner);
            if (member.Attack != null && assignedFocus)
            {
                RecordOrderReceipt(order, actor, FieldOrderReceiptStatus.Pending);
            }
            bool movementBlocked = IsMovementBlocked(owner, actions);
            bool detachedJump = actor.Motor.IsFinishingEncounterJump;
            Vector3 airborne = Vector3.zero;
            bool jumping = detachedJump || _approachRoutes != null && _approachRoutes.TryContinueJump(actor, movementBlocked, out airborne);
            bool hasTacticalOrder = order != null && (order.action switch
            {
                BroadcastAction.FocusFire => assignedFocus,
                BroadcastAction.DesignateTarget => order.designations.TryGetTarget(owner, out _),
                _ => true,
            });
            if (hasTacticalOrder) { _maneuvers.Remove(owner); }
            if (!autonomous) { ApplyGuardModeOrder(member, actor, faction, actions, jumping, hasTacticalOrder); }
            CompanionController3D sister = null;
            bool dodging = !jumping && (GameManager.Data.GetFlags(owner.Hash).Feature & CharacterFeature.Companion) != 0
                && actor.TryGetComponent(out sister) && sister.TryContinueDodge(Time.fixedDeltaTime);
            if (jumping || dodging)
            {
                if (!autonomous && _orders.TryGetValue((faction, actor.OrderTeam), out Order crossingOrder) && crossingOrder.action == BroadcastAction.Rally
                    && CanReceiveRally(crossingOrder, owner))
                {
                    _unfinishedRallies.Add(crossingOrder);
                    RecordOrderReceipt(crossingOrder, actor, FieldOrderReceiptStatus.Pending);
                }
                if (jumping && !detachedJump) { actor.Motor.SimulateFixedStep(airborne, false, Time.fixedDeltaTime); }
                return;
            }
            if (!hasTacticalOrder && _interrupt.Holds(owner))
            {
                if (sister != null) { sister.InterruptFocus(); }
                actor.Motor.SimulateFixedStep(Vector3.zero, false, Time.fixedDeltaTime);
                return;
            }
            bool reactiveGuard = !movementBlocked && member.HoldReactiveGuard(this, actions,
                _targetedMeleeWindups, _observation.Tick, hasTacticalOrder);
            if (reactiveGuard && (!IsRunning || !IsParticipant(actor) || actor.Actor != owner)) { return; }
            if (movementBlocked || reactiveGuard)
            {
                if (sister != null) { sister.InterruptFocus(); }
                if (!autonomous && _orders.TryGetValue((faction, actor.OrderTeam), out Order pending) && pending.action == BroadcastAction.Rally
                    && CanReceiveRally(pending, owner))
                {
                    _unfinishedRallies.Add(pending);
                    RecordOrderReceipt(pending, actor, FieldOrderReceiptStatus.Pending);
                }
                else if (actions.IsPrimaryExecuting(owner.Hash))
                {
                    AssignStation(member, owner, faction);
                }
                actor.Motor.SimulateFixedStep(Vector3.zero, false, Time.fixedDeltaTime);
                return;
            }
            if (sister != null && !hasTacticalOrder
                && !(_guardModeOrders != null && _guardModeOrders.TryGetValue(faction, out Order mode) && mode.guardModes.ContainsKey(owner))
                && sister.TryDriveEncounterTactics(this, Time.fixedDeltaTime))
            {
                // 隊列判断から個別戦術に切り替えた個体の予約を後続の味方に返す。
                if (_reservedLevers.ContainsKey(owner))
                {
                    ReleaseLeversOf(owner);
                    _approachRoutes?.DropOperationRoute(owner);
                }
                return;
            }
            // 号令・隊列の移動に切り替わった場合、個別戦術の加速回復は持ち越さない。
            if (sister != null) { sister.InterruptFocus(); }
            if (!autonomous && member.EscortTarget == null && TryOperateLever(member, actor, faction, actions, out Vector3 leverMove, out bool leverJump))
            {
                actor.Motor.SimulateFixedStep(leverMove, leverJump, Time.fixedDeltaTime);
                return;
            }

            bool hasSighting = _observation.TryChooseSighting(owner, default, out EncounterSighting3D sighting);
            if (hasSighting && order == null && !autonomous)
            {
                GameManager.AI.Choose(actor, faction, _observation, sightRange, obstructionLayers, member.Tactics, ref sighting);
            }
            if (hasSighting && order == null && knightCoverDistance > 0f && faction == CharacterBelong.Enemy
                && alliedCommander != null && sighting.Target == alliedCommander.Actor
                && CurrentKnight is { } defender && _observation.TryChooseSighting(owner, defender.Actor, out EncounterSighting3D cover)
                && TargetAtReport(cover))
            {
                // いま見えている騎士だけが引き受ける。遠い騎士や過去の目撃情報を追わせない。
                Vector3 feet = actor.Motor.FeetPosition;
                float reach = Mathf.Min(member.AttackRange, (sighting.Position - feet).magnitude + knightCoverDistance);
                if ((cover.Position - feet).sqrMagnitude <= reach * reach
                    && _observation.HasDirectSight(owner, defender.Actor, sightRange, obstructionLayers))
                {
                    sighting = cover;
                }
            }
            if (hasSighting && order == null && _observation.HasStun && member.Attack != null
                && !member.PrefersFrontStation && member.Home == null && actor.Motor.IsGrounded)
            {
                PreferReachableStun(member, faction, actions, ref sighting);
            }
            if (!autonomous && order == null && (member.EscortTarget != null || member.FlankSeconds > 0f)
                && TryManeuver(member, actor, hasSighting, sighting, actions, out Vector3 step, out bool leap))
            {
                actor.Motor.SimulateFixedStep(step, leap, Time.fixedDeltaTime);
                return;
            }
            Vector3? destination = null;
            bool shouldFollowKnight = false;
            bool canAttack = true;
            bool fixedStation = false;
            bool approachesTarget = false;
            // ガード処理から号令が出る場合も、ここでは現在の号令を使う。
            order = GetMovementOrder(faction, actor.OrderTeam, autonomous, escort);
            assignedFocus = order != null && order.action == BroadcastAction.FocusFire && ReceivesFocus(order, owner);
            if (order != null)
            {
                int assigned = _orderAssignments.TryGetValue((faction, order.team), out int count) ? count : 0;
                switch (order.action)
                {
                    case BroadcastAction.Rally:
                        if (CanReceiveRally(order, owner)
                            && MultiLockTargeting3D.TryGetActor(order.source, out CharacterActor3D leader))
                        {
                            destination = RallyPosition(leader, assigned);
                            canAttack = false;
                            RecordOrderReceipt(order, actor, FieldOrderReceiptStatus.Accepted);
                            if (!CloseTo(actor.Motor.FeetPosition, destination.Value)) { _unfinishedRallies.Add(order); }
                        }
                        break;
                    case BroadcastAction.DefendPoint:
                        if (!IsValidSurface(order.surface))
                        {
                            EndOrder(faction, order, FieldOrderReceiptStatus.Failed);
                            break;
                        }
                        if (order.team >= 0 || assigned < defendersPerOrder)
                        {
                            Vector3 point = order.surface.transform.TransformPoint(order.localPoint);
                            if (ReserveDefendStation(owner, faction, point))
                            {
                                destination = point;
                                fixedStation = true;
                                canAttack = CloseTo(actor.Motor.FeetPosition, point) && actor.Motor.Ground.Surface == order.surface;
                                RecordOrderReceipt(order, actor, FieldOrderReceiptStatus.Accepted);
                                if (canAttack && TryGetFloorPoint(order.surface, point, out _))
                                {
                                    RecordOrderReceipt(order, actor, FieldOrderReceiptStatus.Completed);
                                }
                            }
                        }
                        break;
                    case BroadcastAction.FocusFire when assignedFocus:
                        hasSighting = _observation.TryChooseSighting(owner, order.target, out sighting);
                        if (!hasSighting) { canAttack = false; }
                        else if (order.issuer == FieldOrderIssuer.Player && FocusApproach != null
                            && FocusApproach(sighting, actor.Motor.FeetPosition) is Vector3 waypoint
                            && ((sighting.Position - actor.Motor.FeetPosition).sqrMagnitude > member.AttackRange * member.AttackRange
                                || !_observation.HasDirectSight(owner, order.target, sightRange, obstructionLayers)))
                        {
                            destination = waypoint;
                            canAttack = false;
                        }
                        else
                        {
                            destination = sighting.Position;
                            approachesTarget = true;
                        }
                        break;
                    case BroadcastAction.DesignateTarget:
                        if (order.designations.TryGetTarget(owner, out ActorRef designated)
                            && _observation.TryChooseSighting(owner, designated, out EncounterSighting3D ordered))
                        {
                            hasSighting = true;
                            sighting = ordered;
                            RecordOrderReceipt(order, actor, FieldOrderReceiptStatus.Accepted);
                            destination = ordered.Position;
                            approachesTarget = true;
                        }
                        break;
                }
                if (destination.HasValue) { _orderAssignments[(faction, order.team)] = assigned + 1; }
                if (order.hitFollower.IsValid && member == assignedHitFollower)
                {
                    canAttack &= owner == order.hitFollower && order.followerReady && !order.sequenceEnded;
                }
                if (order.hitLeader.IsValid && member == assignedHitLeader)
                {
                    canAttack &= owner == order.hitLeader && order.leadInstance == 0 && !order.sequenceEnded;
                }
            }

            if (!destination.HasValue)
            {
                Transform station = AssignStation(member, owner, faction);
                if (station != null)
                {
                    destination = station.position;
                    fixedStation = true;
                    canAttack &= CloseTo(actor.Motor.FeetPosition, station.position);
                }
                else if (!autonomous && member.Home != null)
                {
                    destination = member.Home.position;
                    shouldFollowKnight = sister != null && sister.Knight != null && member.Home == sister.Knight.transform;
                }
                else if (hasSighting && (autonomous || !member.PrefersFrontStation))
                {
                    destination = sighting.Position;
                    approachesTarget = true;
                }
            }

            bool autonomousPursuit = member.Attack != null && (autonomous || !member.PrefersFrontStation)
                && (order == null || (order.action == BroadcastAction.FocusFire && !assignedFocus)
                    || order.designations != null && !order.designations.TryGetTarget(owner, out _));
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
            bool olderReport = hasSighting && sighting.ObservationTick < _observation.Tick;
            if (escort && shouldFollowKnight
                && (sister.Knight.Motor.FeetPosition - actor.Motor.FeetPosition).sqrMagnitude > escortRegroupDistance * escortRegroupDistance)
            {
                canAttack = false;
            }
            if (canAttack && hasSighting && member.Attack != null && actor.Motor.IsGrounded && !actor.Motor.IsGuarding
                && (!shouldFollowKnight || GameManager.Data.GetResources(owner.Hash).currentMp >= member.Attack.mpCost))
            {
                Vector3 offset = sighting.Position - actor.Motor.FeetPosition;
                if (offset.sqrMagnitude <= member.AttackRange * member.AttackRange && TargetAtReport(sighting))
                {
                    ActorRef primaryTarget = sighting.Target;
                    if (_attackSlots.IsTargetReservedByOther(sighting.Target, owner) && !HasTargetOrder(faction, owner)
                        && !actions.IsPrimaryExecuting(owner.Hash)
                        && TryChooseUnreservedAttackTarget(faction, actor, member.AttackRange, out EncounterSighting3D alternate))
                    {
                        sighting = alternate;
                        offset = sighting.Position - actor.Motor.FeetPosition;
                    }
                    if (fixedStation || !TryAdjustAttackPosition(member, sighting, primaryTarget, approachesTarget, actions, out move))
                    {
                        TryStartObservedAttack(actor, sighting, member.Attack, member.AttackRange, actions, offset);
                        _approachRoutes?.Remove(owner);
                    }
                    actor.Motor.SimulateFixedStep(move, false, Time.fixedDeltaTime);
                    return;
                }
            }

            if (approachesTarget && olderReport)
            {
                Vector3 offset = sighting.Position - actor.Motor.FeetPosition;
                followsReport = offset.sqrMagnitude <= member.AttackRange * member.AttackRange;
                if (CloseTo(actor.Motor.FeetPosition, sighting.Position) && !TargetAtReport(sighting))
                {
                    _observation.Investigated(sighting);
                    _lastApproachSightings.Remove(owner);
                    destination = null;
                    followsReport = false;
                    approachesTarget = false;
                }
            }
            if (approachesTarget && !followsReport && canAttack && member.Attack != null && approachWaypoints?.Length > 0)
            {
                EncounterJumpLink3D[] links = ApproachLinks(member);
                EncounterSighting3D routeTarget = sighting;
                EncounterApproachRoutes3D.Decision approach;
                bool ready;
                if (HasTargetOrder(faction, owner) || actions.IsPrimaryExecuting(owner.Hash))
                {
                    ready = _approachRoutes.TryPrepare(actor, sighting, member.AttackRange, approachWaypoints, links,
                        approachGroundLayers, obstructionLayers, out approach, investigateReport: olderReport);
                }
                else
                {
                    ready = _approachRoutes.TryPrepareCandidate(actor, sighting, member.AttackRange, approachWaypoints, links,
                        approachGroundLayers, obstructionLayers, out approach, out bool unreachable, investigateReport: olderReport);
                    if (!ready && unreachable && TryChooseApproachAlternative(faction, actor, sighting.Target,
                        member.AttackRange, out routeTarget))
                    {
                        ready = _approachRoutes.TryPrepareCandidate(actor, routeTarget, member.AttackRange, approachWaypoints,
                            links, approachGroundLayers, obstructionLayers, out approach, out _, investigateReport: routeTarget.ObservationTick < _observation.Tick);
                    }
                }
                if (ready)
                {
                    Vector3 offset = routeTarget.Position - actor.Motor.FeetPosition;
                    if (routeTarget.Target != sighting.Target && offset.sqrMagnitude <= member.AttackRange * member.AttackRange)
                    {
                        if (!_attackSlots.IsTargetReserved(routeTarget.Target)
                            && !TryAdjustAttackPosition(member, routeTarget, sighting.Target, true, actions, out move)
                            && TryStartObservedAttack(actor, routeTarget, member.Attack, member.AttackRange, actions, offset))
                        {
                            _approachRoutes.Remove(owner);
                        }
                    }
                    else
                    {
                        _approachRoutes.TryFollow(actor, routeTarget.Target, approach, links != null,
                            approachGroundLayers, obstructionLayers, out move, out jumpPressed);
                    }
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
                else if (shouldFollowKnight)
                {
                    move = CompanionTactics3D.FollowKnight(actor, sister.Knight, sister.FollowDistance,
                        approachGroundLayers, obstructionLayers);
                }
                else if (destination.HasValue && !CloseTo(actor.Motor.FeetPosition, destination.Value))
                {
                    move = Horizontal(destination.Value - actor.Motor.FeetPosition).normalized;
                }
            }
            actor.Motor.SimulateFixedStep(move, jumpPressed, Time.fixedDeltaTime);
        }

        private bool TryAdjustAttackPosition(EncounterCombatant3D member, in EncounterSighting3D sighting,
            ActorRef primaryTarget, bool pursuing, GameActionRuntime actions, out Vector3 move)
        {
            if (!pursuing || member.Attack.attack3D.shape != AttackShape3D.GroundArea)
            {
                return TryMoveFromObstructedShot(member, sighting, primaryTarget, actions, out move);
            }

            move = Vector3.zero;
            CharacterActor3D actor = member.Actor;
            if (!MultiLockTargeting3D.TryGetActor(sighting.Target, out CharacterActor3D target)
                || !GroundAttack3D.TryCreate(actor, member.Attack.attack3D.radius, out GroundAttack3D area)) { return true; }
            if (area.Contains(target)) { return false; }
            if (actions.IsPrimaryExecuting(actor.Actor.Hash) || !IsValidSurface(sighting.GroundSurface)
                || target.Motor.Ground.Surface != sighting.GroundSurface) { return true; }

            // 境界に立つ相手へ直進すると体がぶつかり、攻撃者の足元が手前の床に残る。
            Vector3 feet = actor.Motor.FeetPosition;
            float clearance = actor.Body.radius + target.Body.radius + actor.Body.skinWidth + target.Body.skinWidth;
            Vector3 side = Vector3.Cross(Vector3.up, sighting.Position - feet).normalized * clearance;
            for (int i = 0; i < 3; i++)
            {
                Vector3 point = sighting.Position + (i == 0 ? side : i == 1 ? -side : Vector3.zero);
                if (!TryGetFloorPoint(sighting.GroundSurface, point, out Vector3 floor)
                    || !EncounterApproachRoutes3D.TryGetDirectWalkDestination(actor, floor, approachGroundLayers,
                        obstructionLayers, out Vector3 destination)) { continue; }
                move = Horizontal(destination - feet).normalized;
                break;
            }
            return true;
        }

        private static bool TargetAtReport(in EncounterSighting3D report)
            => MultiLockTargeting3D.TryGetActor(report.Target, out CharacterActor3D target)
                && CloseTo(target.Motor.FeetPosition, report.Position);

        private bool HasTargetOrder(CharacterBelong faction, ActorRef recipient) => _orders.TryGetValue((faction, TeamOf(recipient)), out Order order)
            && (order.action == BroadcastAction.FocusFire && ReceivesFocus(order, recipient)
                || order.designations?.TryGetTarget(recipient, out _) == true);

        private bool TryChooseApproachAlternative(CharacterBelong faction, CharacterActor3D actor, ActorRef excluded,
            float range, out EncounterSighting3D best)
        {
            best = default;
            ActorRef owner = actor.Actor;
            ActorRef retained = _approachRoutes.GetRetainedAlternative(owner, excluded);
            Vector3 feet = actor.Motor.FeetPosition;
            float rangeSquared = range * range;
            float nearest = float.PositiveInfinity;
            bool bestWasProbed = true;
            foreach (EncounterSighting3D sighting in _observation.KnownTargetsFor(faction))
            {
                if (sighting.Target == excluded || !_observation.CanUseReport(owner, sighting)) { continue; }
                float distance = (sighting.Position - feet).sqrMagnitude;
                if (!float.IsFinite(distance) || distance <= rangeSquared && _attackSlots.IsTargetReserved(sighting.Target)) { continue; }
                bool alreadyProbed = _approachRoutes.TryGetCandidateRetry(owner, sighting.Target, sighting.Position, out float retryAt);
                if (alreadyProbed && Time.fixedTime < retryAt) { continue; }
                if (!alreadyProbed && sighting.Target == retained) { best = sighting; return true; }
                // 一巡するまでは未検査の標的を先に試す。
                if (alreadyProbed && !bestWasProbed
                    || alreadyProbed == bestWasProbed && (distance > nearest
                        || distance == nearest && !ComesBefore(sighting.Target, best.Target))) { continue; }
                nearest = distance;
                bestWasProbed = alreadyProbed;
                best = sighting;
            }
            return best.Target.IsValid;
        }

        private static bool ComesBefore(ActorRef left, ActorRef right)
            => left.Hash < right.Hash || left.Hash == right.Hash && left.Generation < right.Generation;

        private bool TryStartObservedAttack(CharacterActor3D actor, in EncounterSighting3D sighting, AttackInfo attack,
            float attackRange, GameActionRuntime actions, Vector3 offset)
        {
            MissionAttackSlots3D slots = _attackSlots;
            if (slots == null || actor.Motor.IsGuarding) { return false; }
            if (!TargetAtReport(sighting)) { return false; }
            var geometry = new MissionAttackSlots3D.ObservedGeometry(actor.Motor.Ground.Surface, attackRange, sightRange);
            CharacterBelong faction = Faction(actor);
            _orders.TryGetValue((faction, actor.OrderTeam), out Order order);
            ActorRef owner = actor.Actor;
            bool focus = order != null && order.action == BroadcastAction.FocusFire && order.target == sighting.Target
                && ReceivesFocus(order, owner);
            bool lead = focus && order.hitLeader == owner;
            bool follow = focus && order.hitFollower == owner;
            var admission = focus ? new FocusAttackAdmission(this, order.id) : default;
            long instance = 0;
            bool allied = GameManager.Data.GetFlags(owner.Hash).OriginalBelong == CharacterBelong.Ally;
            bool directExplosive = lead && order.directExplosiveGeneration != 0;
            bool accepted = directExplosive
                ? TryShootAssignedExplosive(actor, sighting, attack, actions, slots, geometry, admission, order, out instance)
                : allied && !lead && !follow && TryShootExplosive(actor, sighting, attack, actions, slots, geometry, admission);
            if (!accepted && !directExplosive)
            {
                if (!CanDriveAttempt(slots) || (focus && !IsCurrentFocusOrder(faction, order))) { return false; }
                Vector3 facing = Horizontal(offset);
                if (facing.sqrMagnitude > 0.001f) { actor.transform.rotation = Quaternion.LookRotation(facing); }
                accepted = slots.TryExecute(actor, sighting.Target, attack, out instance,
                    allowDetonation: allied && !lead && !follow && (explosiveProps == null || explosiveProps.Length == 0),
                    geometry: geometry, focusAttack: admission);
            }
            if (!accepted || !focus || actor.Actor != owner || !IsCurrentFocusOrder(faction, order)) { return accepted; }
            RecordOrderReceipt(order, actor, FieldOrderReceiptStatus.Accepted);
            if (!lead && !follow || !IsCurrentAssignedHit(order)) { return true; }

            if (lead)
            {
                order.leadInstance = instance;
                if (!actions.Execution.TryGetGroupId(instance, out order.leadGroup)
                    || !actions.Execution.IsGroupActive(order.leadGroup)) { EndAssignedHit(order); }
                else { order.assignedHitDeadline = AssignedHitDeadline(order.assignedHitExecutionSeconds); }
            }
            else { EndAssignedHit(order); }
            return true;
        }

        private bool IsAssignedHitMember(EncounterCombatant3D member) => member != null && member.isActiveAndEnabled
            && _combatants.Contains(member) && IsParticipant(member.Actor) && Faction(member.Actor) == CharacterBelong.Ally
            && !GameManager.Data.GetFlags(member.Actor.Actor.Hash).IsConfusedEnemy;

        private static double AssignedHitDeadline(float seconds) => seconds > 0f && float.IsFinite(seconds)
            ? Time.fixedTimeAsDouble + seconds
            : double.PositiveInfinity;

        private bool IsCurrentAssignedHit(Order order) => order != null && IsRunning && !order.sequenceEnded
            && Time.fixedTimeAsDouble < order.assignedHitDeadline
            && _orders.TryGetValue((CharacterBelong.Ally, -1), out Order current) && current.id == order.id
            && IsAssignedHitMember(assignedHitLeader) && assignedHitLeader.Actor.Actor == order.hitLeader
            && IsAssignedHitMember(assignedHitFollower) && assignedHitFollower.Actor.Actor == order.hitFollower
            && MultiLockTargeting3D.TryGetActor(order.source, out CharacterActor3D source) && IsParticipant(source)
            && IsCommander(source, order.issuer) && Faction(source) == CharacterBelong.Ally
            && MultiLockTargeting3D.TryGetActor(order.target, out CharacterActor3D target) && IsParticipant(target)
            && Faction(target) == CharacterBelong.Enemy;

        private bool HasFocusOrder(CharacterBelong faction)
        {
            foreach (KeyValuePair<(CharacterBelong faction, int team), Order> pair in _orders)
            {
                if (pair.Key.faction == faction && pair.Value.action == BroadcastAction.FocusFire) { return true; }
            }
            return false;
        }

        private bool IsCurrentFocusOrder(CharacterBelong faction, Order order)
            => IsRunning && ReferenceEquals(order.receiptOrigin, GameManager.Events)
                && (_observedObjective == null || _observedObjective.AttemptVersion == _observedAttempt)
                && _orders.TryGetValue((faction, order.team), out Order current) && ReferenceEquals(order, current);

        private bool CanStartFocusAttack(long orderId, ActorRef owner, ActorRef target, out long sharedOrder)
        {
            sharedOrder = 0;
            if (!MultiLockTargeting3D.TryGetActor(owner, out CharacterActor3D actor) || !Drives(actor)) { return false; }
            CharacterBelong faction = Faction(actor);
            if (!_orders.TryGetValue((faction, actor.OrderTeam), out Order order) || order.id != orderId || order.target != target
                || order.action != BroadcastAction.FocusFire || !ReceivesFocus(order, owner) || !IsCurrentFocusOrder(faction, order)) { return false; }
            // 先行命中を待つ連携は、通常の集中攻撃と違って順番を守る。
            bool share = faction == CharacterBelong.Ally && order.issuer == FieldOrderIssuer.Player
                && !order.hitLeader.IsValid && !order.hitFollower.IsValid && !GameManager.Data.GetFlags(owner.Hash).IsConfusedEnemy;
            if (share) { sharedOrder = order.sharedAttackId; }
            if (owner == order.hitLeader) { return order.leadInstance == 0 && IsCurrentAssignedHit(order); }
            return owner != order.hitFollower || (order.followerReady && IsCurrentAssignedHit(order));
        }

        private void ObserveOrderCombat(GameActionRuntime actions)
        {
            if (ReferenceEquals(_orderDamageEvents, GameManager.Events)
                && ReferenceEquals(_assignedHitExecution, actions.Execution)) { return; }
            StopObservingOrderCombat();
            _orderDamageEvents = GameManager.Events;
            _assignedHitExecution = actions.Execution;
            _orderDamageEvents.OnDamageDealtEvent += OnOrderDamage;
            _assignedHitExecution.GroupChanged += OnAssignedLeadGroup;
        }

        private void StopObservingOrderCombat()
        {
            if (_orderDamageEvents != null) { _orderDamageEvents.OnDamageDealtEvent -= OnOrderDamage; }
            if (_assignedHitExecution != null) { _assignedHitExecution.GroupChanged -= OnAssignedLeadGroup; }
            _orderDamageEvents = null;
            _assignedHitExecution = null;
        }

        private void OnOrderDamage(DamageResult result, int _, int __)
        {
            if (_interrupt.strike != 0 && _interrupt.strike == result.actionInstanceId
                && _interrupt.guard == result.attackerRef && _interrupt.threat == result.defenderRef
                && result.totalDamage > 0) { _interrupt.hit = true; }
            OnAssignedLeadDamage(result);
            if (!result.isKill || !result.defenderRef.IsValid) { return; }

            // 致死の被害通知は、ボスが遭遇を終える撃破通知より先に届く。
            CompleteFocusOnDefeat(CharacterBelong.Ally, result.defenderRef);
            CompleteFocusOnDefeat(CharacterBelong.Enemy, result.defenderRef);
        }

        private void OnAssignedLeadDamage(in DamageResult result)
        {
            if (_orders.TryGetValue((CharacterBelong.Ally, -1), out Order order) && IsCurrentAssignedHit(order)
                && order.directExplosiveGeneration == 0 && order.leadInstance != 0 && result.actionInstanceId == order.leadInstance
                && result.attackerRef == order.hitLeader && result.defenderRef == order.target
                && result.totalDamage > 0) { order.confirmedHit = true; }
        }

        private void CompleteFocusOnDefeat(CharacterBelong faction, ActorRef defeated)
        {
            for (int team = -1; team < ExpeditionSquad.k_TeamCount; team++)
            {
                if (_orders.TryGetValue((faction, team), out Order order) && order.action == BroadcastAction.FocusFire
                    && order.target == defeated && IsCurrentFocusOrder(faction, order))
                {
                    EndOrder(faction, order, FieldOrderReceiptStatus.Completed);
                }
            }
        }

        private void OnAssignedLeadGroup(ActionGroupEvent notice)
        {
            if (!_orders.TryGetValue((CharacterBelong.Ally, -1), out Order order) || order.leadGroup == 0
                || notice.groupId != order.leadGroup || notice.ownerRef != order.hitLeader) { return; }
            if (notice.kind != ActionGroupSignalKind.Completed || !IsCurrentAssignedHit(order)
                || (!order.confirmedHit && order.directExplosiveGeneration == 0))
            {
                EndAssignedHit(order);
                return;
            }
            order.leadCompleted = true;
            ReleaseAssignedFollower(order);
        }

        private static void ReleaseAssignedFollower(Order order)
        {
            if (!order.leadCompleted || !order.confirmedHit) { return; }
            order.followerReady = true;
            order.leadGroup = 0;
        }

        private static void EndAssignedHit(Order order)
        {
            order.leadGroup = 0;
            order.confirmedHit = false;
            order.followerReady = false;
            order.sequenceEnded = true;
        }

        private bool TryChooseUnreservedAttackTarget(CharacterBelong faction, CharacterActor3D actor,
            float range, out EncounterSighting3D best)
        {
            best = default;
            float nearest = float.PositiveInfinity;
            float rangeSquared = range * range;
            Vector3 feet = actor.Motor.FeetPosition;
            ActorRef observer = actor.Actor;
            PhysicsScene world = actor.gameObject.scene.GetPhysicsScene();
            var geometry = new MissionAttackSlots3D.ObservedGeometry(actor.Motor.Ground.Surface, range, sightRange);
            foreach (EncounterSighting3D sighting in _observation.KnownTargetsFor(faction))
            {
                if (!_observation.CanUseReport(observer, sighting) || _attackSlots.IsTargetReserved(sighting.Target)
                    || !TargetAtReport(sighting)) { continue; }
                float distance = (sighting.Position - feet).sqrMagnitude;
                if (!(distance <= rangeSquared) || distance >= nearest
                    || !MultiLockTargeting3D.TryGetActor(sighting.Target, out CharacterActor3D target)
                    || !IsParticipant(target) || target.gameObject.scene.GetPhysicsScene() != world
                    || !geometry.IsCurrent(actor, sighting.Target)) { continue; }

                nearest = distance;
                best = sighting;
            }
            return best.Target.IsValid;
        }

        private bool TryShootAssignedExplosive(CharacterActor3D actor, in EncounterSighting3D sighting,
            AttackInfo attack, GameActionRuntime actions, MissionAttackSlots3D slots,
            MissionAttackSlots3D.ObservedGeometry geometry, FocusAttackAdmission admission, Order order, out long instance)
        {
            instance = 0;
            ExplosiveProp3D prop = order.directExplosive;
            if (!IsCurrentAssignedHit(order) || prop == null || prop.Generation != order.directExplosiveGeneration
                || prop.gameObject.scene != actor.gameObject.scene) { return false; }

            _explosiveAim ??= new EncounterExplosiveAim3D();
            var selection = new EncounterExplosiveAim3D.Selection(_explosiveAim, actor, sighting.Target, prop,
                sightRange, order.directExplosiveGeneration, ConfirmDirectDetonation);
            if (!actions.CanAimExplosiveShot3D(actor, attack, selection)) { return false; }
            Vector3 facing = Horizontal(selection.HitCollider.bounds.center - actor.Motor.FeetPosition);
            if (facing.sqrMagnitude > 0.001f) { actor.transform.rotation = Quaternion.LookRotation(facing); }
            return slots.TryExecuteExplosive(actor, attack, selection, out instance, geometry, admission);

            void ConfirmDirectDetonation(ActorRef source, long actionId)
            {
                if (!IsCurrentAssignedHit(order) || source != order.hitLeader || actionId != order.leadInstance)
                {
                    return;
                }
                order.confirmedHit = true;
                ReleaseAssignedFollower(order);
            }
        }

        private bool TryShootExplosive(CharacterActor3D actor, in EncounterSighting3D sighting, AttackInfo attack,
            GameActionRuntime actions, MissionAttackSlots3D slots,
            MissionAttackSlots3D.ObservedGeometry geometry, FocusAttackAdmission focusAttack)
        {
            if (explosiveProps == null || explosiveProps.Length == 0 || attack.attack3D.shape != AttackShape3D.Projectile)
            {
                return false;
            }
            _explosiveAim ??= new EncounterExplosiveAim3D();
            if (!_explosiveAim.TrySelect(actor, sighting.Target, sighting.TargetCenter, attack, explosiveProps, sightRange,
                actions, out EncounterExplosiveAim3D.Selection selection)) { return false; }

            Vector3 facing = Horizontal(selection.HitCollider.bounds.center - actor.Motor.FeetPosition);
            if (facing.sqrMagnitude > 0.001f) { actor.transform.rotation = Quaternion.LookRotation(facing); }
            return slots.TryExecuteExplosive(actor, attack, selection, out _, geometry, focusAttack);
        }

        private static bool IsActiveStation(Transform station) => station != null && station.gameObject.activeInHierarchy;

        private static bool KeepsDefaultStation(Order order, ActorRef owner)
            => order == null || (order.focusRecipients != null && !ReceivesFocus(order, owner));

        private void ReserveDefaultFront(CharacterBelong faction, Transform station, GameActionRuntime actions,
            ref (ActorRef actor, Transform station) claim)
        {
            if (!IsActiveStation(station) || _occupiedStations.Contains(station))
            {
                claim = default;
                return;
            }

            ActorRef selected = default;
            int priority = int.MaxValue;
            float walkTime = float.PositiveInfinity;
            foreach (EncounterCombatant3D member in _activeCombatants)
            {
                if (!member.PrefersFrontStation) { continue; }
                CharacterActor3D actor = member.Actor;
                if (Faction(actor) != faction || GameManager.Data.GetFlags(actor.Actor.Hash).IsConfusedEnemy) { continue; }
                ActorRef owner = actor.Actor;
                _orders.TryGetValue((faction, actor.OrderTeam), out Order order);
                if (!KeepsDefaultStation(order, owner)) { continue; }
                if (claim.station == station && claim.actor == owner)
                {
                    selected = owner;
                    break;
                }
                float speed = actor.Motor.MoveSpeed;
                if (!(speed > 0f) || IsMovementBlocked(owner, actions) || actor.Motor.IsFinishingEncounterJump) { continue; }
                float candidateTime = Horizontal(station.position - actor.Motor.FeetPosition).magnitude / speed;
                if (!float.IsFinite(candidateTime) || member.AssignmentPriority > priority
                    || (member.AssignmentPriority == priority && candidateTime >= walkTime)) { continue; }
                selected = owner;
                priority = member.AssignmentPriority;
                walkTime = candidateTime;
            }

            claim = default;
            if (!selected.IsValid) { return; }
            claim = (selected, station);
            _occupiedStations.Add(station);
            _assignedStations.Add(selected, station);
        }

        private void RestoreDefaultReserve(CharacterBelong faction, Transform front, Transform station,
            ref (ActorRef actor, Transform station) claim)
        {
            ActorRef owner = claim.actor;
            _orders.TryGetValue((faction, TeamOf(owner)), out Order order);
            if (!owner.IsValid || claim.station != station || !IsActiveStation(front) || !IsActiveStation(station)
                || !KeepsDefaultStation(order, owner) || _occupiedStations.Contains(station) || _assignedStations.ContainsKey(owner)
                || !MultiLockTargeting3D.TryGetActor(owner, out CharacterActor3D actor)
                || !actor.TryGetComponent(out EncounterCombatant3D member) || !member.isActiveAndEnabled
                || !_activeCombatants.Contains(member) || !member.PrefersFrontStation || Faction(actor) != faction)
            {
                claim = default;
                return;
            }

            _occupiedStations.Add(station);
            _assignedStations.Add(owner, station);
        }

        private void ReleaseDefaultStation(ref (ActorRef actor, Transform station) claim)
        {
            if (claim.actor.IsValid && _assignedStations.TryGetValue(claim.actor, out Transform station)
                && station == claim.station)
            {
                _assignedStations.Remove(claim.actor);
                _occupiedStations.Remove(station);
            }
            claim = default;
        }

        private void ReleaseDefaultStationForOrder(Order order, ref (ActorRef actor, Transform station) claim)
        {
            if (order.team == TeamOf(claim.actor) && !KeepsDefaultStation(order, claim.actor)) { ReleaseDefaultStation(ref claim); }
        }

        private Transform AssignStation(EncounterCombatant3D member, ActorRef owner, CharacterBelong faction)
        {
            if (!member.PrefersFrontStation || GameManager.Data.GetFlags(owner.Hash).IsConfusedEnemy) { return null; }
            if (_assignedStations.TryGetValue(owner, out Transform reserved)) { return reserved; }
            Transform front = faction == CharacterBelong.Ally ? alliedFrontStation : enemyFrontStation;
            Transform reserve = faction == CharacterBelong.Ally ? alliedReserveStation : enemyReserveStation;
            Transform assigned = IsActiveStation(front) && _occupiedStations.Add(front) ? front
                : IsActiveStation(reserve) && _occupiedStations.Add(reserve) ? reserve : null;
            if (assigned != null)
            {
                _assignedStations.Add(owner, assigned);
                _orders.TryGetValue((faction, TeamOf(owner)), out Order order);
                if (assigned == reserve && KeepsDefaultStation(order, owner))
                {
                    if (faction == CharacterBelong.Ally) { _alliedDefaultReserve = (owner, assigned); }
                    else { _enemyDefaultReserve = (owner, assigned); }
                }
            }
            return assigned;
        }

        private bool ReserveDefendStation(ActorRef owner, CharacterBelong faction, Vector3 destination)
        {
            Transform front = faction == CharacterBelong.Ally ? alliedFrontStation : enemyFrontStation;
            Transform reserve = faction == CharacterBelong.Ally ? alliedReserveStation : enemyReserveStation;
            Transform station = IsActiveStation(front) && CloseTo(front.position, destination) ? front
                : IsActiveStation(reserve) && CloseTo(reserve.position, destination) ? reserve : null;
            if (station == null) { return true; }
            if (!_occupiedStations.Add(station)) { return false; }
            _assignedStations.Add(owner, station);
            return true;
        }

        private void ExpireOrder(CharacterBelong faction, int team = -1)
        {
            if (!_orders.TryGetValue((faction, team), out Order order)) { return; }
            if (!MultiLockTargeting3D.TryGetActor(order.source, out CharacterActor3D leader) || Faction(leader) != faction
                || (order.action == BroadcastAction.Rally
                    ? !IsParticipant(leader) || !IsCommander(leader, order.issuer)
                    : !_participants.Contains(order.source))
                || (order.designations != null && !order.designations.HasLivePair())
                || (order.designations == null && order.target.IsValid && (!_participants.Contains(order.target)
                    || !MultiLockTargeting3D.TryGetActor(order.target, out CharacterActor3D target)
                    || Faction(target) != (faction == CharacterBelong.Ally ? CharacterBelong.Enemy : CharacterBelong.Ally)))
                || (order.action == BroadcastAction.DefendPoint && (order.surface == null
                    || !TryGetFloorPoint(order.surface, order.surface.transform.TransformPoint(order.localPoint), out _))))
            {
                EndOrder(faction, order, FieldOrderReceiptStatus.Failed);
                return;
            }
            if (order.hitLeader.IsValid && !order.sequenceEnded)
            {
                ExplosiveProp3D prop = order.directExplosive;
                if (!IsCurrentAssignedHit(order)) { EndAssignedHit(order); }
                else if (order.leadInstance == 0 && order.directExplosiveGeneration != 0
                    && (prop == null || !prop.isActiveAndEnabled || prop.HasDetonated
                        || prop.Generation != order.directExplosiveGeneration || prop.gameObject.scene != gameObject.scene))
                {
                    // 古い装置を待ち続けず、同じ号令で対象への通常攻撃を続ける。
                    EndAssignedHit(order);
                    order.hitLeader = default;
                    order.hitFollower = default;
                    order.directExplosive = null;
                    order.directExplosiveGeneration = 0;
                }
            }
            DropMissingOrderRecipients(faction, order);
            if (order.focusRecipients != null) { RefillLimitedFocusRecipients(order, faction); }
        }

        private void ClearOrdersAndSlots()
        {
            _maneuvers.Clear();
            _interrupt = default;
            _lastApproachSightings.Clear();
            ClearLeverAssignments();
            MissionAttackSlots3D attackSlots = _attackSlots;
            _attackSlots = null;
            _factionChange?.Dispose();
            _factionChange = null;
            StopObservingOrderCombat();
            if (_guardModeOrders != null)
            {
                EndGuardModeOrder(CharacterBelong.Ally, FieldOrderReceiptStatus.Cancelled);
                EndGuardModeOrder(CharacterBelong.Enemy, FieldOrderReceiptStatus.Cancelled);
                _guardModeOrders = null;
                foreach (EncounterCombatant3D member in _combatants)
                {
                    if (member != null) { member.ResetGuardMode(this); }
                }
            }
            foreach (Order order in _orders.Values) { CloseOrderReceipts(order, FieldOrderReceiptStatus.Cancelled); }
            _orders.Clear();
            _orderAssignments.Clear();
            _unfinishedRallies.Clear();
            _assignedStations.Clear();
            _alliedDefaultFront = default;
            _enemyDefaultFront = default;
            _alliedDefaultReserve = default;
            _enemyDefaultReserve = default;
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

        private void FinishRally(CharacterBelong faction, int team = -1)
        {
            if (_orders.TryGetValue((faction, team), out Order order) && order.action == BroadcastAction.Rally
                && _orderAssignments.ContainsKey((faction, team)) && !_unfinishedRallies.Contains(order))
            {
                ExpireOrder(faction, team);
                EndOrder(faction, order, FieldOrderReceiptStatus.Completed);
            }
        }

        private bool IsParticipant(CharacterActor3D actor) => actor != null && actor.isActiveAndEnabled && actor.IsAlive
            && (actor.gameObject.scene == gameObject.scene || (objective != null && actor == CurrentKnight
                && actor.gameObject.scene.GetPhysicsScene() == gameObject.scene.GetPhysicsScene()))
            && !GameManager.Data.GetFlags(actor.Actor.Hash).IsVanished;

        private bool IsCommander(CharacterActor3D source, FieldOrderIssuer issuer) => issuer switch
        {
            FieldOrderIssuer.Player => source == CurrentKnight && (GameManager.Data.GetFlags(source.Actor.Hash).Feature & CharacterFeature.Player) != 0,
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
            && !GameManager.TryGetCharacterCollider(surface, out _);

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
