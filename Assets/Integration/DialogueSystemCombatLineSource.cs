using PixelCrushers.DialogueSystem;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>操作を止めない台詞の文章を、Dialogue System のデータベースから引く。</summary>
    public sealed class DialogueSystemCombatLineSource : ICombatLineSource
    {
        private const string k_DisplayNameField = "Display Name";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register() => CombatLineDisplay3D.SetSource(new DialogueSystemCombatLineSource());

        public bool TryResolve(string conversation, int entryId, out string speaker, out string text)
        {
            speaker = string.Empty;
            text = string.Empty;
            if (string.IsNullOrEmpty(conversation) || !DialogueManager.hasInstance) { return false; }
            DialogueDatabase database = DialogueManager.masterDatabase;
            Conversation found = database != null ? database.GetConversation(conversation) : null;
            DialogueEntry entry = found != null ? found.GetDialogueEntry(entryId) : null;
            if (entry == null) { return false; }

            // 会話と同じく [var=...] や [lua(...)] を置き換え、強調タグを変換する。currentDialogueText は現在の言語の文章。
            text = FormattedText.Parse(entry.currentDialogueText, database.emphasisSettings).text;
            Actor actor = database.GetActor(entry.ActorID);
            if (actor != null)
            {
                string displayName = actor.LookupValue(k_DisplayNameField);
                speaker = string.IsNullOrEmpty(displayName) ? actor.Name : displayName;
            }
            return !string.IsNullOrEmpty(text);
        }
    }
}
