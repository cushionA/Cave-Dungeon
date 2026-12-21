using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class GameActionRuntime
    {
        private sealed class SpatialRepeat
        {
            public readonly AttackContext context;
            public readonly AttackHitTracker hits;
            public readonly PhysicsScene world;
            public readonly List<int> hashes;
            public readonly List<ActorRef> eligible;
            public float sampledPhaseTime;

            public SpatialRepeat(in AttackContext context, PhysicsScene world, HitRepeatSettings settings,
                int targetLimit, bool ground, float phaseTime)
            {
                this.context = context;
                this.world = world;
                hits = new AttackHitTracker(targetLimit, settings);
                if (ground)
                {
                    hashes = new List<int>();
                    eligible = new List<ActorRef>();
                }
                sampledPhaseTime = phaseTime;
            }
        }

        private readonly HashSet<long> _repeatingSpatialActions = new HashSet<long>();
        private readonly List<long> _repeatTickSnapshot = new List<long>();
        private bool _tickingSpatialRepeats;

        private void BeginSpatialRepeat(CharacterActor3D owner, in ActionExecution current, CombatExecution combat,
            in AttackContext context)
        {
            // 有効時間中に踏み込む近接技は、初回の判定が届かなくても移動中に接触できる。
            // 単発技の上限は従来どおり一回。静止した攻撃や溜め中には判定を追加しない。
            if (!combat.attack.repeatHits.IsEnabled)
            {
                ref readonly ActionDefinitionSnapshot motion = ref current.definition;
                if (combat.attack3D.shape != AttackShape3D.Melee || combat.multiLockRange > 0f
                    || motion.movementUsesInput || motion.moveSpeed <= 0f || motion.moveDuration <= 0f
                    || motion.moveStartTime >= motion.anticipationDuration + motion.activeDuration
                    || motion.moveStartTime + motion.moveDuration <= current.elapsed) { return; }
            }

            bool ground = combat.attack3D.shape == AttackShape3D.GroundArea;
            int targetLimit = ground ? int.MaxValue : combat.multiLockRange > 0f ? combat.multiLockTargets.Count : 1;
            if (targetLimit == 0) { return; }

            combat.repeat3D = new SpatialRepeat(context, owner.gameObject.scene.GetPhysicsScene(),
                combat.attack.repeatHits, targetLimit, ground, current.phaseElapsed);
            _repeatingSpatialActions.Add(current.instanceId);
            // 行動通知は共有tickの外でも発火し、発動処理が直後に初回の判定を行う。
            Physics.SyncTransforms();
        }

        private bool TickSpatialRepeats()
        {
            if (_repeatingSpatialActions.Count == 0 || _tickingSpatialRepeats) { return false; }

            _tickingSpatialRepeats = true;
            _repeatTickSnapshot.AddRange(_repeatingSpatialActions);
            _repeatTickSnapshot.Sort();
            bool transformsCurrent = false;
            try
            {
                foreach (long instanceId in _repeatTickSnapshot)
                {
                    if (!_combat.TryGetValue(instanceId, out CombatExecution combat)
                        || !Execution.TryGetInstance(instanceId, out ActionExecution current)
                        || !_data.TryGetValue(current.ownerHash, out _)
                        || _data.GetManaged(current.ownerHash) is not CharacterActor3D owner
                        || !CanContinueSpatialRepeat(owner, combat)
                        || combat.repeat3D.hits.IsExhausted)
                    {
                        transformsCurrent &= !EndSpatialRepeat(instanceId, combat);
                        continue;
                    }

                    bool ground = combat.attack3D.shape == AttackShape3D.GroundArea;
                    if (ground && !combat.groundAttack3D.BelongsTo(combat.repeat3D.world))
                    {
                        transformsCurrent &= !EndSpatialRepeat(instanceId, combat);
                        continue;
                    }

                    if (current.phaseElapsed <= combat.repeat3D.sampledPhaseTime) { continue; }
                    if (!combat.attack.repeatHits.IsEnabled)
                    {
                        float stepEnd = current.definition.moveStartTime + current.definition.moveDuration;
                        if (current.definition.anticipationDuration + combat.repeat3D.sampledPhaseTime >= stepEnd)
                        {
                            EndSpatialRepeat(instanceId, combat);
                            continue;
                        }
                        if (current.elapsed <= current.definition.moveStartTime) { continue; }
                    }
                    combat.repeat3D.sampledPhaseTime = current.phaseElapsed;
                    if (!transformsCurrent) { Physics.SyncTransforms(); }

                    // 被弾・起爆の購読者は遮蔽物を動かせる。次の空間判定へそのまま同期結果を渡さない。
                    bool dispatchedEffects = ground
                        ? ResolveGroundAttack3D(owner, combat, combat.repeat3D.context, current.phaseElapsed)
                        : ResolveMelee3D(owner, combat, combat.repeat3D.context, current.phaseElapsed);
                    transformsCurrent = !dispatchedEffects;
                }
            }
            finally
            {
                _repeatTickSnapshot.Clear();
                _tickingSpatialRepeats = false;
            }
            return transformsCurrent;
        }

        private bool EndSpatialRepeat(long instanceId, CombatExecution combat)
        {
            _repeatingSpatialActions.Remove(instanceId);
            if (combat == null) { return false; }
            bool hidesWarning = combat.groundImpactWarning.GameObject != null;
            ClearGroundWarning(combat);
            return hidesWarning;
        }

        private bool CanContinueSpatialRepeat(CharacterActor3D owner, CombatExecution combat)
        {
            long instanceId = combat.attack.actionInstanceId;
            return combat.repeat3D != null && _repeatingSpatialActions.Contains(instanceId) && owner != null && owner.IsAlive
                && owner.Actor == combat.repeat3D.context.Owner
                && owner.gameObject.scene.GetPhysicsScene() == combat.repeat3D.world
                && Execution.TryGetInstance(instanceId, out ActionExecution current)
                && current.phase == AnimationPhase.Active && Execution.CanApplyExecutionEffects(instanceId);
        }

        private static bool CanRegisterSpatialHit(CombatExecution combat, ActorRef target, float phaseTime) =>
            combat.repeat3D == null || combat.repeat3D.hits.CanRegisterHit(target, phaseTime);

        private bool ApplySpatialHit(CharacterActor3D owner, CharacterActor3D target, CombatExecution combat,
            in AttackContext context, Vector3 origin, float phaseTime)
        {
            if (combat.repeat3D != null && (!CanContinueSpatialRepeat(owner, combat)
                || !combat.repeat3D.hits.TryRegisterHit(target.Actor, phaseTime)))
            {
                return false;
            }
            ApplyHit3D(target, combat.attack, context, origin);
            return true;
        }
    }
}
