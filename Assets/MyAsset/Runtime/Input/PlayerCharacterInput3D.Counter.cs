using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem.Controls;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private long _counterSource;
        private long _backstab;
        private ButtonControl _sweepButton;
        private bool _branchChosen;

        internal bool TryCounterMelee(CharacterActor3D source)
        {
            GameActionRuntime runtime = GameManager.Actions;
            if (!isActiveAndEnabled || _techniqueExecution == null || runtime == null
                || _techniqueExecution != runtime.Execution || _actor == null) { return false; }
            if (_counterSource != 0 && _techniqueExecution.HasPendingFrom(_counterSource)) { return true; }
            if (!runtime.TryCounterMelee(_actor, source, _techniqueInstance)) { return false; }
            _counterSource = _techniqueInstance;
            return true;
        }

        internal ActorRef OnCounterStarted(GameActionRuntime runtime, in ActionExecution action)
        {
            if (_techniqueExecution != runtime.Execution || _actor.Actor != action.ownerRef) { return default; }
            // 背後斬りとその連撃は、別のロック対象や同じ場所に現れた新しい個体へ振り替えない。
            if (action.sourceInstanceId == _backstab) { return action.targetRef; }
            if (action.sourceInstanceId != _counterSource) { return default; }
            _counterSource = 0;
            _branchChosen = false;
            _backstab = _techniqueInstance = action.instanceId;
            TrackInputAttack(runtime, action.instanceId);
            _canTurnWindup = false;
            return action.targetRef;
        }

        private void ReleaseSweep()
        {
            if (_sweepButton == null) { return; }
            _sweepButton = null;
            _branchChosen = false;
            GameActionRuntime runtime = GameManager.Actions;
            if (runtime == null || runtime.Execution != _techniqueExecution || _backstab == 0) { return; }
            _techniqueExecution.ClearBufferedAttackInput(_backstab);
            if (_actor != null && _techniqueExecution.TryGetAttackInputFollowUp(_actor.Actor, _backstab, out ActionExecution follow)
                && runtime.TryGetAttackSettings(follow.instanceId, out AttackExecutionSettings settings) && settings.HeldSweep)
            {
                _techniqueExecution.Cancel(follow.instanceId, force: true);
            }
        }

        private bool MoveSweep(GameActionRuntime runtime, float deltaTime)
        {
            if (_sweepButton == null || _actor == null || runtime == null || runtime.Execution != _techniqueExecution
                || !_techniqueExecution.TryGetAttackInputFollowUp(_actor.Actor, _backstab, out ActionExecution follow)
                || !runtime.TryGetAttackSettings(follow.instanceId, out AttackExecutionSettings settings)
                || !settings.HeldSweep) { return false; }
            if (!_sweepButton.isPressed || !_sweepButton.device.added || !_motor.IsGrounded
                || GameManager.Data.GetStatusEffects(_actor.ObjectHash).BlocksMovement)
            {
                ReleaseSweep();
                return false;
            }
            if (follow.phase != AnimationPhase.Active) { return false; }
            Vector3 heading = CameraRelativeDirection(_moveInput, GameplayCamera);
            if (heading.sqrMagnitude < .01f) { heading = _motor.Facing; }
            heading.Normalize();
            float seconds = Mathf.Min(deltaTime, follow.definition.activeDuration - follow.phaseElapsed);
            Vector3 velocity = heading * (settings.MovementSpeed * seconds / deltaTime);
            Vector3 start = _actor.Body.bounds.center;
            // 身体の移動は通常の衝突解決を通す。足場のない方向へは踏み出さない。
            float tolerance = _actor.Body.stepOffset + _actor.Body.skinWidth;
            Vector3 next = _motor.FeetPosition + velocity * deltaTime;
            if (!_actor.gameObject.scene.GetPhysicsScene().Raycast(next + Vector3.up * tolerance, Vector3.down,
                    out RaycastHit support, tolerance * 2f, _motor.GroundLayers, QueryTriggerInteraction.Ignore)
                || support.normal.y < Mathf.Cos(_actor.Body.slopeLimit * Mathf.Deg2Rad))
            {
                ReleaseSweep();
                return false;
            }
            _motor.SimulateVelocityStep(velocity, deltaTime, keepFacing: true);
            runtime.SweepTravel(_actor, follow, start);
            return true;
        }
    }
}
