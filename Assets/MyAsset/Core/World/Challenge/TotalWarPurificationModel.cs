using System;
using UnityEngine;

namespace Game.Core
{
    /// <summary>総力戦の勝利条件（全滅戦を廃止し、重要目標の達成で即決着する）。</summary>
    public enum TotalWarVictoryKind : byte
    {
        SourceDestroyed = 0,
        PurificationCompleted = 1,
        CommanderDefeated = 2,
        SourceOrPurification = 3
    }

    /// <summary>「魔物溜まりの浄化戦」の4フェーズ進行。</summary>
    public enum TotalWarPhase : byte
    {
        Formation = 0,
        Pressure = 1,
        Breakthrough = 2,
        Routed = 3
    }

    /// <summary>総力戦のバランス検証「3条件テスト」の入力条件。</summary>
    public enum TotalWarBalanceCondition : byte
    {
        ActionOnly = 0,
        OrdersOnly = 1,
        Combined = 2
    }

    /// <summary>総力戦の目標・フェーズ遷移パラメータ。</summary>
    [Serializable]
    public struct TotalWarPurificationConfig
    {
        public TotalWarVictoryKind victoryKind;
        public float requiredPurificationSeconds;
        public float pressurePhaseElapsedSeconds;
        public float pressurePhasePurificationRatio;
        public float breakthroughPurificationRatio;
        public bool shouldPausePurificationWhenContested;

        public static TotalWarPurificationConfig Default => new TotalWarPurificationConfig
        {
            victoryKind = TotalWarVictoryKind.SourceOrPurification,
            requiredPurificationSeconds = 25f,
            pressurePhaseElapsedSeconds = 8f,
            pressurePhasePurificationRatio = 0.35f,
            breakthroughPurificationRatio = 0.65f,
            shouldPausePurificationWhenContested = true
        };
    }

    /// <summary>総力戦プロトタイプステージ「魔物溜まりの浄化戦」の構造要件。</summary>
    public readonly struct TotalWarStageBlueprint
    {
        public const int k_MinChokepoints = 2;
        public const int k_MaxChokepoints = 3;
        public const int k_MaxRecommendedAllies = 16;
        public const int k_MaxRecommendedEnemies = 32;

        public int ChokepointCount { get; }
        public bool HasCentralPlaza { get; }
        public bool HasHighGround { get; }
        public bool HasRearSource { get; }
        public int AllyCapacity { get; }
        public int EnemyCount { get; }

        public TotalWarStageBlueprint(
            int chokepointCount,
            bool hasCentralPlaza,
            bool hasHighGround,
            bool hasRearSource,
            int allyCapacity,
            int enemyCount)
        {
            ChokepointCount = chokepointCount;
            HasCentralPlaza = hasCentralPlaza;
            HasHighGround = hasHighGround;
            HasRearSource = hasRearSource;
            AllyCapacity = allyCapacity;
            EnemyCount = enemyCount;
        }

        /// <summary>単調な四角いアリーナを避け、狭路・中央広場・高台・奥の発生源を満たすか判定する。</summary>
        public bool IsValidPrototypeLayout()
            => ChokepointCount >= k_MinChokepoints
                && ChokepointCount <= k_MaxChokepoints
                && HasCentralPlaza
                && HasHighGround
                && HasRearSource
                && AllyCapacity >= 1
                && AllyCapacity <= k_MaxRecommendedAllies
                && EnemyCount >= 1
                && EnemyCount <= k_MaxRecommendedEnemies;

        public static TotalWarStageBlueprint DefaultPurificationStage => new TotalWarStageBlueprint(
            chokepointCount: 2,
            hasCentralPlaza: true,
            hasHighGround: true,
            hasRearSource: true,
            allyCapacity: 12,
            enemyCount: 24);
    }

