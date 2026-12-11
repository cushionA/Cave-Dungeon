using System.Collections.Generic;
using Game.Core;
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
            Started,
            MissingActor,
            MissingMotion,
            Rejected,
        }

        private struct StartedMotion
        {
            public ActorRef owner;
            public long instanceId;
        }

        private static readonly List<StartedMotion> s_Started = new List<StartedMotion>();

        /// <summary>現在の会話で始め、まだ実行中のモーションの数。</summary>
        public static int ActiveCount
        {
            get
            {
                PruneFinished();
                return s_Started.Count;
            }
        }

        /// <summary>subject のキャラの一覧から motionName を引いて再生する。</summary>
        public static PlayResult Play(Transform subject, string motionName, out long instanceId, out bool isLoop)
        {
            instanceId = 0;
            isLoop = false;
            if (subject == null || !CharacterActor3D.TryGetColliderOwner(subject, out CharacterActor3D actor)
                || !actor.Actor.IsValid)
            {
                return PlayResult.MissingActor;
            }
            MotionCatalog catalog = actor.MotionCatalog;
            if (catalog == null || !catalog.TryResolve(motionName, out MotionDefinition motion))
            {
                return PlayResult.MissingMotion;
            }
            GameActionRuntime actions = GameManager.Actions;
            ActorRef owner = actor.Actor;
            if (actions == null || !actions.PlayMotion(owner.Hash, motion, out instanceId)) { return PlayResult.Rejected; }

            PruneFinished();
            s_Started.Add(new StartedMotion { owner = owner, instanceId = instanceId });
            isLoop = motion.loop;
            return PlayResult.Started;
        }

        /// <summary>モーションの実行がまだ続いているか。</summary>
        public static bool IsPlaying(long instanceId)
        {
            GameActionRuntime actions = GameManager.Actions;
            return instanceId != 0 && actions != null && actions.Execution.TryGetInstance(instanceId, out _);
        }

        /// <summary>subject のキャラが現在の会話で始めたループ中のモーションを終える。終えた数を返す。</summary>
        public static int Stop(Transform subject)
        {
            if (subject == null || !CharacterActor3D.TryGetColliderOwner(subject, out CharacterActor3D actor)) { return 0; }
            ActorRef owner = actor.Actor;
            return owner.IsValid ? StopWhere(owner) : 0;
        }

        /// <summary>現在の会話で始めたループ中のモーションをすべて終え、記録を消す。</summary>
        public static int StopAll()
        {
            int stopped = StopWhere(default);
            s_Started.Clear();
            return stopped;
        }

        private static int StopWhere(ActorRef owner)
        {
            GameActionRuntime actions = GameManager.Actions;
            int stopped = 0;
            for (int i = s_Started.Count - 1; i >= 0; i--)
            {
                StartedMotion started = s_Started[i];
                if (owner.IsValid && started.owner != owner) { continue; }
                if (actions != null && actions.StopMotion(started.owner.Hash, started.instanceId)) { stopped++; }
                s_Started.RemoveAt(i);
            }
            return stopped;
        }

        private static void PruneFinished()
        {
            for (int i = s_Started.Count - 1; i >= 0; i--)
            {
                if (!IsPlaying(s_Started[i].instanceId)) { s_Started.RemoveAt(i); }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_Started.Clear();
    }
}
