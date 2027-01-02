using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>シスターが編成した召喚種を、この3D区画の出現地点へ転送する。</summary>
    // 遭遇がそのステップの移動を確定してから、通常探索の追従を試す。
    [DefaultExecutionOrder(50)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed partial class ExpeditionSummonDeployment3D : MonoBehaviour
    {
        private const float k_MinFollowDistance = 0.1f;

        [Serializable]
        public struct SpeciesPrefab
        {
            [SerializeField] private string speciesId;
            [SerializeField] private CharacterActor3D prefab;
            [SerializeField, Tooltip("戦闘素材として先読みする、召喚種族のPrefab。")]
            private AssetReferenceGameObject prefabReference;
            [SerializeField, Tooltip("各個体に付ける表示専用のプレハブ。静止モデルと骨入りモデルを種別ごとに再利用する。")]
            private GameObject visualPrefab;
            [SerializeField] private AssetReferenceGameObject visualPrefabReference;

            public string SpeciesId => speciesId;
            public CharacterActor3D Prefab => prefab;
            public GameObject VisualPrefab => visualPrefab;

            public SpeciesPrefab(string speciesId, CharacterActor3D prefab, GameObject visualPrefab = null)
            {
                this.speciesId = speciesId;
                this.prefab = prefab;
                prefabReference = null;
                this.visualPrefab = visualPrefab;
                visualPrefabReference = null;
            }

            internal bool TryResolvePrefab()
            {
                string guid = prefabReference?.AssetGUID;
                if (string.IsNullOrEmpty(guid)) { return prefab != null; }
                GameObject source = GameManager.ResolveCombatPrefab3D(guid, null);
                return source != null && source.TryGetComponent(out prefab);
            }

            internal bool TryResolveVisual()
            {
                string guid = visualPrefabReference?.AssetGUID;
                if (string.IsNullOrEmpty(guid)) { return true; }
                visualPrefab = GameManager.ResolveCombatPrefab3D(guid, visualPrefab);
                return visualPrefab != null;
            }
        }

        public readonly struct DeployedSummon
        {
            public string SpeciesId { get; }
            public ActorRef Actor { get; }
            public bool IsReinforcement { get; }
            public int Team { get; }

            internal DeployedSummon(string speciesId, ActorRef actor, bool isReinforcement, int team = 0)
            {
                SpeciesId = speciesId;
                Actor = actor;
                IsReinforcement = isReinforcement;
                Team = team;
            }
        }

        private struct Placement
        {
            public SpeciesPrefab species;
            public int team;
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 center;
            public float halfSegment;
            public float radius;
        }

        private sealed class Deployment
        {
            public GameObject root;
            public object reinforcementAttempt;
            public IReadOnlyList<ExpeditionSquad.Selection> confirmedSelection;
            public int slot;
            public int cycle;
            public readonly List<SummonUnit> units = new();
            public Dictionary<(string species, int team), int> casualties;
            public int teamMask;
            public EncounterApproachRoutes3D followRoutes;
            public long followTick;
            public ExplorationOrder order;
            private readonly ExplorationOrder[] _teamOrders = new ExplorationOrder[ExpeditionSquad.k_TeamCount];

            public ref ExplorationOrder OrderFor(int team)
            {
                if (team < 0) { return ref order; }
                return ref _teamOrders[team];
            }

            public SaveManager orderSaves;
            public ulong orderLoadRevision;
            public MissionAttackSlots3D orderAttackSlots;
        }

        [SerializeField] private SpeciesPrefab[] speciesPrefabs = Array.Empty<SpeciesPrefab>();
        [SerializeField] private Transform[] deploymentPoints = Array.Empty<Transform>();
        [SerializeField] private LayerMask obstructionLayers = Physics.DefaultRaycastLayers;
        [SerializeField] private EncounterCombat3D[] encounters = Array.Empty<EncounterCombat3D>();
        [SerializeField, Tooltip("探索の会話から、現在の通常編成で死亡した個体だけを補充する。")]
        private bool refillCasualties;
        [SerializeField] private CharacterActor3D explorationLeader;
        [SerializeField, Min(0f), Tooltip("遠く離れた同行者を騎士の足場に戻す距離。0なら自動合流しない。")]
        private float regroupDistance;
        private CoopWarpLanding3D _regroupLanding;
        private ActorRef _regroupLeader;
        private readonly List<ActorRef> _waitingForLanding = new();
        private double _nextLandingAttempt;
        [SerializeField, Min(k_MinFollowDistance)] private float followDistance = 2.2f;
        [SerializeField, Tooltip("通常召喚が迂回に使う同じ区画の床上の点。空なら従来の直進追従を使う。")]
        private Transform[] followWaypoints = Array.Empty<Transform>();
        [SerializeField] private LayerMask followGroundLayers = Physics.DefaultRaycastLayers;
        [SerializeField] private LayerMask followObstructionLayers = Physics.DefaultRaycastLayers;

        private readonly Collider[] _overlap = new Collider[1];
        private readonly List<ActorRef> _followParticipants = new();
        private CharacterActor3D _sister;
        private SaveManager _saves;
        private Deployment _normal;
        private Deployment _reinforcements;
        private object _pendingReinforcementAttempt;
        private bool _changing;
        private bool _warnedInvalidFollowDistance;
        private uint _revision;

        internal int TeamMask => _normal?.teamMask ?? 0;
        internal object TeamRoster => _normal;
        internal int InitialTeamSize(int team)
        {
            int count = 0;
            if (_normal != null)
            {
                for (int i = 0; i < _normal.confirmedSelection.Count; i++)
                {
                    ExpeditionSquad.Selection entry = _normal.confirmedSelection[i];
                    if (entry.Team == team) { count += entry.Count; }
                }
            }
            return count;
        }

        internal bool HasLivingTeam(int team)
        {
            if (_normal == null) { return false; }
            foreach (SummonUnit unit in _normal.units)
            {
                if (unit.team == team && IsLive(unit.actor)) { return true; }
            }
            return false;
        }

        public int ActiveCount => CountLiveSummons(_normal) + CountLiveSummons(_reinforcements);

        private void Awake() => _sister = GetComponent<CharacterActor3D>();

        internal void RequestRegroup(CharacterActor3D knight)
        {
            if (knight != explorationLeader || !IsExplorationLeaderAvailable()) { return; }
            ObserveSaves(GameManager.Saves);
            _waitingForLanding.Clear();
            if (IsLive(_sister)) { _waitingForLanding.Add(_sister.Actor); }
            if (_normal != null)
            {
                ClearExplorationOrder(_normal);
                foreach (SummonUnit unit in _normal.units)
                {
                    if (IsLive(unit.actor)) { _waitingForLanding.Add(unit.actor.Actor); }
                }
            }
            _regroupLeader = knight.Actor;
            _nextLandingAttempt = 0d;
        }

        private void FixedUpdate()
        {
            _orderObservationTick++;
            _drivingExploration = true;
            try
            {
                if (_waitingForLanding.Count > 0 && (explorationLeader == null || _regroupLeader != explorationLeader.Actor))
                {
                    _waitingForLanding.Clear();
                }
                if ((_waitingForLanding.Count > 0 || regroupDistance > 0f) && !_changing
                    && IsExplorationLeaderAvailable() && explorationLeader.Motor.IsGrounded)
                {
                    if (_waitingForLanding.Count > 0) { RetryLandings(); }
                    else
                    {
                        RegroupIfSeparated(_sister);
                        if (_normal != null)
                        {
                            foreach (SummonUnit unit in _normal.units) { RegroupIfSeparated(unit.actor); }
                        }
                    }
                }
                DriveExploration();
            }
            finally
            {
                _drivingExploration = false;
                PublishExplorationOrderReceipts();
            }
        }

        private void RetryLandings()
        {
            if (Time.fixedTimeAsDouble < _nextLandingAttempt) { return; }
            _nextLandingAttempt = Time.fixedTimeAsDouble + .1d;
            // 空きがなかった個体の世代だけを残す。先に着地した仲間を再転送しない。
            for (int i = _waitingForLanding.Count - 1; i >= 0; i--)
            {
                if (MultiLockTargeting3D.TryGetActor(_waitingForLanding[i], out CharacterActor3D actor)
                    && !IsInEncounter(actor) && !RegroupIfSeparated(actor, true)) { continue; }
                _waitingForLanding.RemoveAt(i);
            }
        }

        private bool RegroupIfSeparated(CharacterActor3D actor, bool force = false)
        {
            if (!IsLive(actor) || !actor.Body.enabled) { return true; }
            Vector3 gap = explorationLeader.Motor.FeetPosition - actor.Motor.FeetPosition;
            if (force)
            {
                if (actor.Motor.IsGrounded && gap.sqrMagnitude < 4f && Mathf.Abs(gap.y) <= actor.Body.stepOffset) { return true; }
            }
            else if (gap.sqrMagnitude <= regroupDistance * regroupDistance && (actor.Motor.IsGrounded || gap.y <= 3f))
            {
                return true;
            }
            // 別働隊の持ち場を通常追従の距離補正で解除しない。強制帰還は従来通り。
            if (!force && actor.OrderTeam >= 0)
            {
                if (IsFollowingExplorationOrder(actor.Actor)) { return true; }
                EncounterCombat3D encounter = FindOrderEncounter(explorationLeader);
                if (encounter != null && encounter.HasAcceptedPlayerOrder(actor.Actor)) { return true; }
            }
            _regroupLanding ??= new CoopWarpLanding3D();
            if (!_regroupLanding.TryFindFollowerLanding(actor, explorationLeader, out Pose landing, force,
                summonCount: _normal?.units.Count ?? 0)) { return false; }
            ExpeditionSavePoint3D.PlaceKnight(actor, landing.position, landing.rotation);
            return true;
        }

        private void DriveExploration()
        {
            // 増援の移動は指定遭遇が担当し、通常編成が探索に同行する。
            Deployment group = _normal;
            GameActionRuntime actions = GameManager.Actions;
            // 未設定の編成だけ対象外とする。設定済みの同行先を失っても重力と接地は進める。
            if (_changing || group == null) { return; }
            if (ReferenceEquals(explorationLeader, null) || actions == null || !HasValidFollowDistance())
            {
                group.followRoutes = null;
                ClearExplorationOrder(group);
                return;
            }

            CharacterActor3D leader = IsExplorationLeaderAvailable() ? explorationLeader : null;
            // プロジェクトでは自動同期を無効にし、最初の経路・号令の物理クエリの直前に同期する。
            bool routesSynced = false;
            PrepareExplorationOrder(group, leader, ref routesSynced);
            if (!ReferenceEquals(group, _normal)) { return; }
            PrepareFollowRoutes(group, leader);
            for (int i = 0; ReferenceEquals(group, _normal) && i < group.units.Count; i++)
            {
                CharacterActor3D actor = group.units[i].actor;
                if (!IsLive(actor) || !actor.Body.enabled) { continue; }

                int hash = actor.Actor.Hash;
                ref readonly CharacterFlags flags = ref GameManager.Data.GetFlags(hash);
                if (flags.IsVanished || flags.ActState == ActState.Dead || flags.Belong != CharacterBelong.Ally) { continue; }

                EncounterApproachRoutes3D routes = group.followRoutes;
                bool encounterOwnsMovement = actor.Motor.IsFinishingEncounterJump || IsInEncounter(actor);
                if (routes != null && encounterOwnsMovement)
                {
                    routes.Remove(actor.Actor);
                    // 遭遇の開始・終了が駆動順の間に入っても、未実行の固定更新はモーターへ渡す。
                    routes = null;
                }

                bool blocked = actions.IsMovementBlocked(hash) || GameManager.Data.GetStatusEffects(hash).BlocksMovement;
                Vector3 direction = Vector3.zero;
                if (blocked && !encounterOwnsMovement)
                {
                    RecordExplorationOrderReceipt(group, actor, FieldOrderReceiptStatus.Pending);
                }
                if (!blocked)
                {
                    if (encounterOwnsMovement || !TryDriveExplorationOrder(group, actor, leader, routes, actions,
                        ref routesSynced, out direction))
                    {
                        direction = FollowExplorationLeader(actor, leader, followDistance, routes, ref routesSynced);
                    }
                }
                if (ReferenceEquals(group, _normal) && IsLive(actor) && actor.Body.enabled)
                {
                    actor.Motor.SimulateFixedStep(direction, false, Time.fixedDeltaTime);
                }
            }
        }

        private void PrepareFollowRoutes(Deployment group, CharacterActor3D leader)
        {
            if (leader == null || followWaypoints == null || followWaypoints.Length == 0)
            {
                group.followRoutes = null;
                return;
            }

            _followParticipants.Clear();
            foreach ((CharacterActor3D actor, string _) in group.units)
            {
                if (actor != null) { _followParticipants.Add(actor.Actor); }
            }
            group.followRoutes ??= new EncounterApproachRoutes3D();
            group.followRoutes.BeginObservation(++group.followTick, _followParticipants);
        }

        private bool HasValidFollowDistance()
        {
            if (float.IsFinite(followDistance) && followDistance >= k_MinFollowDistance) { return true; }
            if (!_warnedInvalidFollowDistance)
            {
                _warnedInvalidFollowDistance = true;
                Debug.LogWarning("[ExpeditionSummonDeployment3D] 追従距離には0.1以上の有限値を設定してください。", this);
            }
            return false;
        }

        private bool IsExplorationLeaderAvailable()
        {
            if (!IsLive(explorationLeader) || !explorationLeader.Body.enabled
                || explorationLeader.gameObject.scene.GetPhysicsScene() != gameObject.scene.GetPhysicsScene()) { return false; }

            ref readonly CharacterFlags flags = ref GameManager.Data.GetFlags(explorationLeader.Actor.Hash);
            return flags.Belong == CharacterBelong.Ally && (flags.Feature & CharacterFeature.Player) != 0
                && flags.ActState != ActState.Dead && !flags.IsVanished;
        }

        private void LateUpdate()
        {
            if (_changing) { return; }
            _changing = true;
            try
            {
                RemoveRetiredUnits(ref _normal);
                RemoveRetiredUnits(ref _reinforcements);
            }
            finally { _changing = false; }
        }

        private void OnDisable()
        {
            _waitingForLanding.Clear();
            ObserveSaves(null);
            DismissAll();
            ClearParkedVisuals();
            PublishExplorationOrderReceipts();
        }

        private void ObserveSaves(SaveManager saves)
        {
            if (ReferenceEquals(_saves, saves)) { return; }
            if (_saves != null) { _saves.Loaded -= OnSlotLoaded; }
            _saves = saves;
            if (_saves != null) { _saves.Loaded += OnSlotLoaded; }
        }

        private void OnSlotLoaded(int slot)
        {
            if (!ReferenceEquals(_saves, GameManager.Saves)) { return; }
            _waitingForLanding.Clear();
            _revision++;
            bool previous = _changing;
            _changing = true;
            try
            {
                Dismiss(ref _reinforcements);
                if (_normal == null) { return; }

                ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>()?.Squad;
                if (_normal.slot != slot || _normal.cycle != GameManager.Playthrough?.CycleNumber
                    || !MatchesConfirmedSelection(_normal.confirmedSelection, squad?.Confirmed))
                {
                    Dismiss(ref _normal);
                    return;
                }
                ClearExplorationOrder(_normal);
            }
            finally { _changing = previous; }
        }

        private static bool MatchesConfirmedSelection(IReadOnlyList<ExpeditionSquad.Selection> deployed,
            IReadOnlyList<ExpeditionSquad.Selection> restored) => restored != null && deployed.Count == restored.Count
            && deployed.All(entry => restored.Any(candidate => entry.Team == candidate.Team && entry.Count == candidate.Count
                && string.Equals(entry.SpeciesId, candidate.SpeciesId, StringComparison.Ordinal)));

        /// <summary>シーンのイベントから、確定した通常編成を呼び出す。</summary>
        public void DeployConfirmed() => TryDeployConfirmed();

        public bool TryDeployConfirmed()
        {
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>()?.Squad;
            return squad != null && TryDeploy(squad, squad.Confirmed, null, ref _normal);
        }

        internal bool TryDeployReinforcements(object attempt, IReadOnlyList<ExpeditionSquad.Selection> selections)
        {
            if (attempt == null || _changing) { return false; }
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>()?.Squad;
            if (squad == null) { return false; }
            _pendingReinforcementAttempt = attempt;
            try { return TryDeploy(squad, selections, attempt, ref _reinforcements); }
            finally { _pendingReinforcementAttempt = null; }
        }

        /// <summary>現在の世代で生存している召喚個体を、出現時の順序で返す。</summary>
        public void CopyActiveSummons(List<DeployedSummon> result)
        {
            result.Clear();
            CopyLiveSummons(_normal, false, result);
            CopyLiveSummons(_reinforcements, true, result);
        }

        public bool TryDismiss(ActorRef actor)
        {
            if (_changing || !actor.IsValid) { return false; }
            _changing = true;
            try { return TryDismiss(ref _normal, actor) || TryDismiss(ref _reinforcements, actor); }
            finally { _changing = false; }
        }

        public void DismissAll()
        {
            _revision++;
            bool previous = _changing;
            _changing = true;
            try
            {
                Dismiss(ref _normal);
                Dismiss(ref _reinforcements);
            }
            finally { _changing = previous; }
        }

        internal void DismissReinforcements(object attempt)
        {
            if (attempt == null) { return; }
            bool ownsActive = ReferenceEquals(attempt, _reinforcements?.reinforcementAttempt);
            if (!ownsActive && !ReferenceEquals(attempt, _pendingReinforcementAttempt)) { return; }
            _revision++;
            if (!ownsActive) { return; }
            bool previous = _changing;
            _changing = true;
            try { Dismiss(ref _reinforcements); }
            finally { _changing = previous; }
        }

        private bool TryDeploy(ExpeditionSquad squad, IReadOnlyList<ExpeditionSquad.Selection> selections,
            object reinforcementAttempt, ref Deployment current)
        {
            SaveManager saves = GameManager.Saves;
            if (_changing || saves == null || saves.IsApplyingLoad || !CanSummon()) { return false; }
            ObserveSaves(saves);
            _changing = true;
            Deployment pending = null;
            Deployment refill = null;
            uint revision = _revision;
            try
            {
                RemoveRetiredUnits(ref current);
                refill = current;
                if (_revision != revision
                    || (refill != null && (reinforcementAttempt != null || !CanRefill(refill, saves, selections)))
                    || !squad.TryMeasure(selections, out int count, out int cost) || count == 0
                    || (reinforcementAttempt == null && !squad.FitsBudget(count, cost)))
                {
                    return false;
                }

                IReadOnlyList<ExpeditionSquad.Selection> requested = selections;
                if (refill != null)
                {
                    requested = MissingCasualties(refill, selections);
                    if (!squad.TryMeasure(requested, out count, out _) || count == 0) { return false; }
                }
                if (count > deploymentPoints.Length || count > GameManager.Data.MaxCapacity - GameManager.Data.Count) { return false; }

                Scene scene = gameObject.scene;
                foreach (var encounter in encounters)
                {
                    if (encounter == null || encounter.gameObject.scene != scene) { return false; }
                }
                List<Placement> placements = new List<Placement>(count);
                if (!TryPlanPlacements(scene, requested, placements)) { return false; }

                GameObject root = new GameObject("[Expedition summons]");
                pending = new Deployment
                {
                    root = root,
                    reinforcementAttempt = reinforcementAttempt,
                    confirmedSelection = reinforcementAttempt == null ? selections : null,
                    slot = saves.LastLoadedSlot?.slotIndex ?? saves.ActiveSlotIndex,
                    cycle = GameManager.Playthrough.CycleNumber,
                };
                if (reinforcementAttempt == null)
                {
                    int mask = 0;
                    foreach (ExpeditionSquad.Selection selection in selections) { mask |= 1 << selection.Team; }
                    // 1隊のときは従来の一括指揮。戦闘中に全滅した隊が出ても番号は変えない。
                    if ((mask & (mask - 1)) != 0) { pending.teamMask = mask; }
                }
                root.SetActive(false);
                SceneManager.MoveGameObjectToScene(root, scene);
                foreach (Placement placement in placements)
                {
                    CharacterActor3D actor = Instantiate(placement.species.Prefab, placement.position, placement.rotation, root.transform);
                    actor.OrderTeam = pending.teamMask != 0 ? placement.team : -1;
                    SummonUnit unit = new SummonUnit(actor, placement.species, placement.team, AttachVisual(placement.species, actor));
                    pending.units.Add(unit);
                    actor.gameObject.SetActive(true);
                }

                root.SetActive(true);
                foreach ((CharacterActor3D actor, string _) in pending.units)
                {
                    if (!IsLive(actor) || !CanSummon() || _revision != revision) { return false; }
                    if (!actor.TryGetComponent(out EncounterCombatant3D combatant)) { continue; }
                    foreach (var encounter in encounters)
                    {
                        if (!encounter.Register(combatant)) { return false; }
                    }
                }

                if (refill == null)
                {
                    current = pending;
                }
                else
                {
                    if (!ReferenceEquals(current, refill) || !CanRefill(refill, saves, squad.Confirmed)) { return false; }
                    foreach ((CharacterActor3D actor, string _) in pending.units)
                    {
                        actor.transform.SetParent(refill.root.transform, worldPositionStays: true);
                        if (_revision != revision || !ReferenceEquals(current, refill)) { return false; }
                    }
                    if (!CanSummon() || !CanRefill(refill, saves, squad.Confirmed)
                        || pending.units.Any(unit => !IsLive(unit.actor))) { return false; }

                    refill.units.AddRange(pending.units);
                    foreach (ExpeditionSquad.Selection selection in requested)
                    {
                        (string, int) key = (selection.SpeciesId, selection.Team);
                        int remaining = refill.casualties[key] - selection.Count;
                        if (remaining == 0) { refill.casualties.Remove(key); }
                        else { refill.casualties[key] = remaining; }
                    }
                    Destroy(pending.root);
                }
                pending = null;
                return true;
            }
            finally
            {
                if (refill != null && pending != null)
                {
                    for (int i = pending.units.Count - 1; i >= 0; i--) { RemoveUnit(pending, i); }
                }
                Dismiss(ref pending);
                _changing = false;
            }
        }

        private bool CanRefill(Deployment group, SaveManager saves, IReadOnlyList<ExpeditionSquad.Selection> selections)
        {
            if (!refillCasualties || (group.casualties == null || group.casualties.Count == 0) || encounters.Length != 0 || _reinforcements != null
                || group.root == null || !group.root.activeInHierarchy || !ReferenceEquals(saves, GameManager.Saves)
                || saves.IsApplyingLoad || saves.ActiveSlotIndex != group.slot || group.cycle != GameManager.Playthrough?.CycleNumber
                || !MatchesConfirmedSelection(group.confirmedSelection, selections)) { return false; }
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                foreach (EncounterSession3D session in root.GetComponentsInChildren<EncounterSession3D>())
                {
                    if (session.IsRunning) { return false; }
                }
            }
            return true;
        }

        private static List<ExpeditionSquad.Selection> MissingCasualties(Deployment group,
            IReadOnlyList<ExpeditionSquad.Selection> selections)
        {
            List<ExpeditionSquad.Selection> missing = new List<ExpeditionSquad.Selection>();
            foreach (ExpeditionSquad.Selection selection in selections)
            {
                int deficit = selection.Count;
                foreach (SummonUnit live in group.units)
                {
                    if (live.team == selection.Team && string.Equals(live.species.SpeciesId, selection.SpeciesId, StringComparison.Ordinal)) { deficit--; }
                }
                if (!group.casualties.TryGetValue((selection.SpeciesId, selection.Team), out int casualties)) { continue; }
                int count = Mathf.Min(deficit, casualties);
                if (count > 0) { missing.Add(new ExpeditionSquad.Selection(selection.SpeciesId, count, selection.Team)); }
            }
            return missing;
        }

        private bool CanSummon()
        {
            if (!isActiveAndEnabled || _sister == null || !_sister.IsAlive || !gameObject.scene.isLoaded) { return false; }
            ref readonly CharacterFlags flags = ref GameManager.Data.GetFlags(_sister.Actor.Hash);
            return flags.Belong == CharacterBelong.Ally && (flags.Feature & CharacterFeature.Companion) != 0
                && !flags.IsVanished;
        }

        private bool TryPlanPlacements(Scene scene, IReadOnlyList<ExpeditionSquad.Selection> selections, List<Placement> placements)
        {
            PhysicsScene world = scene.GetPhysicsScene();
            if (!world.IsValid()) { return false; }
            // 出撃の確定時に、その時点の床と空き場所を確認する。
            Physics.SyncTransforms();
            int blockingLayers = obstructionLayers.value | (1 << _sister.gameObject.layer)
                | OccupiedLayers(_normal) | OccupiedLayers(_reinforcements);
            foreach (ExpeditionSquad.Selection selection in selections)
            {
                if (!TryGetPrefab(selection.SpeciesId, out SpeciesPrefab species, out CharacterController body))
                {
                    return false;
                }
                for (int unit = 0; unit < selection.Count; unit++)
                {
                    if (!TryPlace(scene, world, blockingLayers, species, selection.Team, body, placements)) { return false; }
                }
            }
            return true;
        }

        private bool TryGetPrefab(string speciesId, out SpeciesPrefab species, out CharacterController body)
        {
            species = default;
            body = null;
            bool found = false;
            foreach (SpeciesPrefab entry in speciesPrefabs)
            {
                if (!string.Equals(speciesId, entry.SpeciesId, StringComparison.Ordinal)) { continue; }
                if (found) { return false; }
                found = true;
                species = entry;
            }
            if (!species.TryResolvePrefab()) { return false; }
            CharacterActor3D prefab = species.Prefab;
            if (prefab.transform.parent != null || !prefab.enabled
                || prefab.GetComponentsInChildren<ManagedCharacter>(true).Length != 1
                || !prefab.TryGetComponent(out body) || !body.enabled) { return false; }

            // An embedded visual is already cloned with the actor. A separate display must not register another actor.
            if (!species.TryResolveVisual()) { return false; }
            GameObject visual = species.VisualPrefab;
            if (visual != null && (visual.transform.IsChildOf(prefab.transform)
                || visual.GetComponentInChildren<ManagedCharacter>(true) != null)) { return false; }

            Game.Core.CharacterInfo definition = prefab.Definition;
            if (definition == null || definition.belong != CharacterBelong.Ally || definition.maxHp <= 0
                || (definition.feature & CharacterFeature.Summon) == 0
                || (definition.feature & (CharacterFeature.Player | CharacterFeature.Companion)) != 0) { return false; }
            // 実体化に先立ち、登録が使う防御データの検証も済ませる。
            try { definition.CreateRegistration(); }
            catch (ArgumentException) { return false; }
            return true;
        }

        private bool TryPlace(Scene scene, PhysicsScene world, int blockingLayers, SpeciesPrefab species, int team,
            CharacterController body, List<Placement> placements)
        {
            Vector3 scale = species.Prefab.transform.localScale;
            if (!Finite(scale) || scale.x <= 0f || scale.y <= 0f || scale.z <= 0f) { return false; }
            float radius = body.radius * Mathf.Max(scale.x, scale.z);
            float halfSegment = Mathf.Max(0f, body.height * scale.y * 0.5f - radius);
            if (!float.IsFinite(radius) || radius <= 0f || !float.IsFinite(halfSegment)) { return false; }

            foreach (Transform point in deploymentPoints)
            {
                if (point == null || point.gameObject.scene != scene || !Finite(point.position)) { continue; }
                Quaternion rotation = Quaternion.Euler(0f, point.eulerAngles.y, 0f);
                Vector3 center = point.position + rotation * Vector3.Scale(body.center, scale);
                if (!Finite(center) || OverlapsPlanned(center, halfSegment, radius, placements)) { continue; }

                Vector3 axis = Vector3.up * halfSegment;
                // 接地面に触れた状態は許し、肉厚のある遮蔽物との重なりを調べる。
                float skin = Mathf.Min(body.skinWidth, radius * 0.1f);
                int blocked = world.OverlapCapsule(center - axis, center + axis, radius - skin, _overlap,
                    blockingLayers, QueryTriggerInteraction.Ignore);
                _overlap[0] = null;
                if (blocked != 0) { continue; }
                placements.Add(new Placement
                {
                    species = species, team = team, position = point.position, rotation = rotation,
                    center = center, halfSegment = halfSegment, radius = radius,
                });
                return true;
            }
            return false;
        }

        private static bool OverlapsPlanned(Vector3 center, float halfSegment, float radius, List<Placement> placements)
        {
            foreach (Placement previous in placements)
            {
                Vector3 delta = center - previous.center;
                delta.y = Mathf.Max(0f, Mathf.Abs(delta.y) - (halfSegment + previous.halfSegment));
                float combinedRadius = radius + previous.radius;
                if (delta.sqrMagnitude < combinedRadius * combinedRadius) { return true; }
            }
            return false;
        }

        private void RemoveRetiredUnits(ref Deployment deployment)
        {
            Deployment current = deployment;
            if (current == null) { return; }
            for (int i = current.units.Count - 1; i >= 0 && ReferenceEquals(deployment, current); i--)
            {
                (CharacterActor3D actor, string species) = current.units[i];
                if (IsLive(actor)) { continue; }
                if (refillCasualties && ReferenceEquals(current, _normal) && actor != null && actor.Actor.IsValid
                    && GameManager.Data.GetResources(actor.Actor.Hash).currentHp <= 0)
                {
                    current.casualties ??= new();
                    (string, int) key = (species, current.units[i].team);
                    current.casualties.TryGetValue(key, out int previous);
                    current.casualties[key] = previous + 1;
                }
                RemoveUnit(current, i);
            }
            if (ReferenceEquals(deployment, current) && current.units.Count == 0) { Dismiss(ref deployment); }
        }

        private bool TryDismiss(ref Deployment deployment, ActorRef actor)
        {
            if (deployment == null) { return false; }
            Deployment current = deployment;
            for (int i = 0; i < current.units.Count; i++)
            {
                CharacterActor3D instance = current.units[i].actor;
                if (instance == null || instance.Actor != actor) { continue; }
                RemoveUnit(current, i);
                if (ReferenceEquals(deployment, current) && current.units.Count == 0) { Dismiss(ref deployment); }
                return true;
            }
            return false;
        }

        private void RemoveUnit(Deployment deployment, int index)
        {
            SummonUnit unit = deployment.units[index];
            deployment.units.RemoveAt(index);
            CharacterActor3D actor = unit.actor;
            if (actor == null) { return; }
            LeaveEncounter(actor);
            actor.gameObject.SetActive(false);
            ParkVisual(unit);
            Destroy(actor.gameObject);
        }

        private void Dismiss(ref Deployment deployment)
        {
            Deployment dismissed = deployment;
            deployment = null;
            if (dismissed == null) { return; }
            ClearExplorationOrder(dismissed);
            if (dismissed.root == null) { return; }
            foreach ((CharacterActor3D actor, string _) in dismissed.units)
            {
                if (actor != null) { LeaveEncounter(actor); }
            }
            dismissed.root.SetActive(false);
            foreach (SummonUnit unit in dismissed.units) { ParkVisual(unit); }
            Destroy(dismissed.root);
        }

        private bool IsInEncounter(CharacterActor3D actor)
        {
            foreach (var encounter in encounters)
            {
                if (encounter != null && encounter.Drives(actor)) { return true; }
            }
            return false;
        }

        private void LeaveEncounter(CharacterActor3D actor)
        {
            if (!actor.TryGetComponent(out EncounterCombatant3D combatant)) { return; }
            foreach (var encounter in encounters)
            {
                if (encounter != null) { encounter.Unregister(combatant); }
            }
        }

        private static int CountLiveSummons(Deployment deployment)
        {
            if (deployment == null) { return 0; }
            int count = 0;
            foreach ((CharacterActor3D actor, string _) in deployment.units)
            {
                if (IsLive(actor)) { count++; }
            }
            return count;
        }

        private static int OccupiedLayers(Deployment deployment)
        {
            if (deployment == null) { return 0; }
            CharacterSpatialTable spatial = GameManager.Spatial;
            int layers = 0;
            foreach ((CharacterActor3D actor, string _) in deployment.units)
            {
                if (IsLive(actor) && spatial.TryGetSampled(actor.Actor, out _, out ActorMotion3D motion, out _))
                {
                    layers |= 1 << motion.BodyLayer;
                }
            }
            return layers;
        }

        private static void CopyLiveSummons(Deployment deployment, bool reinforcements, List<DeployedSummon> result)
        {
            if (deployment == null) { return; }
            foreach (SummonUnit unit in deployment.units)
            {
                if (IsLive(unit.actor)) { result.Add(new DeployedSummon(unit.species.SpeciesId, unit.actor.Actor, reinforcements, unit.team)); }
            }
        }

        private static bool IsLive(CharacterActor3D actor) => actor != null && actor.isActiveAndEnabled && actor.IsAlive;

        private static bool Finite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

#if UNITY_INCLUDE_TESTS
        internal void ConfigureForTest(SpeciesPrefab[] prefabs, Transform[] points, LayerMask blockers,
            EncounterCombat3D coordinator = null, CharacterActor3D leader = null)
        {
            speciesPrefabs = prefabs;
            deploymentPoints = points;
            obstructionLayers = blockers;
            encounters = coordinator == null ? Array.Empty<EncounterCombat3D>() : new[] { coordinator };
            explorationLeader = leader;
        }
#endif
    }
}