    /// <summary>1ステップ分の戦場観測入力。</summary>
    public readonly struct TotalWarTickInput
    {
        public float DeltaTime { get; }
        public bool IsKnightAlive { get; }
        public bool HasSourceTarget { get; }
        public bool IsSourceAlive { get; }
        public bool HasCommanderTarget { get; }
        public bool IsCommanderAlive { get; }
        public bool IsEliteDefeated { get; }
        public bool IsPurifierActive { get; }
        public bool IsPurificationZoneContested { get; }

        public TotalWarTickInput(
            float deltaTime,
            bool isKnightAlive,
            bool hasSourceTarget,
            bool isSourceAlive,
            bool hasCommanderTarget,
            bool isCommanderAlive,
            bool isEliteDefeated,
            bool isPurifierActive,
            bool isPurificationZoneContested)
        {
            DeltaTime = float.IsFinite(deltaTime) && deltaTime > 0f ? deltaTime : 0f;
            IsKnightAlive = isKnightAlive;
            HasSourceTarget = hasSourceTarget;
            IsSourceAlive = isSourceAlive;
            HasCommanderTarget = hasCommanderTarget;
            IsCommanderAlive = isCommanderAlive;
            IsEliteDefeated = isEliteDefeated;
            IsPurifierActive = isPurifierActive;
            IsPurificationZoneContested = isPurificationZoneContested;
        }
    }

    /// <summary>1ステップ評価後の状態と統率崩壊トリガ。</summary>
    public readonly struct TotalWarStepResult
    {
        public TotalWarPhase Phase { get; }
        public bool PhaseChanged { get; }
        public float PurificationProgress { get; }
        public bool IsVictory { get; }
        public bool IsDefeat { get; }
        public bool ShouldRoutRemainingEnemies { get; }
        public TotalWarVictoryKind? AchievedVictory { get; }

        public TotalWarStepResult(
            TotalWarPhase phase,
            bool phaseChanged,
            float purificationProgress,
            bool isVictory,
            bool isDefeat,
            bool shouldRoutRemainingEnemies,
            TotalWarVictoryKind? achievedVictory)
        {
            Phase = phase;
            PhaseChanged = phaseChanged;
            PurificationProgress = purificationProgress;
            IsVictory = isVictory;
            IsDefeat = isDefeat;
            ShouldRoutRemainingEnemies = shouldRoutRemainingEnemies;
            AchievedVictory = achievedVictory;
        }
    }

    /// <summary>
    /// 総力戦「魔物溜まりの浄化戦」の4フェーズ進行、重要目標達成による即時勝利、
    /// および敵軍統率崩壊（残党掃討0秒）を制御する純粋ロジック。
    /// </summary>
    public sealed class TotalWarPurificationLogic
    {
        private TotalWarPurificationConfig _config;
        private float _elapsedSeconds;
        private float _purificationSeconds;
        private TotalWarPhase _phase;
        private bool _isCompleted;
        private bool _isDefeated;
        private TotalWarVictoryKind? _achievedVictory;

        public TotalWarPhase Phase => _phase;
        public float ElapsedSeconds => _elapsedSeconds;
        public float PurificationProgress => _config.requiredPurificationSeconds > 0f
            ? Mathf.Clamp01(_purificationSeconds / _config.requiredPurificationSeconds)
            : 1f;
        public bool IsCompleted => _isCompleted;
        public bool IsDefeated => _isDefeated;
        public TotalWarVictoryKind? AchievedVictory => _achievedVictory;

        public TotalWarPurificationLogic(TotalWarPurificationConfig config)
        {
            _config = Sanitize(config);
            Reset();
        }

        public void Reset(TotalWarPurificationConfig? overrideConfig = null)
        {
            if (overrideConfig.HasValue)
            {
                _config = Sanitize(overrideConfig.Value);
            }
            _elapsedSeconds = 0f;
            _purificationSeconds = 0f;
            _phase = TotalWarPhase.Formation;
            _isCompleted = false;
            _isDefeated = false;
            _achievedVictory = null;
        }

