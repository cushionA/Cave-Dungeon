using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    public sealed class PressurePlate3D : AreaMechanism3D
    {
        [SerializeField] private Collider surface;
        [SerializeField] private MechanismTargets targets = MechanismTargets.Knight | MechanismTargets.Summon;
        [SerializeField] private PassageGate3D gate;
        [SerializeField, Tooltip("当たり判定から独立した表示部分。")] private Transform cap;
        [SerializeField, Min(0f)] private float depression = .06f;
        [SerializeField] private UnityEvent onPressed = new();
        [SerializeField] private UnityEvent onReleased = new();
        private Vector3 _rest;

        public UnityEvent OnPressed => onPressed;
        public UnityEvent OnReleased => onReleased;
        public int Occupants { get; private set; }

        private void Awake()
        {
            if (cap != null) { _rest = cap.localPosition; }
        }

        protected override void Restore() => Sample(false);
        protected override void Tick(float deltaTime) => Sample(true);
        protected override void Release() => SetCount(0, false);

        private void Sample(bool notify)
        {
            int count = 0;
            if (surface != null && surface.enabled && surface.gameObject.activeInHierarchy
                && surface.gameObject.scene == gameObject.scene)
            {
                for (int i = 0; i < MechanismActors3D.Count; i++)
                {
                    if (MechanismActors3D.TryGet(i, gameObject.scene, targets, out CharacterActor3D actor)
                        && MechanismActors3D.IsStanding(actor, surface)) { count++; }
                }
                if ((targets & MechanismTargets.Crate) != 0) { count += PushCrate3D.CountOn(surface); }
            }
            SetCount(count, notify);
        }

        private void SetCount(int count, bool notify)
        {
            bool pressed = count > 0;
            bool changed = pressed != (Occupants > 0);
            Occupants = count;
            if (gate != null) { gate.Hold(this, pressed); }
            if (!changed && notify) { return; }
            if (cap != null) { cap.localPosition = _rest - Vector3.up * (pressed ? depression : 0f); }
            if (notify) { (pressed ? onPressed : onReleased).Invoke(); }
        }
    }
}
