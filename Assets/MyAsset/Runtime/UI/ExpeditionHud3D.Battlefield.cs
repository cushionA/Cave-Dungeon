using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public sealed partial class ExpeditionHud3D
    {
        private const float k_SisterSupportRadius = 8f;
        private const float k_DefendBreakthroughRadius = 3.2f;

        private sealed class IndividualRowView
        {
            public VisualElement root;
            public Label nameLabel;
            public Label hpLabel;
            public VisualElement hpFill;
            public string shownName;
            public bool shownReinforcement;
            public int shownHp = -1;
            public int shownMaxHp = -1;
        }

        private sealed class GroupCardView
        {
            public VisualElement root;
            public Label label;
            public Label count;
            public Label state;
            public SquadTaskGroup shownGroup = (SquadTaskGroup)255;
            public int shownAlive = -1;
            public int shownTotal = -1;
            public FrontlineState shownState = (FrontlineState)255;
        }

        private sealed class DetailLineView
        {
            public Label label;
            public SquadTaskGroup shownGroup = (SquadTaskGroup)255;
            public string shownName;
            public SummonRole shownRole = (SummonRole)255;
            public int shownHp = -1;
            public int shownMaxHp = -1;
        }

        private readonly BattlefieldSituationTracker _battlefieldTracker = new BattlefieldSituationTracker();
        private readonly BattlefieldPresentation3D _battlefieldPresentation = new BattlefieldPresentation3D();
        private readonly List<ExpeditionSummonDeployment3D.DeployedSummon> _deployedSummons = new List<ExpeditionSummonDeployment3D.DeployedSummon>(16);
        private readonly List<SquadUnitSample> _unitSamples = new List<SquadUnitSample>(16);
        private readonly IndividualRowView[] _individualViews = new IndividualRowView[BattlefieldSituationTracker.k_MaxIndividualUnits];
        private readonly GroupCardView[] _groupCardViews = new GroupCardView[BattlefieldSituationTracker.k_MaxTaskGroupCards];
        private readonly List<DetailLineView> _detailViews = new List<DetailLineView>(16);

        private ExpeditionSummonDeployment3D _summonDeployment;
        private IDisposable _orderReceiptSubscription;

        private VisualElement _apexSlot;
        private Label _apexName;
        private VisualElement _apexHpFill;
        private sealed class TeamRow
        {
            public Label label;
            public BroadcastAction? order;
            public bool breached;
            public bool attacksCore;
            public int alive;
            public (int alive, int size, BroadcastAction? action, bool core, bool selected, bool breached)? shown;
        }

        private readonly TeamRow[] _teamRows = new TeamRow[ExpeditionSquad.k_TeamCount];
        private Label _teamHint;
        private VisualElement _squadPanel;
        private Label _squadSummary;
        private VisualElement _squadList;
        private VisualElement _squadDetails;
        private Label _orderReceiptLabel;
        [SerializeField] private DawnPurificationCourt3D purificationCourt;
        private Label _purificationLabel;
        private (string status, int seconds, int hp) _shownPurification;
        private Label _adjutantReportLabel;
        private VisualElement _crisisEdgesLayer;

        private BattlefieldHudMode _renderedSquadMode = (BattlefieldHudMode)255;
        private (BattlefieldHudMode mode, int alive, int tracked, int critical)? _shownSummaryKey;
        private (double timestamp, string speaker, string text)? _shownReportKey;

        internal BattlefieldSituationTracker BattlefieldTracker => _battlefieldTracker;

        private void BindBattlefieldHud(VisualElement root)
        {
            _apexSlot = root.Q("hud-apex-slot");
            _apexName = root.Q<Label>("hud-apex-name");
            _apexHpFill = root.Q("hud-apex-hp");
            _squadPanel = root.Q("hud-squad-panel");
            if (_squadPanel != null)
            {
                for (int i = 0; i < _teamRows.Length; i++)
                {
                    _teamRows[i] = new TeamRow { label = TeamLabel($"hud-team-{i + 1}", i + 1) };
                }
                _teamHint = TeamLabel("hud-team-hint", _teamRows.Length + 1);
            }

            _squadSummary = root.Q<Label>("hud-squad-summary");
            _squadList = root.Q("hud-squad-list");
            _squadDetails = root.Q("hud-squad-details");
            _orderReceiptLabel = root.Q<Label>("hud-order-receipt");
            _purificationLabel = root.Q<Label>("hud-purification");
            _shownPurification = default;
            _adjutantReportLabel = root.Q<Label>("hud-adjutant-report");
            _crisisEdgesLayer = root.Q("hud-crisis-edges");

            _battlefieldPresentation.BindEdgeLayer(_crisisEdgesLayer);
            BuildSquadViewPools();
            _renderedSquadMode = (BattlefieldHudMode)255;
            _shownSummaryKey = null;
            _shownReportKey = null;
            if (_purificationLabel != null) { Show(_purificationLabel, false); }
            if (_squadPanel != null) { Show(_squadPanel, false); }
            if (_apexSlot != null) { Show(_apexSlot, false); }
            if (_orderReceiptLabel != null) { Show(_orderReceiptLabel, false); }
            if (_adjutantReportLabel != null) { Show(_adjutantReportLabel, false); }
            if (_squadDetails != null) { Show(_squadDetails, false); }
        }

        private void BindOrderReceiptEvents(GameEvents events)
        {
            if (_orderReceiptSubscription != null)
            {
                _orderReceiptSubscription.Dispose();
                _orderReceiptSubscription = null;
            }
            if (events != null)
            {
                _orderReceiptSubscription = events.OnFieldOrderReceipt.Subscribe(OnFieldOrderReceiptReceived);
            }
            else
            {
                _battlefieldTracker.ResetBattle();
            }
        }

        private void CleanupBattlefieldPresentation()
        {
            if (_orderReceiptSubscription != null)
            {
                _orderReceiptSubscription.Dispose();
                _orderReceiptSubscription = null;
            }
            _battlefieldPresentation.UpdateDefenseFlag(false, Vector3.zero, FrontlineState.Stable, default);
            _battlefieldPresentation.UpdateEdgeSignals(null, null, 0f);
            if (_purificationLabel != null) { Show(_purificationLabel, false); }
            if (_squadPanel != null) { Show(_squadPanel, false); }
            if (_apexSlot != null) { Show(_apexSlot, false); }
            if (_squadDetails != null) { Show(_squadDetails, false); }
            if (_orderReceiptLabel != null) { Show(_orderReceiptLabel, false); }
            if (_adjutantReportLabel != null) { Show(_adjutantReportLabel, false); }
            _shownPurification = default;
            _shownSummaryKey = null;
            _shownReportKey = null;
        }

        private void OnDestroy()
        {
            _battlefieldPresentation.Dispose();
        }

        private void OnFieldOrderReceiptReceived(FieldOrderReceipt receipt)
        {
            _battlefieldTracker.RecordFieldOrderReceipt(receipt, Time.timeAsDouble);
        }

        private Label TeamLabel(string name, int index)
        {
            Label label = _squadPanel.Q<Label>(name);
            if (label == null)
            {
                label = new Label { name = name, pickingMode = PickingMode.Ignore };
                label.AddToClassList("hud-team-line");
                _squadPanel.Insert(index, label);
            }
            Show(label, false);
            return label;
        }

        private void RenderTeams(int mask, int selected, bool holding)
        {
            for (int i = 0; i < _teamRows.Length; i++)
            {
                TeamRow row = _teamRows[i];
                bool visible = (mask & (1 << i)) != 0;
                Show(row.label, visible);
                if (!visible) { continue; }
                int size = _summonDeployment.InitialTeamSize(i);
                bool chosen = selected == i || selected < 0;
                if (row.shown == (row.alive, size, row.order, row.attacksCore, chosen, row.breached)) { continue; }
                row.shown = (row.alive, size, row.order, row.attacksCore, chosen, row.breached);
                string task = row.alive == 0 ? "全滅" : row.breached ? "防衛・敵侵入" : row.attacksCore ? "核を攻撃"
                    : row.order.HasValue ? GroupBattleHud3D.OrderName(row.order.Value) : "おまかせ";
                row.label.text = $"{(chosen ? "＞" : "　")}第{i + 1}隊　{row.alive}/{size}　{task}";
                row.label.EnableInClassList("hud-team-line--selected", chosen);
                row.label.EnableInClassList("hud-team-line--danger", row.breached || row.alive == 0);
            }
            Show(_teamHint, mask != 0);
            if (mask == 0) { return; }
            Show(_squadPanel, true);
            _teamHint.text = holding ? "右スティック / 矢印　上下で隊　左右で号令\n離して選択　短押しで発令"
                : selected < 0 ? "全隊へ発令　各隊の指示を上書き" : "F / 十字上　短押しで発令　長押しで選択";
        }

        private void RefreshBattlefieldHud(ActorRef knight, ActorRef companion, CompanionMpManager barrier)
        {
            if (_squadPanel == null) { return; }

            ExpeditionSquadManager squadManager = GameManager.GetSubManager<ExpeditionSquadManager>();
            ExpeditionSquad squadCatalog = squadManager != null ? squadManager.Squad : null;

            EncounterCombat3D activeEncounter = player.FindOrderEncounter();
            BroadcastAction? activeOrder = null;
            Vector3 defendPoint = Vector3.zero;
            bool hasDefendPoint = false;
            if (activeEncounter != null)
            {
                activeEncounter.TryGetPlayerOrderInfo(out activeOrder, out defendPoint, out hasDefendPoint);
            }
            else if (_summonDeployment != null
                && _summonDeployment.TryReadExplorationOrder(knight, out activeOrder, out defendPoint))
            {
                hasDefendPoint = activeOrder == BroadcastAction.DefendPoint;
            }

            bool hasSister = companion.IsValid;
            bool sisterVanished = barrier != null && barrier.IsVanished;
            float sisterHpRatio = 1f;
            Vector3 sisterPosition = Vector3.zero;
            bool hasSisterPosition = false;
            SoACharaDataDic data = GameManager.Data;
            CharacterSpatialTable spatial = GameManager.Spatial;

            if (hasSister && data != null && data.TryGetValue(companion.Hash, out int sisterIndex))
            {
                CharacterResources sisterResources = data.GetCharacterResourcesByIndex(sisterIndex);
                CharacterVitalLimits sisterLimits = data.GetCharacterVitalLimitsByIndex(sisterIndex);
                sisterHpRatio = sisterLimits.maxHp > 0 ? Mathf.Clamp01((float)sisterResources.currentHp / sisterLimits.maxHp) : 1f;
                if (!sisterVanished && spatial != null && spatial.TryGetSampled(companion, out ActorPose3D sisterPose, out _, out _))
                {
                    sisterPosition = sisterPose.feet;
                    hasSisterPosition = true;
                }
            }

            bool defendBreakthrough = hasDefendPoint && (activeEncounter != null
                ? activeEncounter.HasLiveFactionWithin(CharacterBelong.Enemy, defendPoint, k_DefendBreakthroughRadius)
                : _summonDeployment.IsDefenseBreached(defendPoint, k_DefendBreakthroughRadius));

            int mask = _summonDeployment != null ? _summonDeployment.TeamMask : 0;
            int selected = mask == 0 ? -1 : player.SelectedTeam;
            for (int i = 0; i < _teamRows.Length; i++)
            {
                if ((mask & (1 << i)) == 0) { continue; }
                TeamRow team = _teamRows[i];
                team.alive = 0;
                Vector3 point;
                if (activeEncounter != null)
                {
                    activeEncounter.TryGetPlayerOrderInfo(out team.order, out point, out _, i);
                }
                else { _summonDeployment.TryReadExplorationOrder(knight, out team.order, out point, i); }
                team.attacksCore = activeEncounter != null && purificationCourt != null
                    && activeEncounter.IsTeamAttacking(i, purificationCourt.Battle.ActiveSource);
                team.breached = team.order == BroadcastAction.DefendPoint && (activeEncounter != null
                    ? activeEncounter.HasLiveFactionWithin(CharacterBelong.Enemy, point, k_DefendBreakthroughRadius)
                    : _summonDeployment.IsDefenseBreached(point, k_DefendBreakthroughRadius));
                if (team.order == BroadcastAction.DefendPoint && (!hasDefendPoint || selected == i))
                {
                    hasDefendPoint = true;
                    defendPoint = point;
                }
            }

            _deployedSummons.Clear();
            _unitSamples.Clear();
            if (_summonDeployment != null)
            {
                _summonDeployment.CopyActiveSummons(_deployedSummons);
            }

            float supportRadiusSq = k_SisterSupportRadius * k_SisterSupportRadius;
            for (int i = 0; i < _deployedSummons.Count; i++)
            {
                ExpeditionSummonDeployment3D.DeployedSummon deployed = _deployedSummons[i];
                if (!deployed.Actor.IsValid || data == null || !data.TryGetValue(deployed.Actor.Hash, out int unitIndex)) { continue; }

                CharacterResources resources = data.GetCharacterResourcesByIndex(unitIndex);
                CharacterVitalLimits limits = data.GetCharacterVitalLimitsByIndex(unitIndex);
                CharacterFlags flags = data.GetCharacterFlagsByIndex(unitIndex);
                bool isAlive = !flags.IsVanished && resources.currentHp > 0;

                string displayName = deployed.SpeciesId;
                SummonRole role = SummonRole.Unspecified;
                if (squadCatalog != null && squadCatalog.TryGetSpecies(deployed.SpeciesId, out ExpeditionSquad.Species metadata))
                {
                    displayName = metadata.DisplayName;
                    role = metadata.Role;
                }

                TeamRow team = mask != 0 && !deployed.IsReinforcement ? _teamRows[deployed.Team] : null;
                if (team != null && isAlive) { team.alive++; }
                BroadcastAction? unitOrder = team != null ? team.order : activeOrder;
                bool acceptedOrder = unitOrder.HasValue && (activeEncounter != null
                    ? activeEncounter.HasAcceptedPlayerOrder(deployed.Actor)
                    : _summonDeployment.IsFollowingExplorationOrder(deployed.Actor));
                SquadTaskGroup taskGroup = BattlefieldSituationTracker.ResolveTaskGroup(unitOrder, acceptedOrder, role);

                Vector3 worldPosition = Vector3.zero;
                if (spatial != null && spatial.TryGetSampled(deployed.Actor, out ActorPose3D unitPose, out _, out _))
                {
                    worldPosition = unitPose.feet;
                }

                bool hasSisterSupport = hasSisterPosition && (worldPosition - sisterPosition).sqrMagnitude <= supportRadiusSq;
                bool breakthrough = taskGroup == SquadTaskGroup.Defend && (team?.breached ?? defendBreakthrough);

                _unitSamples.Add(new SquadUnitSample(
                    deployed.Actor,
                    deployed.SpeciesId,
                    displayName,
                    role,
                    deployed.IsReinforcement,
                    resources.currentHp,
                    limits.maxHp,
                    isAlive,
                    taskGroup,
                    worldPosition,
                    hasSisterSupport,
                    breakthrough));
            }

            bool inBattle = activeEncounter != null
                || EncounterSession3D.IsRunningIn(gameObject.scene)
                || EncounterSession3D.TryGetStreamedBoss(_knight, out _, out _);
            double now = Time.timeAsDouble;
            _battlefieldTracker.Evaluate(_unitSamples, now, inBattle, hasSister, sisterHpRatio, sisterVanished);

            RenderBattlefieldUi(hasDefendPoint, defendPoint, player.IsHoldingFieldOrder);
            RenderTeams(mask, selected, player.IsHoldingFieldOrder);
        }

        private void RenderBattlefieldUi(bool hasDefendPoint, Vector3 defendPoint, bool showDetails)
        {
            RenderPurification();
            RenderOrderReceiptNotice();
            RenderAdjutantReport();
            RenderApexSlot();
            RenderSquadPanel(showDetails);

            Camera camera = player != null ? player.GameplayCamera : null;
            _battlefieldPresentation.UpdateEdgeSignals(camera, _battlefieldTracker.EdgeSignals, Time.unscaledTime);

            FrontlineState defendState = _battlefieldTracker.GetGroupState(SquadTaskGroup.Defend);
            _battlefieldPresentation.UpdateDefenseFlag(hasDefendPoint, defendPoint, defendState, gameObject.scene);
            _battlefieldPresentation.PlayAudioRequests(_battlefieldTracker.AudioRequests);
        }

        private void RenderPurification()
        {
            if (_purificationLabel == null || purificationCourt == null || _knight == null) { return; }
            TotalWarPurificationEncounter3D battle = purificationCourt.Battle;
            int seconds = -1;
            string status = null;
            if (battle.IsRunning)
            {
                if (purificationCourt.IsBreached)
                {
                    status = purificationCourt.HasReserves
                        ? "封印崩壊　自陣奪還で増援停止　核破壊で勝利" : "敵の増援は尽きた　核を破壊せよ";
                }
                else if (purificationCourt.IsLosingSeal)
                {
                    seconds = Mathf.CeilToInt(purificationCourt.SecondsToBreach);
                    status = "自陣に敵が侵入　封印崩壊まで";
                }
                else
                {
                    status = battle.IsPurificationZoneContested
                        ? "自陣で交戦中　封印を維持" : "魔法陣が増援を封印中";
                }
            }
            else if (battle.AchievedVictory.HasValue) { status = "核を破壊　敵軍は霧散した"; }
            else if (_knight.transform.position.z - purificationCourt.transform.position.z < 11f)
            {
                status = "南門　魔物溜まりの封印戦（任意）\n自陣の魔法陣が増援を封印　奥の核を壊せ　東の高台は敵の射線内";
            }
            int hp = battle.SourceHp;
            if (_shownPurification == (status, seconds, hp)) { return; }
            _shownPurification = (status, seconds, hp);
            Show(_purificationLabel, status != null);
            _purificationLabel.EnableInClassList("hud-purification--contested", battle.IsRunning
                && (purificationCourt.IsLosingSeal || purificationCourt.IsBreached));
            if (seconds >= 0) { status += $" {seconds}秒"; }
            _purificationLabel.text = battle.IsRunning ? $"核の耐久 {hp}　南門へ戻ると撤退\n{status}" : status;
        }

        private void RenderOrderReceiptNotice()
        {
            if (_orderReceiptLabel == null) { return; }
            bool visible = _battlefieldTracker.HasOrderNotice && !string.IsNullOrEmpty(_battlefieldTracker.OrderNotice.Text);
            Show(_orderReceiptLabel, visible);
            if (visible && _orderReceiptLabel.text != _battlefieldTracker.OrderNotice.Text)
            {
                _orderReceiptLabel.text = _battlefieldTracker.OrderNotice.Text;
            }
        }

        private void RenderAdjutantReport()
        {
            if (_adjutantReportLabel == null) { return; }
            bool visible = _battlefieldTracker.HasActiveReport && !string.IsNullOrEmpty(_battlefieldTracker.ActiveReport.Text);
            Show(_adjutantReportLabel, visible);
            if (!visible)
            {
                _shownReportKey = null;
                return;
            }

            AdjutantReport report = _battlefieldTracker.ActiveReport;
            (double timestamp, string speaker, string text) key = (report.Timestamp, report.Speaker, report.Text);
            if (_shownReportKey == key) { return; }
            _shownReportKey = key;

            _adjutantReportLabel.text = string.IsNullOrEmpty(report.Speaker) ? report.Text : $"{report.Speaker}：{report.Text}";
            _adjutantReportLabel.EnableInClassList("hud-adjutant-report--collapsed", report.Priority == AdjutantReportPriority.FrontlineCollapsed);
            _adjutantReportLabel.EnableInClassList("hud-adjutant-report--sister", report.Priority == AdjutantReportPriority.SisterCritical);
        }

        private void RenderApexSlot()
        {
            if (_apexSlot == null) { return; }
            IReadOnlyList<SquadUnitSample> apexUnits = _battlefieldTracker.PromotedApexUnits;
            bool visible = _battlefieldTracker.HudMode == BattlefieldHudMode.TotalWar && apexUnits.Count > 0;
            Show(_apexSlot, visible);
            if (!visible) { return; }

            SquadUnitSample apex = apexUnits[0];
            if (_apexName != null && _apexName.text != apex.DisplayName)
            {
                _apexName.text = apex.DisplayName;
            }
            SetVitalFill(_apexHpFill, apex.CurrentHp, apex.MaxHp);
        }

        private void RenderSquadPanel(bool showDetails)
        {
            if (_squadPanel == null || _squadList == null) { return; }

            BattlefieldHudMode mode = _battlefieldTracker.HudMode;
            bool hasSquadContent = mode == BattlefieldHudMode.TotalWar
                ? _battlefieldTracker.GroupCards.Count > 0
                : _battlefieldTracker.IndividualUnits.Count > 0;

            Show(_squadPanel, hasSquadContent);
            if (!hasSquadContent)
            {
                _shownSummaryKey = null;
                if (_squadDetails != null) { Show(_squadDetails, false); }
                return;
            }

            if (_squadSummary != null)
            {
                (BattlefieldHudMode mode, int alive, int tracked, int critical) summaryKey = (
                    mode,
                    _battlefieldTracker.TotalAliveCount,
                    _battlefieldTracker.TotalTrackedCount,
                    _battlefieldTracker.CriticalGroupCount);
                if (_shownSummaryKey != summaryKey)
                {
                    _shownSummaryKey = summaryKey;
                    _squadSummary.text = mode == BattlefieldHudMode.TotalWar
                        ? (summaryKey.critical > 0
                            ? $"総力戦　召喚 {summaryKey.alive}/{summaryKey.tracked}　危機 {summaryKey.critical}"
                            : $"総力戦　召喚 {summaryKey.alive}/{summaryKey.tracked}")
                        : $"召喚部隊　{summaryKey.alive}体";
                }
            }

            if (_renderedSquadMode != mode)
            {
                _renderedSquadMode = mode;
                _squadList.Clear();
                if (mode == BattlefieldHudMode.Individual)
                {
                    for (int i = 0; i < _individualViews.Length; i++)
                    {
                        _squadList.Add(_individualViews[i].root);
                    }
                }
                else
                {
                    for (int i = 0; i < _groupCardViews.Length; i++)
                    {
                        _squadList.Add(_groupCardViews[i].root);
                    }
                }
            }

            if (mode == BattlefieldHudMode.Individual)
            {
                IReadOnlyList<SquadUnitSample> units = _battlefieldTracker.IndividualUnits;
                for (int i = 0; i < _individualViews.Length; i++)
                {
                    IndividualRowView view = _individualViews[i];
                    bool active = i < units.Count;
                    Show(view.root, active);
                    if (!active) { continue; }

                    SquadUnitSample unit = units[i];
                    if (view.shownName != unit.DisplayName || view.shownReinforcement != unit.IsReinforcement)
                    {
                        view.shownName = unit.DisplayName;
                        view.shownReinforcement = unit.IsReinforcement;
                        view.nameLabel.text = unit.IsReinforcement ? $"{unit.DisplayName}[増]" : unit.DisplayName;
                    }
                    if (view.shownHp != unit.CurrentHp || view.shownMaxHp != unit.MaxHp)
                    {
                        view.shownHp = unit.CurrentHp;
                        view.shownMaxHp = unit.MaxHp;
                        view.hpLabel.text = $"{unit.CurrentHp}/{unit.MaxHp}";
                        SetVitalFill(view.hpFill, unit.CurrentHp, unit.MaxHp);
                        bool critical = unit.HpRatio <= BattlefieldSituationTracker.k_CriticalHpRatio;
                        view.root.EnableInClassList("hud-squad-row--critical", critical);
                        view.hpFill.EnableInClassList("hud-squad-hp-fill--critical", critical);
                    }
                }
            }
            else
            {
                IReadOnlyList<SquadGroupCard> cards = _battlefieldTracker.GroupCards;
                for (int i = 0; i < _groupCardViews.Length; i++)
                {
                    GroupCardView view = _groupCardViews[i];
                    bool active = i < cards.Count;
                    Show(view.root, active);
                    if (!active) { continue; }

                    SquadGroupCard card = cards[i];
                    if (view.shownGroup != card.Group)
                    {
                        view.shownGroup = card.Group;
                        view.label.text = card.Label;
                    }
                    if (view.shownAlive != card.AliveCount || view.shownTotal != card.TotalCount)
                    {
                        view.shownAlive = card.AliveCount;
                        view.shownTotal = card.TotalCount;
                        view.count.text = $"{card.AliveCount}/{card.TotalCount}";
                    }
                    if (view.shownState != card.State)
                    {
                        view.shownState = card.State;
                        view.state.text = BattlefieldSituationTracker.FormatFrontlineState(card.State);
                        view.root.EnableInClassList("hud-squad-card--strained", card.State == FrontlineState.Strained);
                        view.root.EnableInClassList("hud-squad-card--critical", card.State == FrontlineState.Critical);
                        view.root.EnableInClassList("hud-squad-card--collapsed", card.State == FrontlineState.Collapsed);
                        view.root.EnableInClassList("hud-squad-card--recovered", card.State == FrontlineState.Recovered);
                    }
                }
            }

            RenderSquadDetails(showDetails);
        }

        private void RenderSquadDetails(bool showDetails)
        {
            if (_squadDetails == null) { return; }
            bool visible = showDetails && _unitSamples.Count > 0;
            Show(_squadDetails, visible);
            if (!visible) { return; }

            while (_detailViews.Count < _unitSamples.Count)
            {
                Label line = new Label { pickingMode = PickingMode.Ignore };
                line.AddToClassList("hud-squad-detail-line");
                _detailViews.Add(new DetailLineView { label = line });
                _squadDetails.Add(line);
            }

            for (int i = 0; i < _detailViews.Count; i++)
            {
                DetailLineView view = _detailViews[i];
                bool active = i < _unitSamples.Count;
                Show(view.label, active);
                if (!active) { continue; }

                SquadUnitSample unit = _unitSamples[i];
                if (view.shownGroup == unit.TaskGroup
                    && view.shownName == unit.DisplayName
                    && view.shownRole == unit.Role
                    && view.shownHp == unit.CurrentHp
                    && view.shownMaxHp == unit.MaxHp)
                {
                    continue;
                }

                view.shownGroup = unit.TaskGroup;
                view.shownName = unit.DisplayName;
                view.shownRole = unit.Role;
                view.shownHp = unit.CurrentHp;
                view.shownMaxHp = unit.MaxHp;

                string roleLabel = ExpeditionSquad.FormatRole(unit.Role);
                string groupLabel = BattlefieldSituationTracker.FormatTaskGroup(unit.TaskGroup);
                view.label.text = string.IsNullOrEmpty(roleLabel)
                    ? $"{groupLabel}｜{unit.DisplayName} HP {unit.CurrentHp}/{unit.MaxHp}"
                    : $"{groupLabel}｜{unit.DisplayName}（{roleLabel}）HP {unit.CurrentHp}/{unit.MaxHp}";
            }
        }

        private void BuildSquadViewPools()
        {
            for (int i = 0; i < _individualViews.Length; i++)
            {
                VisualElement row = new VisualElement { name = $"hud-squad-unit-{i}", pickingMode = PickingMode.Ignore };
                row.AddToClassList("hud-squad-row");

                VisualElement head = new VisualElement { pickingMode = PickingMode.Ignore };
                head.AddToClassList("hud-squad-row-head");

                Label nameLabel = new Label { name = $"hud-squad-unit-name-{i}", pickingMode = PickingMode.Ignore };
                nameLabel.AddToClassList("hud-squad-row-name");
                Label hpLabel = new Label { name = $"hud-squad-unit-hp-{i}", pickingMode = PickingMode.Ignore };
                hpLabel.AddToClassList("hud-squad-row-hp");
                head.Add(nameLabel);
                head.Add(hpLabel);

                VisualElement bar = new VisualElement { pickingMode = PickingMode.Ignore };
                bar.AddToClassList("bar-container");
                bar.AddToClassList("hud-squad-hp-bar");
                VisualElement fill = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
                fill.AddToClassList("bar-fill");
                fill.AddToClassList("hud-squad-hp-fill");
                bar.Add(fill);

                row.Add(head);
                row.Add(bar);
                Show(row, false);
                _individualViews[i] = new IndividualRowView
                {
                    root = row,
                    nameLabel = nameLabel,
                    hpLabel = hpLabel,
                    hpFill = fill
                };
            }

            for (int i = 0; i < _groupCardViews.Length; i++)
            {
                VisualElement card = new VisualElement { name = $"hud-squad-card-{i}", pickingMode = PickingMode.Ignore };
                card.AddToClassList("hud-squad-card");

                Label label = new Label { name = $"hud-squad-card-label-{i}", pickingMode = PickingMode.Ignore };
                label.AddToClassList("hud-squad-card-label");
                Label count = new Label { name = $"hud-squad-card-count-{i}", pickingMode = PickingMode.Ignore };
                count.AddToClassList("hud-squad-card-count");
                Label state = new Label { name = $"hud-squad-card-state-{i}", pickingMode = PickingMode.Ignore };
                state.AddToClassList("hud-squad-card-state");

                card.Add(label);
                card.Add(count);
                card.Add(state);
                Show(card, false);
                _groupCardViews[i] = new GroupCardView
                {
                    root = card,
                    label = label,
                    count = count,
                    state = state
                };
            }

            _detailViews.Clear();
            if (_squadDetails != null)
            {
                _squadDetails.Clear();
            }
        }

#if UNITY_INCLUDE_TESTS
        internal void EvaluateBattlefieldForTest(
            IReadOnlyList<SquadUnitSample> units,
            double now,
            bool inBattle,
            bool hasDefendPoint = false,
            Vector3 defendPoint = default,
            bool showDetails = false,
            bool hasSister = true,
            float sisterHpRatio = 1f,
            bool sisterVanished = false)
        {
            _unitSamples.Clear();
            if (units != null)
            {
                for (int i = 0; i < units.Count; i++) { _unitSamples.Add(units[i]); }
            }
            _battlefieldTracker.Evaluate(_unitSamples, now, inBattle, hasSister, sisterHpRatio, sisterVanished);
            RenderBattlefieldUi(hasDefendPoint, defendPoint, showDetails);
        }
#endif
    }
}
