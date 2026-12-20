using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Preview
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class ManorWalkthrough : MonoBehaviour
    {
        [SerializeField] private InputActionAsset controls;
        [SerializeField] private Transform eye;
        [SerializeField] private ManorChamberDoor chamberDoor;

        private CharacterController motor;
        private InputActionMap player;
        private InputAction move;
        private InputAction look;
        private InputAction sprint;
        private InputAction interact;
        private GUIStyle promptStyle;
        private float pitch;
        private float fallSpeed;

        private void Awake()
        {
            motor = GetComponent<CharacterController>();
            player = controls.FindActionMap("Player", true).Clone();
            move = player.FindAction("Move", true);
            look = player.FindAction("Look", true);
            sprint = player.FindAction("Sprint", true);
            interact = player.FindAction("Interact", true);
            pitch = Mathf.DeltaAngle(0, eye.localEulerAngles.x);
        }

        private void OnEnable() => player.Enable();

        private void OnDisable() => player.Disable();

        private void OnDestroy() => player.Dispose();

        private void Update()
        {
            var dt = Time.deltaTime;
            var turn = look.ReadValue<Vector2>();
            if (look.activeControl?.device is Pointer)
                turn *= Mouse.current?.rightButton.isPressed == true ? .15f : 0;
            else
                turn *= 105 * dt;
            transform.Rotate(0, turn.x, 0);
            pitch = Mathf.Clamp(pitch - turn.y, -75, 75);
            eye.localRotation = Quaternion.Euler(pitch, 0, 0);
            var input = Vector2.ClampMagnitude(move.ReadValue<Vector2>(), 1);
            var velocity = (transform.forward * input.y + transform.right * input.x) * (sprint.IsPressed() ? 5.2f : 3.1f);
            fallSpeed = motor.isGrounded ? -4 : Mathf.Max(-16, fallSpeed - 22 * dt);
            velocity.y = fallSpeed;
            motor.Move(velocity * dt);
            if (interact.WasPressedThisFrame()) chamberDoor.TryToggle(motor);
        }

        private void OnGUI()
        {
            if (chamberDoor.IsMoving || !chamberDoor.InReach(motor)) return;
            promptStyle ??= new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
                normal = { textColor = new Color(1f, .91f, .73f) }
            };
            var key = Gamepad.current == null ? "E" : $"E / {Gamepad.current.buttonNorth.displayName}";
            var prompt = chamberDoor.IsOpen && chamberDoor.InSwing(motor)
                ? "扉から離れてください"
                : $"{key}    {(chamberDoor.IsOpen ? "閉める" : "開ける")}";
            GUI.Box(new Rect(Screen.width * .5f - 124, Screen.height * .82f, 248, 42), prompt, promptStyle);
        }
    }
}
