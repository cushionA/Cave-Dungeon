using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public class ActionExecutorController : MonoBehaviour
    {
        [SerializeField] private AttackInfo[] _attackInfos;
        private string[] _definitionIds;
        private int _ownerHash;
        private HitBox _hitBox;
        private DamageDealer _damageDealer;
        private long _instanceId;
        private long _actionGroupId;
        private ActionExecutionSystem _subscribedExecution;

        public bool IsExecuting => GameManager.Actions != null
            && (GameManager.Actions.Execution.IsGroupActive(_actionGroupId) || GameManager.Actions.IsPrimaryExecuting(_ownerHash));
        public long CurrentInstanceId => GameManager.Actions != null
            && GameManager.Actions.Execution.GetGroupPrimary(_actionGroupId, out ActionExecution current)
                ? current.instanceId : _instanceId;
        public long CurrentGroupId => _actionGroupId;
        public ActionDispatchStatus LastDispatchStatus { get; private set; }

#if UNITY_INCLUDE_TESTS
        public void SetAttackInfosForTest(AttackInfo[] infos) { _attackInfos = infos; CacheDefinitionIds(); }
#endif

        private void Awake()
        {
            _ownerHash = gameObject.GetHashCode();
            _hitBox = GetComponentInChildren<HitBox>();
            _damageDealer = GetComponentInChildren<DamageDealer>();
            CacheDefinitionIds();
        }

        private void OnEnable() { Attach(); }

        private void Start()
        {
            if (_hitBox == null) { _hitBox = GetComponentInChildren<HitBox>(); }
            if (_damageDealer == null) { _damageDealer = GetComponentInChildren<DamageDealer>(); }
            Attach();
        }

        private void OnDisable()
        {
            CancelAction();
            if (_subscribedExecution != null) { _subscribedExecution.GroupChanged -= HandleGroupChanged; }
            _subscribedExecution = null;
            GameManager.Actions?.Detach(_ownerHash, this);
        }

        private void Attach()
        {
            GameManager.Actions?.Attach(_ownerHash, this);
            ActionExecutionSystem execution = GameManager.Actions != null ? GameManager.Actions.Execution : null;
            if (ReferenceEquals(execution, _subscribedExecution)) { return; }
            if (_subscribedExecution != null) { _subscribedExecution.GroupChanged -= HandleGroupChanged; }
            _subscribedExecution = execution;
            if (_subscribedExecution != null) { _subscribedExecution.GroupChanged += HandleGroupChanged; }
        }

        private void CacheDefinitionIds()
        {
            _definitionIds = new string[_attackInfos != null ? _attackInfos.Length : 0];
            for (int i = 0; i < _definitionIds.Length; i++)
            {
                _definitionIds[i] = _attackInfos[i] != null ? _attackInfos[i].PersistentId : null;
            }
        }

        /// <summary>旧ActionSlot保存の互換入口。実行前に意味付き要求へ変換する。</summary>
        public bool ExecuteAction(ActionSlot slot, int targetHash = 0)
        {
            ActionCommand command = ActionCommand.FromLegacySlot(slot);
            long replaceGroupId = GameManager.Actions != null && GameManager.Actions.Execution.IsGroupActive(_actionGroupId)
                ? _actionGroupId : 0;
            ActionDispatchResult result = Dispatch(command, targetHash, replaceGroupId);
            if (result.Accepted) { TrackAcceptedGroup(result.GroupId); }
            return result.Accepted;
        }

        public bool ExecuteAttack(AttackInfo definition, int targetHash, float chargeMultiplier,
            ActionVariant variant, out long instanceId, out long groupId)
            => ExecuteAttack(definition, targetHash, null, chargeMultiplier, variant, out instanceId, out groupId);

        public bool ExecuteMultiLock(AttackInfo definition, IReadOnlyList<ActorRef> targets, float chargeMultiplier,
            ActionVariant variant, out long instanceId, out long groupId)
            => ExecuteAttack(definition, 0, targets ?? Array.Empty<ActorRef>(), chargeMultiplier, variant,
                out instanceId, out groupId);

        private bool ExecuteAttack(AttackInfo definition, int targetHash, IReadOnlyList<ActorRef> targets,
            float chargeMultiplier, ActionVariant variant, out long instanceId, out long groupId)
        {
            instanceId = groupId = 0;
            if (GameManager.Actions == null || !GameManager.IsCharacterValid(_ownerHash))
            {
                LastDispatchStatus = ActionDispatchStatus.InvalidOwner;
                return false;
            }
            if (definition == null)
            {
                LastDispatchStatus = ActionDispatchStatus.UnknownDefinition;
                return false;
            }
            long replaceGroupId = GameManager.Actions.Execution.IsGroupActive(_actionGroupId) ? _actionGroupId : 0;
            Vector2 direction = FacingDirection();
            bool accepted = targets == null
                ? GameManager.Actions.Execute(_ownerHash, definition, targetHash, direction,
                    chargeMultiplier, variant, out instanceId, out groupId, replaceGroupId)
                : GameManager.Actions.ExecuteMultiLock(_ownerHash, definition, targets, direction,
                    chargeMultiplier, variant, out instanceId, out groupId, replaceGroupId);
            LastDispatchStatus = accepted ? ActionDispatchStatus.Accepted : ActionDispatchStatus.Rejected;
            if (accepted) { TrackAcceptedGroup(groupId); }
            return accepted;
        }

        private Vector2 FacingDirection() => transform.localScale.x >= 0f ? Vector2.right : Vector2.left;

        private void TrackAcceptedGroup(long groupId) =>
            _actionGroupId = GameManager.Actions != null && GameManager.Actions.Execution.IsGroupActive(groupId) ? groupId : 0;

        private ActionDispatchResult Dispatch(in ActionCommand command, int targetHash, long replaceGroupId = 0)
        {
            if (GameManager.Actions == null || !GameManager.IsCharacterValid(_ownerHash))
            {
                return Result(ActionDispatchStatus.InvalidOwner);
            }
            if (!Supports(command.kind)) { return Result(ActionDispatchStatus.Unsupported); }
            ActorRef targetRef = default;
            if (targetHash != 0 && (GameManager.Actors == null || !GameManager.Actors.TryGet(targetHash, out targetRef)
                || !GameManager.IsCharacterValid(targetHash)))
            {
                return Result(ActionDispatchStatus.InvalidTarget);
            }
            if (targetHash != 0 && GameManager.Data.GetFlags(targetHash).IsVanished) { return Result(ActionDispatchStatus.InvalidTarget); }
            Vector2 direction = FacingDirection();
            long instanceId = 0;
            bool accepted;
            if (command.kind == ActionCommandKind.Attack || command.kind == ActionCommandKind.Cast)
            {
                if (_definitionIds == null || _definitionIds.Length != (_attackInfos != null ? _attackInfos.Length : 0)) { CacheDefinitionIds(); }
                ActionDispatchStatus resolved = ActionDefinitionReference.Resolve(command.attack.definitionId,
                    command.attack.legacyIndex, _definitionIds, out int index);
                if (resolved != ActionDispatchStatus.Accepted) { return Result(resolved); }
                if (_attackInfos[index] == null) { return Result(ActionDispatchStatus.UnknownDefinition); }
                bool attackAccepted = GameManager.Actions.Execute(_ownerHash, _attackInfos[index], targetHash, direction,
                    command.attack.chargeMultiplier, command.attack.variant, out instanceId, out long attackGroup, replaceGroupId);
                if (!attackAccepted) { return Result(ActionDispatchStatus.Rejected); }
                TrackAcceptedGroup(attackGroup);
                return Result(ActionDispatchStatus.Accepted, instanceId, attackGroup);
            }
            if (float.IsNaN(command.sustained.duration) || float.IsInfinity(command.sustained.duration)
                || command.sustained.duration < 0f) { return Result(ActionDispatchStatus.InvalidParameters); }
            if (command.kind == ActionCommandKind.Dodge)
            {
                accepted = GameManager.Actions.TryDodge(_ownerHash, direction, out instanceId, replaceGroupId);
            }
            else if (command.kind == ActionCommandKind.Guard)
            {
                accepted = GameManager.Actions.TrySetGuarding(_ownerHash, true, out instanceId, command.sustained.duration, replaceGroupId);
            }
            else if (command.kind == ActionCommandKind.Idle)
            {
                accepted = GameManager.Actions.TryIdle(_ownerHash, out instanceId, command.sustained.duration, replaceGroupId);
            }
            else
            {
                if (!GameManager.TryGetTargetOffset(_ownerHash, targetHash, out Vector2 delta))
                {
                    return Result(ActionDispatchStatus.InvalidTarget);
                }
                if (command.kind == ActionCommandKind.Retreat || command.kind == ActionCommandKind.Flee) { delta = -delta; }
                accepted = GameManager.Actions.TrySetLocomotion(_ownerHash, delta.normalized,
                    EffectiveMoveSpeed(), out instanceId, command.sustained.duration, targetRef, replaceGroupId);
            }
            long groupId = 0;
            if (accepted) { GameManager.Actions.Execution.TryGetGroupId(instanceId, out groupId); }
            return Result(accepted ? ActionDispatchStatus.Accepted : ActionDispatchStatus.Rejected, instanceId, groupId, targetRef);
        }

        private ActionDispatchResult Result(ActionDispatchStatus status, long instanceId = 0, long groupId = 0, ActorRef targetRef = default)
        {
            LastDispatchStatus = status;
            return new ActionDispatchResult(status, instanceId, groupId, targetRef);
        }

        private static bool Supports(ActionCommandKind kind) => kind >= ActionCommandKind.Attack && kind <= ActionCommandKind.Flee;

        private float EffectiveMoveSpeed()
        {
            CharacterStatusEffects effects = GameManager.Data.GetStatusEffects(_ownerHash);
            return effects.BlocksMovement ? 0f : GameManager.Data.GetMoveParams(_ownerHash).moveSpeed * effects.MoveSpeedMultiplier;
        }

        private void HandleGroupChanged(ActionGroupEvent notification)
        {
            if (notification.groupId == _actionGroupId) { _actionGroupId = 0; }
        }

        public void CancelAction()
        {
            if (_actionGroupId != 0) { GameManager.Actions?.Execution.CancelGroup(_actionGroupId); }
            else if (_instanceId != 0) { GameManager.Actions?.Execution.Cancel(_instanceId, true); }
            Deactivate();
            _instanceId = _actionGroupId = 0;
        }

        public void HandleExecution(in ActionExecutionEvent notification, in AttackMotionData motion, bool projectile)
        {
            if (notification.kind == ActionSignalKind.Started)
            {
                _instanceId = notification.execution.instanceId;
                _actionGroupId = notification.execution.groupId;
            }
            if (notification.execution.instanceId != _instanceId) { return; }
            if (notification.kind == ActionSignalKind.PhaseChanged)
            {
                if (notification.execution.phase == AnimationPhase.Active && !projectile)
                {
                    if (_hitBox != null) { _hitBox.Activate(motion, _ownerHash); }
                    else if (_damageDealer != null) { _damageDealer.Activate(motion, _ownerHash); }
                }
                else { Deactivate(); }
            }
            if (notification.kind == ActionSignalKind.Completed || notification.kind == ActionSignalKind.Interrupted)
            {
                Deactivate();
                _instanceId = 0;
            }
        }

        private void Deactivate()
        {
            if (_hitBox != null) { _hitBox.Deactivate(); }
            if (_damageDealer != null) { _damageDealer.Deactivate(); }
        }
    }
}
