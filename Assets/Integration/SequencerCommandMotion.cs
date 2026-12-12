using Game.Runtime;
using UnityEngine;

namespace PixelCrushers.DialogueSystem.SequencerCommands
{
    /// <summary>
    /// 会話の演出指定から、キャラのモーション一覧の名前でモーションを再生する。
    /// 書式: <c>Motion(name[, subject[, wait]])</c>。subject は speaker / listener / GameObject 名（省略時は speaker）。
    /// wait を付けると、時間で終わるモーションの終わりまで台詞を送らない。見つからないときは記録だけ残して続ける。
    /// </summary>
    public class SequencerCommandMotion : SequencerCommand
    {
        private const string k_WaitKeyword = "wait";

        private long _instanceId;

        public void Awake()
        {
            string motionName = GetParameter(0);
            Transform subject = GetSubject(1, speaker);
            bool wait = string.Equals(GetParameter(2), k_WaitKeyword, System.StringComparison.OrdinalIgnoreCase);

            ConversationMotions.PlayResult result =
                ConversationMotions.Play(subject, motionName, out _instanceId, out bool isLoop);
            if (result != ConversationMotions.PlayResult.Started)
            {
                Debug.LogWarning($"[Dialogue] Motion({motionName}) を {DescribeSubject(subject)} で再生できません: {result}", subject);
                Stop();
                return;
            }
            if (!wait || isLoop)
            {
                // ループは止めるまで終わらないため、wait を付けても待たない。
                Stop();
            }
        }

        public void Update()
        {
            if (!ConversationMotions.IsPlaying(_instanceId)) { Stop(); }
        }

        private static string DescribeSubject(Transform subject) => subject != null ? subject.name : "(対象なし)";
    }
}
