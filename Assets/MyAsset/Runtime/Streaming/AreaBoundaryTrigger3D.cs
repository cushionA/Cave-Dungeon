using System.Collections.Generic;
using Game.Core;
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

        private readonly Dictionary<Collider, (bool load, bool unload)> _completed = new();

        private void OnDisable() => _completed.Clear();
        private void OnTriggerExit(Collider other) => _completed.Remove(other);

        private void Reset()
        {
            GetComponent<BoxCollider>().isTrigger = true;
            Rigidbody body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
        }

        private void OnTriggerEnter(Collider other) => CheckCrossing(other);

        private void OnTriggerStay(Collider other) => CheckCrossing(other);

        private void CheckCrossing(Collider other)
        {
            if (!isActiveAndEnabled || other is not CharacterController body) { return; }
            bool directional = expectedEntryDirection.sqrMagnitude > Mathf.Epsilon;
            bool entered = _completed.TryGetValue(other, out var completed);
            if (!directional && completed.load && completed.unload) { return; }
            if (!body.TryGetComponent(out CharacterActor3D actor) || !actor.IsAlive
                || actor.gameObject.scene.GetPhysicsScene() != gameObject.scene.GetPhysicsScene()) { return; }

            ref readonly CharacterFlags flags = ref GameManager.Data.GetFlags(actor.Actor.Hash);
            if ((flags.Feature & CharacterFeature.Player) == 0 || flags.IsVanished || flags.ActState == ActState.Dead) { return; }

            if (directional)
            {
                Vector3 velocity = actor.Motor.Velocity;
                float progress = Vector2.Dot(new Vector2(velocity.x, velocity.z), expectedEntryDirection);
                if (progress < 0f) { _completed.Remove(other); return; }
                if ((!entered && progress == 0f) || (completed.load && completed.unload)) { return; }
            }

            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (streaming == null || streaming.Orchestrator == null) { return; }
            // 受理済み・重複・無効な指定はこの通過で完了。一時的に競合した操作は状態が変わるまで待つ。
            var areas = streaming.Orchestrator;
            if (!completed.load && (!entered || !areas.IsActivationWaitingForUnload(sceneToLoad)))
            {
                completed.load = string.IsNullOrWhiteSpace(sceneToLoad) || streaming.RequestAreaLoad(sceneToLoad)
                    || !areas.IsActivationWaitingForUnload(sceneToLoad);
            }
            if (!completed.unload && (!entered || !areas.IsUnloadWaitingForAreaChange(sceneToUnload)))
            {
                completed.unload = string.IsNullOrWhiteSpace(sceneToUnload) || streaming.RequestAreaUnload(sceneToUnload)
                    || !areas.IsUnloadWaitingForAreaChange(sceneToUnload);
            }
            _completed[other] = completed;
        }
    }
}