        public TotalWarStepResult Step(in TotalWarTickInput input)
        {
            if (_isCompleted || _isDefeated)
            {
                return new TotalWarStepResult(
                    _phase,
                    phaseChanged: false,
                    PurificationProgress,
                    _isCompleted,
                    _isDefeated,
                    shouldRoutRemainingEnemies: false,
                    _achievedVictory);
            }

            if (!input.IsKnightAlive)
            {
                _isDefeated = true;
                return new TotalWarStepResult(
                    _phase,
                    phaseChanged: false,
                    PurificationProgress,
                    isVictory: false,
                    isDefeat: true,
                    shouldRoutRemainingEnemies: false,
                    achievedVictory: null);
            }

            _elapsedSeconds += input.DeltaTime;

            bool canAdvancePurification = input.IsPurifierActive
                && (!_config.shouldPausePurificationWhenContested || !input.IsPurificationZoneContested);
            if (canAdvancePurification)
            {
                _purificationSeconds = Mathf.Min(_config.requiredPurificationSeconds, _purificationSeconds + input.DeltaTime);
            }

            float progress = PurificationProgress;
            TotalWarVictoryKind? victory = EvaluateVictory(in input, progress);
            if (victory.HasValue)
            {
                bool isPhaseChanged = _phase != TotalWarPhase.Routed;
                _phase = TotalWarPhase.Routed;
                _isCompleted = true;
                _achievedVictory = victory;
                return new TotalWarStepResult(
                    _phase,
                    isPhaseChanged,
                    progress,
                    isVictory: true,
                    isDefeat: false,
                    shouldRoutRemainingEnemies: true,
                    achievedVictory: victory);
            }

            TotalWarPhase nextPhase = _phase;
            if (_phase == TotalWarPhase.Formation)
            {
                if (_elapsedSeconds >= _config.pressurePhaseElapsedSeconds
                    || progress >= _config.pressurePhasePurificationRatio)
                {
                    nextPhase = TotalWarPhase.Pressure;
                }
            }
            if (nextPhase == TotalWarPhase.Pressure)
            {
                if (input.IsEliteDefeated || progress >= _config.breakthroughPurificationRatio)
                {
                    nextPhase = TotalWarPhase.Breakthrough;
                }
            }

            bool hasPhaseChanged = nextPhase != _phase;
            _phase = nextPhase;

            return new TotalWarStepResult(
                _phase,
                hasPhaseChanged,
                progress,
                isVictory: false,
                isDefeat: false,
                shouldRoutRemainingEnemies: false,
                achievedVictory: null);
        }

        private TotalWarVictoryKind? EvaluateVictory(in TotalWarTickInput input, float progress)
        {
            bool isSourceDestroyed = input.HasSourceTarget && !input.IsSourceAlive;
            bool isPurificationDone = progress >= 1f;
            bool isCommanderDefeated = input.HasCommanderTarget && !input.IsCommanderAlive;

            switch (_config.victoryKind)
            {
                case TotalWarVictoryKind.SourceDestroyed:
                    return isSourceDestroyed ? TotalWarVictoryKind.SourceDestroyed : (TotalWarVictoryKind?)null;
                case TotalWarVictoryKind.PurificationCompleted:
                    return isPurificationDone ? TotalWarVictoryKind.PurificationCompleted : (TotalWarVictoryKind?)null;
                case TotalWarVictoryKind.CommanderDefeated:
                    return isCommanderDefeated ? TotalWarVictoryKind.CommanderDefeated : (TotalWarVictoryKind?)null;
                case TotalWarVictoryKind.SourceOrPurification:
                    if (isSourceDestroyed) { return TotalWarVictoryKind.SourceDestroyed; }
                    if (isPurificationDone) { return TotalWarVictoryKind.PurificationCompleted; }
                    return null;
                default:
                    return null;
            }
        }

