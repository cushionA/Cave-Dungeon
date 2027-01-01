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
        [SerializeField, Min(0f)] private float _wallLiftDistance;

        private Vector3 _offset;
        private float _yaw;
        private float _pitch;
        private float _closeLockPitch;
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

        internal void AlignAim(PlayerCharacterInput3D input, Vector3 facing)
        {
            if (_orbitInput != input || _target == null) { return; }
            SetAimAngles(facing, input.CameraLockTarget);
            ApplyOrbit(_target.position, input.CameraLockTarget);
        }

        private void SetAimAngles(Vector3 facing, Game.Core.ActorRef focus)
        {
            if (PlayerCharacterInput3D.TryGetMarkPosition(focus, out Vector3 point))
            {
                facing = point - _target.position;
                _pitch = -Mathf.Asin(facing.normalized.y) * Mathf.Rad2Deg;
            }
            else { _pitch = 0f; }
            _yaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
            _closeLockPitch = 0f;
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

            // 成功演出の一瞬だけカーソルの捕捉を解除すると、復帰時に視点が飛ぶ。
            if (Time.timeScale == 0f && AttackPresentation3D.IsHitStopped(_target.gameObject.scene)) { return; }
            Vector2 look = _orbitInput.ReadCameraLook(out bool captureMouse, out Game.Core.ActorRef focus, out bool canRotate);
            SetCapture(captureMouse && Application.isFocused && !Application.isBatchMode);
            Vector3 pivot = _target.position;
            float blend = 1f - Mathf.Exp(-12f * Time.deltaTime);
            float closePitch = 0f;
            if (focus.IsValid && PlayerCharacterInput3D.TryGetMarkPosition(focus, out Vector3 point))
            {
                Vector3 offset = point - pivot;
                float horizontal = new Vector2(offset.x, offset.z).magnitude;
                // 密着時は騎士の背中で敵が隠れる。解除後の操作に見下ろし角を残さない。
                closePitch = Mathf.SmoothStep(0f, 26f, Mathf.InverseLerp(2.6f, 1f, offset.magnitude));
                if (_orbitInput.IsAiming)
                {
                    SetAimAngles(offset, focus);
                    closePitch = 0f;
                }
                else if (horizontal > .05f)
                {
                    float yaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
                    _yaw = Mathf.LerpAngle(_yaw, yaw, blend);
                }
                float pitch = 12f - Mathf.Atan2(offset.y, horizontal + _distance) * Mathf.Rad2Deg;
                if (!_orbitInput.IsAiming) { _pitch = Mathf.Lerp(_pitch, Mathf.Clamp(pitch, -24f, 62f), blend); }
            }
            else
            {
                _yaw += look.x;
                _pitch = Mathf.Clamp(_pitch - look.y, -24f, 62f);
            }
            // 照準やUI操作で視点を止めている間は、近距離の補正角も保持する。
            if (canRotate) { _closeLockPitch = Mathf.Lerp(_closeLockPitch, closePitch, blend); }
            ApplyOrbit(pivot, focus);
        }

        private void ApplyOrbit(Vector3 pivot, Game.Core.ActorRef focus)
        {
            Quaternion rotation = Quaternion.Euler(Mathf.Min(62f, _pitch + _closeLockPitch), _yaw, 0f);
            Vector3 back = rotation * Vector3.back;
            float limit = _offset.magnitude;
            if (gameObject.scene.GetPhysicsScene().SphereCast(pivot, .21f, back, out RaycastHit hit,
                    limit, _obstructions, QueryTriggerInteraction.Ignore))
            {
                limit = Mathf.Max(0f, hit.distance - .03f);
            }
            // 壁に当たるときは即座に寄せ、遮蔽が消えたときだけゆっくり戻す。
            _distance = Mathf.Min(limit, _distance + 10f * Time.deltaTime);
            Vector3 eye = pivot + back * _distance;
            // 壁際で背中の内側まで寄る代わりに、直上の空きと視線を両方確かめて見下ろす。
            if (_distance < _wallLiftDistance)
            {
                float lift = _wallLiftDistance - _distance;
                PhysicsScene physics = gameObject.scene.GetPhysicsScene();
                if (physics.SphereCast(eye, .21f, Vector3.up, out RaycastHit ceiling,
                        lift, _obstructions, QueryTriggerInteraction.Ignore))
                {
                    lift = Mathf.Max(0f, ceiling.distance - .03f);
                }
                Vector3 raised = eye + Vector3.up * lift;
                Vector3 ray = raised - pivot;
                if (lift > 0f && !physics.SphereCast(pivot, .21f, ray.normalized, out _,
                        ray.magnitude, _obstructions, QueryTriggerInteraction.Ignore))
                {
                    eye = raised;
                    // 旋回方向と入力中のピッチは保持し、手前の騎士から一歩先までを映す。
                    float forward = new Vector2(ray.x, ray.z).magnitude + lift * .32f;
                    rotation = Quaternion.Euler(Mathf.Atan2(ray.y, forward) * Mathf.Rad2Deg, _yaw, 0f);
                }
            }
            if (_orbitInput.IsAiming && focus.IsValid && PlayerCharacterInput3D.TryGetMarkPosition(focus, out Vector3 body)
                && (body - eye).sqrMagnitude > .0001f) { rotation = Quaternion.LookRotation(body - eye); }
            transform.SetPositionAndRotation(eye, rotation);
            if (_companion != null)
            {
                Vector3 local = transform.InverseTransformPoint(_companion.position + Vector3.up);
                HideCompanion(local.z > -.45f && local.z < Vector3.Distance(eye, pivot) - .15f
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
