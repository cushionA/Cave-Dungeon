using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>接地中の床または足元が入った範囲を対象に、作動中だけ個体ごとの間隔でダメージを与える。</summary>
    [DisallowMultipleComponent]
    public sealed class Hazard3D : AreaMechanism3D
    {
        private enum Phase : byte { Off, Warning, Active, Rest }

        [SerializeField, Tooltip("床を指定した場合は、その床に接地中の個体だけが対象。")]
        private Collider floor;
        [SerializeField, Tooltip("空間を指定する場合の判定箱。床も指定した場合はその一部に限定する。")]
        private BoxCollider volume;
        [SerializeField] private MechanismTargets targets = MechanismTargets.Actors;
        [SerializeField, Min(1)] private int damage = 10;
        [SerializeField, Tooltip("毒沼は接触中の闇属性、噴炎は炎属性。離脱後の継続被害は付与しない。")]
        private bool poison;
        [SerializeField, Min(0f)] private float interval = 1f;
        [Header("周期と演出")]
        [SerializeField, Min(0f)] private float warningSeconds;
        [SerializeField, Min(0f), Tooltip("0 なら予告後は作動し続ける。")]
        private float activeSeconds;
        [SerializeField, Min(0f)] private float restSeconds;
        [SerializeField] private GameObject warning;
        [SerializeField] private GameObject active;
        [SerializeField] private UnityEvent onWarning = new();
        [SerializeField] private UnityEvent onActivated = new();

        private readonly Dictionary<ActorRef, double> _lastHit = new();
        private readonly List<ActorRef> _scratch = new();
        private Phase _phase;
        private double _time;
        private double _cycleTime;

        public UnityEvent OnWarning => onWarning;
        public UnityEvent OnActivated => onActivated;

        protected override void Restore()
        {
            _lastHit.Clear();
            _time = 0d;
            _cycleTime = 0d;
            _phase = Phase.Off;
            Show(Phase.Off);
        }

        protected override void Release() => Show(Phase.Off);

        protected override void Tick(float deltaTime)
        {
            Phase next = CurrentPhase();
            if (next != _phase)
            {
                _phase = next;
                Show(next);
                if (next == Phase.Warning) { onWarning.Invoke(); }
                if (next == Phase.Active) { onActivated.Invoke(); }
            }
            if (next == Phase.Active && damage > 0 && EnsureReady() && _phase == Phase.Active) { HitOccupants(); }
            _time += deltaTime;
            _cycleTime += deltaTime;
        }

        private Phase CurrentPhase()
        {
            if (activeSeconds > 0f)
            {
                double cycle = (double)warningSeconds + activeSeconds + restSeconds;
                if (Mathf.Approximately((float)_cycleTime, (float)cycle)) { _cycleTime = 0d; }
                else if (_cycleTime >= cycle) { _cycleTime %= cycle; }
            }
            if (!Elapsed(_cycleTime, warningSeconds)) { return Phase.Warning; }
            return activeSeconds <= 0f || !Elapsed(_cycleTime, (double)warningSeconds + activeSeconds)
                ? Phase.Active : Phase.Rest;
        }

        // 固定刻みの合計と Inspector に保存した秒数の丸め差で、境界を一刻み遅らせない。
        private static bool Elapsed(double time, double duration)
            => time >= duration || Mathf.Approximately((float)time, (float)duration);

        private void Show(Phase phase)
        {
            if (warning != null) { warning.SetActive(phase == Phase.Warning); }
            if (active != null) { active.SetActive(phase == Phase.Active); }
        }

        private bool Inside(CharacterActor3D actor)
        {
            if (floor != null && !MechanismActors3D.IsStanding(actor, floor)) { return false; }
            return volume != null ? MechanismActors3D.Contains(volume, actor.Motor.FeetPosition) : floor != null;
        }

        private void HitOccupants()
        {
            Scene area = gameObject.scene;
            if ((floor != null && floor.gameObject.scene != area) || (volume != null && volume.gameObject.scene != area)) { return; }

            // 出入りで待ち時間を消さない。対象が入れ替わった場合は古い世代だけを捨てる。
            _scratch.Clear();
            foreach (KeyValuePair<ActorRef, double> hit in _lastHit)
            {
                if (Elapsed(_time - hit.Value, interval) || !GameManager.Actors.IsCurrent(hit.Key)) { _scratch.Add(hit.Key); }
            }
            foreach (ActorRef expired in _scratch) { _lastHit.Remove(expired); }

            // 被弾や撃破の通知で空間表の行が入れ替わるため、対象の世代を確定してから解決する。
            _scratch.Clear();
            for (int i = 0; i < MechanismActors3D.Count; i++)
            {
                if (MechanismActors3D.TryGet(i, area, targets, out CharacterActor3D actor)
                    && !_lastHit.ContainsKey(actor.Actor) && Inside(actor)) { _scratch.Add(actor.Actor); }
            }
            foreach (ActorRef target in _scratch)
            {
                if (!EnsureReady() || _phase != Phase.Active) { break; }
                if (!GameManager.Spatial.TryGetSlot(target, out int index)
                    || !MechanismActors3D.TryGet(index, area, targets, out CharacterActor3D actor)
                    || actor.Damageable == null || !Inside(actor)) { continue; }
                _lastHit[target] = _time;
                actor.Damageable.ReceiveHazardDamage3D(target, damage, area.GetPhysicsScene(), poison);
            }
        }
    }
}