        private static TotalWarPurificationConfig Sanitize(TotalWarPurificationConfig config)
        {
            if (!float.IsFinite(config.requiredPurificationSeconds) || config.requiredPurificationSeconds <= 0f)
            {
                config.requiredPurificationSeconds = 25f;
            }
            if (!float.IsFinite(config.pressurePhaseElapsedSeconds) || config.pressurePhaseElapsedSeconds < 0f)
            {
                config.pressurePhaseElapsedSeconds = 0f;
            }
            config.pressurePhasePurificationRatio = float.IsFinite(config.pressurePhasePurificationRatio)
                ? Mathf.Clamp01(config.pressurePhasePurificationRatio)
                : 0.35f;
            config.breakthroughPurificationRatio = float.IsFinite(config.breakthroughPurificationRatio)
                ? Mathf.Clamp(config.breakthroughPurificationRatio, config.pressurePhasePurificationRatio, 1f)
                : Mathf.Max(config.pressurePhasePurificationRatio, 0.65f);
            return config;
        }
    }

    /// <summary>3条件バランス検証の1条件分の結果。</summary>
    public readonly struct TotalWarBalanceReport
    {
        public TotalWarBalanceCondition Condition { get; }
        public bool IsVictory { get; }
        public float ElapsedSeconds { get; }
        public float MopUpSeconds { get; }
        public int SurvivingAllies { get; }
        public int RoutedEnemies { get; }
        public TotalWarPhase FinalPhase { get; }
        public string Reason { get; }

        public TotalWarBalanceReport(
            TotalWarBalanceCondition condition,
            bool isVictory,
            float elapsedSeconds,
            float mopUpSeconds,
            int survivingAllies,
            int routedEnemies,
            TotalWarPhase finalPhase,
            string reason)
        {
            Condition = condition;
            IsVictory = isVictory;
            ElapsedSeconds = elapsedSeconds;
            MopUpSeconds = mopUpSeconds;
            SurvivingAllies = survivingAllies;
            RoutedEnemies = routedEnemies;
            FinalPhase = finalPhase;
            Reason = reason ?? string.Empty;
        }
    }

