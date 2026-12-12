using Game.Runtime;
using UnityEngine;

namespace PixelCrushers.DialogueSystem.SequencerCommands
{
    /// <summary>
    /// 会話で始めたループ中のモーションを終える。書式: <c>MotionStop([subject])</c>（省略時は speaker）。
    /// </summary>
    public class SequencerCommandMotionStop : SequencerCommand
    {
        public void Awake()
        {
            ConversationMotions.Stop(GetSubject(0, speaker));
            Stop();
        }
    }
}
