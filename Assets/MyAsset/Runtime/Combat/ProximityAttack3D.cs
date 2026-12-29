using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>近づいた相手に試作用の攻撃を繰り返す、移動しない3Dの術者。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed class ProximityAttack3D : MonoBehaviour
    {
        [SerializeField] private CharacterActor3D target;
        [SerializeField] private AttackInfo attack;
        [SerializeField] private EncounterSession3D encounter;
        [SerializeField, Min(0f)] private float activationDistance = 2.4f;
        [SerializeField, Min(0.1f)] private float cooldown = 3f;

        private CharacterActor3D _actor;
        private CharacterMotor3D _motor;
        private float _nextAttackTime;

        private void Awake()
        {
            _actor = GetComponent<CharacterActor3D>();
            _motor = GetComponent<CharacterMotor3D>();
        }

        internal void BindOrdinaryEnemyTarget(CharacterActor3D player)
        {
            if (!ReferenceEquals(encounter, null)) { return; }
            target = player;
            _nextAttackTime = 0f;
        }

        private void FixedUpdate()
        {
            bool canFight = ReferenceEquals(encounter, null) || (encounter != null && encounter.IsRunning);
            if (!_actor.IsAlive || !canFight) { return; }

            _motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            GameActionRuntime actions = GameManager.Actions;
            if (actions == null || attack == null
                || !_motor.IsGrounded || Time.fixedTime < _nextAttackTime)
            {
                return;
            }

            ActorRef primary = FindCastingTarget();
            if (primary.IsValid
                && actions.Execute3D(_actor, attack, attack.attack3D.shape == AttackShape3D.Projectile ? primary : default, out _))
            {
                _nextAttackTime = Time.fixedTime + cooldown;
            }
        }

        private ActorRef FindCastingTarget()
        {
            // 橋の上下でも詠唱を始める。実際のロック範囲と命中する床は攻撃側が判定する。
            Vector3 origin = transform.position;
            float nearest = activationDistance * activationDistance;
            ActorRef owner = _actor.Actor;
            CharacterFlags flags = GameManager.Data.GetFlags(owner.Hash);
            if (!flags.IsConfusedEnemy)
            {
                if (target == null || !target.IsAlive) { return default; }
                Vector3 offset = target.transform.position - origin;
                offset.y = 0f;
                return offset.sqrMagnitude <= nearest ? target.Actor : default;
            }

            PhysicsScene world = gameObject.scene.GetPhysicsScene();
            CharacterSpatialTable spatial = GameManager.Spatial;
            var actors = spatial.Actors;
            ActorRef selected = default;
            for (int i = 0; i < spatial.Count; i++)
            {
                ActorRef candidate = actors[i];
                if (candidate == owner || !GameManager.TryGetTargetSpatial(candidate, out ActorPose3D pose,
                        out ActorMotion3D motion, out _)
                    || !spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene other) || other != world
                    || !AttackTargetRules.CanAffect(owner, flags.Belong, candidate,
                        GameManager.Data.GetFlags(candidate.Hash).Belong, AttackTargetRelation.Hostile)) { continue; }
                Vector3 offset = pose.feet - origin;
                offset.y = 0f;
                float distance = offset.sqrMagnitude;
                if (!(distance <= nearest) || (distance == nearest && selected.IsValid && candidate.Hash > selected.Hash)) { continue; }
                nearest = distance;
                selected = candidate;
            }
            return selected;
        }
    }
}
