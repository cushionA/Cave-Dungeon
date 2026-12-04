using System;
using UnityEngine.InputSystem;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private sealed class ModalInputLease : IDisposable
        {
            private PlayerCharacterInput3D _owner;

            internal ModalInputLease(PlayerCharacterInput3D owner) => _owner = owner;

            public void Dispose()
            {
                if (_owner != null) { _owner.ReleaseMenuInput(); }
                _owner = null;
            }
        }

        private int _menuOwners;
        private InputActionMap _menuMap;
        private InputActionMap _previousMenuMap;
        private bool _menuMapReleased;

        public IDisposable SuspendGameplayForMenu()
        {
            PlayerInput input = _playerInput != null ? _playerInput : GetComponent<PlayerInput>();
            if (input == null || !input.isActiveAndEnabled || !input.inputIsActive) { return null; }
            InputActionMap current = input.currentActionMap;
            if (_menuOwners == 0)
            {
                InputActionMap menu = input.actions?.FindActionMap("UI");
                if (current?.name != "Player" || !current.enabled || menu == null) { return null; }
                _playerInput = input;
                _previousMenuMap = current;
                _menuMap = menu;
                _menuMapReleased = false;
                input.SwitchCurrentActionMap(menu.name);
                InputSystem.onActionChange += ObserveMenuOwnership;
            }
            else if (_menuMapReleased || current != _menuMap) { return null; }
            _menuOwners++;
            return new ModalInputLease(this);
        }

        private void ObserveMenuOwnership(object changed, InputActionChange change)
        {
            if (change == InputActionChange.ActionMapDisabled && ReferenceEquals(changed, _menuMap)
                && (_playerInput == null || _playerInput.currentActionMap != _menuMap)) { _menuMapReleased = true; }
        }

        private void ReleaseMenuInput()
        {
            if (--_menuOwners != 0) { return; }
            InputSystem.onActionChange -= ObserveMenuOwnership;
            PlayerInput input = _playerInput;
            InputActionMap menu = _menuMap;
            InputActionMap previous = _previousMenuMap;
            _menuMap = _previousMenuMap = null;
            if (_menuMapReleased || input == null || !input.isActiveAndEnabled || input.currentActionMap != menu) { return; }
            if (input.inputIsActive && menu.enabled) { input.SwitchCurrentActionMap(previous.name); }
            else { input.currentActionMap = null; }
        }

        private void OnDestroy() => InputSystem.onActionChange -= ObserveMenuOwnership;
    }
}
