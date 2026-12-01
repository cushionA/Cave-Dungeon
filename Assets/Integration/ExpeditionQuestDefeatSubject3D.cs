using Game.Core;
using PixelCrushers;
using PixelCrushers.QuestMachine;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>討伐条件を、その試行で確定した3D個体の世代に結びつける。</summary>
    [DisallowMultipleComponent]
    public sealed class ExpeditionQuestDefeatSubject3D : MonoBehaviour, IMessageHandler
    {
        [SerializeField] private QuestJournal journal;
        [SerializeField] private Quest quest;
        [SerializeField] private string nodeId;
        [SerializeField] private string subjectId;
        [SerializeField] private CharacterActor3D target;
        [SerializeField] private CharacterFeature requiredFeature = CharacterFeature.Minion;

        private GameEvents _events;
        private SaveManager _saves;
        private SaveManager _attemptSaves;
        private ulong _attemptRevision;
        private ExpeditionDefeatQuestCondition _condition;
        private ActorRef _attemptActor;
        private bool _targetObserved;
        private bool _refreshPending;

        private void OnEnable()
        {
            if (journal == null) { return; }
            MessageSystem.AddListener(this, QuestMachineMessages.QuestStateChangedMessage, string.Empty);
            Connect();
        }

        private void Start() => Connect();

        private void Update()
        {
            if (_refreshPending) { RefreshAttempt(); }
        }

        private void OnDisable()
        {
            MessageSystem.RemoveListener(this, QuestMachineMessages.QuestStateChangedMessage, string.Empty);
            if (_events != null) { _events.OnCharacterDeathResolvedEvent -= OnDeathResolved; }
            if (_saves != null) { _saves.Loaded -= OnSlotLoaded; }
            _events = null;
            _saves = null;
            _refreshPending = false;
        }

        private void Connect()
        {
            if (journal == null || _events != null || GameManager.Events == null) { return; }
            _events = GameManager.Events;
            _saves = GameManager.Saves;
            _events.OnCharacterDeathResolvedEvent += OnDeathResolved;
            _saves.Loaded += OnSlotLoaded;
            RefreshAttempt();
        }

        private bool IsRestoring => _saves.IsApplyingLoad || PixelCrushersSaveSlotBridge.IsRestoring || QuestMachine.isLoadingGame;

        void IMessageHandler.OnMessage(MessageArgs message)
        {
            if (quest != null && message.parameter == StringField.GetStringValue(quest.id))
            {
                RefreshAttempt();
            }
        }

        private void OnSlotLoaded(int _) => RefreshAttempt();

        private void RefreshAttempt()
        {
            if (_saves == null || GameManager.Saves != _saves) { return; }
            _refreshPending = IsRestoring;
            if (_refreshPending) { return; }

            bool newLoad = _attemptSaves != _saves || _attemptRevision != _saves.LoadRevision;
            _attemptSaves = _saves;
            _attemptRevision = _saves.LoadRevision;
            ExpeditionDefeatQuestCondition waiting = FindActiveCondition();
            if (newLoad || !ReferenceEquals(_condition, waiting))
            {
                _condition = waiting;
                _attemptActor = default;
                _targetObserved = false;
            }
            if (_condition == null || _targetObserved || target == null) { return; }

            ActorRef actor = target.Actor;
            _refreshPending = !actor.IsValid;
            if (_refreshPending) { return; }

            _targetObserved = true;
            if (target.IsAlive && IsMatchingTarget(actor)) { _attemptActor = actor; }
        }

        private ExpeditionDefeatQuestCondition FindActiveCondition()
        {
            if (journal == null || !journal.isActiveAndEnabled || quest == null || StringField.IsNullOrEmpty(quest.id)
                || string.IsNullOrWhiteSpace(nodeId) || string.IsNullOrWhiteSpace(subjectId)) { return null; }
            Quest current = journal.FindQuest(quest.id);
            if (current == null || current.GetState() != QuestState.Active) { return null; }
            QuestNode node = current.GetNode(nodeId);
            if (node?.GetState() != QuestNodeState.Active || node.conditionSet?.conditionList == null) { return null; }

            ExpeditionDefeatQuestCondition found = null;
            foreach (QuestCondition condition in node.conditionSet.conditionList)
            {
                if (condition is not ExpeditionDefeatQuestCondition candidate || !candidate.IsWaitingFor(subjectId)) { continue; }
                if (found != null) { return null; }
                found = candidate;
            }
            return found;
        }

        private bool IsMatchingTarget(ActorRef actor)
        {
            if (target == null || !target.isActiveAndEnabled || target.gameObject.scene != gameObject.scene
                || target.Actor != actor || !GameManager.Actors.IsCurrent(actor) || requiredFeature == 0) { return false; }
            CharacterFlags flags = GameManager.Data.GetFlags(actor.Hash);
            return (flags.Belong & CharacterBelong.Enemy) != 0 && (flags.Feature & requiredFeature) == requiredFeature;
        }

        private void OnDeathResolved(ActorDeathEvent death)
        {
            if (_saves == null || GameManager.Saves != _saves || IsRestoring || _attemptSaves != _saves
                || _attemptRevision != _saves.LoadRevision || !_attemptActor.IsValid || death.Dead != _attemptActor
                || !IsMatchingTarget(death.Dead) || _condition == null || _condition != FindActiveCondition()) { return; }
            int hash = death.Dead.Hash;
            if (GameManager.Data.GetFlags(hash).ActState != ActState.Dead || GameManager.Data.GetVitals(hash).currentHp > 0) { return; }

            _attemptActor = default;
            _condition.SetTrue();
        }
    }
}
