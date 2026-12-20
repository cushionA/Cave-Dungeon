using System;
using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        [Header("NPCとの会話")]
        [SerializeField] private NpcInteraction3D[] interactionTargets = Array.Empty<NpcInteraction3D>();

        private InputAction _interactAction;
        private NpcInteraction3D _heldInteractionTarget;
        private ActorRef _heldInteractionOwner;
        private (SaveManager Manager, ulong Revision) _heldInteractionSave;
        private NpcInteraction3D _pendingInteractionTarget;
        private ActorRef _pendingInteractionOwner;
        private (SaveManager Manager, ulong Revision) _pendingInteractionSave;

        private void BindInteraction(InputAction action)
        {
            if (_interactAction != null)
            {
                _interactAction.started -= BeginInteraction;
                _interactAction.performed -= QueueInteraction;
                _interactAction.canceled -= CancelInteractionPress;
            }
            _interactAction = action;
            if (_interactAction != null)
            {
                _interactAction.started += BeginInteraction;
                _interactAction.performed += QueueInteraction;
                _interactAction.canceled += CancelInteractionPress;
            }
        }

        private void BeginInteraction(InputAction.CallbackContext context)
        {
            _heldInteractionTarget = null;
            _heldInteractionOwner = default;
            _heldInteractionSave = default;
            if (!TryGetInteractionOwner(out ActorRef owner)) { return; }
            SaveManager saves = GameManager.Saves;
            if (saves == null || saves.IsApplyingLoad) { return; }
            _heldInteractionSave = (saves, saves.LoadRevision);

            _heldInteractionTarget = FindInteractionTarget();
            _heldInteractionOwner = owner;
        }

        internal string LeverPrompt
        {
            get
            {
                if (!isActiveAndEnabled || !TryGetInteractionOwner(out _) || GameManager.Saves == null
                    || GameManager.Saves.IsApplyingLoad) { return null; }
                // レバーが近くにある場合だけ、押し始めと同じ優先順で他の操作対象と比較する。
                float distance = float.PositiveInfinity;
                if (!Lever3D.TryFindInteraction(_actor, ref distance, out NpcInteraction3D lever)
                    || FindInteractionTarget() != lever) { return null; }
                return lever.InteractionPrompt;
            }
        }

        private NpcInteraction3D FindInteractionTarget()
        {
            NpcInteraction3D nearest = null;
            float nearestDistance = float.PositiveInfinity;
            NpcInteraction3D door = null;
            float doorDistance = float.PositiveInfinity;
            foreach (NpcInteraction3D target in interactionTargets ?? Array.Empty<NpcInteraction3D>())
            {
                if (target == null || !target.TryGetDistanceSquared(_actor, out float distance)) { continue; }
                if (target.InteractionType == InteractionType.Door && distance < doorDistance)
                {
                    door = target;
                    doorDistance = distance;
                }
                if (distance >= nearestDistance) { continue; }
                nearestDistance = distance;
                nearest = target;
            }
            if (WorldItemPickup3D.TryFindInteraction(_actor, ref nearestDistance, out NpcInteraction3D nearbyPickup))
            {
                nearest = nearbyPickup;
            }
            if (Lever3D.TryFindInteraction(_actor, ref nearestDistance, out NpcInteraction3D nearbyLever))
            {
                nearest = nearbyLever;
            }
            if (NpcInteraction3D.TryFindStreamedNpc(_actor, ref nearestDistance, out NpcInteraction3D streamedNpc))
            {
                nearest = streamedNpc;
            }
            if (_actor.TryGetComponent(out ExpeditionFastTravel3D fastTravel)
                && fastTravel.TryFindInteraction(nearestDistance, out NpcInteraction3D nearbyCheckpoint))
            {
                nearest = nearbyCheckpoint;
            }
            // 追従する仲間が扉の操作を遮らないようにする。
            return door != null && nearest.InteractionType == InteractionType.NpcDialog ? door : nearest;
        }

        private void QueueInteraction(InputAction.CallbackContext context)
        {
            if (_heldInteractionTarget == null || !IsInputSaveCurrent(_heldInteractionSave)
                || !TryGetInteractionOwner(out ActorRef owner)
                || owner != _heldInteractionOwner || !_heldInteractionTarget.TryGetDistanceSquared(_actor, out _))
            {
                return;
            }
            _pendingInteractionTarget = _heldInteractionTarget;
            _pendingInteractionOwner = owner;
            _pendingInteractionSave = _heldInteractionSave;
        }

        private void CancelInteractionPress(InputAction.CallbackContext context)
        {
            _heldInteractionTarget = null;
            _heldInteractionOwner = default;
            _heldInteractionSave = default;
        }

        private void ClearInteraction()
        {
            _heldInteractionTarget = null;
            _heldInteractionOwner = default;
            _heldInteractionSave = default;
            _pendingInteractionTarget = null;
            _pendingInteractionOwner = default;
            _pendingInteractionSave = default;
        }

        private bool ConsumeInteraction()
        {
            NpcInteraction3D target = _pendingInteractionTarget;
            ActorRef pressedOwner = _pendingInteractionOwner;
            (SaveManager Manager, ulong Revision) save = _pendingInteractionSave;
            _pendingInteractionTarget = null;
            _pendingInteractionOwner = default;
            _pendingInteractionSave = default;
            return target != null && IsInputSaveCurrent(save) && TryGetInteractionOwner(out ActorRef owner) && owner == pressedOwner
                && target.TryInteract(_actor);
        }

        private static bool IsInputSaveCurrent((SaveManager Manager, ulong Revision) save)
            => save.Manager != null && ReferenceEquals(save.Manager, GameManager.Saves)
                && !save.Manager.IsApplyingLoad && save.Manager.LoadRevision == save.Revision;

        private bool TryGetInteractionOwner(out ActorRef owner)
        {
            owner = default;
            if (_interactAction == null || !_interactAction.enabled || _playerInput.currentActionMap != _gameplayMap
                || _actor == null || !_actor.isActiveAndEnabled || !_actor.IsAlive) { return false; }
            owner = _actor.Actor;
            return !GameManager.Data.GetStatusEffects(owner.Hash).BlocksActions;
        }
    }
}
