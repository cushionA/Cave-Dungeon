using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Game.Core;
using PixelCrushers.DialogueSystem;

namespace Game.Runtime
{
    /// <summary>
    /// Pixel Crushers Dialogue Systemとゲームシステムのブリッジ。
    /// Dialogue Systemのイベントをゲーム内フラグ・ステートに接続する。
    /// Lua登録でゲームデータをDialogue Systemから参照可能にする。
    /// </summary>
    public class DialogueSystemBridge : MonoBehaviour
    {
        [SerializeField] private CharacterActor3D player3D;

        private readonly List<int> _actorHashes = new List<int>();
        private DialogueSystemController _controller;
        private IsDialogueEntryValidDelegate _previousEntryCheck;
        private System.IDisposable _conversationInput;
        private bool _inConversation;
        private Scene _conversationRoom;
        private GameEvents _conversationEvents;
        private ActorRef _speaker;

        // 互いの方を向かせない近さ（m の2乗）。重なっていると向きが定まらない。
        private const float k_MinFacingDistanceSqr = 0.01f;

        private void OnEnable()
        {
            // Lua関数登録: Dialogue Systemの会話条件からゲームデータを参照
            Lua.RegisterFunction("GetPlayerHP", this,
                SymbolExtensions.GetMethodInfo(() => GetPlayerHP()));
            Lua.RegisterFunction("GetPlayerMP", this,
                SymbolExtensions.GetMethodInfo(() => GetPlayerMP()));
            Lua.RegisterFunction("IsCharacterAlive", this,
                SymbolExtensions.GetMethodInfo(() => IsCharacterAlive(string.Empty)));
            Lua.RegisterFunction("GetFlagValue", this,
                SymbolExtensions.GetMethodInfo(() => GetFlagValue(string.Empty)));
            Lua.RegisterFunction("SetFlagValue", this,
                SymbolExtensions.GetMethodInfo(() => SetFlagValue(string.Empty, 0)));

            if (player3D != null)
            {
                player3D.InventoryPickupFull += OnInventoryPickupFull;
                player3D.InventoryPickupAlreadyOwned += OnInventoryPickupAlreadyOwned;
            }

            EncounterSession3D.AnyStarted += OnEncounterStarted;

            // 会話イベントコールバック
            _controller = GetComponent<DialogueSystemController>();
            if (_controller == null) { _controller = DialogueManager.instance; }
            if (_controller != null)
            {
                _previousEntryCheck = _controller.isDialogueEntryValid;
                _controller.isDialogueEntryValid = CanSelectEntry;
                _controller.conversationStarted += OnConversationStarted;
                _controller.conversationEnded += OnConversationEnded;
            }
        }

        private void OnDisable()
        {
            if (player3D != null)
            {
                player3D.InventoryPickupFull -= OnInventoryPickupFull;
                player3D.InventoryPickupAlreadyOwned -= OnInventoryPickupAlreadyOwned;
            }
            EncounterSession3D.AnyStarted -= OnEncounterStarted;

            // Lua関数解除
            Lua.UnregisterFunction("GetPlayerHP");
            Lua.UnregisterFunction("GetPlayerMP");
            Lua.UnregisterFunction("IsCharacterAlive");
            Lua.UnregisterFunction("GetFlagValue");
            Lua.UnregisterFunction("SetFlagValue");

            if (_controller != null)
            {
                if (_controller.isDialogueEntryValid == CanSelectEntry)
                {
                    _controller.isDialogueEntryValid = _previousEntryCheck;
                }
                _controller.conversationStarted -= OnConversationStarted;
                _controller.conversationEnded -= OnConversationEnded;
            }
            _controller = null;
            EndConversation();
        }

        private void OnInventoryPickupFull() => _controller?.ShowAlert("所持品に空きがありません。");
        private void OnInventoryPickupAlreadyOwned() => _controller?.ShowAlert("すでに所持しています。");

        // 開始通知の中で停止すると、Dialogue System が破棄した会話の最初の台詞へ進もうとする。
        // 最初の候補を評価する段階で同室の戦闘を確認し、開始そのものを抑止する。
        private bool CanSelectEntry(DialogueEntry entry)
        {
            if (_controller != null && (player3D == null || _controller.currentActor == player3D.transform))
            {
                Transform other = _controller.currentConversant;
                if (other != null && EncounterSession3D.IsRunningIn(other.gameObject.scene)) { return false; }
            }
            return _previousEntryCheck == null || _previousEntryCheck(entry);
        }

