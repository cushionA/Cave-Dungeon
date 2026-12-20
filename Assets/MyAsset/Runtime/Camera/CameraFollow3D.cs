using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class CameraFollow3D : MonoBehaviour
    {
        [SerializeField] private Transform _target;
        [SerializeField] private PlayerCharacterInput3D _orbitInput;
        [SerializeField] private Transform _companion;
        [SerializeField] private LayerMask _obstructions;

        private Vector3 _offset;
        private float _yaw;
        private float _pitch;
        private float _distance;
        private bool _captured;
        private CursorLockMode _previousLock;
        private Renderer[] _companionRenderers;
        private bool _companionHidden;

        private void Awake()
        {
            if (_target == null) { return; }
            _offset = transform.position - _target.position;
            _distance = _offset.magnitude;
            _yaw = transform.eulerAngles.y;
            _pitch = Mathf.DeltaAngle(0f, transform.eulerAngles.x);
            if (_companion != null) { _companionRenderers = _companion.GetComponentsInChildren<Renderer>(true); }
        }

        private void LateUpdate()
        {
            if (_target == null || _orbitInput == null)
            {
                SetCapture(false);
                HideCompanion(false);
                if (_target != null) { transform.position = _target.position + _offset; }
                return;
            }

            Vector2 look = _orbitInput.ReadCameraLook(out bool captureMouse);
            SetCapture(captureMouse && Application.isFocused && !Application.isBatchMode);
            _yaw += look.x;
            _pitch = Mathf.Clamp(_pitch - look.y, -24f, 62f);
            Quaternion rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 back = rotation * Vector3.back;
            Vector3 pivot = _target.position;
            float limit = _offset.magnitude;
            if (gameObject.scene.GetPhysicsScene().SphereCast(pivot, .21f, back, out RaycastHit hit,
                    limit, _obstructions, QueryTriggerInteraction.Ignore))
            {
                limit = Mathf.Max(0f, hit.distance - .03f);
            }
            // 壁に当たるときは即座に寄せ、遮蔽が消えたときだけゆっくり戻す。
            _distance = Mathf.Min(limit, _distance + 10f * Time.deltaTime);
            transform.SetPositionAndRotation(pivot + back * _distance, rotation);
            if (_companion != null)
            {
                Vector3 local = transform.InverseTransformPoint(_companion.position + Vector3.up);
                HideCompanion(local.z > -.45f && local.z < _distance - .15f
                    && Mathf.Abs(local.x) < (_companionHidden ? .8f : .62f) && Mathf.Abs(local.y) < 1.65f);
            }
        }

        private void HideCompanion(bool hidden)
        {
            if (_companionHidden == hidden) { return; }
            _companionHidden = hidden;
            foreach (Renderer part in _companionRenderers)
            {
                if (part != null) { part.forceRenderingOff = hidden; }
            }
        }

        private void SetCapture(bool capture)
        {
            if (_captured == capture) { return; }
            if (capture)
            {
                _previousLock = Cursor.lockState;
                Cursor.lockState = CursorLockMode.Locked;
            }
            else if (Cursor.lockState == CursorLockMode.Locked) { Cursor.lockState = _previousLock; }
            _captured = capture;
        }

        private void OnDisable()
        {
            SetCapture(false);
            HideCompanion(false);
        }
    }
}
