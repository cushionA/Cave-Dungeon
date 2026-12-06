using System.Collections.Generic;
using UnityEngine;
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
        private System.IDisposable _conversationInput;
        private float _timeScaleBeforeConversation;
        private bool _pausedForConversation;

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

            // 会話イベントコールバック
            _controller = GetComponent<DialogueSystemController>();
            if (_controller == null) { _controller = DialogueManager.instance; }
            if (_controller != null)
            {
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
            // Lua関数解除
            Lua.UnregisterFunction("GetPlayerHP");
            Lua.UnregisterFunction("GetPlayerMP");
            Lua.UnregisterFunction("IsCharacterAlive");
            Lua.UnregisterFunction("GetFlagValue");
            Lua.UnregisterFunction("SetFlagValue");

            if (_controller != null)
            {
                _controller.conversationStarted -= OnConversationStarted;
                _controller.conversationEnded -= OnConversationEnded;
            }
            _controller = null;
            RestoreConversationTime();
        }

        private void OnInventoryPickupFull() => _controller?.ShowAlert("所持品に空きがありません。");
        private void OnInventoryPickupAlreadyOwned() => _controller?.ShowAlert("すでに所持しています。");

        private void OnConversationStarted(Transform actor)
        {
            if (_pausedForConversation || (player3D != null && actor != player3D.transform)) { return; }
            _timeScaleBeforeConversation = Time.timeScale;
            _pausedForConversation = true;
            if (player3D != null)
            {
                _conversationInput = player3D.GetComponent<PlayerCharacterInput3D>()?.SuspendGameplayForMenu();
            }
            Time.timeScale = 0f;
#if UNITY_EDITOR
            Debug.Log($"[Dialogue] Conversation started with {actor?.name}");
#endif
        }

        private void OnConversationEnded(Transform actor)
        {
            if (player3D != null && actor != player3D.transform) { return; }
            RestoreConversationTime();
#if UNITY_EDITOR
            Debug.Log($"[Dialogue] Conversation ended with {actor?.name}");
#endif
        }

        private void RestoreConversationTime()
        {
            if (!_pausedForConversation) { return; }
            _pausedForConversation = false;
            Time.timeScale = _timeScaleBeforeConversation;
            _conversationInput?.Dispose();
            _conversationInput = null;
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
