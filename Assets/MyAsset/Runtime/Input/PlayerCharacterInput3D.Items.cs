using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine.InputSystem;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private enum ItemPressKind : byte { Use, Previous, Next }

        private readonly struct ItemPress
        {
            public readonly InputAction Action;
            public readonly ActorRef Owner;
            public readonly ItemPressKind Kind;
            private readonly SaveManager _saves;
            private readonly ulong _loadRevision;
            private readonly ulong _slotRevision;

            public bool IsCurrent => ReferenceEquals(_saves, GameManager.Saves)
                && _loadRevision == (_saves?.LoadRevision ?? 0)
                && _slotRevision == (_saves?.ActiveSlotRevision ?? 0)
                && _saves?.IsApplyingLoad != true;

            public ItemPress(InputAction action, ActorRef owner, ItemPressKind kind)
            {
                Action = action;
                Owner = owner;
                Kind = kind;
                _saves = GameManager.Saves;
                _loadRevision = _saves?.LoadRevision ?? 0;
                _slotRevision = _saves?.ActiveSlotRevision ?? 0;
            }
        }

        private PlayerItemUse3D _itemUse;
        private InputAction _itemUseAction;
        private InputAction _previousItemAction;
        private InputAction _nextItemAction;
        private readonly Queue<ItemPress> _pendingItemInputs = new Queue<ItemPress>(4);

        private void BindItems(InputActionMap map)
        {
            BindItemAction(ref _itemUseAction, map?.FindAction("ItemUse"), QueueItemUse);
            BindItemAction(ref _previousItemAction, map?.FindAction("Previous"), QueuePreviousItem);
            BindItemAction(ref _nextItemAction, map?.FindAction("Next"), QueueNextItem);
        }

        private static void BindItemAction(ref InputAction bound, InputAction action, Action<InputAction.CallbackContext> handler)
        {
            if (bound != null) { bound.performed -= handler; }
            bound = action;
            if (bound != null) { bound.performed += handler; }
        }

        private void QueueItemUse(InputAction.CallbackContext context) => QueueItemPress(context, ItemPressKind.Use);
        private void QueuePreviousItem(InputAction.CallbackContext context) => QueueItemPress(context, ItemPressKind.Previous);
        private void QueueNextItem(InputAction.CallbackContext context) => QueueItemPress(context, ItemPressKind.Next);

        private void QueueItemPress(InputAction.CallbackContext context, ItemPressKind kind)
        {
            if (BlockedByOverlay(context)) { return; }
            // ガード中の前後入力は、消耗品ベルトの代わりに仲間の戦術プリセットを切り替える。
            if (kind != ItemPressKind.Use && TryQueueTacticPresetStep(kind == ItemPressKind.Previous ? -1 : 1,
                context.control.device)) { return; }
            if (GameManager.Saves?.IsApplyingLoad != true && TryGetItemRequester(out ActorRef owner))
            {
                _pendingItemInputs.Enqueue(new ItemPress(context.action, owner, kind));
            }
        }

        private void CancelItemInputIfDisabled(object action)
        {
            if (ReferenceEquals(action, _itemUseAction)
                || ReferenceEquals(action, _previousItemAction) || ReferenceEquals(action, _nextItemAction))
            {
                _pendingItemInputs.Clear();
            }
            if (ReferenceEquals(action, _previousItemAction) || ReferenceEquals(action, _nextItemAction))
            {
                ClearPendingTacticPresetStep();
            }
        }

        private void ConsumeItemInput()
        {
            while (_pendingItemInputs.TryDequeue(out ItemPress press))
            {
                if (!press.IsCurrent || !press.Action.enabled || !TryGetItemRequester(out ActorRef owner) || owner != press.Owner) { continue; }
                switch (press.Kind)
                {
                    case ItemPressKind.Use:
                        _itemUse.TryUseActive();
                        break;
                    case ItemPressKind.Previous:
                        GameManager.ConsumableBelt?.Prev();
                        break;
                    case ItemPressKind.Next:
                        GameManager.ConsumableBelt?.Next();
                        break;
                }
            }
        }

        private bool TryGetItemRequester(out ActorRef owner)
        {
            owner = default;
            if (!isActiveAndEnabled || _playerInput.currentActionMap != _gameplayMap
                || _itemUse == null || !_itemUse.isActiveAndEnabled
                || _actor == null || !_actor.isActiveAndEnabled || !_actor.IsAlive)
            {
                return false;
            }
            owner = _actor.Actor;
            return owner.IsValid;
        }
    }
}
