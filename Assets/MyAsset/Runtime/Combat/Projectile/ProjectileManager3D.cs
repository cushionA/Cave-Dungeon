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
            private readonly ExplosiveProp3D _selectedProp;
            private readonly ulong _selectedPropGeneration;
            private readonly Action<ActorRef, long> _confirmAssignedDetonation;

            // 既定値は通常の着弾。AIは許可した装置だけを起爆し、未指定なら着弾だけ行う。
            internal ExplosiveContact(Collider allowed, ExplosiveProp3D selectedProp = null,
                ulong selectedPropGeneration = 0, Action<ActorRef, long> confirmAssignedDetonation = null)
            {
                _restricted = true;
                _allowed = allowed;
                _selectedProp = selectedProp;
                _selectedPropGeneration = selectedPropGeneration;
                _confirmAssignedDetonation = confirmAssignedDetonation;
            }

            internal bool Allows(Collider contact) => !_restricted || contact == _allowed;
            internal bool TargetsProp => !ReferenceEquals(_allowed, null);

            internal void TryDetonate(ExplosiveProp3D prop, in AttackContext context, Scene scene, PhysicsScene world, long actionId)
            {
                if (_restricted && (prop != _selectedProp || prop.Generation != _selectedPropGeneration
                    || prop.gameObject.scene != scene)) { return; }
                if (_confirmAssignedDetonation != null && actionId == 0) { return; }
                if (prop.TryDetonate(context, world)) { _confirmAssignedDetonation?.Invoke(context.Owner, actionId); }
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
            public Vector3? throwVelocity;
            public bool burstOnStop;
            public Action<Vector3> presentImpact;
            public float stepStart;
            public float stepDuration;
            public float stepEnd;
            public float remainingDistance;
            public float appearRemaining;
            public float moveStartRemaining;
            public float NextDelay => appearRemaining > 0f ? appearRemaining : moveStartRemaining;
            public bool IsWaiting => appearRemaining > 0f || moveStartRemaining > 0f;
            public bool partOfVolley;
            public int remainingHits;
            public HashSet<ActorRef> hitActors;
            public bool active;
            public AttackProfile3D shape;
            public BulletProfile profile;
            public ChildBulletConfig child;
            public ChildBulletClock childClock;
            public GameObject visualPrefab;
            public int splitTargetHash;
            public MagicType magicType;
            public int healAmount;
            public AttackMotionData attack;
            public AttackContext context;
            public PlayerProgression3D.ProjectileCredit reward;
            public ActorRef assignedTarget;
            public ActorRef explicitTarget;
            public float requiredLockRange;
            public float? manualLaunchAngle;
            public Vector3? fallenCenter;
            public bool suppressLockWarning;
            public bool canReleaseExplicitLock;
            public ActorRef automaticTarget;
            public int shooterLayerMask;
            public ActorRef reflectedFrom;
            public GroundAttack3D? groundImpact;
            public GroundAttackWarning3D.Lease warning;
            public ExplosiveContact explosiveContact;
            public EncounterCombat3D.ProjectileObstructionRecipient obstructionRecipient;
            public BossEncounter3D.ShotOutcome bossShots;

            public float Speed => Mathf.Max(0f, profile.speed + profile.acceleration * elapsed);
        }

        private struct Contact
        {
            public bool found;
            public bool emitTimed;
            public bool continueArc;
            public float distance;
            public ActorRef actor;
            public Collider propCollider;
            public ActorRef reflector;
            public Vector3 normal;
        }

        private readonly struct ContactTrace
        {
            public readonly PhysicsScene world;
            public readonly Vector3 position;
            public readonly Vector3 direction;
            public readonly AttackProfile3D shape;
            public readonly AttackContext context;
            public readonly MagicType magicType;
            public readonly HashSet<ActorRef> hitActors;
            public readonly int splitTargetHash;
            public readonly ActorRef assignedTarget;
            public readonly ActorRef reflectedFrom;

            public ContactTrace(PhysicsScene world, Vector3 position, Vector3 direction, in AttackProfile3D shape,
                in AttackContext context, ActorRef assignedTarget = default, ActorRef reflectedFrom = default,
                MagicType magicType = MagicType.Attack, HashSet<ActorRef> hitActors = null, int splitTargetHash = 0)
            {
                this.world = world;
                this.position = position;
                this.direction = direction;
                this.shape = shape;
                this.context = context;
                this.magicType = magicType;
                this.hitActors = hitActors;
                this.splitTargetHash = splitTargetHash;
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

        internal bool HasCombatShot(CharacterActor3D knight)
        {
            var world = knight.gameObject.scene.GetPhysicsScene();
            ActorRef target = knight.Actor;
            CharacterBelong side = _data.GetFlags(target.Hash).Belong;
            foreach (Shot shot in _active)
            {
                if (shot.world == world && shot.magicType == MagicType.Attack && CanSimulate(shot)
                    && (shot.context.Owner == target || AttackTargetRules.CanAffect(shot.context.Owner,
                        shot.context.Belong, target, side, AttackTargetRelation.Hostile))) { return true; }
            }
            return false;
        }

        internal bool IsLaunchingVolley(ActorRef owner)
        {
            foreach (Shot shot in _active)
            {
                if (shot.partOfVolley && shot.IsWaiting && shot.context.Owner == owner && CanSimulate(shot))
                {
                    return true;
                }
            }
            return false;
        }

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
            ExplosiveContact explosiveContact = default, float? manualLaunchAngle = null, Vector3? fallenCenter = null,
            float requiredLockRange = 0f)
            => SpawnWithProfile(scene, position, direction, shape, magic, magic.bulletProfile, attack, context,
                explicitTarget, explosiveContact, manualLaunchAngle, fallenCenter, requiredLockRange);

        private bool SpawnWithProfile(Scene scene, Vector3 position, Vector3 direction, in AttackProfile3D shape,
            in MagicDefinition magic, in BulletProfile profile, in AttackMotionData attack, in AttackContext context,
            ActorRef explicitTarget, ExplosiveContact explosiveContact, float? manualLaunchAngle, Vector3? fallenCenter,
            float requiredLockRange)
        {
            Shot shot = CreateShot(scene, position, direction, shape, magic, profile, attack, context,
                fallenCenter.HasValue ? default : explicitTarget);
            if (shot == null) { return false; }
            shot.requiredLockRange = requiredLockRange;
            if (shot.IsWaiting && IsCasterHomingShot(shot.profile)) { shot.manualLaunchAngle = manualLaunchAngle; }
            if (fallenCenter.HasValue)
            {
                // 世代違いへの誤命中は防ぎつつ、警告と飛行中の自動再捕捉を止める。
                shot.assignedTarget = explicitTarget;
                shot.fallenCenter = fallenCenter;
                StopHoming(shot);
            }
            shot.explosiveContact = explosiveContact;
            GroundAttackWarning3D.Lease warning = default;
            return ActivateShot(shot, GameManager.ResolveCombatPrefab3D(magic.projectilePrefabGuid, magic.projectilePrefab),
                ref warning);
        }

        internal enum LaunchTargetState { Normal, Lost, ManualMark }

        private static bool IsCasterHomingShot(in BulletProfile profile)
            => !profile.spawnAtTarget && profile.moveType == BulletMoveType.Homing;

        private static bool CanLaunch(in BulletProfile profile, LaunchTargetState state, bool fallen) => state switch
        {
            LaunchTargetState.Lost => profile.spawnAtTarget,
            LaunchTargetState.ManualMark when fallen => IsCasterHomingShot(profile),
            _ => true,
        };

        private static float SpreadOffset(int index, int count, float angle)
        {
            if (count <= 1) { return 0f; }
            return angle == 360f ? angle / count * index : -angle / 2f + angle / (count - 1) * index;
        }

        internal void SpawnSpread(Scene scene, Vector3 position, Vector3 direction, float spreadAngle,
            in AttackProfile3D shape, in MagicDefinition magic, in AttackMotionData attack,
            in AttackContext context, ActorRef explicitTarget, ExplosiveContact explosiveContact,
            bool multiLock = false, LaunchTargetState targetState = LaunchTargetState.Normal, Vector3? fallenCenter = null,
            float requiredLockRange = 0f, bool fixedAim = false)
        {
            // マルチロックは扇状の基本弾を各標的1発に置き換える。追加設定は標的ごとに1組。
            int count = multiLock ? 1 : magic.bulletCount;
            if (!CanLaunch(magic.bulletProfile, targetState, fallenCenter.HasValue)) { count = 0; }
            bool manual = targetState == LaunchTargetState.ManualMark;
            for (int i = 0; i < count; i++)
            {
                float offset = SpreadOffset(i, count, spreadAngle);
                Vector3 heading = offset == 0f ? direction : Quaternion.AngleAxis(offset, Vector3.up) * direction;
                if (!Spawn(scene, position, heading, shape, magic, attack, context, explicitTarget, explosiveContact,
                    manual ? offset : null, fallenCenter, requiredLockRange))
                {
                    return;
                }
            }

            foreach (ref readonly BulletProfile additional in magic.additionalShots.AsSpan())
            {
                if (!CanLaunch(additional, targetState, fallenCenter.HasValue)) { continue; }
                BulletProfile profile = additional;
                if (fixedAim) { profile.homingSearchRadius3D = 0f; }
                Vector3 heading = profile.spreadAngle == 0f
                    ? direction : Quaternion.AngleAxis(profile.spreadAngle, Vector3.up) * direction;
                if (!SpawnWithProfile(scene, position, heading, shape, magic, profile, attack, context,
                    explicitTarget, explosiveContact, manual ? profile.spreadAngle : null, fallenCenter, requiredLockRange))
                {
                    return;
                }
            }
        }

        internal static bool SupportsImpact(MagicType type, int healAmount, bool hasEffects, bool groundImpact)
            => type switch
            {
                MagicType.Attack => true,
                MagicType.Recover => !groundImpact && healAmount > 0,
                MagicType.Support => !groundImpact && hasEffects,
                _ => false,
            };

        private Shot CreateShot(Scene scene, Vector3 position, Vector3 direction, in AttackProfile3D shape,
            in MagicDefinition magic, in BulletProfile profile, in AttackMotionData attack, in AttackContext context,
            ActorRef explicitTarget, GroundAttack3D? groundImpact = null)
        {
            if (_data == null || !isActiveAndEnabled || _isClearing || !scene.isLoaded
                || !IsFinite(position) || !IsFinite(direction) || !float.IsFinite(direction.sqrMagnitude)
                || !PositiveFinite(shape.projectileRadius) || !profile.IsValidFlight3D()
                || !magic.childBullet.IsValid3D(magic.magicType, groundImpact.HasValue)
                || !SupportsImpact(magic.magicType, magic.healAmount, context.HasStatusEffects, groundImpact.HasValue)
                || (explicitTarget == context.Owner && magic.magicType == MagicType.Attack)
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
                appearRemaining = profile.appearDelay,
                moveStartRemaining = profile.moveStartDelay,
                partOfVolley = attack.actionInstanceId != 0
                    && (magic.bulletCount > 1 || magic.additionalShots is { Length: > 0 }),
                shape = shape,
                profile = profile,
                child = magic.childBullet,
                childClock = new ChildBulletClock(magic.childBullet),
                magicType = magic.magicType,
                healAmount = magic.healAmount,
                remainingHits = Math.Max(1, profile.hitLimit),
                attack = attack,
                context = context,
                assignedTarget = explicitTarget,
                explicitTarget = explicitTarget,
                shooterLayerMask = 1 << owner.Body.gameObject.layer,
                groundImpact = groundImpact,
            };
            if (explicitTarget.IsValid)
            {
                CharacterActor3D target = GetTarget(shot, explicitTarget);
                if (target == null)
                {
                    if (!groundImpact.HasValue && !profile.spawnAtTarget) { return null; }
                    shot.explicitTarget = default;
                }
                else if (profile.spawnAtTarget)
                {
                    shot.position = target.Body.bounds.center;
                }
            }
            if (magic.magicType == MagicType.Attack && !groundImpact.HasValue && explicitTarget.IsValid && attack.actionInstanceId != 0
                && context.Belong == CharacterBelong.Enemy)
            {
                shot.obstructionRecipient = EncounterCombat3D.CaptureProjectileObstructionRecipient(owner);
            }
            if (magic.magicType == MagicType.Attack && (context.Belong & CharacterBelong.Enemy) != 0)
            {
                shot.bossShots = EncounterCombat3D.CaptureBossShots(owner);
            }
            shot.canReleaseExplicitLock = shot.explicitTarget.IsValid;
            return shot;
        }

        private bool ActivateShot(Shot shot, GameObject prefab, ref GroundAttackWarning3D.Lease warning, Shot parent = null)
        {
            shot.reward = parent != null ? parent.reward
                : new PlayerProgression3D.ProjectileCredit(shot.IsWaiting ? default : shot.context.Owner);
            shot.visualPrefab = prefab;
            shot.visualPool = GetVisualPool(shot.scene);
            shot.presenter = shot.visualPool.Rent(prefab, shot.position, shot.direction, shot.shape.projectileRadius);
            shot.warning = warning;
            warning = default;
            shot.active = true;
            _active.Add(shot);
            _spatial.Invalidate();
            try
            {
                if (shot.appearRemaining == 0f) { ShowProjectile(shot); }
                if (shot.active && !shot.IsWaiting && shot.child.trigger == ChildBulletTrigger.OnActivate)
                {
                    EmitChildren(shot, shot.position);
                }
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
                    if (!CanSimulate(shot) || shot.IsWaiting || shot.magicType != MagicType.Attack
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
                    if (shot.magicType != MagicType.Attack || shot.suppressLockWarning
                        || shot.explicitTarget != target || !CanSimulate(shot)
                        || shot.IsWaiting || shot.Speed <= 0f) { continue; }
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

        internal bool HasShotForAction(long actionId)
        {
            foreach (Shot shot in _active)
            {
                if (shot.attack.actionInstanceId == actionId && CanSimulate(shot)) { return true; }
            }
            return false;
        }

        internal void SimulationTick(float deltaTime, bool transformsCurrent = false)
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
                // 直接実行や、被弾・起爆の通知後には共有アクションの同期結果を再利用できない。
                if (!transformsCurrent) { Physics.SyncTransforms(); }
                foreach (Shot shot in _tick)
                {
                    shot.stepStart = 0f;
                    shot.stepDuration = 0f;
                    if (!shot.active) { continue; }
                    if (!CanSimulate(shot)) { Retire(shot); continue; }
                    if (!shot.IsWaiting) { BeginFlight(shot, deltaTime); }
                }
                AdvanceContacts(deltaTime);
            }
            finally
            {
                _tick.Clear();
                _isTicking = false;
            }
        }

        private void BeginFlight(Shot shot, float deltaTime)
        {
            Vector3? targetCenter = null;
            if (shot.explicitTarget.IsValid)
            {
                if (TryGetTargetBody(shot, shot.explicitTarget, out ActorBody3D target)) { targetCenter = target.center; }
                else { shot.explicitTarget = default; }
            }

            bool launching = shot.IsWaiting;
            if (launching)
            {
                // 表示・発射はそれぞれの時刻で射手と標的を再検査する。先行した弾が射手を倒す場合がある。
                float wait = Mathf.Min(shot.NextDelay, deltaTime - shot.stepStart);
                shot.stepStart += wait;
                if (!PrepareLaunch(shot, targetCenter, wait)) { return; }
                shot.reward = shot.reward.TransferTo(shot.context.Owner);
            }
            if (!shot.visual.activeSelf) { ShowProjectile(shot); }
            if (!CanSimulate(shot)) { Retire(shot); return; }
            if (launching && shot.child.trigger == ChildBulletTrigger.OnActivate)
            {
                EmitChildren(shot, shot.position);
                if (!CanSimulate(shot)) { Retire(shot); return; }
            }
            float duration = Mathf.Min(deltaTime - shot.stepStart, shot.profile.lifeTime - shot.elapsed);
            if (duration > 0f)
            {
                PrepareFlight(shot, targetCenter ?? ResolveAutomaticHomingTarget(shot), duration);
            }
        }

        internal void CaptureWaitingMark(ActorRef dead, PhysicsScene world, Vector3 center)
        {
            foreach (Shot shot in _active)
            {
                if (!shot.IsWaiting || !shot.manualLaunchAngle.HasValue || shot.explicitTarget != dead
                    || shot.world != world) { continue; }
                shot.fallenCenter = center;
                StopHoming(shot);
            }
        }

        private bool PrepareLaunch(Shot shot, Vector3? targetCenter, float wait)
        {
            // 受理済みの弾は行動が終わっても残す。射手の世代を参照するのは離れるまで。
            if (!MultiLockTargeting3D.TryGetActor(shot.context.Owner, out CharacterActor3D owner)
                || owner.gameObject.scene.GetPhysicsScene() != shot.world)
            {
                Retire(shot);
                return false;
            }
            // 共通行動を経由しない直接発射では呼び出し側の指定座標を保つ。
            Vector3? fallback = shot.attack.actionInstanceId == 0 && !shot.profile.spawnAtTarget
                ? shot.position : null;
            Vector3 position = shot.profile.spawnAtTarget && targetCenter.HasValue ? targetCenter.Value
                : shot.shape.shape == AttackShape3D.Projectile ? MultiLockTargeting3D.Origin(owner, shot.shape, fallback)
                : shot.position;
            if (!IsFinite(position)) { Retire(shot); return false; }
            // 出現と発射の待機中は射出口が動く。追加弾の開き角を保って死亡地点を狙う。
            if (shot.fallenCenter.HasValue && shot.manualLaunchAngle.HasValue)
            {
                Vector3 aim = shot.fallenCenter.Value - position;
                if (aim.sqrMagnitude > .0001f)
                {
                    shot.direction = Quaternion.AngleAxis(shot.manualLaunchAngle.Value, Vector3.up) * aim.normalized;
                }
            }
            MoveShot(shot, position);
            if (shot.appearRemaining > 0f)
            {
                shot.appearRemaining -= wait;
                if (shot.appearRemaining > 0f) { return false; }
            }
            else { shot.moveStartRemaining -= wait; }
            if (shot.moveStartRemaining == 0f)
            {
                if (shot.requiredLockRange > 0f && (!targetCenter.HasValue ||
                    !MultiLockTargeting3D.TryGetCandidate(owner.Actor, _data.GetFlags(owner.ObjectHash).Belong,
                        shot.world, MultiLockTargeting3D.Origin(owner, shot.shape), shot.explicitTarget, shot.shape,
                        AttackTargetRelation.Hostile, shot.requiredLockRange, true, out _)))
                {
                    Retire(shot);
                    return false;
                }
                return true;
            }
            if (!shot.visual.activeSelf) { ShowProjectile(shot); }
            return false;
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

        private void PrepareFlight(Shot shot, Vector3? targetCenter, float duration)
        {
            using ProfilerMarker.AutoScope sample = s_AdvanceMarker.Auto();
            if (!shot.groundImpact.HasValue && targetCenter.HasValue && shot.profile.moveType == BulletMoveType.Homing)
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

            if (shot.throwVelocity is Vector3 velocity)
            {
                // 各区間の平均速度で球を掃引し、低フレームレートでも放物線と地形の接触を拾う。
                duration = Mathf.Min(duration, .04f);
                Vector3 average = velocity + Vector3.down * (ThrowGravity * duration * .5f);
                shot.throwVelocity = velocity + Vector3.down * (ThrowGravity * duration);
                shot.profile.speed = average.magnitude;
                if (shot.profile.speed > 0f) { shot.direction = average.normalized; }
            }
            float distance = shot.Speed * duration;
            if (!float.IsFinite(distance)) { Retire(shot); return; }
            shot.stepEnd = shot.stepStart + duration;
            shot.stepDuration = duration;
            shot.childClock.Advance(duration, shot.elapsed, shot.profile.lifeTime);
            shot.remainingDistance = distance;
        }

        private Contact NextContact(Shot shot)
        {
            float distance = shot.remainingDistance;
            if (shot.groundImpact is GroundAttack3D impact)
            {
                float landing = (FlightDestination(impact, shot.shape) - shot.position).magnitude;
                return new Contact { found = landing <= distance || Mathf.Approximately(landing, distance), distance = landing };
            }
            Contact contact = FindFirstContact(shot, distance);
            if (shot.magicType != MagicType.Attack || shot.reflectedFrom.IsValid || distance <= 0f
                || !ProjectileReflectionShield3D.TryFindContact(shot.context, shot.world, shot.position, shot.direction,
                    distance, shot.shape.projectileRadius, out float hitDistance, out Vector3 normal,
                    out CharacterActor3D reflector, out ActorRef bearer)
                || (contact.found && hitDistance >= contact.distance
                    && (contact.actor != bearer || !Mathf.Approximately(hitDistance, contact.distance))))
            {
                return contact;
            }
            return new Contact { found = true, distance = hitDistance, reflector = reflector.Actor, normal = normal };
        }

        private void Reflect(Shot shot, in Contact contact)
        {
            ActorRef newOwner = contact.reflector;
            Vector3 impact = shot.position + shot.direction * contact.distance;
            shot.bossShots = null;
            shot.reflectedFrom = shot.context.Owner;
            shot.context = shot.context.Reflect(newOwner, _data.GetFlags(newOwner.Hash).Belong);
            shot.reward = shot.reward.TransferTo(newOwner);
            shot.shape.targetLayers = shot.shape.targetLayers.value | shot.shooterLayerMask;
            shot.assignedTarget = default;
            StopHoming(shot);
            shot.attack.actionInstanceId = 0;
            shot.explosiveContact = new ExplosiveContact(null);
            shot.throwVelocity = null;
            shot.direction = Vector3.Reflect(shot.direction, contact.normal).normalized;
            MoveShot(shot, impact);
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

        private void ApplyRestoration(Shot shot, CharacterActor3D recipient, ActorRef actor)
        {
            if (recipient == null) { return; }
            Vector3 position = recipient.Body.bounds.center;
            if (shot.magicType == MagicType.Recover)
            {
                ref CharacterResources resources = ref _data.GetResources(actor.Hash);
                int maximum = _data.GetVitalLimits(actor.Hash).maxHp;
                if (resources.currentHp < maximum)
                {
                    resources.currentHp = (int)Math.Min(maximum, (long)resources.currentHp + shot.healAmount);
                }
            }
            if (shot.context.HasStatusEffects)
            {
                GameManager.StatusEffects.ApplyApplications(shot.context, actor.Hash, GuardResult.NoGuard, 0f);
            }
            AttackPresentation3D.Play(shot.scene, position, Quaternion.identity, shot.attack.hitPresentation3D);
        }

        private static DamageResult ApplyDamage(Shot shot, CharacterActor3D defender, ActorRef actor, Vector3 origin,
            Vector3? incoming = null)
        {
            DamageReceiver receiver = defender != null ? defender.Damageable : null;
            if (receiver == null) { return default; }
            DamageData damage = CombatDataHelper.BuildDamageData(shot.context.Owner.Hash, actor.Hash,
                shot.attack, shot.context.AttackStats, isProjectile: true);
            shot.context.ApplyTo(ref damage, actor);
            return receiver.ReceiveProjectileDamage3D(damage, origin, shot.world, shot.attack.hitPresentation3D, incoming, shot.reward);
        }

        private static ProjectileSpatialSample<PhysicsScene> SampleFlight(Shot shot)
            => shot.active && !shot.IsWaiting ? new ProjectileSpatialSample<PhysicsScene>(shot.world, shot.position) : default;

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
                shot.context, shot.assignedTarget, shot.reflectedFrom, shot.magicType, shot.hitActors, shot.splitTargetHash), distance);

        internal bool CanReachTargetFrom(PhysicsScene world, Vector3 origin, Vector3 targetCenter,
            in AttackProfile3D profile, in AttackContext context, ActorRef target, float range)
            => target.IsValid && FirstActorOnShot(world, origin, targetCenter, profile, context, target, range) == target;

        internal ActorRef FirstActorOnShot(PhysicsScene world, Vector3 origin, Vector3 targetCenter,
            in AttackProfile3D profile, in AttackContext context, ActorRef target, float range)
        {
            Vector3 offset = targetCenter - origin;
            float distance = offset.magnitude;
            if (!world.IsValid() || !PositiveFinite(distance) || distance > range) { return default; }
            var trace = new ContactTrace(world, origin, offset / distance, profile, context, target);
            return FindFirstContact(trace, distance).actor;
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
            if (trace.magicType == MagicType.Attack && (trace.shape.targetLayers.value & layer) != 0
                && ExplosiveProp3D.FindLiveContact(collider) != null)
            {
                if (tie && (contact.propCollider == null
                    || ExplosiveProp3D.CompareContactOrder(collider, contact.propCollider) >= 0)) { return; }
                propCollider = collider;
            }
            else if (GameManager.TryGetCharacterCollider(collider, out actor))
            {
                if (actor.Hash == trace.splitTargetHash || trace.hitActors?.Contains(actor) == true) { return; }
                if (GetTarget(trace.world, trace.shape, trace.context, trace.assignedTarget, trace.reflectedFrom,
                    actor) == null || !CanReceiveEffect(trace.magicType, trace.context, actor)) { return; }
                // 同距離は遮蔽物、個体、爆発物の順。個体同士はHashで決める。
                if (tie && contact.propCollider == null
                    && (!contact.actor.IsValid || actor.Hash >= contact.actor.Hash)) { return; }
            }
            else if ((trace.shape.obstructionLayers.value & layer) == 0) { return; }

            contact = new Contact { found = true, distance = distance, actor = actor, propCollider = propCollider };
        }

        private CharacterActor3D GetTarget(Shot shot, ActorRef actor)
            => actor.Hash == shot.splitTargetHash ? null
                : GetTarget(shot.world, shot.shape, shot.context, shot.assignedTarget, shot.reflectedFrom, actor);

        private CharacterActor3D GetTarget(PhysicsScene world, in AttackProfile3D shape, in AttackContext context,
            ActorRef assignedTarget, ActorRef reflectedFrom, ActorRef actor)
            => MatchesShotTarget(context.Owner, assignedTarget, reflectedFrom, actor)
                ? GetEligibleActor(world, shape, context, actor) : null;

        private static bool MatchesShotTarget(ActorRef owner, ActorRef assignedTarget, ActorRef reflectedFrom, ActorRef actor)
            => (actor.Hash != owner.Hash || (actor == owner && assignedTarget == owner))
                && (actor.Hash != assignedTarget.Hash || actor == assignedTarget)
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
            => actor.Hash != shot.splitTargetHash && shot.hitActors?.Contains(actor) != true
                && IsTargetAllowed(shot.shape, shot.context, actor, motion.BodyLayer)
                && CanReceiveEffect(shot.magicType, shot.context, actor);

        // 純回復はHP満タンの味方を通過する。追加効果がある弾は満タンでも命中させる。
        private bool CanReceiveEffect(MagicType type, in AttackContext context, ActorRef actor)
            => type != MagicType.Recover || context.HasStatusEffects
                || _data.GetResources(actor.Hash).currentHp < _data.GetVitalLimits(actor.Hash).maxHp;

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
            GroundAttackWarning3D.Lease warning = shot.warning;
            shot.warning = default;
            ProjectileVisualPool3D.Presenter presenter = shot.presenter;
            shot.presenter = null;
            warning.Hide();
            shot.visualPool.Return(presenter);
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool PositiveFinite(float value) => value > 0f && float.IsFinite(value);
    }
}
