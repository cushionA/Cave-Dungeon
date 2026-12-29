using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>3Dの騎士が境界を横切ったとき、隣接エリアのロードや離脱エリアのアンロードを要求する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider), typeof(Rigidbody))]
    public sealed class AreaBoundaryTrigger3D : MonoBehaviour
    {
        [SerializeField, Tooltip("Additiveロードするシーンの名前または完全パス。")]
        private string sceneToLoad;

        [SerializeField, Tooltip("境界通過後にアンロードする非アクティブなシーン。")]
        private string sceneToUnload;

        [SerializeField, Tooltip("世界座標 X、Z の進入方向。ゼロなら方向を問わない。")]
        private Vector2 expectedEntryDirection;

        [SerializeField, Tooltip("次の床を利用できるまで、手前の足場の端で移動を止めるコライダー。")]
        private BoxCollider passageBarrier;

        private sealed class Crossing
        {
            public readonly ActorRef actor;
            public bool load;
            public bool unload;
            public bool waitingForReturn;
            public Crossing(ActorRef actor) => this.actor = actor;
        }

        private readonly Dictionary<int, Crossing> _completed = new();
        private GameEvents _events;
        private IDisposable _removed;

        private void OnEnable() => SyncPassageBarrier();

        private void OnDisable() => BindWorld(null);

        private void FixedUpdate() => SyncPassageBarrier();

        private void SyncPassageBarrier()
        {
            if (passageBarrier == null) { return; }
            bool closed = GameManager.LevelStreaming?.Orchestrator?.IsAvailableArea(sceneToLoad) != true;
            if (passageBarrier.enabled != closed) { passageBarrier.enabled = closed; }
        }

        private void BindWorld(GameEvents events)
        {
            if (ReferenceEquals(_events, events)) { return; }
            _completed.Clear();
            _removed?.Dispose();
            _removed = null;
            if (_events != null) { _events.OnCharacterDeathResolvedEvent -= ForgetDead; }
            _events = events;
            if (_events == null) { return; }
            _removed = _events.OnCharacterRemoved.Subscribe(ForgetUnregistered);
            _events.OnCharacterDeathResolvedEvent += ForgetDead;
        }

        private void ForgetDead(ActorDeathEvent death)
        {
            if (_completed.TryGetValue(death.Dead.Hash, out Crossing crossing) && crossing.actor == death.Dead)
            {
                _completed.Remove(death.Dead.Hash);
            }
        }

        private void ForgetUnregistered(int hash)
        {
            if (_completed.TryGetValue(hash, out Crossing crossing) && GameManager.Actors?.IsCurrent(crossing.actor) != true)
            {
                _completed.Remove(hash);
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (other is CharacterController body && body != null
                && ActorObjectKeys.TryGetKey(body.gameObject.GetEntityId(), out int key))
            {
                if (_completed.Remove(key, out Crossing crossing) && crossing.waitingForReturn)
                {
                    // 判定範囲を離れると OnTriggerStay による再試行がなくなる。
                    GameManager.LevelStreaming?.Orchestrator?.RetreatFromPendingArea(sceneToUnload, sceneToLoad);
                }
            }
        }

        private void Reset()
        {
            GetComponent<BoxCollider>().isTrigger = true;
            Rigidbody body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
        }

        private void OnTriggerEnter(Collider other) => CheckCrossing(other, newContact: true);

        private void OnTriggerStay(Collider other) => CheckCrossing(other, newContact: false);

        private void CheckCrossing(Collider other, bool newContact)
        {
            if (!isActiveAndEnabled || other is not CharacterController body || body == null) { return; }
            if (GameManager.Actors == null || !ActorObjectKeys.TryGetKey(body.gameObject.GetEntityId(), out int hash)
                || !GameManager.Actors.TryGet(hash, out ActorRef owner)
                || GameManager.Data.GetManaged(hash) is not CharacterActor3D actor
                || actor.gameObject.scene.GetPhysicsScene() != gameObject.scene.GetPhysicsScene()) { return; }

            ref readonly CharacterFlags flags = ref GameManager.Data.GetFlags(hash);
            if ((flags.Feature & CharacterFeature.Player) == 0) { return; }
            BindWorld(GameManager.Events);
            if (newContact) { _completed.Remove(hash); } // 転移時に身体だけを無効化するとExitを経ずに再進入する。
            if (!body.enabled || GameManager.Data.GetResources(hash).currentHp <= 0 || flags.IsVanished || flags.ActState == ActState.Dead)
            {
                _completed.Remove(hash);
                return;
            }
            bool entered = _completed.TryGetValue(hash, out Crossing completed) && completed.actor == owner;
            bool directional = expectedEntryDirection.sqrMagnitude > Mathf.Epsilon;
            if (directional)
            {
                Vector3 velocity = actor.Motor.Velocity;
                float progress = Vector2.Dot(new Vector2(velocity.x, velocity.z), expectedEntryDirection);
                if (progress < 0f) { _completed.Remove(hash); return; }
                if (!entered && progress == 0f) { return; }
            }
            if (entered && completed.load && completed.unload) { return; }
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (streaming == null || streaming.Orchestrator == null) { return; }
            if (!entered) { _completed[hash] = completed = new Crossing(owner); }
            // 受理済み・重複・無効な指定はこの通過で完了。一時的に競合した操作は状態が変わるまで待つ。
            var areas = streaming.Orchestrator;
            // 進入前に引き返した場合、遅れて完了する往路のロードが復路の活動区画を上書きする。
            bool reversingPendingLoad = !completed.load && !string.IsNullOrWhiteSpace(sceneToUnload)
                && areas.IsAreaLoadPending(sceneToUnload) && areas.IsLoaded(sceneToLoad);
            completed.waitingForReturn = directional && reversingPendingLoad;
            if (!completed.load && !reversingPendingLoad && (!entered || !areas.IsActivationWaitingForUnload(sceneToLoad)))
            {
                completed.load = string.IsNullOrWhiteSpace(sceneToLoad) || streaming.RequestAreaLoad(sceneToLoad)
                    || !areas.IsActivationWaitingForUnload(sceneToLoad);
            }
            if (!completed.unload && (!entered || !areas.IsUnloadWaitingForAreaChange(sceneToUnload)))
            {
                completed.unload = string.IsNullOrWhiteSpace(sceneToUnload) || streaming.RequestAreaUnload(sceneToUnload)
                    || !areas.IsUnloadWaitingForAreaChange(sceneToUnload);
            }
        }
    }
}
