using Game.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>2つの固定点を直線で往復し、台に接地した個体を運ぶ。</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)] // 騎士とAIの移動判定より先に支持床を動かす。
    public sealed class Elevator3D : MonoBehaviour
    {
        public enum TravelState : byte { AtStart, ToEnd, AtEnd, ToStart }

        [SerializeField, Tooltip("上面に原点がある床。台上のレバーと柵も子にする。")]
        private BoxCollider platform;
        [SerializeField, Min(.1f), Tooltip("経路に沿った移動速度（m/秒）")]
        private float speed = 2f;
        [SerializeField] private ElevatorStop3D startStop;
        [SerializeField] private ElevatorStop3D endStop;
        [SerializeField] private Lever3D ride;

        public TravelState State { get; private set; }
        public BoxCollider Platform => platform;
        public bool IsMoving => State is TravelState.ToEnd or TravelState.ToStart;

        private void OnEnable()
        {
            if (platform == null || platform.isTrigger || !float.IsFinite(speed) || speed <= 0f
                || startStop == null || endStop == null || startStop.transform.IsChildOf(platform.transform)
                || endStop.transform.IsChildOf(platform.transform) || !ValidRoute())
            {
                Debug.LogError("エレベーターの床、2つの固定停留所、速度を確認してください。", this);
                enabled = false;
                return;
            }
            FallRecovery3D.SetUnstable(platform, true);
            if (!IsMoving)
            {
                platform.transform.position = (State == TravelState.AtStart ? startStop : endStop).transform.position;
            }
            if (startStop.Call != null) { startStop.Call.OnPulled.AddListener(MoveToStart); }
            if (endStop.Call != null) { endStop.Call.OnPulled.AddListener(MoveToEnd); }
            if (ride != null) { ride.OnPulled.AddListener(Depart); }
            RefreshStops();
        }

        private bool ValidRoute()
        {
            Vector3 delta = endStop.transform.position - startStop.transform.position;
            return float.IsFinite(delta.sqrMagnitude) && delta.sqrMagnitude > 0f;
        }

        private void OnDisable()
        {
            FallRecovery3D.SetUnstable(platform, false);
            if (startStop != null) { Disconnect(startStop.Call, MoveToStart); }
            if (endStop != null) { Disconnect(endStop.Call, MoveToEnd); }
            Disconnect(ride, Depart);
        }

        private static void Disconnect(Lever3D lever, UnityAction action)
        {
            if (lever == null) { return; }
            lever.OnPulled.RemoveListener(action);
            lever.enabled = false;
        }

        // 他の台の出発・到着イベントからも指定できる。既に目的地にいる台は動かさない。
        public void MoveToStart()
        {
            if (State == TravelState.AtEnd) { Depart(); }
        }

        public void MoveToEnd()
        {
            if (State == TravelState.AtStart) { Depart(); }
        }

        private void Depart()
        {
            if (!isActiveAndEnabled || IsMoving) { return; }
            bool isForward = State == TravelState.AtStart;
            // 相互に連動させても、通知が戻る前に移動中にしておく。
            State = isForward ? TravelState.ToEnd : TravelState.ToStart;
            RefreshStops();
            (isForward ? startStop : endStop).OnDeparture.Invoke();
        }

        private void RefreshStops()
        {
            startStop.SetAccess(State == TravelState.AtStart, State == TravelState.AtEnd);
            endStop.SetAccess(State == TravelState.AtEnd, State == TravelState.AtStart);
            if (ride != null) { ride.enabled = !IsMoving; }
        }

        private void FixedUpdate()
        {
            if (!IsMoving) { return; }
            bool isForward = State == TravelState.ToEnd;
            ElevatorStop3D destination = isForward ? endStop : startStop;
            Vector3 target = destination.transform.position;
            Vector3 position = platform.transform.position;
            Vector3 next = Vector3.MoveTowards(position, target, speed * Time.fixedDeltaTime);
            CarryPassengers(next - position);
            platform.transform.position = next;
            Physics.SyncTransforms();
            if (!next.Equals(target)) { return; }
            State = isForward ? TravelState.AtEnd : TravelState.AtStart;
            RefreshStops();
            destination.OnArrival.Invoke();
        }

        private void CarryPassengers(Vector3 displacement)
        {
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null) { return; }
            NativeArray<ActorRef>.ReadOnly actors = spatial.Actors;
            NativeArray<ActorMotion3D>.ReadOnly motions = spatial.Motions;
            for (int i = 0; i < spatial.Count; i++)
            {
                ActorMotion3D motion = motions[i];
                if (!motion.IsGrounded || !motion.IsBodyEnabled || spatial.Surfaces.Resolve(motion.groundSurfaceId) != platform
                    || !MultiLockTargeting3D.TryGetActor(actors[i], out CharacterActor3D actor)
                    || !actor.Motor.isActiveAndEnabled || actor.Motor.Ground.Surface != platform) { continue; }

                // 自力の移動・跳躍速度に台の移動分を混ぜず、床と同時に物理へ反映する。
                actor.transform.position += displacement;
            }
        }
    }
}
