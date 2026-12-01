using System;
using PixelCrushers.QuestMachine;
using UnityEngine;

namespace Game.Runtime
{
    public sealed class ExpeditionDefeatQuestCondition : QuestCondition
    {
        [SerializeField] private string subjectId;

        public override string GetEditorName() => $"遠征の討伐対象: {subjectId}";

        internal bool IsWaitingFor(string id) => isChecking && !alreadyTrue
            && string.Equals(subjectId, id, StringComparison.Ordinal);
    }
}
