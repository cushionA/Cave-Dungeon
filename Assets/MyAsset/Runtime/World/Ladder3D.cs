using Game.Core;
using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>調べる操作で乗降する。縄ばしごには上端専用の開通フラグを指定する。</summary>
    [DisallowMultipleComponent]
    public sealed class Ladder3D : AreaMechanism3D
    {
        [SerializeField] private NpcInteraction3D bottom;
        [SerializeField] private NpcInteraction3D top;
        [SerializeField, Tooltip("空欄なら固定はしご。")] private string flagId;
        [SerializeField] private GameObject deployed;
        [SerializeField] private GameObject rolled;
        [SerializeField, Min(.1f)] private float speed = 3f;
        [SerializeField] private UnityEvent onDeployed = new();

        private readonly CoopWarpLanding3D _landing = new();
        private CharacterActor3D _knight;
        private ActorRef _owner;
        private Vector3 _origin;
        private Quaternion _rotation;
        private Vector3 _corner;
        private bool _atCorner;
        private NpcInteraction3D _destination;
        private bool _extended;

        protected override void Restore()
        {
            Forget();
            if (bottom == null || top == null || bottom == top) { return; }
            bottom.Ladder = this;
            top.Ladder = this;
            Present(string.IsNullOrWhiteSpace(flagId) || ReadFlag(flagId));
        }

        protected override void Release()
        {
            Cancel();
            if (bottom != null && bottom.Ladder == this) { bottom.Ladder = null; }
            if (top != null && top.Ladder == this) { top.Ladder = null; }
        }

        private void Present(bool extended)
        {
            _extended = extended;
            if (deployed != null) { deployed.SetActive(extended); }
            if (rolled != null) { rolled.SetActive(!extended); }
        }

        internal string Prompt(NpcInteraction3D end) => !_extended ? "縄ばしごを下ろす"
            : end == bottom ? "はしごを登る" : "はしごを降りる";

        internal bool CanUse(NpcInteraction3D end, CharacterActor3D knight)
            => EnsureReady() && _knight == null && (end == top || (_extended && end == bottom))
                && knight.Motor.IsGrounded && knight.Motor.Ladder == null
                && Mathf.Abs(knight.Motor.FeetPosition.y - end.transform.position.y) <= knight.Body.stepOffset + .2f;

        internal bool TryUse(NpcInteraction3D end, CharacterActor3D knight)
        {
            if (!CanUse(end, knight) || !float.IsFinite(speed) || speed <= 0f
                || top == null || bottom == null || top.gameObject.scene != gameObject.scene
                || bottom.gameObject.scene != gameObject.scene || GameManager.Actions.IsMovementBlocked(knight.Actor.Hash)
                || GameManager.Data.GetStatusEffects(knight.Actor.Hash).BlocksMovement) { return false; }

            if (!_extended)
            {
                Present(true);
                WriteFlag(flagId, true);
                onDeployed.Invoke();
                return true;
            }

            NpcInteraction3D destination = end == bottom ? top : bottom;
            Physics.SyncTransforms();
            if (!TryLanding(knight, destination.transform.position, destination.transform.rotation, out _)) { return false; }
            _origin = knight.Motor.FeetPosition;
            _rotation = knight.transform.rotation;
            _destination = destination;
            _corner = end == bottom ? _origin : bottom.transform.position;
            _corner.y = top.transform.position.y + knight.Body.skinWidth + .08f;
            _atCorner = false;
            _knight = knight;
            _owner = knight.Actor;
            knight.Motor.ResetMotion();
            knight.Motor.Ladder = this;
            return true;
        }

        private bool TryLanding(CharacterActor3D knight, Vector3 feet, Quaternion rotation, out Pose pose)
            => _landing.TryStandAt(knight, gameObject.scene, feet, rotation, out pose, out _)
                && !FallRecovery3D.Unsafe(gameObject.scene, feet);

        protected override void Tick(float deltaTime)
        {
            if (!_owner.IsValid) { return; }
            if (!Current()) { Forget(); return; }
            if (_destination == null || !_destination.isActiveAndEnabled
                || GameManager.Data.GetStatusEffects(_owner.Hash).BlocksMovement
                || GameManager.Actions.IsMovementBlocked(_owner.Hash))
            {
                Cancel();
                return;
            }
            Transform end = _destination.transform;
            Vector3 feet = _knight.Motor.FeetPosition;
            Vector3 goal = _atCorner ? end.position + Vector3.up * (_knight.Body.skinWidth + .08f) : _corner;
            Vector3 step = Vector3.ClampMagnitude(goal - feet, speed * deltaTime);
            _knight.Body.Move(step);
            if ((_knight.Motor.FeetPosition - goal).sqrMagnitude < .0025f)
            {
                if (!_atCorner) { _atCorner = true; return; }
                if (!TryLanding(_knight, end.position, end.rotation, out Pose landing)) { Cancel(); return; }
                Place(landing);
            }
            else if ((_knight.Motor.FeetPosition - feet).sqrMagnitude < step.sqrMagnitude * .01f)
            {
                Cancel();
            }
        }

        private bool Current() => _knight != null && _knight.Actor == _owner && _knight.IsAlive
            && _knight.Body.enabled && _knight.Motor.Ladder == this;

        public void Cancel()
        {
            if (Current() && TryLanding(_knight, _origin, _rotation, out Pose landing)) { Place(landing); }
            else { Forget(); }
        }

        private void Place(Pose pose)
        {
            CharacterActor3D actor = _knight;
            Forget();
            ExpeditionSavePoint3D.PlaceKnight(actor, pose.position, pose.rotation);
            actor.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            if (actor.PlayerControls != null) { actor.PlayerControls.RegroupAfterTraversal(); }
        }

        private void Forget()
        {
            if (_knight != null && _knight.Motor.Ladder == this) { _knight.Motor.Ladder = null; }
            _knight = null;
            _owner = default;
            _destination = null;
        }
    }
}
