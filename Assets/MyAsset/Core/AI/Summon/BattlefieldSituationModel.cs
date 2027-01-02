using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>召喚部隊の戦線状態（5段階）。</summary>
    public enum FrontlineState : byte
    {
        Stable = 0,
        Strained = 1,
        Critical = 2,
        Collapsed = 3,
        Recovered = 4
    }

    /// <summary>総力戦HUDの任務・戦線カード区分（最大4枚）。</summary>
    public enum SquadTaskGroup : byte
    {
        Defend = 0,
        Attack = 1,
        Follow = 2,
        SupportAndUtility = 3
    }

    /// <summary>部隊規模に応じたHUD表示モード。</summary>
    public enum BattlefieldHudMode : byte
    {
        Individual = 0,
        TotalWar = 1
    }

    /// <summary>副官報告の優先度（大きいほど優先）。</summary>
    public enum AdjutantReportPriority : byte
    {
        ObjectiveProgress = 0,
        FrontlineCritical = 1,
        FrontlineCollapsed = 2,
        SisterCritical = 3
    }

    /// <summary>戦況通知で再生するSE種別。</summary>
    public enum BattlefieldAudioCue : byte
    {
        None = 0,
        OrderAccepted = 1,
        FrontlineStrained = 2,
        FrontlineCritical = 3,
        FrontlineCollapsed = 4,
        FrontlineRecovered = 5
    }

    /// <summary>1体の召喚魔物の現在スナップショット。</summary>
    public readonly struct SquadUnitSample
    {
        public ActorRef Actor { get; }
        public string SpeciesId { get; }
        public string DisplayName { get; }
        public SummonRole Role { get; }
        public bool IsReinforcement { get; }
        public int CurrentHp { get; }
        public int MaxHp { get; }
        public bool IsAlive { get; }
        public SquadTaskGroup TaskGroup { get; }
        public Vector3 WorldPosition { get; }
        public bool HasSisterSupport { get; }
        public bool HasEnemyBreakthrough { get; }

        public float HpRatio => MaxHp > 0 ? Mathf.Clamp01((float)CurrentHp / MaxHp) : (IsAlive ? 1f : 0f);

        public SquadUnitSample(
            ActorRef actor,
            string speciesId,
            string displayName,
            SummonRole role,
            bool isReinforcement,
            int currentHp,
            int maxHp,
            bool isAlive,
            SquadTaskGroup taskGroup,
            Vector3 worldPosition,
            bool hasSisterSupport = false,
            bool hasEnemyBreakthrough = false)
        {
            Actor = actor;
            SpeciesId = speciesId ?? string.Empty;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? SpeciesId : displayName;
            Role = role;
            IsReinforcement = isReinforcement;
            CurrentHp = currentHp < 0 ? 0 : currentHp;
            MaxHp = maxHp < 0 ? 0 : maxHp;
            IsAlive = isAlive && CurrentHp > 0;
            TaskGroup = taskGroup;
            WorldPosition = worldPosition;
            HasSisterSupport = hasSisterSupport;
            HasEnemyBreakthrough = hasEnemyBreakthrough;
        }
    }

    /// <summary>総力戦HUDに表示する任務・戦線カード。</summary>
    public readonly struct SquadGroupCard
    {
        public SquadTaskGroup Group { get; }
        public string Label { get; }
        public int AliveCount { get; }
        public int TotalCount { get; }
        public float MinHpRatio { get; }
        public float AverageHpRatio { get; }
        public FrontlineState State { get; }
        public bool HasFocusPosition { get; }
        public Vector3 FocusPosition { get; }

        public SquadGroupCard(
            SquadTaskGroup group,
            string label,
            int aliveCount,
            int totalCount,
            float minHpRatio,
            float averageHpRatio,
            FrontlineState state,
            bool hasFocusPosition,
            Vector3 focusPosition)
        {
            Group = group;
            Label = label;
            AliveCount = aliveCount;
            TotalCount = totalCount;
            MinHpRatio = minHpRatio;
            AverageHpRatio = averageHpRatio;
            State = state;
            HasFocusPosition = hasFocusPosition;
            FocusPosition = focusPosition;
        }
    }

    /// <summary>危機・崩壊時のみ画面端へ出す琥珀色シグナル（同時最大2件）。</summary>
    public readonly struct EdgeCrisisSignal
    {
        public SquadTaskGroup Group { get; }
        public FrontlineState State { get; }
        public Vector3 WorldPosition { get; }
        public bool IsCollapseFlash { get; }

        public EdgeCrisisSignal(SquadTaskGroup group, FrontlineState state, Vector3 worldPosition, bool isCollapseFlash)
        {
            Group = group;
            State = state;
            WorldPosition = worldPosition;
            IsCollapseFlash = isCollapseFlash;
        }
    }

    /// <summary>副官（既定はシスター、撤退時はシステム通知）による短文報告。</summary>
    public readonly struct AdjutantReport
    {
        public AdjutantReportPriority Priority { get; }
        public SquadTaskGroup Group { get; }
        public FrontlineState State { get; }
        public string Speaker { get; }
        public string Text { get; }
        public double Timestamp { get; }

        public AdjutantReport(
            AdjutantReportPriority priority,
            SquadTaskGroup group,
            FrontlineState state,
            string speaker,
            string text,
            double timestamp)
        {
            Priority = priority;
            Group = group;
            State = state;
            Speaker = speaker ?? string.Empty;
            Text = text ?? string.Empty;
            Timestamp = timestamp;
        }
    }

    /// <summary>騎士発令の号令に対する受理・完了・失敗の集計表示。</summary>
    public readonly struct OrderReceiptNotice
    {
        public long OrderId { get; }
        public BroadcastAction Action { get; }
        public FieldOrderReceiptStatus Status { get; }
        public int Count { get; }
        public string Text { get; }
        public double Timestamp { get; }

        public OrderReceiptNotice(
            long orderId,
            BroadcastAction action,
            FieldOrderReceiptStatus status,
            int count,
            string text,
            double timestamp)
        {
            OrderId = orderId;
            Action = action;
            Status = status;
            Count = count;
            Text = text ?? string.Empty;
            Timestamp = timestamp;
        }
    }

    /// <summary>今回フレームで再生すべきSE要求。</summary>
    public readonly struct BattlefieldAudioRequest
    {
        public BattlefieldAudioCue Cue { get; }
        public bool IsSpatial { get; }
        public Vector3 WorldPosition { get; }

        public BattlefieldAudioRequest(BattlefieldAudioCue cue, bool isSpatial, Vector3 worldPosition)
        {
            Cue = cue;
            IsSpatial = isSpatial;
            WorldPosition = worldPosition;
        }
    }

    /// <summary>
    /// 召喚部隊の戦線状態（5段階）、通常／総力戦HUDの自動切替と固定、
    /// 危機エッジシグナル（最大2件）、号令受理集計、副官報告の優先度・クールタイムを制御する。
    /// </summary>
    public sealed class BattlefieldSituationTracker
    {
        public const int k_TotalWarUnitThreshold = 5;
        public const int k_MaxIndividualUnits = 4;
        public const int k_MaxTaskGroupCards = 4;
        public const int k_MaxEdgeCrisisSignals = 2;
        public const double k_LossWindowSeconds = 4.0;
        public const double k_RecoveredHoldSeconds = 2.0;
        public const double k_CollapseFlashSeconds = 1.2;
        public const double k_DefaultReportCooldownSeconds = 10.0;
        public const double k_ReportDisplaySeconds = 3.5;
        public const double k_OrderReceiptDisplaySeconds = 2.5;
        public const float k_CriticalHpRatio = 0.30f;
        public const float k_StrainedAverageHpRatio = 0.65f;
        public const float k_StrainedMinHpRatio = 0.55f;
        public const float k_RecoveredAverageHpRatio = 0.70f;
        public const float k_RecoveredMinHpRatio = 0.40f;
        public const float k_SisterCriticalHpRatio = 0.30f;

        private const int k_HistoryCapacity = 9;
        private const double k_HistorySampleInterval = 0.5;
        private const double k_AudioCueCooldownSeconds = 2.5;
        private const string k_DefaultAdjutantSpeaker = "シスター";

        private struct HpSample
        {
            public double time;
            public float ratio;
        }

        private sealed class GroupRuntimeState
        {
            public readonly HpSample[] history = new HpSample[k_HistoryCapacity];
            public int historyCount;
            public int historyHead;
            public double lastSampleTime = double.NegativeInfinity;
            public int peakTotalCount;
            public int casualtyCount;
            public FrontlineState state;
            public double recoveredUntil = double.NegativeInfinity;
            public double collapsedAt = double.NegativeInfinity;
            public Vector3 lastKnownPosition;
            public bool hasLastKnownPosition;
            public bool hadLiveUnits;

            public void Reset()
            {
                historyCount = 0;
                historyHead = 0;
                lastSampleTime = double.NegativeInfinity;
                peakTotalCount = 0;
                casualtyCount = 0;
                state = FrontlineState.Stable;
                recoveredUntil = double.NegativeInfinity;
                collapsedAt = double.NegativeInfinity;
                lastKnownPosition = Vector3.zero;
                hasLastKnownPosition = false;
                hadLiveUnits = false;
            }

            public void RecordSample(double now, float averageRatio)
            {
                if (historyCount > 0 && now - lastSampleTime < k_HistorySampleInterval)
                {
                    int latestIndex = (historyHead + historyCount - 1) % k_HistoryCapacity;
                    if (averageRatio > history[latestIndex].ratio)
                    {
                        history[latestIndex].ratio = averageRatio;
                    }
                    return;
                }

                lastSampleTime = now;
                if (historyCount < k_HistoryCapacity)
                {
                    int index = (historyHead + historyCount) % k_HistoryCapacity;
                    history[index] = new HpSample { time = now, ratio = averageRatio };
                    historyCount++;
                }
                else
                {
                    history[historyHead] = new HpSample { time = now, ratio = averageRatio };
                    historyHead = (historyHead + 1) % k_HistoryCapacity;
                }
            }

            public float ComputeRecentLossFraction(double now, float currentAverageRatio)
            {
                if (historyCount == 0) { return 0f; }
                float highestRecent = currentAverageRatio;
                double cutoff = now - k_LossWindowSeconds;
                for (int i = 0; i < historyCount; i++)
                {
                    HpSample sample = history[(historyHead + i) % k_HistoryCapacity];
                    if (sample.time >= cutoff && sample.ratio > highestRecent)
                    {
                        highestRecent = sample.ratio;
                    }
                }
                return Mathf.Max(0f, highestRecent - currentAverageRatio);
            }
        }

        private readonly GroupRuntimeState[] _groups = new GroupRuntimeState[k_MaxTaskGroupCards];
        private readonly List<SquadGroupCard> _groupCards = new List<SquadGroupCard>(k_MaxTaskGroupCards);
        private readonly List<SquadUnitSample> _individualUnits = new List<SquadUnitSample>(k_MaxIndividualUnits);
        private readonly List<SquadUnitSample> _promotedApexUnits = new List<SquadUnitSample>(2);
        private readonly List<EdgeCrisisSignal> _edgeSignals = new List<EdgeCrisisSignal>(k_MaxEdgeCrisisSignals);
        private readonly List<BattlefieldAudioRequest> _audioRequests = new List<BattlefieldAudioRequest>(4);
        private readonly List<BattlefieldAudioRequest> _deferredAudioRequests = new List<BattlefieldAudioRequest>(4);
        private readonly Dictionary<ActorRef, SquadTaskGroup> _previousLiveGroup = new Dictionary<ActorRef, SquadTaskGroup>(16);
        private readonly Dictionary<ActorRef, SquadTaskGroup> _currentLiveGroup = new Dictionary<ActorRef, SquadTaskGroup>(16);
        private readonly double[] _reportCooldownUntil = new double[4 * k_MaxTaskGroupCards * 5];
        private readonly double[] _audioCueCooldownUntil = new double[6];

        private readonly HashSet<ActorRef> _acceptedRecipients = new HashSet<ActorRef>();
        private readonly HashSet<ActorRef> _completedRecipients = new HashSet<ActorRef>();
        private readonly HashSet<ActorRef> _failedRecipients = new HashSet<ActorRef>();
        private long _trackedOrderId = -1;
        private bool _orderAcceptedCuePlayed;

        private readonly double _reportCooldownSeconds;
        private bool _hasActiveReport;
        private AdjutantReport _activeReport;
        private bool _hasOrderNotice;
        private OrderReceiptNotice _orderNotice;
        private int _totalAliveCount;
        private int _totalTrackedCount;
        private int _criticalGroupCount;
        private bool _sisterWasCritical;
        private bool _sisterWasVanished;

        public BattlefieldHudMode HudMode { get; private set; } = BattlefieldHudMode.Individual;
        public int TotalAliveCount => _totalAliveCount;
        public int TotalTrackedCount => _totalTrackedCount;
        public int CriticalGroupCount => _criticalGroupCount;
        public IReadOnlyList<SquadGroupCard> GroupCards => _groupCards;
        public IReadOnlyList<SquadUnitSample> IndividualUnits => _individualUnits;
        public IReadOnlyList<SquadUnitSample> PromotedApexUnits => _promotedApexUnits;
        public IReadOnlyList<EdgeCrisisSignal> EdgeSignals => _edgeSignals;
        public IReadOnlyList<BattlefieldAudioRequest> AudioRequests => _audioRequests;
        public bool HasActiveReport => _hasActiveReport;
        public AdjutantReport ActiveReport => _activeReport;
        public bool HasOrderNotice => _hasOrderNotice;
        public OrderReceiptNotice OrderNotice => _orderNotice;

        public BattlefieldSituationTracker(double reportCooldownSeconds = k_DefaultReportCooldownSeconds)
        {
            _reportCooldownSeconds = reportCooldownSeconds >= 0.0 ? reportCooldownSeconds : k_DefaultReportCooldownSeconds;
            for (int i = 0; i < k_MaxTaskGroupCards; i++)
            {
                _groups[i] = new GroupRuntimeState();
            }
            ResetCooldowns();
        }

        /// <summary>任務グループ名を返す。</summary>
        public static string FormatTaskGroup(SquadTaskGroup group)
        {
            switch (group)
            {
                case SquadTaskGroup.Defend:
                    return "防衛組";
                case SquadTaskGroup.Attack:
                    return "攻撃組";
                case SquadTaskGroup.SupportAndUtility:
                    return "支援・探索組";
                default:
                    return "追従組";
            }
        }

        /// <summary>戦線状態ラベルを返す。</summary>
        public static string FormatFrontlineState(FrontlineState state)
        {
            switch (state)
            {
                case FrontlineState.Strained:
                    return "劣勢";
                case FrontlineState.Critical:
                    return "危機";
                case FrontlineState.Collapsed:
                    return "崩壊";
                case FrontlineState.Recovered:
                    return "回復";
                default:
                    return "安定";
            }
        }

        /// <summary>号令表示名を返す。</summary>
        public static string FormatOrderName(BroadcastAction action)
        {
            switch (action)
            {
                case BroadcastAction.DesignateTarget:
                    return "ターゲット指示";
                case BroadcastAction.Rally:
                    return "集合";
                case BroadcastAction.FocusFire:
                    return "集中攻撃";
                case BroadcastAction.DefendPoint:
                    return "ここを守れ";
                case BroadcastAction.ReleaseOrder:
                    return "おまかせ";
                default:
                    return "号令";
            }
        }

        /// <summary>現在の号令と魔物ロールから任務グループを決める。</summary>
        public static SquadTaskGroup ResolveTaskGroup(BroadcastAction? activeOrder, bool hasAcceptedOrder, SummonRole role)
        {
            if (hasAcceptedOrder && activeOrder.HasValue)
            {
                switch (activeOrder.Value)
                {
                    case BroadcastAction.DefendPoint:
                        return SquadTaskGroup.Defend;
                    case BroadcastAction.FocusFire:
                    case BroadcastAction.DesignateTarget:
                        return SquadTaskGroup.Attack;
                }
            }

            if (role == SummonRole.Support || role == SummonRole.Exploration)
            {
                return SquadTaskGroup.SupportAndUtility;
            }
            return SquadTaskGroup.Follow;
        }

        /// <summary>戦闘・遭遇の終了やロード時に戦況とレイアウト固定をリセットする。</summary>
        public void ResetBattle()
        {
            HudMode = BattlefieldHudMode.Individual;
            for (int i = 0; i < k_MaxTaskGroupCards; i++)
            {
                _groups[i].Reset();
            }
            _groupCards.Clear();
            _individualUnits.Clear();
            _promotedApexUnits.Clear();
            _edgeSignals.Clear();
            _audioRequests.Clear();
            _deferredAudioRequests.Clear();
            _previousLiveGroup.Clear();
            _currentLiveGroup.Clear();
            _totalAliveCount = 0;
            _totalTrackedCount = 0;
            _criticalGroupCount = 0;
            _sisterWasCritical = false;
            _sisterWasVanished = false;
            _hasActiveReport = false;
            _activeReport = default;
            _hasOrderNotice = false;
            _orderNotice = default;
            _trackedOrderId = -1;
            _orderAcceptedCuePlayed = false;
            _acceptedRecipients.Clear();
            _completedRecipients.Clear();
            _failedRecipients.Clear();
            ResetCooldowns();
        }

        /// <summary>号令応答を記録する。騎士発令分のみ集計し、敵指揮官の号令・旧号令IDは無視する。</summary>
        public void RecordFieldOrderReceipt(in FieldOrderReceipt receipt, double now)
        {
            if (receipt.Issuer != FieldOrderIssuer.Player) { return; }
            if (receipt.Status != FieldOrderReceiptStatus.Accepted
                && receipt.Status != FieldOrderReceiptStatus.Completed
                && receipt.Status != FieldOrderReceiptStatus.Failed)
            {
                return;
            }
            if (receipt.OrderId < _trackedOrderId) { return; }

            if (receipt.OrderId > _trackedOrderId)
            {
                _trackedOrderId = receipt.OrderId;
                _orderAcceptedCuePlayed = false;
                _acceptedRecipients.Clear();
                _completedRecipients.Clear();
                _failedRecipients.Clear();
            }

            string orderName = FormatOrderName(receipt.Action);
            switch (receipt.Status)
            {
                case FieldOrderReceiptStatus.Accepted:
                    if (_acceptedRecipients.Add(receipt.Recipient))
                    {
                        int acceptedCount = _acceptedRecipients.Count;
                        string acceptedText = $"{orderName}を受理 {acceptedCount}体";
                        _orderNotice = new OrderReceiptNotice(receipt.OrderId, receipt.Action, receipt.Status, acceptedCount, acceptedText, now);
                        _hasOrderNotice = true;
                        if (!_orderAcceptedCuePlayed)
                        {
                            _orderAcceptedCuePlayed = true;
                            QueueAudioCue(_deferredAudioRequests, BattlefieldAudioCue.OrderAccepted, false, Vector3.zero, now);
                        }
                    }
                    break;
                case FieldOrderReceiptStatus.Completed:
                    if (_completedRecipients.Add(receipt.Recipient))
                    {
                        int completedCount = _completedRecipients.Count;
                        string completedText = $"{orderName}を完了";
                        _orderNotice = new OrderReceiptNotice(receipt.OrderId, receipt.Action, receipt.Status, completedCount, completedText, now);
                        _hasOrderNotice = true;
                    }
                    break;
                case FieldOrderReceiptStatus.Failed:
                    if (_failedRecipients.Add(receipt.Recipient))
                    {
                        int failedCount = _failedRecipients.Count;
                        string failedText = $"{orderName}が失敗";
                        _orderNotice = new OrderReceiptNotice(receipt.OrderId, receipt.Action, receipt.Status, failedCount, failedText, now);
                        _hasOrderNotice = true;
                    }
                    break;
            }
        }

        /// <summary>ギミックや目標進捗などの低優先度報告を登録する。</summary>
        public bool ReportObjectiveProgress(string message, double now, bool sisterAvailable = true, string speakerOverride = null)
        {
            if (string.IsNullOrWhiteSpace(message)) { return false; }
            string speaker = ResolveSpeaker(sisterAvailable, speakerOverride);
            return TryEmitReport(AdjutantReportPriority.ObjectiveProgress, SquadTaskGroup.SupportAndUtility,
                FrontlineState.Stable, speaker, message.Trim(), now);
        }

        /// <summary>現在フレームの召喚個体群とシスター状態から、戦線・HUD・エッジ・副官報告・SEを更新する。</summary>
        public void Evaluate(
            IReadOnlyList<SquadUnitSample> units,
            double now,
            bool inBattle,
            bool hasSister = false,
            float sisterHpRatio = 1f,
            bool sisterVanished = false,
            string adjutantSpeakerOverride = null)
        {
            _audioRequests.Clear();
            for (int i = 0; i < _deferredAudioRequests.Count; i++)
            {
                _audioRequests.Add(_deferredAudioRequests[i]);
            }
            _deferredAudioRequests.Clear();
            _groupCards.Clear();
            _individualUnits.Clear();
            _promotedApexUnits.Clear();
            _edgeSignals.Clear();

            if (_hasOrderNotice && now - _orderNotice.Timestamp >= k_OrderReceiptDisplaySeconds)
            {
                _hasOrderNotice = false;
            }
            if (_hasActiveReport && now - _activeReport.Timestamp >= k_ReportDisplaySeconds)
            {
                _hasActiveReport = false;
            }

            int unitCount = units != null ? units.Count : 0;
            int liveCount = 0;
            _currentLiveGroup.Clear();
            for (int i = 0; i < unitCount; i++)
            {
                if (units[i].IsAlive)
                {
                    liveCount++;
                    if (units[i].Actor.IsValid)
                    {
                        _currentLiveGroup[units[i].Actor] = units[i].TaskGroup;
                    }
                }
            }

            // 総力戦（5体以上）に入ったら戦闘終了までレイアウトを固定し、戦闘終了後は通常探索へ戻す。
            if (liveCount >= k_TotalWarUnitThreshold || unitCount >= k_TotalWarUnitThreshold)
            {
                HudMode = BattlefieldHudMode.TotalWar;
            }
            else if (!inBattle)
            {
                if (HudMode == BattlefieldHudMode.TotalWar)
                {
                    HudMode = BattlefieldHudMode.Individual;
                    for (int g = 0; g < k_MaxTaskGroupCards; g++)
                    {
                        _groups[g].Reset();
                    }
                    _previousLiveGroup.Clear();
                }
                else if (liveCount == 0)
                {
                    for (int g = 0; g < k_MaxTaskGroupCards; g++)
                    {
                        _groups[g].Reset();
                    }
                    _previousLiveGroup.Clear();
                }
            }

            // 前フレームの生存個体が別任務へ移った場合は再割当、消えた場合は損耗として扱う。
            foreach (KeyValuePair<ActorRef, SquadTaskGroup> previous in _previousLiveGroup)
            {
                int prevGroupIndex = (int)previous.Value;
                if (prevGroupIndex < 0 || prevGroupIndex >= k_MaxTaskGroupCards) { continue; }
                GroupRuntimeState prevRuntime = _groups[prevGroupIndex];
                if (_currentLiveGroup.TryGetValue(previous.Key, out SquadTaskGroup currentGroup))
                {
                    if (currentGroup != previous.Value && prevRuntime.peakTotalCount > 0)
                    {
                        prevRuntime.peakTotalCount--;
                    }
                }
                else
                {
                    prevRuntime.casualtyCount++;
                }
            }

            _previousLiveGroup.Clear();
            foreach (KeyValuePair<ActorRef, SquadTaskGroup> current in _currentLiveGroup)
            {
                _previousLiveGroup[current.Key] = current.Value;
            }

            _totalAliveCount = liveCount;
            _totalTrackedCount = 0;
            _criticalGroupCount = 0;

            bool sisterAvailable = hasSister && !sisterVanished;
            string speaker = ResolveSpeaker(sisterAvailable, adjutantSpeakerOverride);

            // 最優先：シスター自身の撤退と体力低下（別々のエッジ・クールタイムで確実に通知する）
            if (hasSister && sisterVanished && !_sisterWasVanished)
            {
                TryEmitReport(
                    AdjutantReportPriority.SisterCritical,
                    SquadTaskGroup.Follow,
                    FrontlineState.Collapsed,
                    ResolveSpeaker(false, adjutantSpeakerOverride),
                    "シスターが撤退しました！",
                    now);
            }
            bool sisterLowHp = hasSister && !sisterVanished && sisterHpRatio <= k_SisterCriticalHpRatio;
            if (sisterLowHp && !_sisterWasCritical)
            {
                TryEmitReport(
                    AdjutantReportPriority.SisterCritical,
                    SquadTaskGroup.Follow,
                    FrontlineState.Critical,
                    ResolveSpeaker(true, adjutantSpeakerOverride),
                    "シスターの体力が危険です！",
                    now);
            }
            _sisterWasVanished = hasSister && sisterVanished;
            _sisterWasCritical = sisterLowHp;

            if (HudMode == BattlefieldHudMode.Individual)
            {
                for (int i = 0; i < unitCount && _individualUnits.Count < k_MaxIndividualUnits; i++)
                {
                    if (units[i].IsAlive)
                    {
                        _individualUnits.Add(units[i]);
                    }
                }
            }
            else
            {
                for (int i = 0; i < unitCount; i++)
                {
                    if (units[i].IsAlive && units[i].Role == SummonRole.Apex)
                    {
                        _promotedApexUnits.Add(units[i]);
                    }
                }
            }

            // グループ別の集計（最大4グループ）
            for (int g = 0; g < k_MaxTaskGroupCards; g++)
            {
                SquadTaskGroup groupId = (SquadTaskGroup)g;
                GroupRuntimeState runtime = _groups[g];
                int groupAlive = 0;
                int groupSubmitted = 0;
                int explicitDeadInGroup = 0;
                float hpSum = 0f;
                float minHp = 1f;
                bool anySisterSupport = false;
                bool anyBreakthrough = false;
                Vector3 positionSum = Vector3.zero;
                Vector3 lowestUnitPosition = Vector3.zero;
                bool hasLowestUnitPosition = false;

                for (int i = 0; i < unitCount; i++)
                {
                    SquadUnitSample unit = units[i];
                    if (unit.TaskGroup != groupId) { continue; }
                    groupSubmitted++;
                    if (!unit.IsAlive)
                    {
                        explicitDeadInGroup++;
                        continue;
                    }

                    groupAlive++;
                    float ratio = unit.HpRatio;
                    hpSum += ratio;
                    if (!hasLowestUnitPosition || ratio < minHp)
                    {
                        minHp = ratio;
                        lowestUnitPosition = unit.WorldPosition;
                        hasLowestUnitPosition = true;
                    }
                    positionSum += unit.WorldPosition;
                    if (unit.HasSisterSupport) { anySisterSupport = true; }
                    if (unit.HasEnemyBreakthrough) { anyBreakthrough = true; }
                }

                // 全員が他任務へ再割当され、実損耗も無いグループは「崩壊」ではなく空に戻す。
                if (groupAlive == 0 && explicitDeadInGroup == 0 && runtime.casualtyCount == 0)
                {
                    if (runtime.hadLiveUnits)
                    {
                        runtime.Reset();
                    }
                    continue;
                }

                if (groupAlive > 0)
                {
                    runtime.hadLiveUnits = true;
                    int currentTotal = groupAlive + Mathf.Max(runtime.casualtyCount, explicitDeadInGroup);
                    if (groupSubmitted > runtime.peakTotalCount) { runtime.peakTotalCount = groupSubmitted; }
                    if (currentTotal > runtime.peakTotalCount) { runtime.peakTotalCount = currentTotal; }
                    runtime.lastKnownPosition = hasLowestUnitPosition ? lowestUnitPosition : (positionSum / groupAlive);
                    runtime.hasLastKnownPosition = true;
                }
                else
                {
                    int collapsedTotal = Mathf.Max(runtime.peakTotalCount, Mathf.Max(groupSubmitted, runtime.casualtyCount));
                    if (collapsedTotal > runtime.peakTotalCount) { runtime.peakTotalCount = collapsedTotal; }
                }

                if (!runtime.hadLiveUnits && groupSubmitted == 0 && runtime.casualtyCount == 0) { continue; }

                int displayTotal = runtime.peakTotalCount > 0 ? runtime.peakTotalCount : groupSubmitted;
                if (displayTotal < groupAlive) { displayTotal = groupAlive; }
                _totalTrackedCount += displayTotal;

                float averageHp = groupAlive > 0 ? hpSum / groupAlive : 0f;
                if (groupAlive == 0) { minHp = 0f; }

                runtime.RecordSample(now, averageHp);
                float recentLoss = runtime.ComputeRecentLossFraction(now, averageHp);

                FrontlineState previousState = runtime.state;
                FrontlineState nextState = DetermineFrontlineState(
                    runtime,
                    groupAlive,
                    displayTotal,
                    minHp,
                    averageHp,
                    recentLoss,
                    anySisterSupport,
                    anyBreakthrough,
                    now);

                runtime.state = nextState;
                if (nextState == FrontlineState.Critical || nextState == FrontlineState.Collapsed)
                {
                    _criticalGroupCount++;
                }

                SquadGroupCard card = new SquadGroupCard(
                    groupId,
                    FormatTaskGroup(groupId),
                    groupAlive,
                    displayTotal,
                    minHp,
                    averageHp,
                    nextState,
                    runtime.hasLastKnownPosition,
                    runtime.lastKnownPosition);
                _groupCards.Add(card);

                HandleStateTransitionNotifications(groupId, previousState, nextState, card, speaker, now);
            }

            if (HudMode == BattlefieldHudMode.TotalWar)
            {
                BuildEdgeCrisisSignals(now);
            }
        }

        /// <summary>指定グループの現在戦線状態を返す（未稼働時は Stable）。</summary>
        public FrontlineState GetGroupState(SquadTaskGroup group)
        {
            int index = (int)group;
            return index >= 0 && index < k_MaxTaskGroupCards ? _groups[index].state : FrontlineState.Stable;
        }

        private FrontlineState DetermineFrontlineState(
            GroupRuntimeState runtime,
            int aliveCount,
            int totalCount,
            float minHpRatio,
            float averageHpRatio,
            float recentLossFraction,
            bool hasSisterSupport,
            bool hasBreakthrough,
            double now)
        {
            if (aliveCount <= 0)
            {
                if (runtime.state != FrontlineState.Collapsed)
                {
                    runtime.collapsedAt = now;
                }
                return FrontlineState.Collapsed;
            }

            bool severeLoss = recentLossFraction >= (hasSisterSupport ? 0.45f : 0.35f);
            bool heavyCasualties = totalCount >= 2 && aliveCount * 2 <= totalCount && (recentLossFraction >= 0.10f || averageHpRatio <= 0.50f);
            if (hasBreakthrough || minHpRatio <= k_CriticalHpRatio || severeLoss || heavyCasualties)
            {
                return FrontlineState.Critical;
            }

            bool acceleratingLoss = recentLossFraction >= (hasSisterSupport ? 0.25f : 0.15f);
            if (averageHpRatio <= k_StrainedAverageHpRatio || minHpRatio <= k_StrainedMinHpRatio || acceleratingLoss)
            {
                return FrontlineState.Strained;
            }

            if (runtime.state == FrontlineState.Critical
                || runtime.state == FrontlineState.Strained
                || runtime.state == FrontlineState.Collapsed)
            {
                if (averageHpRatio >= k_RecoveredAverageHpRatio && minHpRatio > k_RecoveredMinHpRatio && recentLossFraction < 0.05f)
                {
                    runtime.recoveredUntil = now + k_RecoveredHoldSeconds;
                    return FrontlineState.Recovered;
                }
                return FrontlineState.Strained;
            }

            if (runtime.state == FrontlineState.Recovered && now < runtime.recoveredUntil)
            {
                return FrontlineState.Recovered;
            }

            return FrontlineState.Stable;
        }

        private void HandleStateTransitionNotifications(
            SquadTaskGroup group,
            FrontlineState previous,
            FrontlineState current,
            in SquadGroupCard card,
            string speaker,
            double now)
        {
            if (previous == current) { return; }

            switch (current)
            {
                case FrontlineState.Strained:
                    if (previous == FrontlineState.Stable || previous == FrontlineState.Recovered)
                    {
                        QueueAudioCue(_audioRequests, BattlefieldAudioCue.FrontlineStrained, card.HasFocusPosition, card.FocusPosition, now);
                    }
                    break;

                case FrontlineState.Critical:
                    QueueAudioCue(_audioRequests, BattlefieldAudioCue.FrontlineCritical, card.HasFocusPosition, card.FocusPosition, now);
                    TryEmitReport(
                        AdjutantReportPriority.FrontlineCritical,
                        group,
                        FrontlineState.Critical,
                        speaker,
                        $"{card.Label}が危ないです！",
                        now);
                    break;

                case FrontlineState.Collapsed:
                    QueueAudioCue(_audioRequests, BattlefieldAudioCue.FrontlineCollapsed, card.HasFocusPosition, card.FocusPosition, now);
                    TryEmitReport(
                        AdjutantReportPriority.FrontlineCollapsed,
                        group,
                        FrontlineState.Collapsed,
                        speaker,
                        $"{card.Label}の戦線が崩れました！",
                        now);
                    break;

                case FrontlineState.Recovered:
                    QueueAudioCue(_audioRequests, BattlefieldAudioCue.FrontlineRecovered, false, Vector3.zero, now);
                    break;
            }
        }

        private void BuildEdgeCrisisSignals(double now)
        {
            // 最大2件：崩壊フラッシュ（直近）＞ 危機（最低HP順）
            for (int pass = 0; pass < 2 && _edgeSignals.Count < k_MaxEdgeCrisisSignals; pass++)
            {
                bool lookingForCollapsed = pass == 0;
                int bestIndex = -1;
                float bestScore = float.PositiveInfinity;

                for (int i = 0; i < _groupCards.Count; i++)
                {
                    SquadGroupCard card = _groupCards[i];
                    if (!card.HasFocusPosition) { continue; }
                    if (ContainsSignalForGroup(card.Group)) { continue; }

                    if (lookingForCollapsed)
                    {
                        if (card.State != FrontlineState.Collapsed) { continue; }
                        GroupRuntimeState runtime = _groups[(int)card.Group];
                        double age = now - runtime.collapsedAt;
                        if (age < 0.0 || age > k_CollapseFlashSeconds) { continue; }
                        float score = (float)age;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestIndex = i;
                        }
                    }
                    else
                    {
                        if (card.State != FrontlineState.Critical) { continue; }
                        if (card.MinHpRatio < bestScore)
                        {
                            bestScore = card.MinHpRatio;
                            bestIndex = i;
                        }
                    }
                }

                if (bestIndex >= 0)
                {
                    SquadGroupCard chosen = _groupCards[bestIndex];
                    _edgeSignals.Add(new EdgeCrisisSignal(
                        chosen.Group,
                        chosen.State,
                        chosen.FocusPosition,
                        lookingForCollapsed));
                    // 同じ優先度から2件目も拾えるようにループをやり直す。
                    pass--;
                }
            }
        }

        private bool ContainsSignalForGroup(SquadTaskGroup group)
        {
            for (int i = 0; i < _edgeSignals.Count; i++)
            {
                if (_edgeSignals[i].Group == group) { return true; }
            }
            return false;
        }

        private bool TryEmitReport(
            AdjutantReportPriority priority,
            SquadTaskGroup group,
            FrontlineState state,
            string speaker,
            string text,
            double now)
        {
            int key = ((int)priority * k_MaxTaskGroupCards + (int)group) * 5 + (int)state;
            if (key >= 0 && key < _reportCooldownUntil.Length && now < _reportCooldownUntil[key])
            {
                return false;
            }

            if (_hasActiveReport && now - _activeReport.Timestamp < k_ReportDisplaySeconds
                && priority < _activeReport.Priority)
            {
                return false;
            }

            if (key >= 0 && key < _reportCooldownUntil.Length)
            {
                _reportCooldownUntil[key] = now + _reportCooldownSeconds;
            }

            _activeReport = new AdjutantReport(priority, group, state, speaker, text, now);
            _hasActiveReport = true;
            return true;
        }

        private void QueueAudioCue(
            List<BattlefieldAudioRequest> destination,
            BattlefieldAudioCue cue,
            bool isSpatial,
            Vector3 position,
            double now)
        {
            int index = (int)cue;
            if (index <= 0 || index >= _audioCueCooldownUntil.Length) { return; }
            if (cue != BattlefieldAudioCue.OrderAccepted && now < _audioCueCooldownUntil[index])
            {
                return;
            }
            _audioCueCooldownUntil[index] = now + k_AudioCueCooldownSeconds;
            destination.Add(new BattlefieldAudioRequest(cue, isSpatial, position));
        }

        private static string ResolveSpeaker(bool sisterAvailable, string speakerOverride)
        {
            if (!string.IsNullOrWhiteSpace(speakerOverride))
            {
                return speakerOverride.Trim();
            }
            return sisterAvailable ? k_DefaultAdjutantSpeaker : string.Empty;
        }

        private void ResetCooldowns()
        {
            for (int i = 0; i < _reportCooldownUntil.Length; i++)
            {
                _reportCooldownUntil[i] = double.NegativeInfinity;
            }
            for (int i = 0; i < _audioCueCooldownUntil.Length; i++)
            {
                _audioCueCooldownUntil[i] = double.NegativeInfinity;
            }
        }
    }
}
