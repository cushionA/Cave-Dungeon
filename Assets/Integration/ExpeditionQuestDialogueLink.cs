using System.Collections.Generic;
using PixelCrushers.DialogueSystem;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Scripting;

namespace Game.Runtime
{
    /// <summary>Dialogue System の会話相手と依頼を結びつける。</summary>
    [DisallowMultipleComponent]
    public sealed partial class ExpeditionQuestDialogueLink : MonoBehaviour
    {
        [SerializeField] private ExpeditionQuestGiver questGiver;
        [SerializeField] private Transform questConversant;

        [AutoStaticsCleanup]
        private static readonly List<ExpeditionQuestDialogueLink> s_activeLinks = new List<ExpeditionQuestDialogueLink>();

        private void OnEnable()
        {
            if (questGiver == null) { return; }

            s_activeLinks.Add(this);
            if (s_activeLinks.Count != 1) { return; }

            Lua.RegisterFunction(nameof(ExpeditionQuestStage), null,
                SymbolExtensions.GetMethodInfo(() => ExpeditionQuestStage()));
            Lua.RegisterFunction(nameof(ExpeditionAcceptQuest), null,
                SymbolExtensions.GetMethodInfo(() => ExpeditionAcceptQuest()));
            Lua.RegisterFunction(nameof(ExpeditionReportQuest), null,
                SymbolExtensions.GetMethodInfo(() => ExpeditionReportQuest()));
        }

        private void OnDisable()
        {
            if (!s_activeLinks.Remove(this) || s_activeLinks.Count != 0) { return; }

            Lua.UnregisterFunction(nameof(ExpeditionQuestStage));
            Lua.UnregisterFunction(nameof(ExpeditionAcceptQuest));
            Lua.UnregisterFunction(nameof(ExpeditionReportQuest));
        }

        [Preserve]
        public static double ExpeditionQuestStage()
        {
            ExpeditionQuestGiver quest = ResolveQuest(DialogueManager.currentConversant);
            return quest != null ? quest.Stage : -1;
        }

        [Preserve]
        public static bool ExpeditionAcceptQuest()
        {
            if (!DialogueManager.isConversationActive) { return false; }
            ExpeditionQuestGiver quest = ResolveQuest(DialogueManager.instance.activeConversation?.conversant);
            return quest != null && quest.TryAccept();
        }

        [Preserve]
        public static bool ExpeditionReportQuest()
        {
            if (!DialogueManager.isConversationActive) { return false; }
            ExpeditionQuestGiver quest = ResolveQuest(DialogueManager.instance.activeConversation?.conversant);
            return quest != null && quest.TryReport();
        }

        private static ExpeditionQuestGiver ResolveQuest(Transform conversant)
        {
            if (conversant == null) { return null; }
            ExpeditionQuestGiver matchedGiver = null;
            foreach (ExpeditionQuestDialogueLink link in s_activeLinks)
            {
                Transform expected = link.questConversant != null ? link.questConversant : link.transform;
                if (expected != conversant || link.questGiver == null || !link.questGiver.isActiveAndEnabled) { continue; }
                if (matchedGiver != null) { return null; }
                matchedGiver = link.questGiver;
            }
            return matchedGiver;
        }
    }
}
