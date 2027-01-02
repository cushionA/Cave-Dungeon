using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>騎士が実際に押した面の奥へだけ動く。移動をやめた箱は通常の床・遮蔽になる。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(BoxCollider))]
    public sealed partial class PushCrate3D : AreaMechanism3D
    {
        [AutoStaticsCleanup]
        private static readonly Dictionary<Collider, PushCrate3D> s_Boxes = new();
        private const float k_Clearance = .01f;
        private const float k_SupportTolerance = .06f;
        [SerializeField, Min(.01f)] private float speed = 1.6f;
        [SerializeField] private LayerMask groundLayers = Physics.DefaultRaycastLayers;
        [SerializeField, Tooltip("箱を置ける範囲。出口やリセット用レバーを含めない。")]
        private BoxCollider limits;
        private BoxCollider _body;
        private Vector3 _home;
        private bool _resetPending;
        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private readonly Collider[] _overlaps = new Collider[8];

        private Vector3 Center => transform.TransformPoint(_body.center);
        private Vector3 Half => Vector3.Scale(_body.size, transform.lossyScale) * .5f;

        private void Awake()
        {
            _body = GetComponent<BoxCollider>();
            _home = transform.position;
        }

        protected override void Restore()
        {
            s_Boxes[_body] = this;
            _resetPending = transform.position != _home;
            if (_resetPending) { ResetPosition(); }
        }

        protected override void Release() => s_Boxes.Remove(_body);

        protected override void Tick(float deltaTime)
        {
            if (_resetPending || !HasSupport(Center, out _)) { ResetPosition(); }
        }

        internal static bool TryGet(Collider collider, out PushCrate3D crate) => s_Boxes.TryGetValue(collider, out crate);

        internal static int CountOn(Collider surface)
        {
            int count = 0;
            foreach (PushCrate3D crate in s_Boxes.Values)
            {
                if (crate._body.enabled && crate.gameObject.scene == surface.gameObject.scene
                    && crate.HasSupport(crate.Center, out Collider support) && support == surface) { count++; }
            }
            return count;
        }

        internal static bool Overlaps(BoxCollider box)
        {
            if (s_Boxes.Count == 0) { return false; }
            // 柵が非表示でも閉じたときの寸法で検査する。
            Bounds bounds = new(box.transform.TransformPoint(box.center), Vector3.zero);
            Vector3 half = box.size * .5f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new((i & 1) == 0 ? half.x : -half.x, (i & 2) == 0 ? half.y : -half.y,
                    (i & 4) == 0 ? half.z : -half.z);
                bounds.Encapsulate(box.transform.TransformPoint(box.center + corner));
            }
            foreach (PushCrate3D crate in s_Boxes.Values)
            {
                if (crate.gameObject.scene == box.gameObject.scene && crate._body.enabled
                    && bounds.Intersects(crate._body.bounds)) { return true; }
            }
            return false;
        }

        public void ResetPosition()
        {
            if (!EnsureReady() || HasRider()) { return; }
            Vector3 target = Center + (_home - transform.position);
            if (!CanPlace(target)) { return; }
            transform.position = _home;
            _resetPending = false;
            Physics.SyncTransforms();
        }

        internal void Push(CharacterActor3D knight, Vector3 displacement, Vector3 normal, float deltaTime)
        {
            if (!EnsureReady() || _resetPending || speed <= 0f || !float.IsFinite(speed) || Mathf.Abs(normal.y) > .1f
                || (GameManager.Data.GetFlags(knight.Actor.Hash).Feature & CharacterFeature.Player) == 0
                || !LevelStreamingController.CanUseExpeditionScene(knight.gameObject.scene, gameObject.scene)
                || HasRider()) { return; }
            Vector3 local = transform.InverseTransformDirection(-normal);
            Vector3 axis = Mathf.Abs(local.z) > Mathf.Abs(local.x) ? transform.forward * Mathf.Sign(local.z)
                : transform.right * Mathf.Sign(local.x);
            float distance = Mathf.Min(speed * deltaTime, Vector3.Dot(displacement, axis));
            if (distance <= 0f) { return; }

            PhysicsScene world = gameObject.scene.GetPhysicsScene();
            int count = world.BoxCast(Center, Half - Vector3.up * k_Clearance, axis, _hits, transform.rotation,
                distance + k_Clearance, Physics.AllLayers, QueryTriggerInteraction.Ignore);
            if (count == _hits.Length) { return; }
            for (int i = 0; i < count; i++)
            {
                if (_hits[i].collider != _body && _hits[i].collider != knight.Body)
                {
                    distance = Mathf.Min(distance, _hits[i].distance - k_Clearance);
                }
            }
            Vector3 movement = axis * distance;
            if (distance <= 0f || !CanPlace(Center + movement)) { return; }
            transform.position += movement;
            Physics.SyncTransforms();
        }

        private bool HasRider()
        {
            for (int i = 0; i < MechanismActors3D.Count; i++)
            {
                if (MechanismActors3D.TryGet(i, gameObject.scene, MechanismTargets.Actors, out CharacterActor3D actor)
                    && MechanismActors3D.IsStanding(actor, _body)) { return true; }
            }
            return false;
        }

        private bool CanPlace(Vector3 center)
        {
            Vector3 half = Half;
            if (!HasSupport(center, out _)) { return false; }
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = center + transform.right * (((i & 1) == 0 ? 1f : -1f) * (half.x - k_Clearance))
                    + transform.forward * (((i & 2) == 0 ? 1f : -1f) * (half.z - k_Clearance));
                if ((limits != null && !MechanismActors3D.Contains(limits, corner)) || !HasSupport(corner, out _))
                {
                    return false;
                }
            }
            int count = gameObject.scene.GetPhysicsScene().OverlapBox(center, half - Vector3.one * k_Clearance,
                _overlaps, transform.rotation, Physics.AllLayers, QueryTriggerInteraction.Ignore);
            if (count == _overlaps.Length) { return false; }
            for (int i = 0; i < count; i++)
            {
                if (_overlaps[i] != _body) { return false; }
            }
            return true;
        }

        private bool HasSupport(Vector3 center, out Collider support)
        {
            Vector3 origin = center - Vector3.up * (Half.y - k_SupportTolerance);
            support = null;
            if (!gameObject.scene.GetPhysicsScene().Raycast(origin, Vector3.down, out RaycastHit hit,
                k_SupportTolerance * 2f, groundLayers, QueryTriggerInteraction.Ignore)
                || hit.collider == _body || hit.collider is CharacterController || hit.normal.y < .99f
                || hit.collider.gameObject.scene != gameObject.scene) { return false; }
            support = hit.collider;
            return true;
        }
    }
}