        private void OnConversationStarted(Transform actor)
        {
            if (_inConversation || (player3D != null && actor != player3D.transform)) { return; }
            Transform conversant = DialogueManager.currentConversant;
            _inConversation = true;
            _conversationRoom = conversant != null ? conversant.gameObject.scene : default;
            ConversationState.Begin();
            if (player3D != null)
            {
                _speaker = player3D.Actor;
                _conversationEvents = GameManager.Events;
                _conversationEvents.OnCharacterDeathResolvedEvent += OnDeath;
                SceneManager.activeSceneChanged += OnSceneChanged;
                SceneManager.sceneUnloaded += OnRoomUnloaded;
                _conversationInput = player3D.GetComponent<PlayerCharacterInput3D>()?.SuspendGameplayForMenu();
            }
            // イベント中の会話では、立ち位置と向きを Timeline の演出に任せる。
            if (!ExpeditionEventConversation3D.IsConversationActive) { FaceEachOther(actor, conversant); }
#if UNITY_EDITOR
            Debug.Log($"[Dialogue] Conversation started with {(actor != null ? actor.name : "(none)")}");
#endif
        }

        private void OnConversationEnded(Transform actor)
        {
            if (player3D != null && actor != player3D.transform) { return; }
            EndConversation();
#if UNITY_EDITOR
            Debug.Log($"[Dialogue] Conversation ended with {(actor != null ? actor.name : "(none)")}");
#endif
        }

        private void OnEncounterStarted(EncounterSession3D session)
        {
            // 会話中は騎士の操作を止めているため、同じ部屋で戦闘が始まったら会話を終えて操作を戻す。
            if (!_inConversation || _controller == null || session == null
                || session.gameObject.scene != _conversationRoom) { return; }
            StopConversation();
        }

        private void OnDeath(ActorDeathEvent death)
        {
            if (death.Dead == _speaker) { StopConversation(); }
        }

        private void OnSceneChanged(Scene previous, Scene next)
        {
            if (previous == _conversationRoom || (player3D != null && previous == player3D.gameObject.scene))
            {
                StopConversation();
            }
        }

        private void OnRoomUnloaded(Scene scene)
        {
            if (scene == _conversationRoom) { StopConversation(); }
        }

        private void StopConversation()
        {
            if (_controller != null) { _controller.StopConversation(); }
            EndConversation();
        }

        private void EndConversation()
        {
            if (!_inConversation) { return; }
            _inConversation = false;
            if (_conversationEvents != null)
            {
                _conversationEvents.OnCharacterDeathResolvedEvent -= OnDeath;
                _conversationEvents = null;
                SceneManager.activeSceneChanged -= OnSceneChanged;
                SceneManager.sceneUnloaded -= OnRoomUnloaded;
            }
            _conversationRoom = default;
            ConversationMotions.StopAll();
            ConversationState.End();
            _conversationInput?.Dispose();
            _conversationInput = null;
        }

        /// <summary>会話の両者がキャラなら、水平方向で互いの方を向かせる。</summary>
        private static void FaceEachOther(Transform first, Transform second)
        {
            CharacterActor3D firstActor = first != null ? first.GetComponentInParent<CharacterActor3D>() : null;
            CharacterActor3D secondActor = second != null ? second.GetComponentInParent<CharacterActor3D>() : null;
            if (firstActor == null || secondActor == null || firstActor == secondActor) { return; }
            FaceTowards(firstActor.transform, secondActor.transform.position);
            FaceTowards(secondActor.transform, firstActor.transform.position);
        }

        private static void FaceTowards(Transform self, Vector3 target)
        {
            Vector3 direction = target - self.position;
            direction.y = 0f;
            if (direction.sqrMagnitude < k_MinFacingDistanceSqr) { return; }
            self.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }

        // === Lua関数 ===

        public double GetPlayerHP()
        {
            if (GameManager.Data == null)
            {
                return 0;
            }

            int playerHash = GetPlayerHash();
            if (playerHash == 0 || !GameManager.Data.TryGetValue(playerHash, out int _))
            {
                return 0;
            }

            return GameManager.Data.GetVitals(playerHash).currentHp;
        }

        public double GetPlayerMP()
        {
            if (GameManager.Data == null)
            {
                return 0;
            }

            int playerHash = GetPlayerHash();
            if (playerHash == 0 || !GameManager.Data.TryGetValue(playerHash, out int _))
            {
                return 0;
            }

            return GameManager.Data.GetVitals(playerHash).currentMp;
        }

        private int GetPlayerHash() => player3D != null ? player3D.Actor.Hash : 0;

        public bool IsCharacterAlive(string characterName)
        {
            SoACharaDataDic actors = GameManager.Data;
            if (actors == null || string.IsNullOrEmpty(characterName)) { return false; }
            _actorHashes.Clear();
            actors.GetAllHashes(_actorHashes);
            foreach (int hash in _actorHashes)
            {
                if (actors.GetManaged(hash) is CharacterActor3D actor
                    && actor.DefinitionName == characterName && actor.IsAlive)
                {
                    return true;
                }
            }
            return false;
        }

        public double GetFlagValue(string flagName)
        {
            // フラグシステム実装時に接続
            return DialogueLua.GetVariable(flagName).asFloat;
        }

        public void SetFlagValue(string flagName, double value)
        {
            // Dialogue System側とゲーム側の両方に設定
            DialogueLua.SetVariable(flagName, value);
        }
    }
}
