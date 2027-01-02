using System;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>配置したボス個体の撃破で、3D遭遇の完了と周回条件付きの解放を進める。</summary>
    public sealed partial class BossEncounter3D : EncounterSession3D
    {
        [SerializeField] private CharacterActor3D boss;
        [SerializeField] private string bossId;
        [SerializeField, Tooltip("形態の攻撃スロットから永続IDで選ぶ追加攻撃。空のIDでは個体の基本攻撃を使う。")]
        private TacticalAttack3D[] phaseAttacks = Array.Empty<TacticalAttack3D>();
        [SerializeField] private BossPhaseData[] phases = Array.Empty<BossPhaseData>();
        [SerializeField] private ExpeditionAidUnlocks.BossRule[] aidRules = Array.Empty<ExpeditionAidUnlocks.BossRule>();
        [SerializeField] private UnityEvent<int> onPhaseChanged = new UnityEvent<int>();

        // 区画の編成が無効になった後も、発射済みの弾は発射時の試行の結果だけを参照する。
        internal sealed class ShotOutcome
        {
            internal readonly ActorRef Knight;
            internal bool Won;
            internal ShotOutcome(ActorRef knight) => Knight = knight;
        }

        internal ShotOutcome CurrentShots { get; private set; }
        private ActorRef _attemptBoss;
        private BossControllerLogic _controller;
        private SaveManager _saves;
        private IDisposable _deathSubscription;
        private IDisposable _removedSubscription;
        private IDisposable _actionSubscription;
        private IDisposable _aidSubscription;
        private int _actionCount;
        private bool _defeatConfirmed;

        public int CurrentPhase => _controller?.CurrentPhase ?? -1;

        internal CharacterActor3D ActiveBoss => IsRunning && boss != null && boss.Actor == _attemptBoss && boss.IsAlive ? boss : null;
        internal string CurrentPhaseName => CurrentPhase >= 0 && phases != null && CurrentPhase < phases.Length ? phases[CurrentPhase].phaseName : string.Empty;

        protected override bool IsObjectiveAvailable
        {
            get
            {
                if (!IsBossBattle || string.IsNullOrWhiteSpace(bossId) || boss == null || !boss.isActiveAndEnabled
                    || boss.gameObject.scene != gameObject.scene) { return false; }

                ActorRef actor = boss.Actor;
                if (!actor.IsValid) { return false; }
                if (IsRunning) { return actor == _attemptBoss && (_defeatConfirmed || boss.IsAlive); }
                if (_phaseAddPreloadPending) { return false; }

                CharacterFlags flags = GameManager.Data.GetFlags(actor.Hash);
                return boss.IsAlive && (flags.Feature & CharacterFeature.Boss) != 0
                    && (flags.Belong & CharacterBelong.Enemy) != 0 && !flags.IsVanished && flags.ActState != ActState.Dead;
            }
        }

        protected override bool HasMetCompletionCondition() => _defeatConfirmed;

        public void BeginEncounter()
        {
            if (isActiveAndEnabled && _phaseAddPreloadPending) { _beginAfterPhaseAddPreload = true; }
            else { TryStartEncounter(); }
        }

        protected override void OnEncounterStarted()
        {
            _attemptBoss = boss.Actor;
            if (Knight.gameObject.scene != gameObject.scene) { CurrentShots = new ShotOutcome(Knight.Actor); }
            _controller = new BossControllerLogic(phases ?? Array.Empty<BossPhaseData>(), bossId);
            _phaseAttempt = new PhaseAttempt(_attemptBoss, GameManager.Actions.Execution, phaseAddCombat);
            _saves = GameManager.Saves;
            _saves.Loaded += OnSaveLoaded;
            _deathSubscription = GameManager.Events.OnCharacterDeathResolved.Subscribe(OnCharacterDeath);
            _removedSubscription = GameManager.Events.OnCharacterRemoved.Subscribe(OnCharacterRemoved);
            _actionSubscription = GameManager.Events.OnActionExecution.Subscribe(OnActionExecution);
            _aidSubscription = GameManager.ExpeditionAid.ObserveBossDefeats(_controller, GameManager.Playthrough, aidRules);
            _controller.StartEncounter();
            ApplyPhaseTactics();
        }

        private void ApplyPhaseTactics()
        {
            var transitions = CurrentPhase >= 0 && phases != null && CurrentPhase < phases.Length
                ? phases[CurrentPhase].modeTransitionRules : null;
            GameManager.AI.SetPhase(_attemptBoss, _controller.GetCurrentPhaseModes(), phaseAttacks, transitions);
        }

        protected override void OnEncounterTick(float deltaTime)
        {
            PhaseAttempt attempt = _phaseAttempt;
            AdvancePhaseProtection(attempt, deltaTime);
            if (!IsCurrentPhaseAttempt(attempt)) { return; }

            SoACharaDataDic data = GameManager.Data;
            int maxHp = data.GetVitalLimits(_attemptBoss.Hash).maxHp;
            float hpRatio = maxHp > 0 ? (float)data.GetResources(_attemptBoss.Hash).currentHp / maxHp : 0f;
            BossPhaseTransitionResult transition = _controller.UpdateEncounter(hpRatio, deltaTime, _actionCount);
            if (!transition.transitioned) { return; }

            ApplyPhaseTactics();
            StartPhaseProtection(attempt, transition.invincibleTime);
            if (!IsCurrentPhaseAttempt(attempt)) { return; }
            SpawnPhaseAdds(attempt, transition.addSpawnerIds);
            if (IsCurrentPhaseAttempt(attempt)) { onPhaseChanged.Invoke(transition.newPhase); }
        }

        protected override void OnEncounterEnded(ChallengeState state)
        {
            BossControllerLogic controller = _controller;
            IDisposable aidSubscription = _aidSubscription;
            PhaseAttempt attempt = _phaseAttempt;
            _controller = null;
            _phaseAttempt = null;
            if (CurrentShots != null)
            {
                CurrentShots.Won = state == ChallengeState.Completed;
                CurrentShots = null;
            }
            Vector3 feet = state == ChallengeState.Completed ? boss.Motor.FeetPosition : default;
            GameManager.AI?.EndPhase(_attemptBoss);
            _attemptBoss = default;
            _actionCount = 0;
            _defeatConfirmed = false;
            _saves.Loaded -= OnSaveLoaded;
            _saves = null;
            _deathSubscription.Dispose();
            _deathSubscription = null;
            _removedSubscription.Dispose();
            _removedSubscription = null;
            _actionSubscription.Dispose();
            _actionSubscription = null;
            _aidSubscription = null;

            try
            {
                ReleasePhaseEffects(attempt);
                if (state == ChallengeState.Completed)
                {
                    string mapId = LevelStreamingController.GetFlagMapId(gameObject.scene);
                    GameManager.Instance.CollectBlessingShard($"boss/{mapId}/{bossId}", feet);
                    controller.OnDefeated();
                }
            }
            finally { aidSubscription.Dispose(); }
        }

        private void OnCharacterDeath(ActorDeathEvent death)
        {
            if (!IsRunning || death.Dead != _attemptBoss || boss == null || boss.Actor != _attemptBoss) { return; }
            SoACharaDataDic data = GameManager.Data;
            if (data.GetResources(_attemptBoss.Hash).currentHp > 0 || data.GetFlags(_attemptBoss.Hash).ActState != ActState.Dead)
            {
                return;
            }

            _defeatConfirmed = true;
            CompleteEncounter();
        }

        private void OnActionExecution(ActionExecutionEvent action)
        {
            PhaseAttempt attempt = _phaseAttempt;
            if (attempt != null && action.kind == ActionSignalKind.Started && action.execution.ownerRef == attempt.Boss
                && action.execution.definitionId != attempt.ProtectionDefinition) { _actionCount++; }
        }

        private void OnCharacterRemoved(int hash)
        {
            if (_attemptBoss.IsValid && hash == _attemptBoss.Hash && GameManager.Actors?.IsCurrent(_attemptBoss) != true)
            {
                AbortEncounter();
            }
        }

        private void OnSaveLoaded(int _) => AbortEncounter();

#if UNITY_INCLUDE_TESTS
        internal void ConfigureBossForTest(CharacterActor3D target, string stableBossId, BossPhaseData[] phaseDefinitions,
            ExpeditionAidUnlocks.BossRule[] rules)
        {
            boss = target;
            bossId = stableBossId;
            phases = phaseDefinitions;
            aidRules = rules;
        }
#endif
    }
}
