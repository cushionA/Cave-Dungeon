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
        }

        private sealed class GroupCardView
        {
            public VisualElement root;
            public Label label;
            public Label count;
            public Label state;
        }

        private readonly BattlefieldSituationTracker _battlefieldTracker = new BattlefieldSituationTracker();
        private readonly BattlefieldPresentation3D _battlefieldPresentation = new BattlefieldPresentation3D();
        private readonly List<ExpeditionSummonDeployment3D.DeployedSummon> _deployedSummons = new List<ExpeditionSummonDeployment3D.DeployedSummon>(16);
        private readonly List<SquadUnitSample> _unitSamples = new List<SquadUnitSample>(16);
        private readonly Dictionary<string, ExpeditionSquad.Species> _speciesLookup = new Dictionary<string, ExpeditionSquad.Species>(StringComparer.Ordinal);
        private readonly IndividualRowView[] _individualViews = new IndividualRowView[BattlefieldSituationTracker.k_MaxIndividualUnits];
        private readonly GroupCardView[] _groupCardViews = new GroupCardView[BattlefieldSituationTracker.k_MaxTaskGroupCards];
        private readonly List<Label> _detailLabels = new List<Label>(16);

        private ExpeditionSummonDeployment3D _summonDeployment;
        private ExpeditionSquad _cachedSquadCatalog;
        private IDisposable _orderReceiptSubscription;

        private VisualElement _apexSlot;
        private Label _apexName;
        private VisualElement _apexHpFill;
        private VisualElement _squadPanel;
        private Label _squadSummary;
        private VisualElement _squadList;
        private VisualElement _squadDetails;
        private Label _orderReceiptLabel;
        private Label _adjutantReportLabel;
        private VisualElement _crisisEdgesLayer;
        private BattlefieldHudMode _renderedSquadMode = (BattlefieldHudMode)255;

        internal BattlefieldSituationTracker BattlefieldTracker => _battlefieldTracker;

        private void BindBattlefieldHud(VisualElement root)
        {
            _apexSlot = root.Q("hud-apex-slot");
            _apexName = root.Q<Label>("hud-apex-name");
            _apexHpFill = root.Q("hud-apex-hp");
            _squadPanel = root.Q("hud-squad-panel");
            _squadSummary = root.Q<Label>("hud-squad-summary");
            _squadList = root.Q("hud-squad-list");
            _squadDetails = root.Q("hud-squad-details");
            _orderReceiptLabel = root.Q<Label>("hud-order-receipt");
            _adjutantReportLabel = root.Q<Label>("hud-adjutant-report");
            _crisisEdgesLayer = root.Q("hud-crisis-edges");

            _battlefieldPresentation.BindEdgeLayer(_crisisEdgesLayer);
            BuildSquadViewPools();
            _renderedSquadMode = (BattlefieldHudMode)255;
            if (_squadPanel != null) { Show(_squadPanel, false); }
            if (_apexSlot != null) { Show(_apexSlot, false); }
            if (_orderReceiptLabel != null) { Show(_orderReceiptLabel, false); }
            if (_adjutantReportLabel != null) { Show(_adjutantReportLabel, false); }
            if (_squadDetails != null) { Show(_squadDetails, false); }
        }

        private void BindOrderReceiptEvents(GameEvents events)
        {
            _orderReceiptSubscription?.Dispose();
            _orderReceiptSubscription = events?.OnFieldOrderReceipt.Subscribe(OnFieldOrderReceiptReceived);
            if (events == null)
            {
                _battlefieldTracker.ResetBattle();
            }
        }

        private void CleanupBattlefieldPresentation()
        {
            _orderReceiptSubscription?.Dispose();
            _orderReceiptSubscription = null;
            _battlefieldPresentation.UpdateDefenseFlag(false, Vector3.zero, FrontlineState.Stable, default);
            _battlefieldPresentation.UpdateEdgeSignals(null, null, 0f);
            if (_orderReceiptLabel != null) { Show(_orderReceiptLabel, false); }
            if (_adjutantReportLabel != null) { Show(_adjutantReportLabel, false); }
        }

        private void OnDestroy()
        {
            _battlefieldPresentation.Dispose();
        }

        private void OnFieldOrderReceiptReceived(FieldOrderReceipt receipt)
        {
            _battlefieldTracker.RecordFieldOrderReceipt(receipt, Time.timeAsDouble);
        }

        private void RefreshBattlefieldHud(ActorRef knight, ActorRef companion, CompanionMpManager barrier)
        {
            if (_squadPanel == null) { return; }

            ResolveSummonDeployment();
            RefreshSpeciesLookup();

            EncounterCombat3D activeEncounter = EncounterCombat3D.FindActiveForKnight(_knight);
            BroadcastAction? activeOrder = null;
            Vector3 defendPoint = Vector3.zero;
            bool hasDefendPoint = false;
            if (activeEncounter != null)
            {
                activeEncounter.TryGetPlayerOrderInfo(out activeOrder, out defendPoint, out hasDefendPoint);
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

            bool defendBreakthrough = hasDefendPoint && activeEncounter != null
                && activeEncounter.HasEnemyNearPoint(defendPoint, k_DefendBreakthroughRadius);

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
                if (_speciesLookup.TryGetValue(deployed.SpeciesId, out ExpeditionSquad.Species metadata))
                {
                    displayName = metadata.DisplayName;
                    role = metadata.Role;
                }

                bool acceptedOrder = activeEncounter != null && activeEncounter.HasAcceptedPlayerOrder(deployed.Actor);
                SquadTaskGroup taskGroup = BattlefieldSituationTracker.ResolveTaskGroup(activeOrder, acceptedOrder, role);

                Vector3 worldPosition = Vector3.zero;
                if (spatial != null && spatial.TryGetSampled(deployed.Actor, out ActorPose3D unitPose, out _, out _))
                {
                    worldPosition = unitPose.feet;
                }

                bool hasSisterSupport = hasSisterPosition && (worldPosition - sisterPosition).sqrMagnitude <= supportRadiusSq;
                bool breakthrough = taskGroup == SquadTaskGroup.Defend && defendBreakthrough;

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

            bool inBattle = activeEncounter != null || EncounterSession3D.IsRunningIn(gameObject.scene);
            double now = Time.timeAsDouble;
            _battlefieldTracker.Evaluate(_unitSamples, now, inBattle, hasSister, sisterHpRatio, sisterVanished);

            RenderBattlefieldUi(hasDefendPoint, defendPoint, player.IsHoldingFieldOrder);
        }

        private void RenderBattlefieldUi(bool hasDefendPoint, Vector3 defendPoint, bool showDetails)
        {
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
            if (!visible) { return; }

            AdjutantReport report = _battlefieldTracker.ActiveReport;
            string line = string.IsNullOrEmpty(report.Speaker) ? report.Text : $"{report.Speaker}：{report.Text}";
            if (_adjutantReportLabel.text != line)
            {
                _adjutantReportLabel.text = line;
            }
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
                if (_squadDetails != null) { Show(_squadDetails, false); }
                return;
            }

            if (_squadSummary != null)
            {
                string summary = mode == BattlefieldHudMode.TotalWar
                    ? (_battlefieldTracker.CriticalGroupCount > 0
                        ? $"総力戦　召喚 {_battlefieldTracker.TotalAliveCount}/{_battlefieldTracker.TotalTrackedCount}　危機 {_battlefieldTracker.CriticalGroupCount}"
                        : $"総力戦　召喚 {_battlefieldTracker.TotalAliveCount}/{_battlefieldTracker.TotalTrackedCount}")
                    : $"召喚部隊　{_battlefieldTracker.TotalAliveCount}体";
                if (_squadSummary.text != summary)
                {
                    _squadSummary.text = summary;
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
                    string name = unit.IsReinforcement ? $"{unit.DisplayName}[増]" : unit.DisplayName;
                    if (view.nameLabel.text != name) { view.nameLabel.text = name; }
                    string hpText = $"{unit.CurrentHp}/{unit.MaxHp}";
                    if (view.hpLabel.text != hpText) { view.hpLabel.text = hpText; }
                    SetVitalFill(view.hpFill, unit.CurrentHp, unit.MaxHp);
                    bool critical = unit.HpRatio <= BattlefieldSituationTracker.k_CriticalHpRatio;
                    view.root.EnableInClassList("hud-squad-row--critical", critical);
                    view.hpFill.EnableInClassList("hud-squad-hp-fill--critical", critical);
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
                    if (view.label.text != card.Label) { view.label.text = card.Label; }
                    string countText = $"{card.AliveCount}/{card.TotalCount}";
                    if (view.count.text != countText) { view.count.text = countText; }
                    string stateText = BattlefieldSituationTracker.FormatFrontlineState(card.State);
                    if (view.state.text != stateText) { view.state.text = stateText; }

                    view.root.EnableInClassList("hud-squad-card--strained", card.State == FrontlineState.Strained);
                    view.root.EnableInClassList("hud-squad-card--critical", card.State == FrontlineState.Critical);
                    view.root.EnableInClassList("hud-squad-card--collapsed", card.State == FrontlineState.Collapsed);
                    view.root.EnableInClassList("hud-squad-card--recovered", card.State == FrontlineState.Recovered);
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

            while (_detailLabels.Count < _unitSamples.Count)
            {
                Label line = new Label { pickingMode = PickingMode.Ignore };
                line.AddToClassList("hud-squad-detail-line");
                _detailLabels.Add(line);
                _squadDetails.Add(line);
            }

            for (int i = 0; i < _detailLabels.Count; i++)
            {
                Label line = _detailLabels[i];
                bool active = i < _unitSamples.Count;
                Show(line, active);
                if (!active) { continue; }

                SquadUnitSample unit = _unitSamples[i];
                string roleLabel = ExpeditionSquad.FormatRole(unit.Role);
                string groupLabel = BattlefieldSituationTracker.FormatTaskGroup(unit.TaskGroup);
                string text = string.IsNullOrEmpty(roleLabel)
                    ? $"{groupLabel}｜{unit.DisplayName} HP {unit.CurrentHp}/{unit.MaxHp}"
                    : $"{groupLabel}｜{unit.DisplayName}（{roleLabel}）HP {unit.CurrentHp}/{unit.MaxHp}";
                if (line.text != text) { line.text = text; }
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

            _detailLabels.Clear();
            _squadDetails?.Clear();
        }

        private void ResolveSummonDeployment()
        {
            if (_summonDeployment != null) { return; }
            if (sister != null)
            {
                _summonDeployment = sister.GetComponent<ExpeditionSummonDeployment3D>();
            }
        }

        private void RefreshSpeciesLookup()
        {
            ExpeditionSquadManager manager = GameManager.GetSubManager<ExpeditionSquadManager>();
            ExpeditionSquad squad = manager != null ? manager.Squad : null;
            if (ReferenceEquals(squad, _cachedSquadCatalog)) { return; }
            _cachedSquadCatalog = squad;
            _speciesLookup.Clear();
            if (squad == null) { return; }
            foreach (ExpeditionSquad.Species entry in squad.GetUnlockedSpecies())
            {
                _speciesLookup[entry.SpeciesId] = entry;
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
