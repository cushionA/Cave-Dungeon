using System.Collections.Generic;
using Game.Core;

namespace Game.Runtime
{
    /// <summary>
    /// 会話やイベントが名前で始めたモーションを記録し、終了時にループ中のものを終える。
    /// 会話とイベントは別々の記録を持ち、一方の終了が他方のモーションを止めない。
    /// </summary>
    public sealed class ScriptedMotionTracker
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

        private readonly List<StartedMotion> _started = new List<StartedMotion>();

        /// <summary>この記録で始め、まだ実行中のモーションの数。</summary>
        public int ActiveCount
        {
            get
            {
                PruneFinished();
                return _started.Count;
            }
        }

        /// <summary>モーションの実行がまだ続いているか。</summary>
        public static bool IsPlaying(long instanceId)
        {
            GameActionRuntime actions = GameManager.Actions;
            return instanceId != 0 && actions != null && actions.Execution.TryGetInstance(instanceId, out _);
        }

        /// <summary>actor のモーション一覧から motionName を引いて再生する。</summary>
        public PlayResult Play(CharacterActor3D actor, string motionName, out long instanceId, out bool isLoop)
        {
            instanceId = 0;
            isLoop = false;
            if (actor == null || !actor.Actor.IsValid) { return PlayResult.MissingActor; }
            MotionCatalog catalog = actor.MotionCatalog;
            if (catalog == null || !catalog.TryResolve(motionName, out MotionDefinition motion))
            {
                return PlayResult.MissingMotion;
            }
            GameActionRuntime actions = GameManager.Actions;
            ActorRef owner = actor.Actor;
            if (actions == null || !actions.PlayMotion(owner.Hash, motion, out instanceId)) { return PlayResult.Rejected; }

            PruneFinished();
            _started.Add(new StartedMotion { owner = owner, instanceId = instanceId });
            isLoop = motion.loop;
            return PlayResult.Started;
        }

        /// <summary>この記録で始めた1つのモーションを、ループなら終える。</summary>
        public bool StopInstance(long instanceId)
        {
            for (int i = _started.Count - 1; i >= 0; i--)
            {
                StartedMotion started = _started[i];
                if (started.instanceId != instanceId) { continue; }
                _started.RemoveAt(i);
                GameActionRuntime actions = GameManager.Actions;
                return actions != null && actions.StopMotion(started.owner.Hash, started.instanceId);
            }
            return false;
        }

        /// <summary>actor がこの記録で始めたループ中のモーションを終える。終えた数を返す。</summary>
        public int Stop(CharacterActor3D actor)
        {
            if (actor == null) { return 0; }
            ActorRef owner = actor.Actor;
            return owner.IsValid ? StopWhere(owner) : 0;
        }

        /// <summary>この記録で始めたループ中のモーションをすべて終え、記録を消す。</summary>
        public int StopAll()
        {
            int stopped = StopWhere(default);
            _started.Clear();
            return stopped;
        }

        /// <summary>モーションは止めずに記録だけ消す。前回の再生の静的な状態を捨てるときに使う。</summary>
        public void Clear() => _started.Clear();

        private int StopWhere(ActorRef owner)
        {
            GameActionRuntime actions = GameManager.Actions;
            int stopped = 0;
            for (int i = _started.Count - 1; i >= 0; i--)
            {
                StartedMotion started = _started[i];
                if (owner.IsValid && started.owner != owner) { continue; }
                if (actions != null && actions.StopMotion(started.owner.Hash, started.instanceId)) { stopped++; }
                _started.RemoveAt(i);
            }
            return stopped;
        }

        private void PruneFinished()
        {
            for (int i = _started.Count - 1; i >= 0; i--)
            {
                if (!IsPlaying(_started[i].instanceId)) { _started.RemoveAt(i); }
            }
        }
    }
}
