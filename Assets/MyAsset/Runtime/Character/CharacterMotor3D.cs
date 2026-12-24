using System.Collections.Generic;
using Game.Core;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Runtime
{
    /// <summary>ワールド座標の移動入力を受け、3Dの移動と接地を確定する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterController))]
    public sealed partial class CharacterMotor3D : MonoBehaviour
    {
        private static readonly ProfilerMarker s_SimulateMarker = new("CharacterMotor3D.Simulate");

        public readonly struct GroundContact
        {
            public Collider Surface { get; }
            public Vector3 Point { get; }
            public Vector3 Normal { get; }
            public bool IsGrounded => Surface != null;

            internal GroundContact(Collider surface, Vector3 point, Vector3 normal)
            {
                Surface = surface;
                Point = point;
                Normal = normal;
            }
        }

        private struct DetachedJump
        {
            public CharacterActor3D owner;
            public ActorRef actor;
            public Scene scene;
            public Vector3 landing;
            public float groundSpeed;
            public float deadline;
            public bool interrupted;
        }

        [Header("移動")]
        [SerializeField, Min(0f)] private float moveSpeed = 4.5f;
        [SerializeField, Min(0.01f)] private float jumpHeight = 1.15f;
        [SerializeField, Min(0f), Tooltip("登攀用の段差を登る速さ（m/秒）。0の個体は登れない。")]
        private float climbSpeed;
        [SerializeField, Min(0.01f)] private float gravity = 22f;

        [Header("接地")]
        [SerializeField, Min(0.01f)] private float groundStickSpeed = 2f;
        [SerializeField] private LayerMask groundLayers = Physics.DefaultRaycastLayers;

        private CharacterController _controller;
        private CharacterActor3D _statusOwner;
        private GroundContact _groundFromMove;
        private List<ActorRef> _actorsTouchedByMove;
        private ActorRef _contactOwner;
        private Collider _wallFromMove;
        private Vector3 _wallNormal;
        private double _wallObservedAt;
        private Collider _lastKickedWall;
        private float _verticalSpeed;
        private float _minimumGroundNormalY;
        private double _lastSimulatedFixedTime = double.NegativeInfinity;
        private double _lastSupportedFixedTime = double.NegativeInfinity;
        private (GameActionRuntime Runtime, ActorRef Owner, long Instance) _playerJump;
        private int _playerJumpFinishRevision;
        private DetachedJump _detachedJump;

        /// <summary>直近の移動で接地したコライダーと、ワールド座標の接触点・法線。</summary>
        public GroundContact Ground { get; private set; }
        public bool IsGrounded => Ground.IsGrounded;
        public CollisionFlags Collisions { get; private set; }

        /// <summary>衝突による押し戻しを含めた、直近のワールド速度。</summary>
        public Vector3 Velocity { get; private set; }
        public Vector3 FeetPosition => _controller.transform.TransformPoint(
            _controller.center - Vector3.up * (_controller.height * 0.5f));
        public Vector3 Facing => transform.forward;
        internal LayerMask GroundLayers => groundLayers;
        internal bool HasPendingPlayerJump => _playerJump.Instance != 0;
        internal float MoveSpeed => ResolveMoveSpeed(moveSpeed, ReadMovementStatus());
        internal float Gravity => gravity;
        internal float ClimbSpeed => float.IsFinite(climbSpeed) ? climbSpeed : 0f;
        internal float JumpLaunchSpeed => Mathf.Sqrt(2f * gravity * jumpHeight);
        internal bool IsFinishingEncounterJump => !IsGrounded && HasCurrentDetachedJump();
        internal bool IsGuarding => TryGetGuardingActor(out _);

        private void Awake() => GetBody();

        internal CharacterController GetBody()
        {
            if (_controller == null) { _controller = GetComponent<CharacterController>(); }
            return _controller;
        }

        private bool TryGetGuardingActor(out ActorRef owner)
        {
            owner = _statusOwner != null ? _statusOwner.Actor : default;
            SoACharaDataDic data = GameManager.Data;
            return owner.IsValid && data != null && data.GetDefenseState(owner.Hash).isGuarding;
        }

        private void OnDisable() => ResetMotion();

        internal void BindStatusOwner(CharacterActor3D owner) => _statusOwner = owner;

        private CharacterStatusEffects ReadMovementStatus()
        {
            ActorRef owner = _statusOwner != null ? _statusOwner.Actor : default;
            SoACharaDataDic data = GameManager.Data;
            return owner.IsValid && data != null ? data.GetStatusEffects(owner.Hash) : default;
        }

        private static float ResolveMoveSpeed(float baseSpeed, in CharacterStatusEffects status)
        {
            float speed = baseSpeed * status.MoveSpeedMultiplier;
            return !status.BlocksMovement && float.IsFinite(speed) ? speed : 0f;
        }

        internal void ResetMotion()
        {
            CancelAerialAttack();
            _aerialLightOwner = default;
            Ground = default;
            _wallFromMove = null;
            _lastKickedWall = null;
            Collisions = CollisionFlags.None;
            Velocity = Vector3.zero;
            _verticalSpeed = 0f;
            _detachedJump = default;
            _knockback = default;
            _lastSimulatedFixedTime = double.NegativeInfinity;
            _lastSupportedFixedTime = double.NegativeInfinity;
            FinishPlayerJump();
        }

        private void FixedUpdate()
        {
            if (HasCurrentKnockback())
            {
                SimulateFixedStep(Vector3.zero, false, Time.fixedDeltaTime);
                return;
            }
            if (!_detachedJump.actor.IsValid) { return; }
            if (!HasCurrentDetachedJump() || (IsGrounded && _lastSimulatedFixedTime != Time.fixedTimeAsDouble))
            {
                _detachedJump = default;
                return;
            }
            if (!IsGrounded) { SimulateFixedStep(Vector3.zero, false, Time.fixedDeltaTime); }
        }

        internal void FinishDetachedEncounterJump(CharacterActor3D owner, Vector3 landing, float groundSpeed,
            float deadline, bool interrupted)
        {
            if (!isActiveAndEnabled || !_controller.enabled || IsGrounded || owner == null || owner.Motor != this) { return; }
            _detachedJump = new DetachedJump
            {
                owner = owner,
                actor = owner.Actor,
                scene = owner.gameObject.scene,
                landing = landing,
                groundSpeed = groundSpeed,
                deadline = deadline,
                interrupted = interrupted,
            };
        }

        internal Vector3 EncounterJumpDirection(Vector3 landing, float groundSpeed, float deltaTime)
        {
            float speed = MoveSpeed;
            if (!(speed > 0f) || !(deltaTime > 0f)) { return Vector3.zero; }
            Vector3 offset = landing - FeetPosition;
            offset.y = 0f;
            return Vector3.ClampMagnitude(offset / (speed * deltaTime), groundSpeed / speed);
        }

        private bool HasCurrentDetachedJump() => _detachedJump.actor.IsValid && _detachedJump.owner != null
            && _detachedJump.owner.isActiveAndEnabled && _detachedJump.owner.Actor == _detachedJump.actor && _detachedJump.owner.IsAlive
            && _detachedJump.owner.gameObject.scene == _detachedJump.scene;

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (hit.collider is CharacterController other && EncounterCombat3D.HasEnabledEncounters
                && _statusOwner != null && GameManager.Actors != null
                && ActorObjectKeys.TryGetKey(other.gameObject.GetEntityId(), out int key)
                && GameManager.Actors.TryGet(key, out ActorRef actor))
            {
                _actorsTouchedByMove ??= new List<ActorRef>(2);
                if (_actorsTouchedByMove.Count == 0) { _contactOwner = _statusOwner.Actor; }
                if (!_actorsTouchedByMove.Contains(actor)) { _actorsTouchedByMove.Add(actor); }
            }
            if ((groundLayers.value & (1 << hit.gameObject.layer)) == 0) { return; }
            if (hit.normal.y < _minimumGroundNormalY)
            {
                if (_wallFromMove == null && Mathf.Abs(hit.normal.y) < _minimumGroundNormalY
                    && hit.collider is not CharacterController && hit.rigidbody == null)
                {
                    _wallFromMove = hit.collider;
                    _wallNormal = hit.normal;
                    _wallObservedAt = Time.fixedTimeAsDouble;
                }
                return;
            }

            // 段差で複数の面に触れたときは、足を支える高い面を記録する。
            if (!_groundFromMove.IsGrounded || hit.point.y > _groundFromMove.Point.y)
            {
                _groundFromMove = new GroundContact(hit.collider, hit.point, hit.normal);
            }
        }

        /// <summary>一回の固定ステップを進める。入力はワールドXZ、ジャンプはそのステップでの押下。</summary>
        public void Simulate(Vector3 moveDirection, bool jumpPressed, float deltaTime)
            => Simulate(moveDirection, jumpPressed, deltaTime, oncePerFixedStep: false);

        // 遭遇と通常探索の制御を、同じ固定ステップで重ねて適用しない。
        internal void SimulateFixedStep(Vector3 moveDirection, bool jumpPressed, float deltaTime)
            => Simulate(moveDirection, jumpPressed, deltaTime, oncePerFixedStep: true);

        internal bool CanFaceDirection => !HasCurrentKnockback() && !ReadMovementStatus().BlocksActions;

        internal void FaceDirection(Vector3 facing)
        {
            if (!CanFaceDirection) { return; }
            transform.rotation = Quaternion.LookRotation(facing, Vector3.up);
        }

        internal void SimulateVelocityStep(Vector3 planarVelocity, float deltaTime, bool keepFacing = false)
            => Simulate(planarVelocity, false, deltaTime, oncePerFixedStep: true, useVelocity: true, keepFacing: keepFacing);

        internal void SimulateClimbStep(Vector3 edge)
        {
            Vector3 remaining = edge - FeetPosition;
            Vector3 horizontal = new(remaining.x, 0f, remaining.z);
            if (horizontal.sqrMagnitude < 0.0001f) { return; }
            float step = Time.fixedDeltaTime;
            Vector3 velocity = remaining.y > 0.001f
                ? Vector3.up * Mathf.Min(ClimbSpeed, remaining.y / step)
                : Vector3.ClampMagnitude(horizontal / step, ClimbSpeed);
            Simulate(velocity, false, step, oncePerFixedStep: true, useVelocity: true, climbing: true);
        }

        internal bool SimulatePlayerStep(Vector3 movement, bool jumpPressed, float deltaTime,
            CharacterActor3D player, GameActionRuntime actions, bool sprintHeld = false, bool keepFacing = false)
            => Simulate(movement, jumpPressed, deltaTime, oncePerFixedStep: true, player: player, actions: actions,
                sprintHeld: sprintHeld, keepFacing: keepFacing);

        internal void FinishPlayerJump()
        {
            _runUp = default;
            _groundApproachSpeed = 0f;
            _playerJumpFinishRevision++;
            (GameActionRuntime runtime, ActorRef owner, long instance) = _playerJump;
            _playerJump = default;
            if (instance != 0) { runtime.EndJump3D(owner, instance); }
        }

        private bool Simulate(Vector3 movement, bool jumpPressed, float deltaTime, bool oncePerFixedStep,
            bool useVelocity = false, CharacterActor3D player = null, GameActionRuntime actions = null, bool climbing = false,
            bool sprintHeld = false, bool keepFacing = false)
        {
            using ProfilerMarker.AutoScope sample = s_SimulateMarker.Auto();
            if (!isActiveAndEnabled || !_controller.enabled || deltaTime <= 0f
                || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
            {
                return false;
            }

            bool knockback = HasCurrentKnockback();
            bool traversalOverride = false;
            if (knockback)
            {
                if (_knockback.landed) { return false; }
                movement = _knockback.planarVelocity;
                jumpPressed = false;
                oncePerFixedStep = true;
                useVelocity = true;
            }
            else if (_detachedJump.actor.IsValid)
            {
                if (!HasCurrentDetachedJump()) { _detachedJump = default; }
                else if (IsGrounded)
                {
                    if (_lastSimulatedFixedTime == Time.fixedTimeAsDouble) { return false; }
                    _detachedJump = default;
                }
                else
                {
                    GameActionRuntime detachedActions = GameManager.Actions;
                    _detachedJump.interrupted |= Time.fixedTime >= _detachedJump.deadline
                        || (Collisions & (CollisionFlags.Above | CollisionFlags.Sides)) != 0
                        || (detachedActions != null && (detachedActions.IsMovementBlocked(_detachedJump.actor.Hash)
                            || GameManager.Data.GetStatusEffects(_detachedJump.actor.Hash).BlocksActions));
                    movement = _detachedJump.interrupted ? Vector3.zero
                        : EncounterJumpDirection(_detachedJump.landing, _detachedJump.groundSpeed, deltaTime);
                    jumpPressed = false;
                    oncePerFixedStep = true;
                    useVelocity = false;
                    traversalOverride = true;
                }
            }

            if (oncePerFixedStep)
            {
                double fixedTime = Time.fixedTimeAsDouble;
                if (_lastSimulatedFixedTime == fixedTime) { return false; }
                _lastSimulatedFixedTime = fixedTime;
            }

            CharacterStatusEffects status = knockback ? default : ReadMovementStatus();
            float planarSpeed = 1f;
            if (!knockback)
            {
                if (status.BlocksMovement)
                {
                    movement = Vector3.zero;
                    jumpPressed = false;
                }
                // 回避の速度は共通行動で補正済み。
                if (!useVelocity) { planarSpeed = ResolveMoveSpeed(moveSpeed, status); }
            }

            Vector3 move = new Vector3(movement.x, 0f, movement.z);
            if (!useVelocity) { move = Vector3.ClampMagnitude(move, 1f); }
            if (!knockback && !useVelocity && !traversalOverride && TryGetGuardingActor(out ActorRef guardingActor))
            {
                if (GameManager.Actions?.IsMovementBlocked(guardingActor.Hash) == true) { move = Vector3.zero; }
                if (IsGrounded)
                {
                    CharacterInfo definition = _statusOwner.Definition;
                    float walkSpeed = definition != null ? definition.walkSpeed : 0f;
                    planarSpeed = walkSpeed > 0f ? ResolveMoveSpeed(walkSpeed, status) : 0f;
                }
            }
            else if (!knockback && !keepFacing && move.sqrMagnitude > 0f)
            {
                transform.rotation = Quaternion.LookRotation(move, Vector3.up);
            }

            bool jumpAccepted = false;
            float launchSpeed = 0f;
            Vector3 planarDisplacement = move * (planarSpeed * deltaTime);
            if (jumpPressed && player != null)
            {
                jumpPressed = false;
                ActorRef owner = player.Actor;
                float speed = PlayerJumpLaunchSpeed(owner, player.Definition, deltaTime);
                int finishRevision = _playerJumpFinishRevision;
                if (speed > 0f && actions != null && actions.TryBeginJump3D(owner, out long instance))
                {
                    // 開始通知で中断されても、この押下の消費は確定している。
                    jumpAccepted = true;
                    if (finishRevision != _playerJumpFinishRevision || this == null || !isActiveAndEnabled
                        || !_controller.enabled || player == null
                        || !player.isActiveAndEnabled || !player.IsAlive || player.Actor != owner)
                    {
                        actions.EndJump3D(owner, instance);
                        return true;
                    }
                    if (actions.Execution.TryGetInstance(instance, out _))
                    {
                        _playerJump = (actions, owner, instance);
                        launchSpeed = speed;
                    }
                }
                else if (speed <= 0f && !IsGrounded && owner.IsValid
                    && TryWallKick(GameManager.Data.GetFlags(owner.Hash).AbilityFlags, deltaTime, out Vector3 kickVelocity))
                {
                    jumpAccepted = true;
                    planarDisplacement = kickVelocity * deltaTime;
                }
            }

            _groundApproachSpeed = 0f;
            if (player != null && !knockback && !traversalOverride && !IsGuarding && !status.BlocksActions
                && move.sqrMagnitude > 0f && planarSpeed > 0f)
            {
                float multiplier = PlayerSpeedMultiplier(player.Actor, move, sprintHeld, jumpAccepted, launchSpeed, deltaTime);
                planarDisplacement *= multiplier;
                if (IsGrounded && !jumpAccepted) { _groundApproachSpeed = planarSpeed * multiplier; }
            }
            else { _runUp = default; }

            bool supported = IsGrounded;
            climbing &= !knockback && !traversalOverride && !status.BlocksMovement;
            if (climbing) { _verticalSpeed = 0f; }
            float gravityScale = player != null && !knockback && !traversalOverride && !status.BlocksMovement
                ? ApplyAerialMovement(player, deltaTime, ref planarDisplacement) : 1f;
            float verticalDistance = climbing ? movement.y * deltaTime
                : CalculateVerticalDistance(jumpPressed, launchSpeed, deltaTime, gravityScale);
            Vector3 displacement = planarDisplacement + Vector3.up * verticalDistance;
            _groundFromMove = default;
            _wallFromMove = null;
            _minimumGroundNormalY = Mathf.Max(0.01f, Mathf.Cos(_controller.slopeLimit * Mathf.Deg2Rad));

            Vector3 previousPosition = transform.position;
            _actorsTouchedByMove?.Clear();
            Collisions = _controller.Move(displacement);
            Velocity = (transform.position - previousPosition) / deltaTime;
            Ground = verticalDistance <= 0f && (Collisions & CollisionFlags.Below) != 0 ? _groundFromMove : default;
            // 衝突コールバック中は Transform が移動前を指す。Move が確定した足元・支持床を報告する。
            if (_actorsTouchedByMove is { Count: > 0 } && _statusOwner != null && _statusOwner.Actor == _contactOwner)
            {
                foreach (ActorRef other in _actorsTouchedByMove) { EncounterCombat3D.ReportBodyContact(_statusOwner, other); }
            }
            if (IsGrounded || (_verticalSpeed > 0f && (Collisions & CollisionFlags.Above) != 0))
            {
                _verticalSpeed = 0f;
            }
            if (launchSpeed > 0f || (jumpPressed && supported)) { _lastSupportedFixedTime = double.NegativeInfinity; }
            else if (supported || IsGrounded) { _lastSupportedFixedTime = Time.fixedTimeAsDouble; }
            if (IsGrounded)
            {
                _lastKickedWall = null;
                _aerialLightOwner = default;
            }
            if (knockback && IsGrounded) { _knockback.landed = true; }
            if (IsGrounded && _playerJump.Instance != 0) { FinishPlayerJump(); }
            if (IsGrounded && player != null) { LandAerialAttack(player); }
            return jumpAccepted;
        }

        private bool TryWallKick(AbilityFlag abilities, float deltaTime, out Vector3 planarVelocity)
        {
            planarVelocity = Vector3.zero;
            Collider wall = _wallFromMove;
            if (wall == null || wall == _lastKickedWall || !wall.enabled || !wall.gameObject.activeInHierarchy
                || wall.gameObject.scene.GetPhysicsScene() != gameObject.scene.GetPhysicsScene()
                || Time.fixedTimeAsDouble - _wallObservedAt > deltaTime + 0.000001) { return false; }

            Vector2 kick = AdvancedMovementLogic.TryWallKick(abilities, isTouchingWall: true,
                jumpPressed: true, isFacingRight: true);
            if (kick == Vector2.zero) { return false; }
            _lastKickedWall = wall;
            planarVelocity = Vector3.ProjectOnPlane(_wallNormal, Vector3.up).normalized * kick.x;
            _verticalSpeed = kick.y;
            return true;
        }

        private float PlayerJumpLaunchSpeed(ActorRef owner, CharacterInfo definition, float deltaTime)
        {
            if (!owner.IsValid || definition == null || !(definition.jumpHeight > 0f)) { return 0f; }
            if (!IsGrounded)
            {
                float coyoteTime = GameManager.Data.GetMoveParams(owner.Hash).coyoteTime;
                if (!(coyoteTime > 0f) || !float.IsFinite(coyoteTime)
                    || Time.fixedTimeAsDouble - _lastSupportedFixedTime > coyoteTime) { return 0f; }
            }

            float speed = Mathf.Sqrt(2f * gravity * definition.jumpHeight);
            return speed > 0.5f * gravity * deltaTime && float.IsFinite(speed) ? speed : 0f;
        }

        private float CalculateVerticalDistance(bool jumpPressed, float launchSpeed, float deltaTime, float gravityScale)
        {
            if (launchSpeed > 0f) { _verticalSpeed = launchSpeed; }
            else if (IsGrounded)
            {
                if (!jumpPressed)
                {
                    return -groundStickSpeed * deltaTime;
                }

                _verticalSpeed = JumpLaunchSpeed;
            }

            float nextVerticalSpeed = _verticalSpeed - gravity * gravityScale * deltaTime;
            float distance = (_verticalSpeed + nextVerticalSpeed) * (0.5f * deltaTime);
            _verticalSpeed = nextVerticalSpeed;
            return distance;
        }
    }
}
