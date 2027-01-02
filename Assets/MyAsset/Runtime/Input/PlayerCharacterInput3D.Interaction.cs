using System;
using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        [Header("NPCとの会話")]
        [SerializeField] private NpcInteraction3D[] interactionTargets = Array.Empty<NpcInteraction3D>();

        private InputAction _interactAction;
        private NpcInteraction3D _heldInteractionTarget;
        private ActorRef _heldInteractionOwner;
        private (SaveManager Manager, ulong Load, ulong Slot) _heldInteractionSave;
        private NpcInteraction3D _pendingInteractionTarget;
        private ActorRef _pendingInteractionOwner;
        private (SaveManager Manager, ulong Load, ulong Slot) _pendingInteractionSave;

        private void BindInteraction(InputAction action)
        {
            if (_interactAction != null)
            {
                _interactAction.started -= BeginInteraction;
                _interactAction.performed -= QueueInteraction;
                _interactAction.canceled -= CancelInteractionPress;
            }
            _interactAction = action;
            _lastBinding = null;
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
            _heldInteractionSave = (saves, saves.LoadRevision, saves.ActiveSlotRevision);

            _heldInteractionTarget = FindInteractionTarget();
            _heldInteractionOwner = owner;
        }

        internal string TrainingHint { get; set; }

        private string _lastPrompt, _lastBinding, _guideText;

        internal bool HasQueuedAttack => _pendingAttack != null || _multiLockReleasePending
            || _stanceQueued != null || _combo?.HasQueuedChain == true;

        internal bool CanShowFieldGuide => isActiveAndEnabled && TryGetInteractionOwner(out _)
            && GameManager.Saves != null && !GameManager.Saves.IsApplyingLoad;

        internal string GetInteractionPrompt(out bool isLever) => GetInteractionPrompt(out isLever, out _);

        internal string GetInteractionPrompt(out bool isLever, out string objective)
        {
            objective = null;
            isLever = false;
            // 訓練場の床を待つ間だけ、操作を止めたまま読み込み案内を出す。
            if (!enabled) { return TrainingHint; }
            if (!CanShowFieldGuide) { return null; }
            // 長押し中に隣の台へ近づいても、確定先は押し始めた時の対象。
            NpcInteraction3D target;
            if (_heldInteractionOwner.IsValid)
            {
                if (!CanCompleteInteraction()) { return null; }
                target = _heldInteractionTarget;
            }
            else { target = FindInteractionTarget(); }
            if (target == null) { return TrainingHint ?? NearbyObjective(); }
            if (target.LockedHint is string reason) { return reason; }
            if (target.InteractionType == InteractionType.NpcDialog)
            {
                objective = NearbyObjective();
            }
            string prompt = target.InteractionPrompt;
            if (target.TryGetComponent(out Lever3D lever))
            {
                isLever = true;
                if (!lever.IsReady) { return null; }
                if (!lever.ShowControl) { return prompt; }
            }

            ReadOnlyArray<InputBinding> bindings = _interactAction.bindings;
            InputBinding group = InputBinding.MaskByGroup(_playerInput.currentControlScheme == "Gamepad" ? "Gamepad" : "Keyboard&Mouse");
            for (int i = 0; i < bindings.Count; i++)
            {
                InputBinding binding = bindings[i];
                if (!group.Matches(binding) || string.IsNullOrEmpty(binding.effectivePath)) { continue; }
                if (prompt != _lastPrompt || _lastBinding != binding.effectivePath)
                {
                    _lastPrompt = prompt;
                    _lastBinding = binding.effectivePath;
                    string key = ExpeditionKeyBindings.DisplayBinding(_interactAction, i, InputBinding.DisplayStringOptions.DontIncludeInteractions);
                    bool held = string.Equals(_interactAction.interactions, "Hold", StringComparison.OrdinalIgnoreCase);
                    _guideText = held ? $"{key} 長押し　{prompt}" : $"{key}　{prompt}";
                }
                return _guideText;
            }
            return prompt;
        }

        // 同行者が追いついても会話と並べて読めるようにする。開門条件や操作の案内を優先する。
        private string NearbyObjective()
        {
            string hint = ExpeditionFlagState3D.NearbyHint(_actor);
            if (hint != null || _motor == null || !_motor.IsGrounded) { return hint; }
            return _motor.Ground.Surface.TryGetComponent(out ExpeditionStageFloor3D floor)
                && floor.Current?.NearIntroduction(_motor.FeetPosition) == true
                ? "追い風　羽根の向きに進むと加速。帯の中央がいちばん速い" : null;
        }

        private NpcInteraction3D FindInteractionTarget()
        {
            NpcInteraction3D nearest = null;
            float nearestDistance = float.PositiveInfinity;
            // 合流したシスターが案内や出発用レバーを隠さないよう、稽古中はレバーだけを候補にする。
            if (TrainingHint != null)
            {
                Lever3D.TryFindInteraction(_actor, ref nearestDistance, out NpcInteraction3D training);
                return training;
            }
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

        private bool CanCompleteInteraction()
            => _heldInteractionTarget != null && IsInteractionSaveCurrent(_heldInteractionSave)
                && TryGetInteractionOwner(out ActorRef owner) && owner == _heldInteractionOwner
                && _heldInteractionTarget.TryGetDistanceSquared(_actor, out _);

        private void QueueInteraction(InputAction.CallbackContext context)
        {
            if (!CanCompleteInteraction())
            {
                return;
            }
            _pendingInteractionTarget = _heldInteractionTarget;
            _pendingInteractionOwner = _heldInteractionOwner;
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
            (SaveManager Manager, ulong Load, ulong Slot) save = _pendingInteractionSave;
            _pendingInteractionTarget = null;
            _pendingInteractionOwner = default;
            _pendingInteractionSave = default;
            return target != null && IsInteractionSaveCurrent(save) && TryGetInteractionOwner(out ActorRef owner) && owner == pressedOwner
                && target.TryInteract(_actor);
        }

        private static bool IsInteractionSaveCurrent((SaveManager Manager, ulong Load, ulong Slot) save)
            => IsInputSaveCurrent((save.Manager, save.Load)) && save.Manager.ActiveSlotRevision == save.Slot;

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
