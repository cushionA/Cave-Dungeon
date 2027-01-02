using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    [Flags]
    public enum EncounterTraits
    {
        None = 0,
        Boss = 1 << 0,
        GroupBattle = 1 << 1,
    }

    /// <summary>3D遭遇の試行を開始・終了し、集団戦とボス戦の設定を保持する。</summary>
    [DisallowMultipleComponent]
    public partial class EncounterSession3D : MonoBehaviour
    {
        [AutoStaticsCleanup]
        private static readonly HashSet<EncounterSession3D> s_Running = new HashSet<EncounterSession3D>();

        [SerializeField] private CharacterActor3D knight;
        [SerializeField] private ChallengeDefinition challenge;
        [SerializeField] private bool startAutomatically = true;
        [SerializeField] private UnityEvent onCompleted = new UnityEvent();
        [SerializeField] private EncounterTraits traits;
        [SerializeField, Tooltip("設定すると、自動開始は騎士がこの床に立ったときに行う。未設定なら騎士が部屋にいれば始める。")]
        private Collider startGround;

        private readonly ChallengeRunner _runner = new ChallengeRunner();
        private ChallengeDefinition _timeAttack;
        private ActorRef _participant;
        private CharacterActor3D _participantKnight;
        private SaveManager _participantSaves;
        private ulong _participantLoadRevision;
        private bool _waitingForAutomaticStart;

        public EncounterTraits Traits => traits;
        public bool IsBossBattle => (traits & EncounterTraits.Boss) != 0;
        public bool IsGroupBattle => (traits & EncounterTraits.GroupBattle) != 0;
        public bool IsRunning => _runner.State == ChallengeState.Running;
        public ChallengeResult Result
        {
            get
            {
                ChallengeResult result = _runner.GetResult();
                if (_timeAttack != null)
                {
                    result.score = result.state == ChallengeState.Completed
                        ? ChallengeScoreCalculator.CalculateScore(result, _timeAttack) : 0;
                    result.rank = ChallengeScoreCalculator.EvaluateRank(result, _timeAttack);
                }
                return result;
            }
        }
        internal float ElapsedTime => _runner.ElapsedTime;
        internal uint AttemptVersion { get; private set; }
        internal CharacterActor3D ActiveKnight => IsRunning && HasCurrentParticipant() ? Knight : null;

        /// <summary>
        /// 指定したシーン（部屋）で進行中の遭遇があるか。会話やイベントを始めてよいかの判定に使う。
        /// 別の部屋の遭遇は数えない。
        /// </summary>
        public static bool IsRunningIn(Scene room)
        {
            if (!room.IsValid()) { return false; }
            foreach (EncounterSession3D session in s_Running)
            {
                if (session != null && session.IsRunning && session.gameObject.scene == room) { return true; }
            }
            return false;
        }

        internal static bool IsFighting(CharacterActor3D player, bool allowPractice)
        {
            foreach (EncounterSession3D session in s_Running)
            {
                if (session == null || session.ActiveKnight != player) { continue; }
                if (allowPractice && session._timeAttack == null && session.TryGetComponent(out ExpeditionReinforcementDrill3D _)) { continue; }
                return true;
            }
            return false;
        }

        internal static bool IsInTimeAttack(CharacterActor3D player)
        {
            foreach (EncounterSession3D session in s_Running)
            {
                if (session != null && session._timeAttack != null && session.ActiveKnight == player) { return true; }
            }
            return false;
        }

        // 永続側の HUD は、区画の読み直しで作り直されたボスや床を保持しない。
        internal static bool TryGetStreamedBoss(CharacterActor3D player, out BossEncounter3D boss, out Collider floor)
        {
            foreach (EncounterSession3D session in s_Running)
            {
                if (player != null && session != null && session is BossEncounter3D candidate && session.startGround != null
                    && session.gameObject.scene != player.gameObject.scene && session.ActiveKnight == player)
                {
                    boss = candidate;
                    floor = session.startGround;
                    return true;
                }
            }
            boss = null;
            floor = null;
            return false;
        }

        /// <summary>どこかの遭遇が始まった。会話中の部屋で戦闘が始まったら会話を終えるために使う。</summary>
        [AutoStaticsCleanup]
        public static event Action<EncounterSession3D> AnyStarted;

        public event Action Started;
        public event Action<ChallengeState> Ended;

        protected CharacterActor3D Knight => _participantKnight;
        protected bool HasLocalArenaEntry => startAutomatically && startGround != null && knight != null
            && knight.gameObject.scene == gameObject.scene;
        protected void RecordDamage(DamageResult damage, int attackerHash, int defenderHash)
            => _runner.OnDamageDealt(damage, attackerHash, defenderHash);
        protected virtual bool IsObjectiveAvailable => true;
        protected virtual bool CompletesAutomatically => false;
        protected virtual bool HasMetCompletionCondition() => true;
        protected virtual void OnEncounterStarted() { }
        protected virtual void OnEncounterTick(float deltaTime) { }
        protected virtual void OnEncounterEnded(ChallengeState state) { }

        protected void Start()
        {
            if (!startAutomatically || _runner.State != ChallengeState.Ready) { return; }
            _waitingForAutomaticStart = true;
            if (startGround == null && knight != null && knight.gameObject.scene == gameObject.scene) { TryStartEncounter(knight); }
        }

        protected void FixedUpdate()
        {
            if (!IsRunning)
            {
                if (_waitingForAutomaticStart)
                {
                    CharacterActor3D candidate = ResolveKnight();
                    if (candidate == null) { return; }
                    var room = gameObject.scene;
                    Collider ground = candidate.Motor.Ground.Surface;
                    bool entered = startGround != null
                        ? ground == startGround
                        : (candidate == knight && candidate.gameObject.scene == room) || (ground != null && ground.gameObject.scene == room);
                    if (entered)
                    {
                        TryStartEncounter(candidate);
                    }
                }
                return;
            }
            if (!HasCurrentParticipant())
            {
                if (_timeAttack != null && Knight != null && Knight.Actor == _participant && !Knight.IsAlive)
                {
                    _runner.OnPlayerDeath();
                }
                AbortEncounter();
                return;
            }

            _runner.Tick(Time.fixedDeltaTime);
            if (!IsRunning)
            {
                NotifyEnded();
                return;
            }

            OnEncounterTick(Time.fixedDeltaTime);
            if (IsRunning && CompletesAutomatically) { CompleteIfConditionMet(); }
        }

        protected void OnDisable()
        {
            AbortEncounter();
            s_Running.Remove(this);
        }

        protected void OnDestroy() => s_Running.Remove(this);

        public bool TryStartEncounter()
            => TryStartEncounter(ResolveKnight());

        protected bool TryStartEncounter(CharacterActor3D candidate, ChallengeDefinition timeAttack = null)
        {
            SaveManager saves = GameManager.Saves;
            ChallengeDefinition definition = timeAttack != null ? timeAttack : challenge;
            if (IsRunning || !isActiveAndEnabled || definition == null || saves == null || saves.IsApplyingLoad
                || !TryReadKnight(candidate, out ActorRef actor))
            {
                return false;
            }

            _waitingForAutomaticStart = false;
            _participantKnight = candidate;
            _participant = actor;
            _participantSaves = saves;
            _participantLoadRevision = saves.LoadRevision;
            _timeAttack = timeAttack;
            _runner.SetPlayerHash(actor.Hash);
            _runner.Start(definition);
            AttemptVersion++;
            s_Running.Add(this);
            OnEncounterStarted();
            Started?.Invoke();
            AnyStarted?.Invoke(this);
            return true;
        }

        public void CompleteEncounter()
        {
            if (!IsRunning) { return; }
            if (HasCurrentParticipant()) { CompleteIfConditionMet(); }
            else { AbortEncounter(); }
        }

        public void AbortEncounter()
        {
            if (_runner.Abort()) { NotifyEnded(); }
        }

        internal virtual void WithdrawToStart()
        {
            AbortEncounter();
            _waitingForAutomaticStart = startAutomatically && startGround != null;
        }

        private CharacterActor3D ResolveKnight()
        {
            if (knight != null) { return knight; }
            LevelStreamingController streaming = GameManager.LevelStreaming;
            return streaming != null ? streaming.FindPersistentKnight(gameObject.scene) : null;
        }

        private bool HasCurrentParticipant() => _participantSaves != null && ReferenceEquals(_participantSaves, GameManager.Saves)
            && _participantSaves.LoadRevision == _participantLoadRevision
            && TryReadKnight(_participantKnight, out ActorRef actor) && actor == _participant;

        private bool TryReadKnight(CharacterActor3D candidate, out ActorRef actor)
        {
            actor = default;
            Scene room = gameObject.scene;
            if (candidate == null || !candidate.IsAlive || !LevelStreamingController.CanUseExpeditionScene(candidate.gameObject.scene, room)
                || candidate.Body == null || !candidate.Body.enabled || !IsObjectiveAvailable)
            {
                return false;
            }

            actor = candidate.Actor;
            CharacterFlags flags = GameManager.Data.GetFlags(actor.Hash);
            return (flags.Feature & CharacterFeature.Player) != 0 && !flags.IsVanished && flags.ActState != ActState.Dead;
        }

        private void CompleteIfConditionMet()
        {
            if (!HasMetCompletionCondition()) { return; }
            _runner.Complete();
            NotifyEnded();
        }

        private void NotifyEnded()
        {
            ChallengeState state = _runner.State;
            s_Running.Remove(this);
            _participant = default;
            _participantKnight = null;
            _participantSaves = null;
            OnEncounterEnded(state);
            Ended?.Invoke(state);
            if (state == ChallengeState.Completed) { onCompleted.Invoke(); }
        }

#if UNITY_INCLUDE_TESTS
        internal void ConfigureForTest(CharacterActor3D actor, ChallengeDefinition definition,
            EncounterTraits encounterTraits = EncounterTraits.None, bool autoStart = false)
        {
            knight = actor;
            challenge = definition;
            traits = encounterTraits;
            startAutomatically = autoStart;
        }
#endif
    }
}
