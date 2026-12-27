using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class CharacterMotor3D
    {
        private struct AerialAttack
        {
            public GameActionRuntime runtime;
            public ActorRef owner;
            public long instance;
            public ActionVariant variant;
            public AttackExecutionSettings settings;
            public Vector3 forward;
            public bool started;
        }

        private AerialAttack _aerial;
        private ActorRef _aerialLightOwner;
        private (ActorRef Owner, Vector3 Direction, float Multiplier) _runUp;
        private float _groundApproachSpeed;

        internal bool HasRunUp(ActorRef owner) => owner.IsValid && _runUp.Owner == owner
            && IsGrounded && _groundApproachSpeed > 0f && Time.fixedTimeAsDouble - _lastSimulatedFixedTime <= Time.fixedDeltaTime * 1.5
            && Vector3.Dot(Velocity, _runUp.Direction) >= _groundApproachSpeed * .85f;

        internal float LightOpenerExtraTime(ActorRef owner, in AttackExecutionSettings settings)
        {
            // 押下と同時にスティックを離しても直前の実移動を使う。壁押し・横移動・回避には乗せない。
            if (!IsGrounded || _groundApproachSpeed <= 0f
                || Time.fixedTimeAsDouble - _lastSimulatedFixedTime > Time.fixedDeltaTime * 1.5
                || Vector3.Dot(Velocity, Facing) < _groundApproachSpeed * 0.85f) { return 0f; }
            return _runUp.Owner == owner ? settings.SprintLightExtraTime : settings.ForwardLightExtraTime;
        }

        internal bool HasUsedAerialLight(ActorRef owner) => owner.IsValid && _aerialLightOwner == owner;

        private float PlayerSpeedMultiplier(ActorRef owner, Vector3 move, bool sprintHeld, bool jumpAccepted,
            float launchSpeed, float deltaTime)
        {
            if (owner.IsValid && IsGrounded && !jumpAccepted && sprintHeld
                && GroundMovementLogic.TrySprintStep(ref GameManager.Data.GetResources(owner.Hash).currentStamina,
                    deltaTime, GameManager.Data.GetMoveParams(owner.Hash), out float multiplier))
            {
                _runUp = (owner, move.normalized, multiplier);
                return multiplier;
            }

            // 直前に実際に走った方向への跳躍だけが助走を引き継ぐ。崖からの落下には加算しない。
            if (owner.IsValid && _runUp.Owner == owner && _playerJump.Owner == owner
                && (launchSpeed > 0f || (!jumpAccepted && !IsGrounded))
                && Vector3.Dot(Velocity, _runUp.Direction) > 0f)
            {
                float forward = Vector3.Dot(move.normalized, _runUp.Direction);
                if (forward > 0f) { return Mathf.Lerp(1f, _runUp.Multiplier, forward); }
            }
            _runUp = default;
            return 1f;
        }

        internal void BeginAerialAttack(GameActionRuntime runtime, in ActionExecution attack, ActionVariant variant,
            in AttackExecutionSettings settings)
        {
            if (variant == ActionVariant.Aerial) { _aerialLightOwner = attack.ownerRef; }
            _aerial = new AerialAttack
            {
                runtime = runtime, owner = attack.ownerRef, instance = attack.instanceId, variant = variant,
                settings = settings, forward = Vector3.ProjectOnPlane(Facing, Vector3.up).normalized,
            };
        }

        internal void CancelAerialAttack()
        {
            AerialAttack attack = _aerial;
            _aerial = default;
            if (attack.instance != 0 && ReferenceEquals(attack.runtime, GameManager.Actions)
                && attack.runtime.Execution.TryGetInstance(attack.instance, out ActionExecution current)
                && current.ownerRef == attack.owner)
            {
                attack.runtime.Execution.Cancel(attack.instance, force: true);
            }
        }

        private float ApplyAerialMovement(CharacterActor3D player, float deltaTime, ref Vector3 displacement)
        {
            if (_aerial.instance == 0) { return 1f; }
            if (player.Actor != _aerial.owner || !ReferenceEquals(_aerial.runtime, GameManager.Actions)
                || !_aerial.runtime.Execution.TryGetInstance(_aerial.instance, out ActionExecution current)
                || current.ownerRef != _aerial.owner)
            {
                _aerial = default;
                return 1f;
            }
            if (IsGrounded) { return 1f; }
            ref readonly AttackExecutionSettings settings = ref _aerial.settings;
            if (_aerial.variant == ActionVariant.Diving)
            {
                _verticalSpeed = Mathf.Min(_verticalSpeed, 0f);
                displacement = _aerial.forward * (settings.DivingForwardSpeed * deltaTime);
                return Mathf.Max(1f, settings.DivingGravityMultiplier);
            }
            // 助走ジャンプ中の弱攻撃で滞空時間や到達高度を増やさない。
            if (_playerJump.Owner == player.Actor) { return 1f; }
            if (current.elapsed >= settings.AirHangDuration) { return 1f; }
            Vector2 direction = settings.AerialMoveDirection.normalized;
            float speed = settings.MovementSpeed > 0f ? settings.MovementSpeed : settings.AerialMoveSpeedDefault;
            if (!_aerial.started)
            {
                _aerial.started = true;
                _verticalSpeed = direction.y * speed;
            }
            displacement = _aerial.forward * (direction.x * speed * deltaTime);
            return settings.AirHangGravityScale;
        }

        private void LandAerialAttack(CharacterActor3D player)
        {
            if (_aerial.instance == 0) { return; }
            if (_aerial.variant == ActionVariant.Diving && _aerial.owner == player.Actor
                && ReferenceEquals(_aerial.runtime, GameManager.Actions)
                && _aerial.runtime.Execution.TryGetInstance(_aerial.instance, out ActionExecution dive))
            {
                // 低い段差からの攻撃でも予備動作は省略しない。
                if (dive.phase == AnimationPhase.Anticipation) { return; }
                GameActionRuntime runtime = _aerial.runtime;
                _aerial = default;
                runtime.LandDivingAttack3D(player, dive);
                return;
            }
            _aerial = default;
        }
    }
}
