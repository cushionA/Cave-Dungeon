using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>
    /// 総力戦「魔物溜まりの浄化戦」の3D遭遇。
    /// 重要目標（発生源破壊／浄化完了／敵指揮官撃破）の達成と同時に敵軍の統率崩壊を発動し、
    /// 残党を即時霧散させて掃討時間0秒で決着する。
    /// </summary>
    public sealed class TotalWarPurificationEncounter3D : EncounterSession3D
    {
        private struct FormationSnapshot
        {
            public Transform member;
            public Vector3 localPosition;
            public Quaternion localRotation;
            public bool wasActive;
        }

        [Header("総力戦の勝利条件とフェーズ")]
        [SerializeField] private TotalWarPurificationConfig config = TotalWarPurificationConfig.Default;
        [SerializeField, Min(0.5f)] private float purificationRadius = 4f;
        [SerializeField, Min(0.5f)] private float contestedRadius = 4.5f;

        [Header("重要目標・浄化・統率崩壊の参照")]
        [SerializeField, Tooltip("奥の発生源アクター（破壊で勝利）。任意。")]
        private CharacterActor3D sourceActor;
        [SerializeField, Tooltip("敵指揮官アクター（撃破で勝利）。任意。")]
        private CharacterActor3D commanderActor;
        [SerializeField, Tooltip("圧力フェーズの敵精鋭アクター（撃破で突破フェーズへ移行）。任意。")]
        private CharacterActor3D eliteActor;
        [SerializeField, Tooltip("中央広場で浄化を進める担当（既定はシスター）。")]
        private CharacterActor3D purifierActor;
        [SerializeField, Tooltip("中央広場の浄化地点。")]
        private Transform purificationAnchor;
        [SerializeField, Tooltip("残党霧散と浄化圏の敵侵入判定に使う遭遇。")]
        private EncounterCombat3D encounterCombat;
        [SerializeField, Tooltip("遭遇外に配置した残党も同時に霧散させる親ルート。任意。")]
        private Transform routableEnemiesRoot;
        [SerializeField, Tooltip("再挑戦時に初期配置・有効状態を復元する親ルート。任意。")]
        private Transform formationRoot;

        [Header("イベント")]
        [SerializeField] private UnityEvent<int> onPhaseChanged = new UnityEvent<int>();
        [SerializeField] private UnityEvent<int> onEnemiesRouted = new UnityEvent<int>();

        private readonly List<CharacterActor3D> _extraRoutBuffer = new List<CharacterActor3D>(32);
        private TotalWarPurificationLogic _logic;
        private FormationSnapshot[] _formation;
        private ActorRef _attemptSource;
        private ActorRef _attemptCommander;
        private ActorRef _attemptElite;

        public TotalWarPhase CurrentPhase => _logic != null ? _logic.Phase : TotalWarPhase.Formation;
        public float PurificationProgress => _logic != null ? _logic.PurificationProgress : 0f;
        public TotalWarVictoryKind? AchievedVictory => _logic != null ? _logic.AchievedVictory : null;
        public int LastRoutedEnemyCount { get; private set; }
        public bool IsPurificationZoneContested { get; private set; }

        protected override bool CompletesAutomatically => true;

        protected override bool IsObjectiveAvailable
        {
            get
            {
                if (!IsGroupBattle) { return false; }
                switch (config.victoryKind)
                {
                    case TotalWarVictoryKind.SourceDestroyed:
                        return IsConfiguredTargetReady(sourceActor, _attemptSource);
                    case TotalWarVictoryKind.CommanderDefeated:
                        return IsConfiguredTargetReady(commanderActor, _attemptCommander);
                    case TotalWarVictoryKind.PurificationCompleted:
                        return purificationAnchor != null || purifierActor != null;
                    case TotalWarVictoryKind.SourceOrPurification:
                        return IsConfiguredTargetReady(sourceActor, _attemptSource)
                            || purificationAnchor != null
                            || purifierActor != null;
                    default:
                        return false;
                }
            }
        }

        private void Awake()
        {
            _logic = new TotalWarPurificationLogic(config);
            CaptureFormationSnapshot();
        }

        protected override void OnEncounterStarted()
        {
            EnsureLogic();
            _logic.Reset(config);
            LastRoutedEnemyCount = 0;
            IsPurificationZoneContested = false;
            _attemptSource = sourceActor != null && sourceActor.isActiveAndEnabled ? sourceActor.Actor : default;
            _attemptCommander = commanderActor != null && commanderActor.isActiveAndEnabled ? commanderActor.Actor : default;
            _attemptElite = eliteActor != null && eliteActor.isActiveAndEnabled ? eliteActor.Actor : default;
            RefreshExtraRoutCache();
        }

        protected override void OnEncounterTick(float deltaTime)
        {
            EnsureLogic();
            bool hasSource = _attemptSource.IsValid;
            bool isSourceAlive = hasSource && IsAttemptActorAlive(sourceActor, _attemptSource);
            bool hasCommander = _attemptCommander.IsValid;
            bool isCommanderAlive = hasCommander && IsAttemptActorAlive(commanderActor, _attemptCommander);
            bool isEliteDefeated = _attemptElite.IsValid && !IsAttemptActorAlive(eliteActor, _attemptElite);

            bool hasZone = purificationAnchor != null;
            Vector3 zonePosition = hasZone ? purificationAnchor.position : Vector3.zero;
            bool isPurifierActive = IsPurifierOperating(hasZone, zonePosition);
            bool isContested = hasZone && HasContestedEnemy(zonePosition);
            IsPurificationZoneContested = isContested;

            TotalWarTickInput input = new TotalWarTickInput(
                deltaTime: deltaTime,
                isKnightAlive: Knight != null && Knight.IsAlive,
                hasSourceTarget: hasSource,
                isSourceAlive: isSourceAlive,
                hasCommanderTarget: hasCommander,
                isCommanderAlive: isCommanderAlive,
                isEliteDefeated: isEliteDefeated,
                isPurifierActive: isPurifierActive,
                isPurificationZoneContested: isContested);

            TotalWarStepResult result = _logic.Step(in input);
            if (result.PhaseChanged)
            {
                onPhaseChanged.Invoke((int)result.Phase);
            }
            if (result.IsDefeat)
            {
                AbortEncounter();
            }
        }

        protected override bool HasMetCompletionCondition() => _logic != null && _logic.IsCompleted;

        protected override void OnEncounterEnded(ChallengeState state)
        {
            if (state == ChallengeState.Completed)
            {
                int routed = RoutRemainingEnemies();
                LastRoutedEnemyCount = routed;
                onEnemiesRouted.Invoke(routed);
            }
            _attemptSource = default;
            _attemptCommander = default;
            _attemptElite = default;
            _extraRoutBuffer.Clear();
            IsPurificationZoneContested = false;
        }

        internal override void WithdrawToStart()
        {
            base.WithdrawToStart();
            EnsureLogic();
            _logic.Reset(config);
            LastRoutedEnemyCount = 0;
            IsPurificationZoneContested = false;
            RestoreFormationSnapshot();
        }

        private void RefreshExtraRoutCache()
        {
            _extraRoutBuffer.Clear();
            if (routableEnemiesRoot != null)
            {
                routableEnemiesRoot.GetComponentsInChildren<CharacterActor3D>(false, _extraRoutBuffer);
            }
        }

        private int RoutRemainingEnemies()
        {
            int routed = 0;
            if (encounterCombat != null)
            {
                routed += encounterCombat.RoutEnemiesOfFaction(CharacterBelong.Enemy);
            }

            for (int i = 0; i < _extraRoutBuffer.Count; i++)
            {
                CharacterActor3D actor = _extraRoutBuffer[i];
                if (actor == null || !actor.gameObject.activeSelf || !actor.Actor.IsValid) { continue; }
                if (actor == Knight || actor == purifierActor) { continue; }
                SoACharaDataDic data = GameManager.Data;
                if (data == null || !data.TryGetValue(actor.Actor.Hash, out int index)) { continue; }
                CharacterFlags flags = data.GetCharacterFlagsByIndex(index);
                if ((flags.Belong & CharacterBelong.Enemy) == 0 || flags.IsVanished || !actor.IsAlive) { continue; }
                actor.gameObject.SetActive(false);
                routed++;
            }

            return routed;
        }

        private bool IsPurifierOperating(bool hasZone, Vector3 zonePosition)
        {
            if (purifierActor == null || !purifierActor.isActiveAndEnabled || !purifierActor.IsAlive || !purifierActor.Actor.IsValid)
            {
                return false;
            }
            SoACharaDataDic data = GameManager.Data;
            if (data != null && data.TryGetValue(purifierActor.Actor.Hash, out int index)
                && data.GetCharacterFlagsByIndex(index).IsVanished)
            {
                return false;
            }
            if (!hasZone) { return true; }

            Vector3 position = ResolveActorPosition(purifierActor);
            return (position - zonePosition).sqrMagnitude <= purificationRadius * purificationRadius;
        }

        private bool HasContestedEnemy(Vector3 zonePosition)
        {
            if (encounterCombat != null && encounterCombat.HasLiveEnemyWithin(CharacterBelong.Enemy, zonePosition, contestedRadius))
            {
                return true;
            }
            if (_extraRoutBuffer.Count == 0) { return false; }

            float radiusSq = contestedRadius * contestedRadius;
            for (int i = 0; i < _extraRoutBuffer.Count; i++)
            {
                CharacterActor3D actor = _extraRoutBuffer[i];
                if (actor == null || !actor.gameObject.activeInHierarchy || !actor.IsAlive || !actor.Actor.IsValid) { continue; }
                SoACharaDataDic data = GameManager.Data;
                if (data == null || !data.TryGetValue(actor.Actor.Hash, out int index)) { continue; }
                CharacterFlags flags = data.GetCharacterFlagsByIndex(index);
                if ((flags.Belong & CharacterBelong.Enemy) == 0 || flags.IsVanished) { continue; }
                if ((ResolveActorPosition(actor) - zonePosition).sqrMagnitude <= radiusSq)
                {
                    return true;
                }
            }
            return false;
        }

        private bool IsConfiguredTargetReady(CharacterActor3D target, ActorRef attemptActor)
        {
            if (target == null || target.gameObject.scene != gameObject.scene) { return false; }
            if (IsRunning) { return attemptActor.IsValid; }
            return target.isActiveAndEnabled && target.IsAlive && target.Actor.IsValid;
        }

        private static bool IsAttemptActorAlive(CharacterActor3D target, ActorRef attemptActor)
        {
            if (target == null || !target.isActiveAndEnabled || target.Actor != attemptActor || !target.IsAlive)
            {
                return false;
            }
            SoACharaDataDic data = GameManager.Data;
            if (data == null || !data.TryGetValue(attemptActor.Hash, out int index)) { return false; }
            CharacterFlags flags = data.GetCharacterFlagsByIndex(index);
            return !flags.IsVanished && flags.ActState != ActState.Dead && data.GetCharacterResourcesByIndex(index).currentHp > 0;
        }

        private static Vector3 ResolveActorPosition(CharacterActor3D actor)
        {
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial != null && spatial.TryGetSampled(actor.Actor, out ActorPose3D pose, out _, out _))
            {
                return pose.feet;
            }
            return actor.transform.position;
        }

        private void CaptureFormationSnapshot()
        {
            if (formationRoot == null) { return; }
            int count = formationRoot.childCount;
            _formation = new FormationSnapshot[count];
            for (int i = 0; i < count; i++)
            {
                Transform member = formationRoot.GetChild(i);
                _formation[i] = new FormationSnapshot
                {
                    member = member,
                    localPosition = member.localPosition,
                    localRotation = member.localRotation,
                    wasActive = member.gameObject.activeSelf
                };
            }
        }

        private void RestoreFormationSnapshot()
        {
            if (formationRoot == null || _formation == null) { return; }
            formationRoot.gameObject.SetActive(false);
            for (int i = 0; i < _formation.Length; i++)
            {
                FormationSnapshot snapshot = _formation[i];
                if (snapshot.member == null) { continue; }
                snapshot.member.SetLocalPositionAndRotation(snapshot.localPosition, snapshot.localRotation);
                snapshot.member.gameObject.SetActive(snapshot.wasActive);
            }
            formationRoot.gameObject.SetActive(true);
        }

        private void EnsureLogic()
        {
            if (_logic == null)
            {
                _logic = new TotalWarPurificationLogic(config);
            }
        }

#if UNITY_INCLUDE_TESTS
        internal void ConfigureForTest(
            CharacterActor3D player,
            ChallengeDefinition definition,
            TotalWarPurificationConfig purificationConfig,
            CharacterActor3D source = null,
            CharacterActor3D commander = null,
            CharacterActor3D elite = null,
            CharacterActor3D purifier = null,
            Transform anchor = null,
            EncounterCombat3D combat = null,
            Transform extraEnemiesRoot = null,
            Transform retryFormationRoot = null)
        {
            config = purificationConfig;
            sourceActor = source;
            commanderActor = commander;
            eliteActor = elite;
            purifierActor = purifier;
            purificationAnchor = anchor;
            encounterCombat = combat;
            routableEnemiesRoot = extraEnemiesRoot;
            formationRoot = retryFormationRoot;
            _logic = new TotalWarPurificationLogic(config);
            CaptureFormationSnapshot();
            base.ConfigureForTest(player, definition, EncounterTraits.GroupBattle, autoStart: false);
        }
#endif
    }
}
