using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>乗員、期限、恒久開通のうち一つでも有効なら開く。戸口が空くまで閉鎖を待つ。</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(100)]
    public sealed class PassageGate3D : AreaMechanism3D
    {
        [SerializeField] private BoxCollider barrier;
        [SerializeField, Tooltip("戸口の前後に退避を待つ範囲を広げる場合に指定。")]
        private BoxCollider passage;
        [SerializeField, Tooltip("時限門の助走路。両側に同行者が残っている間は閉じない。門のローカル Z 軸が通行方向。")]
        private BoxCollider partyRoute;
        [SerializeField, Tooltip("当たり判定と独立して上げ下げする門の表示。")]
        private Transform door;
        [SerializeField, Min(0f)] private float rise = 3f;
        [SerializeField, Tooltip("内側レバーの開通を保存する区画フラグ。")] private string flagId;
        [SerializeField, Min(.01f)] private float duration = 5f;
        [SerializeField] private bool allowRestart;
        [SerializeField] private GameObject[] lights = Array.Empty<GameObject>();
        [SerializeField] private UnityEvent onOpen = new();
        [SerializeField] private UnityEvent onClose = new();
        [SerializeField] private UnityEvent onCountdown = new();

        private readonly HashSet<PressurePlate3D> _plates = new();
        private Vector3 _closed;
        private bool _doorReady;
        private float _height;
        private double _deadline;
        private bool _latched;
        private int _lit;

        public UnityEvent OnOpen => onOpen;
        public UnityEvent OnClose => onClose;
        public UnityEvent OnCountdown => onCountdown;
        public bool IsOpen { get; private set; }
        public float Remaining => Mathf.Max(0f, (float)(_deadline - Time.fixedTimeAsDouble));

        protected override void Restore()
        {
            if (!_doorReady && door != null) { _closed = door.localPosition; _doorReady = true; }
            _deadline = 0d;
            _latched = ReadFlag(flagId);
            Refresh(false);
        }

        protected override void Release()
        {
            _plates.Clear();
            _deadline = 0d;
            if (barrier != null && barrier.gameObject.scene == gameObject.scene
                && !MechanismActors3D.Occupied(barrier) && !MechanismActors3D.Occupied(passage))
            {
                SetOpen(_latched, false);
            }
            UpdateLights(0, false);
        }

        public void OpenTemporarily()
        {
            if (!EnsureReady() || _latched || (!allowRestart && Remaining > 0f)
                || !float.IsFinite(duration) || duration <= 0f) { return; }
            _deadline = Time.fixedTimeAsDouble + duration;
            Refresh(true);
        }

        public void LatchOpen()
        {
            if (!EnsureReady() || _latched) { return; }
            _latched = true;
            _deadline = 0d;
            WriteFlag(flagId, true);
            Refresh(true);
        }

        internal void Hold(PressurePlate3D plate, bool pressed)
        {
            if (plate.gameObject.scene != gameObject.scene) { return; }
            if (!pressed) { _plates.Remove(plate); }
            else if (EnsureReady()) { _plates.Add(plate); }
        }

        protected override void Tick(float deltaTime)
        {
            Refresh(true);
            if (door != null) { MoveDoor(Mathf.MoveTowards(_height, IsOpen ? 1f : 0f, deltaTime * 5f)); }
        }

        private void MoveDoor(float height)
        {
            _height = height;
            door.localPosition = _closed + Vector3.up * (height * rise);
        }

        private bool PartyCrossing()
        {
            if (_deadline <= 0d || partyRoute == null || partyRoute.gameObject.scene != gameObject.scene) { return false; }
            bool left = false, right = false;
            const MechanismTargets party = MechanismTargets.Knight | MechanismTargets.Sister | MechanismTargets.Summon;
            for (int i = 0; i < MechanismActors3D.Count; i++)
            {
                if (!MechanismActors3D.TryGet(i, gameObject.scene, party, out CharacterActor3D actor)) { continue; }
                Vector3 feet = actor.Motor.FeetPosition;
                if (!MechanismActors3D.Contains(partyRoute, feet)) { continue; }
                if (barrier.transform.InverseTransformPoint(feet).z < barrier.center.z) { left = true; }
                else { right = true; }
                if (left && right) { return true; }
            }
            return false;
        }

        private void Refresh(bool notify)
        {
            if (barrier == null || barrier.gameObject.scene != gameObject.scene) { return; }
            _latched |= ReadFlag(flagId);
            float remaining = Remaining;
            bool held = _latched || _plates.Count > 0;
            bool open = held || remaining > 0f;
            if (!open && (IsOpen || !notify))
            {
                // 復元時は戸口に重なる身体だけを保護する。手前の待機者には開通を許可しない。
                open = MechanismActors3D.Occupied(barrier)
                    || (notify && IsOpen && (MechanismActors3D.Occupied(passage) || PartyCrossing()));
            }
            SetOpen(open, notify);
            int count = held ? lights.Length : remaining > 0f
                ? Mathf.CeilToInt(Mathf.Clamp01(remaining / duration) * lights.Length) : 0;
            UpdateLights(count, notify);
        }

        private void SetOpen(bool open, bool notify)
        {
            bool changed = open != IsOpen;
            IsOpen = open;
            if (!notify && door != null) { MoveDoor(open ? 1f : 0f); }
            barrier.enabled = !open;
            if (!transform.IsChildOf(barrier.transform) && barrier.gameObject.activeSelf == open)
            {
                barrier.gameObject.SetActive(!open);
            }
            if (notify && changed) { (open ? onOpen : onClose).Invoke(); }
        }

        private void UpdateLights(int count, bool notify)
        {
            if (notify && _lit == count) { return; }
            bool dimmed = count < _lit && count > 0;
            _lit = count;
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null) { lights[i].SetActive(i < count); }
            }
            if (notify && dimmed) { onCountdown.Invoke(); }
        }
    }
}
