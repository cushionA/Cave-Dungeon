using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>停止時の台の原点。レバーや柵は停留所から離して配置できる。</summary>
    [DisallowMultipleComponent]
    public sealed class ElevatorStop3D : MonoBehaviour
    {
        [SerializeField] private Lever3D call;
        [SerializeField, Tooltip("台が離れている間、乗り場を塞ぐ柵。")]
        private GameObject gate;
        [SerializeField, Tooltip("この停留所で開く台側の柵。固定壁のある縦穴では省略可。")]
        private GameObject carGate;
        [SerializeField, Tooltip("出発時に他の台の MoveToStart / MoveToEnd などを呼ぶ。")]
        private UnityEvent onDeparture = new();
        [SerializeField, Tooltip("到着して柵が開いた後に1回呼ぶ。初期配置では呼ばない。")]
        private UnityEvent onArrival = new();

        internal Lever3D Call => call;
        public UnityEvent OnDeparture => onDeparture;
        public UnityEvent OnArrival => onArrival;

        internal void SetAccess(bool docked, bool canCall)
        {
            if (call != null) { call.enabled = canCall; }
            if (gate != null) { gate.SetActive(!docked); }
            if (carGate != null) { carGate.SetActive(!docked); }
        }
    }
}
