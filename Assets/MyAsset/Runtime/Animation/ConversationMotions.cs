using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>
    /// 会話から名前で指定したモーションを再生し、会話の終了時にループ中のものを終える。
    /// 再生はキャラのモーション一覧から引いた定義を共通の行動実行へ渡す。
    /// </summary>
    public static class ConversationMotions
    {
        public enum PlayResult : byte
        {
            Started = ScriptedMotionTracker.PlayResult.Started,
            MissingActor = ScriptedMotionTracker.PlayResult.MissingActor,
            MissingMotion = ScriptedMotionTracker.PlayResult.MissingMotion,
            Rejected = ScriptedMotionTracker.PlayResult.Rejected,
        }

        // ResetStatics では再生中のモーションに触れず記録だけを消す。
        [NoAutoStaticsCleanup]
        private static readonly ScriptedMotionTracker s_Tracker = new ScriptedMotionTracker();

        /// <summary>現在の会話で始め、まだ実行中のモーションの数。</summary>
        public static int ActiveCount => s_Tracker.ActiveCount;

        /// <summary>subject のキャラの一覧から motionName を引いて再生する。</summary>
        public static PlayResult Play(Transform subject, string motionName, out long instanceId, out bool isLoop)
        {
            instanceId = 0;
            isLoop = false;
            if (!TryResolveActor(subject, out CharacterActor3D actor)) { return PlayResult.MissingActor; }
            return (PlayResult)s_Tracker.Play(actor, motionName, out instanceId, out isLoop);
        }

        /// <summary>モーションの実行がまだ続いているか。</summary>
        public static bool IsPlaying(long instanceId) => ScriptedMotionTracker.IsPlaying(instanceId);

        /// <summary>subject のキャラが現在の会話で始めたループ中のモーションを終える。終えた数を返す。</summary>
        public static int Stop(Transform subject) => TryResolveActor(subject, out CharacterActor3D actor) ? s_Tracker.Stop(actor) : 0;

        /// <summary>現在の会話で始めたループ中のモーションをすべて終え、記録を消す。</summary>
        public static int StopAll() => s_Tracker.StopAll();

        private static bool TryResolveActor(Transform subject, out CharacterActor3D actor)
        {
            actor = null;
            return subject != null && CharacterActor3D.TryGetColliderOwner(subject, out actor);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        // 前回の再生のランタイムが残っている段階なので、止めずに記録だけ消す。
        private static void ResetStatics() => s_Tracker.Clear();
    }
}
