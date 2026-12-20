using UnityEngine;

namespace Game.Preview
{
    public sealed class ManorChamberDoor : MonoBehaviour
    {
        [SerializeField] private Transform leftLeaf;
        [SerializeField] private Transform rightLeaf;

        private const float TravelSeconds = .52f;
        private float travel;
        private float direction;
        private CharacterController visitor;

        public bool IsOpen { get; private set; }
        public bool IsMoving => travel != (IsOpen ? 1f : 0f);

        public bool InReach(CharacterController actor)
        {
            var offset = transform.position - actor.transform.position;
            if (Mathf.Abs(offset.y) > .45f) return false;
            offset.y = 0;
            return offset.sqrMagnitude <= 2.15f * 2.15f &&
                   Vector3.Dot(actor.transform.forward, offset) > .32f * offset.magnitude;
        }

        public bool InSwing(CharacterController actor)
        {
            var p = transform.InverseTransformPoint(actor.transform.position);
            var radius = actor.radius + .08f;
            if (direction * p.x < 0) return Mathf.Abs(p.x) < radius;

            // Each leaf sweeps a quarter circle about its hinge.
            var width = leftLeaf.localPosition.z;
            var depth = Mathf.Max(0, width - Mathf.Abs(p.z));
            return p.x * p.x + depth * depth < (width + radius) * (width + radius);
        }

        public void TryToggle(CharacterController actor)
        {
            if (IsMoving || !InReach(actor) || (IsOpen && InSwing(actor))) return;
            if (!IsOpen)
                direction = transform.InverseTransformPoint(actor.transform.position).x < 0 ? 1f : -1f;
            visitor = actor;
            IsOpen = !IsOpen;
        }

        private void Update()
        {
            if (!IsMoving) return;
            if (!IsOpen && visitor && InSwing(visitor)) IsOpen = true;
            travel = Mathf.MoveTowards(travel, IsOpen ? 1f : 0f, Time.deltaTime / TravelSeconds);
            var angle = direction * Mathf.SmoothStep(0, 90, travel);
            leftLeaf.localRotation = Quaternion.Euler(0, -angle, 0);
            rightLeaf.localRotation = Quaternion.Euler(0, angle, 0);
            Physics.SyncTransforms();
        }
    }
}