using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal enum SentryRole3D : byte { WatchKnight, CounterShooter }

    /// <summary>持ち場から騎士を狙う術者。反撃役は視認できる直近の攻撃者を優先する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed class ProximityAttack3D : MonoBehaviour
    {
        [SerializeField] private CharacterActor3D target;
        [SerializeField] private AttackInfo attack;
        [SerializeField] private EncounterSession3D encounter;
        [SerializeField, Min(0f)] private float activationDistance = 2.4f;
        [SerializeField, Min(0.1f)] private float cooldown = 3f;

        [SerializeField] private SentryRole3D role;
        [SerializeField, Tooltip("追加技と切り替え条件。空なら基本攻撃だけを使う。")]
        private EnemyTactics3D tactics;
        internal EnemyTactics3D CustomTactics => tactics;
        [SerializeField] private Vector2 judgeInterval;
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

            AIManager3D ai = GameManager.AI;
            ActorRef owner = _actor.Actor;
            if (actions.IsPrimaryExecuting(owner.Hash) || !ai.ShouldObserve(owner, judgeInterval)) { return; }
            float range = ai.SentryRange(owner, activationDistance);
            ActorRef primary = FindCastingTarget(range);
            if (!primary.IsValid) { return; }
            TacticalAttack3D choice = ai.ChooseSentry(_actor, primary, range, attack.attack3D.obstructionLayers);
            AttackInfo chosen = choice.attack != null ? choice.attack : attack;
            float reach = choice.attack != null ? choice.range : activationDistance;
            if (reach < range)
            {
                if (!MultiLockTargeting3D.TryGetActor(primary, out var enemy)) { return; }
                Vector3 delta = enemy.transform.position - transform.position;
                delta.y = 0f;
                if (delta.sqrMagnitude > reach * reach) { return; }
            }
            bool projectile = chosen.attack3D.shape == AttackShape3D.Projectile;
            if (projectile
                ? actions.Execute3DWithoutDetonation(_actor, chosen, primary, out _)
                : actions.Execute3D(_actor, chosen, out _))
            {
                _nextAttackTime = Time.fixedTime + cooldown;
            }
        }

        // 発射直後のクールダウン中も、射程内に標的がいれば戦闘は続いている。
        internal bool Threatens(CharacterActor3D knight)
        {
            if (!isActiveAndEnabled || !_actor.IsAlive || attack == null
                || (!ReferenceEquals(encounter, null) && (encounter == null || !encounter.IsRunning))) { return false; }
            ActorRef opponent = FindCastingTarget(GameManager.AI.SentryRange(_actor.Actor, activationDistance));
            return opponent.IsValid && (opponent == knight.Actor ||
                (GameManager.Data.GetFlags(opponent.Hash).OriginalBelong & CharacterBelong.Ally) != 0);
        }

        private ActorRef FindCastingTarget(float range)
        {
            // 橋の上下でも詠唱を始める。実際のロック範囲と命中する床は攻撃側が判定する。
            Vector3 origin = transform.position;
            float nearest = range * range;
            ActorRef owner = _actor.Actor;
            CharacterFlags flags = GameManager.Data.GetFlags(owner.Hash);
            if (!flags.IsConfusedEnemy)
            {
                if (role == SentryRole3D.CounterShooter
                    && MultiLockTargeting3D.TryGetLiveActor(GameManager.AI.LastAttacker(owner), out var attacker)
                    && attacker.gameObject.scene.GetPhysicsScene() == gameObject.scene.GetPhysicsScene()
                    && AttackTargetRules.CanAffect(owner, flags.Belong, attacker.Actor,
                        GameManager.Data.GetFlags(attacker.Actor.Hash).Belong, AttackTargetRelation.Hostile)
                    && CompanionTactics3D.CanSee(_actor, attacker, range, Physics.DefaultRaycastLayers))
                {
                    return attacker.Actor;
                }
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
