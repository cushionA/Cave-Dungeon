using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal readonly struct ProjectileLockWarning
    {
        public readonly ulong LeaseId;
        public readonly Vector3 FromTarget;

        public ProjectileLockWarning(ulong leaseId, Vector3 fromTarget)
        {
            LeaseId = leaseId;
            FromTarget = fromTarget;
        }
    }

    /// <summary>3Dの物理ワールドで、飛翔体の経路・命中・明示ロックを管理する。</summary>
    public sealed partial class ProjectileManager3D : MonoBehaviour, IGameSubManager
    {
        private static readonly ProfilerMarker s_SimulationTickMarker = new("ProjectileManager3D.SimulationTick");
        private static readonly ProfilerMarker s_AdvanceMarker = new("ProjectileManager3D.Advance");
        private static readonly ProfilerMarker s_FindFirstContactMarker = new("ProjectileManager3D.FindFirstContact");

        private const int k_InitOrder = 310;

        internal readonly struct ExplosiveContact
        {
            private readonly bool _restricted;
            private readonly Collider _allowed;
            private readonly ExplosiveProp3D _assignedProp;
            private readonly ulong _assignedPropGeneration;
            private readonly Action<ActorRef, long> _confirmAssignedDetonation;

            // 既定値は通常の着弾。AIは許可した装置だけを起爆し、未指定なら着弾だけ行う。
            internal ExplosiveContact(Collider allowed, ExplosiveProp3D assignedProp = null,
                ulong assignedPropGeneration = 0, Action<ActorRef, long> confirmAssignedDetonation = null)
            {
                _restricted = true;
                _allowed = allowed;
                _assignedProp = assignedProp;
                _assignedPropGeneration = assignedPropGeneration;
                _confirmAssignedDetonation = confirmAssignedDetonation;
            }

            internal bool Allows(Collider contact) => !_restricted || contact == _allowed;
            internal bool TargetsProp => !ReferenceEquals(_allowed, null);

            internal void TryDetonate(ExplosiveProp3D prop, in AttackContext context, Scene scene, PhysicsScene world, long actionId)
            {
                if (_confirmAssignedDetonation == null)
                {
                    prop.TryDetonate(context, world);
                    return;
                }

                if (actionId != 0 && prop == _assignedProp && prop.Generation == _assignedPropGeneration
                    && prop.gameObject.scene == scene
                    && prop.TryDetonate(context, world))
                {
                    _confirmAssignedDetonation(context.Owner, actionId);
                }
            }
        }

        private sealed class Shot
        {
            public ulong leaseId;
            public Scene scene;
            public PhysicsScene world;
            public ProjectileVisualPool3D visualPool;
            public ProjectileVisualPool3D.Presenter presenter;
            public GameObject visual => presenter?.Root;
            public Vector3 position;
            public Vector3 direction;
            public float elapsed;
            public float delay;
            public bool active;
            public AttackProfile3D shape;
            public BulletProfile profile;
            public AttackMotionData attack;
            public AttackContext context;
            public ActorRef assignedTarget;
            public ActorRef explicitTarget;
            public bool suppressLockWarning;
            public bool canReleaseExplicitLock;
            public ActorRef automaticTarget;
            public int shooterLayerMask;
            public ActorRef reflectedFrom;
            public GroundAttack3D? groundImpact;
            public GameObject warning;
            public ExplosiveContact explosiveContact;
            public EncounterCombat3D.ProjectileObstructionRecipient obstructionRecipient;

            public float Speed => Mathf.Max(0f, profile.speed + profile.acceleration * elapsed);
        }

        private struct Contact
        {
            public bool found;
            public float distance;
            public ActorRef actor;
            public Collider propCollider;
        }

        private readonly struct ContactTrace
        {
            public readonly PhysicsScene world;
            public readonly Vector3 position;
            public readonly Vector3 direction;
            public readonly AttackProfile3D shape;
            public readonly AttackContext context;
            public readonly ActorRef assignedTarget;
            public readonly ActorRef reflectedFrom;

            public ContactTrace(PhysicsScene world, Vector3 position, Vector3 direction, in AttackProfile3D shape,
                in AttackContext context, ActorRef assignedTarget = default, ActorRef reflectedFrom = default)
            {
                this.world = world;
                this.position = position;
                this.direction = direction;
                this.shape = shape;
                this.context = context;
                this.assignedTarget = assignedTarget;
                this.reflectedFrom = reflectedFrom;
            }
        }

        private readonly Dictionary<Scene, ProjectileVisualPool3D> _visualPools = new();
        private readonly List<Shot> _active = new List<Shot>(16);
        private readonly List<Shot> _tick = new List<Shot>(16);
        private readonly ProjectileSpatialIndex<Shot, PhysicsScene> _spatial = new ProjectileSpatialIndex<Shot, PhysicsScene>(SampleFlight);
        private readonly List<Shot> _nearby = new List<Shot>(16);
        private RaycastHit[] _sweepHits = new RaycastHit[16];
        private Collider[] _overlaps = new Collider[16];
        private SoACharaDataDic _data;
        private ulong _nextLeaseId;
        private bool _isTicking;
        private bool _isClearing;

        public int InitOrder => k_InitOrder;
        public int ActiveCount => _active.Count;

        void IGameSubManager.Initialize(SoACharaDataDic data, GameEvents events) => _data = data;

        void IGameSubManager.Dispose()
        {
            _data = null;
            ClearAll();
        }

        private void OnEnable() => SceneManager.sceneUnloaded += OnSceneUnloaded;

        private void OnDisable()
        {
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            ClearAll();
        }

        private void OnSceneUnloaded(Scene scene)
        {
            if (!_visualPools.Remove(scene, out ProjectileVisualPool3D pool)) { return; }
            pool.Dispose();
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                // 予告の終了通知から別の弾が取り消されることがある。
                if (i < _active.Count && _active[i].scene == scene) { Retire(_active[i]); }
            }
        }

        internal bool Spawn(Scene scene, Vector3 position, Vector3 direction, in AttackProfile3D shape,
            in MagicDefinition magic, in AttackMotionData attack, in AttackContext context, ActorRef explicitTarget,
            ExplosiveContact explosiveContact = default)
        {
            Shot shot = CreateShot(scene, position, direction, shape, magic, attack, context, explicitTarget);
            if (shot == null) { return false; }
            shot.explosiveContact = explosiveContact;
            GameObject warning = null;
            return ActivateShot(shot, GameManager.ResolveCombatPrefab3D(magic.projectilePrefabGuid, magic.projectilePrefab),
                ref warning);
        }

        internal void SpawnSpread(Scene scene, Vector3 position, Vector3 direction, float spreadAngle,
            in AttackProfile3D shape, in MagicDefinition magic, in AttackMotionData attack,
            in AttackContext context, ActorRef explicitTarget, ExplosiveContact explosiveContact)
        {
            int count = magic.bulletCount;
            float firstOffset = 0f;
            float angleStep = 0f;
            if (count > 1)
            {
                const float fullCircle = 360f;
                if (spreadAngle == fullCircle)
                {
                    angleStep = spreadAngle / count;
                }
                else
                {
                    firstOffset = -spreadAngle / 2f;
                    angleStep = spreadAngle / (count - 1);
                }
            }

            for (int i = 0; i < count; i++)
            {
                float offset = firstOffset + angleStep * i;
                Vector3 heading = offset == 0f ? direction : Quaternion.AngleAxis(offset, Vector3.up) * direction;
                if (!Spawn(scene, position, heading, shape, magic, attack, context, explicitTarget, explosiveContact))
                {
                    break;
                }
            }
        }

        private Shot CreateShot(Scene scene, Vector3 position, Vector3 direction, in AttackProfile3D shape,
            in MagicDefinition magic, in AttackMotionData attack, in AttackContext context, ActorRef explicitTarget,
            GroundAttack3D? groundImpact = null)
        {
            BulletProfile profile = magic.bulletProfile;
            if (_data == null || !isActiveAndEnabled || _isClearing || !scene.isLoaded
                || !IsFinite(position) || !IsFinite(direction) || !float.IsFinite(direction.sqrMagnitude)
                || !PositiveFinite(shape.projectileRadius) || !PositiveFinite(profile.speed)
                || !PositiveFinite(profile.lifeTime) || (profile.moveType != BulletMoveType.Straight
                    && profile.moveType != BulletMoveType.Homing)
                || !float.IsFinite(profile.spawnDelay) || !float.IsFinite(profile.acceleration)
                || !float.IsFinite(profile.homingStrength) || !float.IsFinite(profile.homingAcceleration)
                || !float.IsFinite(profile.homingSearchRadius3D) || profile.homingSearchRadius3D < 0f
                || magic.magicType != MagicType.Attack
                || !context.IsCaptured || GameManager.Actors == null || !GameManager.Actors.IsCurrent(context.Owner))
            {
                return null;
            }

            PhysicsScene world = scene.GetPhysicsScene();
            if (!world.IsValid() || _data.GetManaged(context.Owner.Hash) is not CharacterActor3D owner
                || owner == null || !owner.IsAlive || owner.gameObject.scene.GetPhysicsScene() != world)
            {
                return null;
            }

            Vector3 heading = direction.normalized;
            if (heading == Vector3.zero) { return null; }

            Shot shot = new Shot
            {
                leaseId = ++_nextLeaseId,
                scene = scene,
                world = world,
                position = position,
                direction = heading,
                delay = Mathf.Max(0f, profile.spawnDelay),
                shape = shape,
                profile = profile,
                attack = attack,
                context = context,
                assignedTarget = explicitTarget,
                explicitTarget = explicitTarget,
                shooterLayerMask = 1 << owner.Body.gameObject.layer,
                groundImpact = groundImpact,
            };
            if (explicitTarget.IsValid && GetTarget(shot, explicitTarget) == null)
            {
                if (!groundImpact.HasValue) { return null; }
                shot.explicitTarget = default;
            }
            if (!groundImpact.HasValue && explicitTarget.IsValid && attack.actionInstanceId != 0
                && context.Belong == CharacterBelong.Enemy)
            {
                shot.obstructionRecipient = EncounterCombat3D.CaptureProjectileObstructionRecipient(owner);
            }
            shot.canReleaseExplicitLock = shot.explicitTarget.IsValid;
            return shot;
        }

        private bool ActivateShot(Shot shot, GameObject prefab, ref GameObject warning)
        {
            if (!_visualPools.TryGetValue(shot.scene, out shot.visualPool))
            {
                shot.visualPool = new ProjectileVisualPool3D(shot.scene);
                _visualPools.Add(shot.scene, shot.visualPool);
            }
            shot.presenter = shot.visualPool.Rent(prefab, shot.position, shot.direction, shot.shape.projectileRadius);
            shot.warning = warning;
            warning = null;
            shot.active = true;
            _active.Add(shot);
            _spatial.Invalidate();
            try
            {
                if (shot.delay == 0f) { shot.visual.SetActive(true); }
            }
            catch
            {
                Retire(shot);
                throw;
            }
            return shot.active;
        }

        /// <summary>明示ロックの発行済みリースを解除し、標的を失った後も現在の方向を保つ。</summary>
        internal bool ReleaseExplicitLock(ulong leaseId)
        {
            foreach (Shot shot in _active)
            {
                if (shot.leaseId != leaseId || !shot.canReleaseExplicitLock) { continue; }
                StopHoming(shot);
                return true;
            }
            return false;
        }

        internal void SuppressExecutionLockWarnings(ActorRef owner, long instanceId)
        {
            foreach (Shot shot in _active)
            {
                if (shot.context.Owner == owner && shot.attack.actionInstanceId == instanceId)
                {
                    shot.suppressLockWarning = true;
                }
            }
        }

        /// <summary>同じ3D物理空間で、観測者に作用し得る近くの敵対弾を数える。</summary>
        public int CountNearbyHostileProjectiles(CharacterActor3D observer, float radius)
        {
            if (_data == null || observer == null || !PositiveFinite(radius)) { return 0; }
            ActorRef target = observer.Actor;
            if (!GameManager.TryGetTargetSpatial(target, out _, out ActorMotion3D motion, out ActorBody3D body)
                || !GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene world)) { return 0; }

            CharacterBelong faction = _data.GetFlags(target.Hash).Belong;
            _spatial.Collect(_active, world, body.center, radius, _nearby, canCache: !_isTicking);
            int count = 0;
            try
            {
                foreach (Shot shot in _nearby)
                {
                    if (!CanSimulate(shot) || shot.delay > 0f
                        || !AttackTargetRules.CanAffect(shot.context.Owner, shot.context.Belong,
                            target, faction, AttackTargetRelation.Hostile)) { continue; }
                    if ((shot.groundImpact.HasValue || MatchesShotTarget(shot.context.Owner, shot.assignedTarget,
                        shot.reflectedFrom, target)) && IsSpatialTargetEligible(shot, target, motion)) { count++; }
                }
            }
            finally { _nearby.Clear(); }
            return count;
        }

        internal void CollectLockWarnings(ActorRef target, List<ProjectileLockWarning> warnings,
            float radius = ProjectileSpatialIndex.DefaultQueryRadius)
        {
            warnings.Clear();
            if (_data == null || !PositiveFinite(radius)
                || !GameManager.TryGetTargetSpatial(target, out _, out ActorMotion3D motion, out ActorBody3D body)
                || !GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene world)) { return; }

            Vector3 center = body.center;
            _spatial.Collect(_active, world, center, radius, _nearby, canCache: !_isTicking);
            try
            {
                foreach (Shot shot in _nearby)
                {
                    if (shot.suppressLockWarning || shot.explicitTarget != target || !CanSimulate(shot)
                        || shot.delay > 0f || shot.Speed <= 0f) { continue; }
                    if (!MatchesShotTarget(shot.context.Owner, shot.assignedTarget, shot.reflectedFrom, target)
                        || !IsSpatialTargetEligible(shot, target, motion)) { continue; }

                    Vector3 fromTarget = shot.position - center;
                    if (Vector3.Dot(fromTarget, shot.direction) < 0f)
                    {
                        warnings.Add(new ProjectileLockWarning(shot.leaseId, fromTarget));
                    }
                }
            }
            finally { _nearby.Clear(); }
        }

        internal void SimulationTick(float deltaTime)
        {
            using ProfilerMarker.AutoScope sample = s_SimulationTickMarker.Auto();
            if (_data == null || !isActiveAndEnabled || _isTicking || _isClearing
                || !PositiveFinite(deltaTime)) { return; }

            _spatial.BeginTick();
            if (_active.Count == 0) { return; }
            _isTicking = true;
            _tick.AddRange(_active);
            try
            {
                Physics.SyncTransforms();
                foreach (Shot shot in _tick)
                {
                    if (!shot.active) { continue; }
                    if (!CanSimulate(shot)) { Retire(shot); continue; }
                    Vector3? targetCenter = null;
                    if (shot.explicitTarget.IsValid)
                    {
                        if (TryGetTargetBody(shot, shot.explicitTarget, out ActorBody3D target))
                        {
                            targetCenter = target.center;
                        }
                        else
                        {
                            shot.explicitTarget = default;
                        }
                    }

                    float delay = Mathf.Min(deltaTime, shot.delay);
                    shot.delay -= delay;
                    if (shot.delay > 0f) { continue; }
                    if (!shot.visual.activeSelf) { shot.visual.SetActive(true); }
                    if (!CanSimulate(shot)) { Retire(shot); continue; }
                    float remaining = shot.profile.lifeTime - shot.elapsed;
                    float duration = Mathf.Min(deltaTime - delay, remaining);
                    if (duration <= 0f) { continue; }
                    Advance(shot, targetCenter ?? ResolveAutomaticHomingTarget(shot), duration);
                    shot.elapsed += duration;
                    if (duration >= remaining) { Retire(shot); }
                }
            }
            finally
            {
                _tick.Clear();
                _isTicking = false;
            }
        }

        public void ClearAll()
        {
            if (_isClearing) { return; }
            _isClearing = true;
            _spatial.Invalidate();
            try
            {
                while (_active.Count != 0) { Retire(_active[_active.Count - 1]); }
                foreach (ProjectileVisualPool3D pool in _visualPools.Values) { pool.Dispose(); }
                _visualPools.Clear();
            }
            finally
            {
                _isClearing = false;
            }
        }

        private void Advance(Shot shot, Vector3? targetCenter, float duration)
        {
            using ProfilerMarker.AutoScope sample = s_AdvanceMarker.Auto();
            if (shot.groundImpact is GroundAttack3D impact)
            {
                AdvanceGroundImpact(shot, impact, duration);
                return;
            }
            if (targetCenter.HasValue && shot.profile.moveType == BulletMoveType.Homing)
            {
                Vector3 toTarget = targetCenter.Value - shot.position;
                if (toTarget.sqrMagnitude > 0.0001f)
                {
                    float strength = shot.profile.GetEffectiveHomingStrength()
                        + shot.profile.homingAcceleration * shot.elapsed;
                    float angle = Vector3.Angle(shot.direction, toTarget) * Mathf.Deg2Rad;
                    shot.direction = Vector3.RotateTowards(shot.direction, toTarget.normalized,
                        angle * Mathf.Clamp01(strength * duration), 0f);
                }
            }

            Vector3 origin = shot.position;
            float distance = shot.Speed * duration;
            if (!float.IsFinite(distance))
            {
                Retire(shot);
                return;
            }
            Contact contact = FindFirstContact(shot, distance);
            if (TryReflect(shot, distance, contact, out float distanceToShield))
            {
                distance -= distanceToShield;
                if (distance <= 0f) { return; }
                origin = shot.position;
                contact = FindFirstContact(shot, distance);
            }
            if (contact.found)
            {
                Retire(shot);
                if (contact.propCollider != null)
                {
                    if (shot.explosiveContact.Allows(contact.propCollider))
                    {
                        TryDetonateContact(shot, distance, contact);
                    }
                }
                else if (contact.actor.IsValid)
                {
                    CharacterActor3D defender = GetTarget(shot, contact.actor);
                    ApplyDamage(shot, defender, contact.actor, origin);
                }
                else if (!shot.reflectedFrom.IsValid && !shot.explosiveContact.TargetsProp)
                {
                    shot.obstructionRecipient.Report(shot.context, shot.assignedTarget, shot.shape,
                        shot.profile.speed * shot.profile.lifeTime);
                }
                return;
            }

            MoveShot(shot, shot.position + shot.direction * distance);
        }

        private bool TryReflect(Shot shot, float distance, in Contact contact, out float distanceToShield)
        {
            distanceToShield = 0f;
            if (shot.reflectedFrom.IsValid || distance <= 0f
                || !ProjectileReflectionShield3D.TryFindContact(shot.context, shot.world, shot.position, shot.direction,
                    distance, shot.shape.projectileRadius, out float hitDistance, out Vector3 normal,
                    out CharacterActor3D reflector, out ActorRef bearer)
                || (contact.found && hitDistance >= contact.distance
                    && (contact.actor != bearer || !Mathf.Approximately(hitDistance, contact.distance))))
            {
                return false;
            }

            ActorRef newOwner = reflector.Actor;
            Vector3 impact = shot.position + shot.direction * hitDistance;
            shot.reflectedFrom = shot.context.Owner;
            shot.context = shot.context.Reflect(newOwner, _data.GetFlags(newOwner.Hash).Belong);
            shot.shape.targetLayers = shot.shape.targetLayers.value | shot.shooterLayerMask;
            shot.assignedTarget = default;
            StopHoming(shot);
            shot.attack.actionInstanceId = 0;
            shot.explosiveContact = new ExplosiveContact(null);
            shot.direction = Vector3.Reflect(shot.direction, normal).normalized;
            MoveShot(shot, impact);
            distanceToShield = hitDistance;
            return true;
        }

        private void TryDetonateContact(Shot shot, float distance, in Contact contact)
        {
            // ビジュアルを退場させる通知で装置や遮蔽物が動いた場合、古い接触を使わない。
            if (this == null || !isActiveAndEnabled || _data == null || !ReferenceEquals(_data, GameManager.Data)
                || !shot.scene.isLoaded || !shot.world.IsValid()) { return; }
            Physics.SyncTransforms();
            Contact current = FindFirstContact(shot, distance);
            if (current.propCollider != contact.propCollider || !Mathf.Approximately(current.distance, contact.distance)) { return; }
            ExplosiveProp3D prop = ExplosiveProp3D.FindLiveContact(current.propCollider);
            if (prop != null)
            {
                shot.explosiveContact.TryDetonate(prop, shot.context, shot.scene, shot.world, shot.attack.actionInstanceId);
            }
        }

        private static void ApplyDamage(Shot shot, CharacterActor3D defender, ActorRef actor, Vector3 origin)
        {
            DamageReceiver receiver = defender != null ? defender.Damageable : null;
            if (receiver == null) { return; }
            DamageData damage = CombatDataHelper.BuildDamageData(shot.context.Owner.Hash, actor.Hash,
                shot.attack, shot.context.AttackStats, isProjectile: true);
            shot.context.ApplyTo(ref damage, actor);
            receiver.ReceiveProjectileDamage3D(damage, origin, shot.world, shot.attack.hitPresentation3D);
        }

        private static ProjectileSpatialSample<PhysicsScene> SampleFlight(Shot shot)
            => shot.active && shot.delay <= 0f ? new ProjectileSpatialSample<PhysicsScene>(shot.world, shot.position) : default;

        private static void MoveShot(Shot shot, Vector3 position)
        {
            shot.position = position;
            if (shot.visual != null)
            {
                shot.visual.transform.SetPositionAndRotation(shot.position, Quaternion.LookRotation(shot.direction));
            }
        }

        private Contact FindFirstContact(Shot shot, float distance)
            => FindFirstContact(new ContactTrace(shot.world, shot.position, shot.direction, shot.shape,
                shot.context, shot.assignedTarget, shot.reflectedFrom), distance);

        internal bool CanReachTargetFrom(PhysicsScene world, Vector3 origin, Vector3 targetCenter,
            in AttackProfile3D profile, in AttackContext context, ActorRef target, float range)
        {
            Vector3 offset = targetCenter - origin;
            float distance = offset.magnitude;
            if (!world.IsValid() || !PositiveFinite(distance) || distance > range) { return false; }
            var trace = new ContactTrace(world, origin, offset / distance, profile, context, target);
            return FindFirstContact(trace, distance).actor == target;
        }

        /// <summary>AIが作動させる装置まで、発射と同じ初回接触を確認する。</summary>
        internal bool CanHitExplosiveFirst(CharacterActor3D owner, ExplosiveProp3D prop, Vector3 origin,
            Vector3 direction, float distance, in AttackProfile3D shape, in AttackContext context)
        {
            if (_data == null || !isActiveAndEnabled || _isClearing || owner == null || !owner.IsAlive
                || !context.IsCaptured || owner.Actor != context.Owner || prop == null
                || shape.shape != AttackShape3D.Projectile || !PositiveFinite(shape.projectileRadius)
                || !PositiveFinite(distance) || !IsFinite(origin) || !IsFinite(direction)
                || !PositiveFinite(direction.sqrMagnitude)) { return false; }
            Collider collider = prop.HitCollider;
            Scene scene = owner.gameObject.scene;
            PhysicsScene world = scene.GetPhysicsScene();
            if (!scene.isLoaded || !world.IsValid() || ExplosiveProp3D.FindLiveContact(collider) != prop
                || prop.gameObject.scene.GetPhysicsScene() != world) { return false; }

            Vector3 heading = direction.normalized;
            if (heading == Vector3.zero) { return false; }
            var trace = new ContactTrace(world, origin, heading, shape, context);
            return FindFirstContact(trace, distance).propCollider == collider;
        }

        private Contact FindFirstContact(in ContactTrace trace, float distance)
        {
            using ProfilerMarker.AutoScope sample = s_FindFirstContactMarker.Auto();
            Contact contact = default;
            int layers = trace.shape.targetLayers.value | trace.shape.obstructionLayers.value;
            int count = QueryOverlaps(trace.world, trace.position, trace.shape.projectileRadius, layers);
            for (int i = 0; i < count; i++)
            {
                ConsiderContact(trace, _overlaps[i], 0f, ref contact);
                _overlaps[i] = null;
            }
            if (contact.found || distance <= 0f) { return contact; }

            count = QuerySweep(trace.world, trace.position, trace.shape.projectileRadius, trace.direction, distance, layers);
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _sweepHits[i];
                ConsiderContact(trace, hit.collider, hit.distance, ref contact);
            }
            return contact;
        }

        private int QueryOverlaps(PhysicsScene world, Vector3 position, float radius, int layers)
        {
            while (true)
            {
                int count = world.OverlapSphere(position, radius, _overlaps, layers, QueryTriggerInteraction.Ignore);
                if (count < _overlaps.Length) { return count; }
                Array.Resize(ref _overlaps, _overlaps.Length * 2);
            }
        }

        private int QuerySweep(PhysicsScene world, Vector3 position, float radius, Vector3 direction,
            float distance, int layers)
        {
            while (true)
            {
                int count = world.SphereCast(position, radius, direction, _sweepHits, distance,
                    layers, QueryTriggerInteraction.Ignore);
                if (count < _sweepHits.Length) { return count; }
                Array.Resize(ref _sweepHits, _sweepHits.Length * 2);
            }
        }

        private void ConsiderContact(in ContactTrace trace, Collider collider, float distance, ref Contact contact)
        {
            if (collider == null || (contact.found && distance > contact.distance)) { return; }

            ActorRef actor = default;
            Collider propCollider = null;
            bool tie = contact.found && distance == contact.distance;
            int layer = 1 << collider.gameObject.layer;
            if ((trace.shape.targetLayers.value & layer) != 0 && ExplosiveProp3D.FindLiveContact(collider) != null)
            {
                if (tie && (contact.propCollider == null
                    || ExplosiveProp3D.CompareContactOrder(collider, contact.propCollider) >= 0)) { return; }
                propCollider = collider;
            }
            else if (GameManager.TryGetCharacterCollider(collider, out actor))
            {
                if (GetTarget(trace.world, trace.shape, trace.context, trace.assignedTarget, trace.reflectedFrom,
                    actor) == null) { return; }
                // 同距離は遮蔽物、個体、爆発物の順。個体同士はHashで決める。
                if (tie && contact.propCollider == null
                    && (!contact.actor.IsValid || actor.Hash >= contact.actor.Hash)) { return; }
            }
            else if ((trace.shape.obstructionLayers.value & layer) == 0) { return; }

            contact = new Contact { found = true, distance = distance, actor = actor, propCollider = propCollider };
        }

        private CharacterActor3D GetTarget(Shot shot, ActorRef actor)
            => GetTarget(shot.world, shot.shape, shot.context, shot.assignedTarget, shot.reflectedFrom, actor);

        private CharacterActor3D GetTarget(PhysicsScene world, in AttackProfile3D shape, in AttackContext context,
            ActorRef assignedTarget, ActorRef reflectedFrom, ActorRef actor)
            => MatchesShotTarget(context.Owner, assignedTarget, reflectedFrom, actor)
                ? GetEligibleActor(world, shape, context, actor) : null;

        private static bool MatchesShotTarget(ActorRef owner, ActorRef assignedTarget, ActorRef reflectedFrom, ActorRef actor)
            => actor.Hash != owner.Hash && (actor.Hash != assignedTarget.Hash || actor == assignedTarget)
                && (actor.Hash != reflectedFrom.Hash || actor == reflectedFrom);

        private bool TryGetTargetBody(Shot shot, ActorRef actor, out ActorBody3D body)
        {
            body = default;
            return MatchesShotTarget(shot.context.Owner, shot.assignedTarget, shot.reflectedFrom, actor)
                && GameManager.TryGetTargetSpatial(actor, out _, out ActorMotion3D motion, out body)
                && IsSpatialTargetEligible(shot, actor, motion)
                && GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene world)
                && shot.world == world;
        }

        private bool IsSpatialTargetEligible(Shot shot, ActorRef actor, in ActorMotion3D motion)
            => IsTargetAllowed(shot.shape, shot.context, actor, motion.BodyLayer);

        // 誘導・警告と実際の接触で、陣営・生存状態・レイヤーの条件を共有する。
        private bool IsTargetAllowed(in AttackProfile3D shape, in AttackContext context, ActorRef actor, int bodyLayer)
        {
            ref readonly CharacterFlags flags = ref _data.GetFlags(actor.Hash);
            return flags.ActState != ActState.Dead && !flags.IsVanished
                && (shape.targetLayers.value & (1 << bodyLayer)) != 0
                && AttackTargetRules.CanAffect(context, actor, flags.Belong);
        }

        private CharacterActor3D GetEligibleActor(Shot shot, ActorRef actor)
            => GetEligibleActor(shot.world, shot.shape, shot.context, actor);

        private CharacterActor3D GetEligibleActor(PhysicsScene world, in AttackProfile3D shape, in AttackContext context,
            ActorRef actor)
        {
            if (_data == null || GameManager.Actors?.IsCurrent(actor) != true
                || _data.GetManaged(actor.Hash) is not CharacterActor3D body || body == null
                || body.Actor != actor || !body.IsAlive || !body.Body.enabled
                || !IsTargetAllowed(shape, context, actor, body.Body.gameObject.layer)
                || body.gameObject.scene.GetPhysicsScene() != world)
            {
                return null;
            }
            return body;
        }

        private static bool CanSimulate(Shot shot) =>
            shot.active && shot.visual != null && shot.scene.isLoaded && shot.world.IsValid()
                && (!shot.groundImpact.HasValue || shot.groundImpact.Value.BelongsTo(shot.world));

        private void Retire(Shot shot)
        {
            if (!shot.active) { return; }
            shot.active = false;
            _active.Remove(shot);
            _spatial.Invalidate();
            GameObject warning = shot.warning;
            shot.warning = null;
            ProjectileVisualPool3D.Presenter presenter = shot.presenter;
            shot.presenter = null;
            AttackWarningPresentation.HideGroundImpact(warning);
            shot.visualPool.Return(presenter);
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool PositiveFinite(float value) => value > 0f && float.IsFinite(value);
    }
}
