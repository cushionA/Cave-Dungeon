using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Game.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PixelCrushers;
using PixelCrushers.DialogueSystem;
using PixelCrushers.QuestMachine;
using UnityEngine;
using JournalQuestState = PixelCrushers.QuestMachine.QuestState;

namespace Game.Runtime
{
    /// <summary>Quest Machine と Dialogue System のスナップショットをゲーム本体のスロットへ保存する。</summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class PixelCrushersSaveSlotBridge : MonoBehaviour, IResetOnNextPlaythrough,
        ISaveableLoadPreflight, ISaveableWithLoadRollback, ISaveableWithDetachedJson, IExpeditionQuestJournalSource
    {
        public const string k_SaveId = SaveManager.k_StorySaveId;
        private const int k_Version = 1;

        [SerializeField, Tooltip("保存する Quest Journal。Include In Saved Game Data を有効にする。")]
        private QuestJournal questJournal;

        [SerializeField, Tooltip("会話の Lua 変数なども同じスロットに保存するときに指定する。")]
        private DialogueSystemSaver dialogueSystemSaver;

        [Serializable]
        private sealed class Snapshot
        {
            public int version;
            public string questJournal;
            public string dialogue;
        }

        private sealed class StoryHandoff
        {
            public readonly Snapshot snapshot = new Snapshot();
            public ulong revision;
            public int slot;
            public WeakReference<QuestJournal> journal;
            public WeakReference<DialogueSystemSaver> dialogue;
        }

        private SaveManager _saves;
        private bool _quitting;
        private SaveManager _observedSaveManager;
        private ulong _observedLoadRevision;
        private int _observedSlot;
        private Coroutine _initialization;
        private bool _started;
        private static int _restoreDepth;
        private static ulong _journalLoadRevision;
        private static ConditionalWeakTable<SaveManager, StoryHandoff> _handoffs = new();

        public string SaveId => k_SaveId;
        internal static bool IsRestoring => _restoreDepth != 0;

        public bool CanReadQuestJournal => isActiveAndEnabled && _saves != null && _saves == GameManager.Saves
            && !_saves.IsApplyingLoad && !QuestMachine.isLoadingGame && questJournal != null
            && questJournal.isActiveAndEnabled && questJournal.gameObject.scene == gameObject.scene;

        bool IExpeditionQuestJournalSource.HasCompletedQuest(string questId)
        {
            if (!CanReadQuestJournal) { return false; }
            Quest quest = questJournal.FindQuest(questId);
            return quest != null && quest.GetState() == JournalQuestState.Successful;
        }

        bool IExpeditionQuestJournalSource.TryReadQuestJournal(List<(string title, bool completed)> quests)
        {
            if (!CanReadQuestJournal) { return false; }

            foreach (Quest quest in questJournal.questList)
            {
                if (quest == null) { continue; }
                JournalQuestState state = quest.GetState();
                if (state != JournalQuestState.Active && state != JournalQuestState.Successful) { continue; }
                string title = StringField.GetStringValue(quest.title);
                if (!string.IsNullOrWhiteSpace(title)) { quests.Add((title, state == JournalQuestState.Successful)); }
            }
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            _restoreDepth = 0;
            _journalLoadRevision = 0;
            _handoffs = new ConditionalWeakTable<SaveManager, StoryHandoff>();
        }

        private void OnEnable()
        {
            ExpeditionQuestJournalSources.Register(this);
            UseGameSlots(questJournal);
            UseGameSlots(dialogueSystemSaver);
            if (_started && GameManager.Saves?.IsApplyingLoad != true) { Register(); }
            else { _initialization = StartCoroutine(RegisterAfterJournalStartup()); }
        }

        private IEnumerator RegisterAfterJournalStartup()
        {
            // QuestListContainer.Start はリストを作り直し、その初期化をさらにフレーム末尾へ送る。
            yield return null;
            _initialization = null;
            _started = true;
            Register();
        }

        private void Register()
        {
            SaveManager saves = GameManager.Saves;
            if (saves == null || _saves == saves || saves.IsApplyingLoad
                || (questJournal == null && dialogueSystemSaver == null)) { return; }

            // RecordData also runs during scene teardown, when the vendor cannot safely create its serializer.
            _ = SaveSystem.serializer;
            saves.Register(this);
            _saves = saves;
            saves.Loaded += ObserveLoad;
            bool restoreLoadedSlot = !ObservesStory(saves) && saves.LastLoadedSlot != null;
            try
            {
                RestoreRegisteredStory(saves, restoreLoadedSlot);
                ObserveLoad(saves.ActiveSlotIndex);
            }
            catch (Exception exception) when (exception is FormatException or InvalidOperationException)
            {
                Debug.LogError($"{k_SaveId} の起動時復元に失敗しました (slot={StorySlot(saves)}): {exception.Message}", this);
            }
        }

        private void RestoreRegisteredStory(SaveManager saves, bool restoreLoadedSlot)
        {
            if (_handoffs.TryGetValue(saves, out StoryHandoff handoff) && MatchesStory(handoff, saves))
            {
                bool restoreJournal = NeedsRestore(questJournal, handoff.journal, restoreLoadedSlot);
                bool restoreDialogue = NeedsRestore(dialogueSystemSaver, handoff.dialogue, restoreLoadedSlot);
                if (restoreJournal || restoreDialogue)
                {
                    bool needsLoadedSnapshot = restoreJournal && handoff.journal == null
                        || restoreDialogue && handoff.dialogue == null;
                    Snapshot loaded = needsLoadedSnapshot ? ReadLoadedSnapshot(saves) : null;
                    Restore(new Snapshot
                    {
                        questJournal = handoff.journal != null ? handoff.snapshot.questJournal : loaded?.questJournal,
                        dialogue = handoff.dialogue != null ? handoff.snapshot.dialogue : loaded?.dialogue,
                    }, restoreJournal, restoreDialogue);
                }
            }
            else if (restoreLoadedSlot) { Restore(ReadLoadedSnapshot(saves)); }
        }

        private static bool NeedsRestore<T>(T target, WeakReference<T> previous, bool restoreLoadedSlot) where T : UnityEngine.Object
        {
            return target != null && (previous == null ? restoreLoadedSlot
                : !previous.TryGetTarget(out T prior) || !ReferenceEquals(target, prior));
        }

        private static Snapshot ReadLoadedSnapshot(SaveManager saves)
        {
            return saves.LastLoadedSlot.entries.TryGetValue(k_SaveId, out object data) ? ReadSnapshot(data) : null;
        }

        private void ObserveLoad(int _)
        {
            if (_saves == null) { return; }
            _observedSaveManager = _saves;
            _observedLoadRevision = _saves.LoadRevision;
            _observedSlot = StorySlot(_saves);
        }

        // 保存先だけの変更は、現在再生しているストーリーの読込とは異なる。
        private static int StorySlot(SaveManager saves) => saves.LastLoadedSlot?.slotIndex ?? saves.ActiveSlotIndex;

        private bool ObservesStory(SaveManager saves) => _observedSaveManager == saves
            && _observedLoadRevision == saves.LoadRevision && _observedSlot == StorySlot(saves);

        private static bool MatchesStory(StoryHandoff handoff, SaveManager saves) => handoff.revision == saves.LoadRevision
            && handoff.slot == StorySlot(saves);

        private void OnApplicationQuit() => _quitting = true;

        private void OnDisable()
        {
            ExpeditionQuestJournalSources.Unregister(this);
            if (_initialization != null)
            {
                StopCoroutine(_initialization);
                _initialization = null;
            }
            if (_saves == null) { return; }
            SaveManager saves = _saves;
            try { RememberLiveStory(saves); }
            finally
            {
                saves.Loaded -= ObserveLoad;
                saves.Unregister(this);
                _saves = null;
            }
        }

        private void RememberLiveStory(SaveManager saves)
        {
            if (_quitting || GameManager.Saves != saves || IsRestoring || saves.IsApplyingLoad || !ObservesStory(saves)) { return; }
            Snapshot live = CaptureSnapshot();
            if (!_handoffs.TryGetValue(saves, out StoryHandoff handoff) || !MatchesStory(handoff, saves))
            {
                _handoffs.Remove(saves);
                handoff = new StoryHandoff { revision = saves.LoadRevision, slot = StorySlot(saves) };
                _handoffs.Add(saves, handoff);
            }
            if (questJournal != null)
            {
                handoff.snapshot.questJournal = live.questJournal;
                handoff.journal = new WeakReference<QuestJournal>(questJournal);
            }
            if (dialogueSystemSaver != null)
            {
                handoff.snapshot.dialogue = live.dialogue;
                handoff.dialogue = new WeakReference<DialogueSystemSaver>(dialogueSystemSaver);
            }
        }

        private static void UseGameSlots(Saver saver)
        {
            if (saver == null) { return; }
            saver.restoreStateOnStart = false;
            SaveSystem.UnregisterSaver(saver);
        }

        object ISaveable.Serialize() => TryGetUnrestoredStory(out object unresolved)
            ? unresolved : JsonUtility.ToJson(CaptureSnapshot());

        bool ISaveableWithDetachedJson.TryCaptureAutosaveJson(out object snapshot)
        {
            snapshot = null;
            if (TryGetUnrestoredStory(out _)) { return false; }
            // RecordData reads the live vendor objects here. Only the two immutable strings and version
            // are handed to the worker, using the same JSON format as manual saves.
            snapshot = CaptureSnapshot();
            return true;
        }

        private bool TryGetUnrestoredStory(out object unresolved)
        {
            unresolved = null;
            return _saves != null && !ObservesStory(_saves) && _saves.LastLoadedSlot != null
                && _saves.LastLoadedSlot.entries.TryGetValue(k_SaveId, out unresolved);
        }

        private Snapshot CaptureSnapshot() => new Snapshot
        {
            version = k_Version,
            questJournal = questJournal != null ? questJournal.RecordData() : null,
            dialogue = dialogueSystemSaver != null ? dialogueSystemSaver.RecordData() : null,
        };

        void ISaveable.Deserialize(object data) => Restore(ReadSnapshot(data));

        void ISaveableWithMissingEntry.RestoreMissingEntry() => Restore(null);

        void ISaveableLoadPreflight.ValidateLoad(object data) => RequireJournalConfiguration(ReadSnapshot(data), true);

        object ISaveableWithLoadRollback.CaptureLoadRollback() => CaptureSnapshot();

        void ISaveableWithLoadRollback.RestoreLoadRollback(object snapshot) => Restore((Snapshot)snapshot);

        private static Snapshot ReadSnapshot(object data)
        {
            if (data is not string text || string.IsNullOrWhiteSpace(text))
            {
                throw new FormatException($"{k_SaveId} の JSON が無効です。");
            }
            JObject json;
            try
            {
                json = JObject.Parse(text, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            }
            catch (JsonException exception)
            {
                throw new FormatException($"{k_SaveId} の JSON が無効です。", exception);
            }
            if (!JToken.DeepEquals(json[nameof(Snapshot.version)], new JValue(k_Version)))
            {
                throw new FormatException($"{k_SaveId} の保存バージョンは未対応です。");
            }
            return new Snapshot
            {
                version = k_Version,
                questJournal = ReadSnapshotField(json, nameof(Snapshot.questJournal)),
                dialogue = ReadSnapshotField(json, nameof(Snapshot.dialogue)),
            };
        }

        private static string ReadSnapshotField(JObject json, string fieldName)
        {
            JToken field = json[fieldName];
            if (field?.Type is not (JTokenType.String or JTokenType.Null))
            {
                throw new FormatException($"{k_SaveId} の JSON 項目 {fieldName} が無効です。");
            }
            return (string)field;
        }

        private QuestMachineConfiguration RequireJournalConfiguration(Snapshot snapshot, bool restoreJournal)
        {
            if (!restoreJournal || questJournal == null || string.IsNullOrEmpty(snapshot?.questJournal)) { return null; }
            QuestMachineConfiguration configuration = QuestMachineConfiguration.instance;
            if (configuration == null || !configuration.isActiveAndEnabled)
            {
                throw new InvalidOperationException($"{k_SaveId} の Quest Journal の復元には有効な Quest Machine Configuration が必要です。");
            }
            return configuration;
        }

        private void Restore(Snapshot snapshot, bool restoreJournal = true, bool restoreDialogue = true)
        {
            QuestMachineConfiguration configuration = RequireJournalConfiguration(snapshot, restoreJournal);
            _restoreDepth++;
            try
            {
                // クエストの条件や UI が復元中に参照する Lua 状態を先に戻す。
                if (restoreDialogue && dialogueSystemSaver != null)
                {
                    if (string.IsNullOrEmpty(snapshot?.dialogue)) { dialogueSystemSaver.OnRestartGame(); }
                    else
                    {
                        DialogueManager.StopAllConversations();
                        dialogueSystemSaver.ApplyData(snapshot.dialogue);
                    }
                }
                if (!restoreJournal || questJournal == null) { return; }
                if (string.IsNullOrEmpty(snapshot?.questJournal))
                {
                    // ベンダーはフレーム末尾に実行する初期化にもこの状態を引き継ぐ。
                    bool wasLoading = QuestMachine.isLoadingGame;
                    QuestMachine.isLoadingGame = true;
                    try
                    {
                        questJournal.ResetToOriginalState();
                        questJournal.RepaintUIs();
                    }
                    finally { QuestMachine.isLoadingGame = wasLoading; }
                }
                else { ApplyJournal(snapshot.questJournal, configuration); }
            }
            finally { _restoreDepth--; }
        }

        private void ApplyJournal(string data, QuestMachineConfiguration configuration)
        {
            ulong revision = ++_journalLoadRevision;
            try { questJournal.ApplyData(data); }
            finally { ReleaseInterruptedJournalLoad(configuration, revision); }
        }

        private static async void ReleaseInterruptedJournalLoad(QuestMachineConfiguration configuration, ulong revision)
        {
            // Quest Machine 自身が2フレームかけて復元を終える。退場時は両管理者が消えるため PlayerLoop で待つ。
            CancellationToken exit = Application.exitCancellationToken;
            try
            {
                for (int frame = 0; frame < 3; frame++) { await Awaitable.NextFrameAsync(exit); }
            }
            catch (OperationCanceledException) when (exit.IsCancellationRequested) { return; }
            if (_journalLoadRevision != revision || (configuration != null && configuration.gameObject.activeInHierarchy))
            {
                return;
            }
            QuestMachine.isLoadingGame = false;
            MessageSystem.allowReceiveSameFrameAdded = true;
        }
    }
}