    /// <summary>
    /// 設計書 §5-2 の「3条件テスト」（号令なし／アクションなし／両方使用）を
    /// 決定論的に評価し、アクションと部隊指揮の双方が必須であることを検証する。
    /// </summary>
    public static class TotalWarBalanceEvaluator
    {
        public static TotalWarBalanceReport SimulateCondition(
            TotalWarBalanceCondition condition,
            TotalWarStageBlueprint blueprint,
            TotalWarPurificationConfig config)
        {
            TotalWarPurificationLogic logic = new TotalWarPurificationLogic(config);
            bool hasOrders = condition == TotalWarBalanceCondition.OrdersOnly
                || condition == TotalWarBalanceCondition.Combined;
            bool hasKnightAction = condition == TotalWarBalanceCondition.ActionOnly
                || condition == TotalWarBalanceCondition.Combined;

            float allyFrontlineHp = Math.Max(1, blueprint.AllyCapacity) * 100f;
            float knightHp = 100f;
            float eliteHp = 180f;
            float sourceHp = 220f;
            float commanderHp = 200f;
            bool hasCommanderTarget = config.victoryKind == TotalWarVictoryKind.CommanderDefeated;
            int remainingRegularEnemies = Math.Max(1, blueprint.EnemyCount - 2);
            const float stepSeconds = 0.5f;
            const float maxSimulationSeconds = 90f;

            for (float elapsed = 0f; elapsed < maxSimulationSeconds; elapsed += stepSeconds)
            {
                // 号令なしでは複数狭路を封鎖できず、戦線への集中ダメージが跳ね上がる。
                float incomingFrontlineDps = hasOrders ? 26f : 95f;
                if (logic.Phase == TotalWarPhase.Pressure && eliteHp > 0f)
                {
                    // 敵精鋭はジャストガード・崩しなしだと前衛を高速で食い破る。
                    incomingFrontlineDps += hasKnightAction ? 18f : 72f;
                }

                allyFrontlineHp = Mathf.Max(0f, allyFrontlineHp - incomingFrontlineDps * stepSeconds);
                bool isFrontlineCollapsed = allyFrontlineHp <= 0f;

                if (logic.Phase >= TotalWarPhase.Pressure && eliteHp > 0f)
                {
                    float eliteDamageRate = hasKnightAction ? 36f : 8f;
                    eliteHp = Mathf.Max(0f, eliteHp - eliteDamageRate * stepSeconds);
                }

                if (logic.Phase == TotalWarPhase.Breakthrough && eliteHp <= 0f && !isFrontlineCollapsed)
                {
                    float objectiveDamageRate = hasKnightAction ? 44f : 12f;
                    if (hasCommanderTarget)
                    {
                        commanderHp = Mathf.Max(0f, commanderHp - objectiveDamageRate * stepSeconds);
                    }
                    else
                    {
                        sourceHp = Mathf.Max(0f, sourceHp - objectiveDamageRate * stepSeconds);
                    }
                }

                // 戦線が崩壊すると敵大群が中央広場と騎士へ雪崩れ込む。
                if (isFrontlineCollapsed)
                {
                    knightHp = Mathf.Max(0f, knightHp - 28f * stepSeconds);
                }

                bool isContested = isFrontlineCollapsed || (!hasOrders && logic.Phase >= TotalWarPhase.Pressure);
                bool isPurifierActive = !isFrontlineCollapsed;

                TotalWarTickInput input = new TotalWarTickInput(
                    deltaTime: stepSeconds,
                    isKnightAlive: knightHp > 0f,
                    hasSourceTarget: !hasCommanderTarget,
                    isSourceAlive: sourceHp > 0f,
                    hasCommanderTarget: hasCommanderTarget,
                    isCommanderAlive: commanderHp > 0f,
                    isEliteDefeated: eliteHp <= 0f,
                    isPurifierActive: isPurifierActive,
                    isPurificationZoneContested: isContested);

                TotalWarStepResult result = logic.Step(in input);
                int survivingAllies = Mathf.CeilToInt(allyFrontlineHp / 100f);

                if (result.IsVictory)
                {
                    // 目標達成と同時に敵軍統率崩壊（残党掃討時間 0 秒）
                    int routed = result.ShouldRoutRemainingEnemies ? remainingRegularEnemies : 0;
                    string victoryReason = result.AchievedVictory switch
                    {
                        TotalWarVictoryKind.SourceDestroyed => "発生源破壊により敵軍統率崩壊",
                        TotalWarVictoryKind.CommanderDefeated => "敵指揮官撃破により敵軍統率崩壊",
                        _ => "浄化完了により敵軍統率崩壊"
                    };
                    return new TotalWarBalanceReport(
                        condition,
                        isVictory: true,
                        elapsedSeconds: logic.ElapsedSeconds,
                        mopUpSeconds: 0f,
                        survivingAllies: survivingAllies,
                        routedEnemies: routed,
                        finalPhase: result.Phase,
                        reason: victoryReason);
                }

                if (result.IsDefeat)
                {
                    string defeatReason = !hasOrders
                        ? "号令不足で複数狭路の戦線が崩壊"
                        : "騎士アクション不足で敵精鋭を止められず崩壊";
                    return new TotalWarBalanceReport(
                        condition,
                        isVictory: false,
                        elapsedSeconds: logic.ElapsedSeconds,
                        mopUpSeconds: 0f,
                        survivingAllies: survivingAllies,
                        routedEnemies: 0,
                        finalPhase: result.Phase,
                        reason: defeatReason);
                }
            }

            return new TotalWarBalanceReport(
                condition,
                isVictory: false,
                elapsedSeconds: logic.ElapsedSeconds,
                mopUpSeconds: 0f,
                survivingAllies: Mathf.CeilToInt(allyFrontlineHp / 100f),
                routedEnemies: 0,
                finalPhase: logic.Phase,
                reason: "制限時間内に目標を達成できず敗北");
        }
    }
}
