using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>切替中は両岸を閉じ、到着時だけ接続先と保存フラグを確定する。</summary>
    public abstract class TwoStopMechanism3D : AreaMechanism3D
    {
        [SerializeField, Tooltip("可動範囲と両端の柵を含める。水門では水没する通路全体。")]
        private BoxCollider clearance;
        [SerializeField] private GameObject firstAccess;
        [SerializeField] private GameObject secondAccess;
        [SerializeField] private GameObject firstFence;
        [SerializeField] private GameObject secondFence;
        [SerializeField, Min(.01f)] private float duration = 2f;
        [SerializeField] private string flagId;
        [SerializeField] private UnityEvent onDepart = new();
        [SerializeField] private UnityEvent onArrive = new();

        private float _progress;
        public bool IsMoving { get; private set; }
        public bool AtSecond { get; private set; }
        protected abstract bool HasMovingPart { get; }
        protected abstract void SetPose(float position);

        protected override void Restore()
        {
            AtSecond = ReadFlag(flagId);
            Dock();
        }

        public void Toggle()
        {
            if (!EnsureReady() || IsMoving || !HasMovingPart || !float.IsFinite(duration) || duration <= 0f
                || clearance == null || clearance.gameObject.scene != gameObject.scene
                || MechanismActors3D.Occupied(clearance)) { return; }
            IsMoving = true;
            _progress = 0f;
            SetPose(AtSecond ? 1f : 0f);
            SetAccess(false, false);
            onDepart.Invoke();
        }

        protected override void Tick(float deltaTime)
        {
            if (!IsMoving) { return; }
            if (!HasMovingPart || clearance == null)
            {
                Dock();
                return;
            }
            // 柵を飛び越えた個体が掃引範囲を出るまでは、床も柵も動かさない。
            if (MechanismActors3D.Occupied(clearance)) { return; }
            _progress = Mathf.MoveTowards(_progress, 1f, deltaTime / duration);
            if (_progress < 1f)
            {
                SetPose(AtSecond ? 1f - _progress : _progress);
                return;
            }
            AtSecond = !AtSecond;
            Dock();
            WriteFlag(flagId, AtSecond);
            onArrive.Invoke();
        }

        protected override void Release()
        {
            if (IsMoving) { Dock(); }
        }

        private void Dock()
        {
            IsMoving = false;
            if (!HasMovingPart) { return; }
            SetPose(AtSecond ? 1f : 0f);
            SetAccess(!AtSecond, AtSecond);
            Physics.SyncTransforms();
        }

        private void SetAccess(bool first, bool second)
        {
            if (firstAccess != null) { firstAccess.SetActive(first); }
            if (secondAccess != null) { secondAccess.SetActive(second); }
            if (firstFence != null) { firstFence.SetActive(!first); }
            if (secondFence != null) { secondFence.SetActive(!second); }
        }
    }
}
