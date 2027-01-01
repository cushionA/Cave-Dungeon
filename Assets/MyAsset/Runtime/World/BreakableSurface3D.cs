using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Pool;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>踏み抜き、攻撃、爆風を受けた地形の当たり判定と外見を一緒に切り替える。</summary>
    [DisallowMultipleComponent]
    public sealed partial class BreakableSurface3D : AreaMechanism3D
    {
        [AutoStaticsCleanup]
        private static readonly Dictionary<Collider, BreakableSurface3D> s_Surfaces = new();

        [SerializeField, Tooltip("同じ区画の非 Trigger 面。近接・爆風には Box、Sphere、Capsule、凸 Mesh のいずれかを使う。")]
        private Collider surface;
        [SerializeField] private bool collapseOnStep;
        [SerializeField] private MechanismTargets targets = MechanismTargets.Actors;
        [SerializeField] private bool allowAttack;
        [SerializeField] private bool allowBlast;
        [SerializeField, Min(0f)] private float delay;
        [SerializeField, Tooltip("破壊済み状態を保存する区画内のID。空なら区画の再読込で復元。")]
        private string flagId;
        [Header("外見と演出")]
        [SerializeField] private GameObject intact;
        [SerializeField] private GameObject broken;
        [SerializeField] private GameObject warning;
        [SerializeField] private UnityEvent onWarning = new();
        [SerializeField] private UnityEvent onBroken = new();

        private float _remaining;
        private ulong _generation;

        public bool IsBroken { get; private set; }
        public UnityEvent OnBroken => onBroken;
        internal static bool HasSurfaces => s_Surfaces.Count > 0;

        protected override void Restore()
        {
            _generation++;
            if (surface == null || surface.isTrigger || surface.gameObject.scene != gameObject.scene) { return; }
            FallRecovery3D.SetUnstable(surface, true);
            // 非凸メッシュ等は ClosestPoint を扱えない。踏み抜き専用の床としては利用できる。
            if ((allowAttack || allowBlast)
                && surface is BoxCollider or SphereCollider or CapsuleCollider or MeshCollider { convex: true })
            {
                s_Surfaces[surface] = this;
            }
            SetBroken(ReadFlag(flagId));
        }

        protected override void Release()
        {
            FallRecovery3D.SetUnstable(surface, false);
            if (!ReferenceEquals(surface, null) && s_Surfaces.TryGetValue(surface, out BreakableSurface3D owner)
                && owner == this) { s_Surfaces.Remove(surface); }
            _remaining = 0f;
            if (warning != null) { warning.SetActive(false); }
        }

        protected override void Tick(float deltaTime)
        {
            if (IsBroken || surface == null || !surface.enabled || surface.isTrigger
                || surface.gameObject.scene != gameObject.scene) { return; }
            if (_remaining > 0f)
            {
                _remaining -= deltaTime;
                if (_remaining <= 0f) { Break(); }
                return;
            }
            if (!collapseOnStep) { return; }
            for (int i = 0; i < MechanismActors3D.Count; i++)
            {
                if (MechanismActors3D.TryGet(i, gameObject.scene, targets, out CharacterActor3D actor)
                    && MechanismActors3D.IsStanding(actor, surface))
                {
                    BeginBreak();
                    return;
                }
            }
        }

        internal static BreakableSurface3D FindAttackTarget(Collider hit, in AttackContext strike)
        {
            if (!s_Surfaces.TryGetValue(hit, out BreakableSurface3D target) || target == null
                || !target.allowAttack || !strike.IsCaptured || strike.Belong == CharacterBelong.Enemy
                || (GameManager.Actors.IsCurrent(strike.Owner)
                    && GameManager.Data.GetFlags(strike.Owner.Hash).OriginalBelong == CharacterBelong.Enemy)
                || !target.EnsureReady() || target.IsBroken || target._remaining > 0f) { return null; }
            return target;
        }

        internal static void ApplyBlast(Scene area, Vector3 center, float radiusSquared)
        {
            if (s_Surfaces.Count == 0) { return; }
            // 破壊イベントが別の壁を無効化・再登録する前に、爆風内の対象を確定する。
            using (ListPool<(BreakableSurface3D, ulong)>.Get(out List<(BreakableSurface3D wall, ulong generation)> hits))
            {
                foreach (BreakableSurface3D wall in s_Surfaces.Values)
                {
                    if (wall == null || wall.gameObject.scene != area || !wall.allowBlast || wall.IsBroken
                        || wall.surface == null || !wall.surface.enabled || !wall.surface.gameObject.activeInHierarchy
                        || wall.surface.bounds.SqrDistance(center) > radiusSquared
                        || (wall.surface.ClosestPoint(center) - center).sqrMagnitude > radiusSquared) { continue; }
                    hits.Add((wall, wall._generation));
                }
                foreach ((BreakableSurface3D wall, ulong generation) in hits)
                {
                    if (wall != null && wall.EnsureReady() && wall._generation == generation) { wall.BeginBreak(); }
                }
            }
        }

        internal bool BeginBreak()
        {
            if (!EnsureReady() || IsBroken || _remaining > 0f || surface == null || !surface.enabled) { return false; }
            if (delay > 0f)
            {
                _remaining = delay;
                if (warning != null) { warning.SetActive(true); }
                onWarning.Invoke();
            }
            else { Break(); }
            return true;
        }

        private void Break()
        {
            SetBroken(true);
            WriteFlag(flagId, true);
            onBroken.Invoke();
        }

        private void SetBroken(bool value)
        {
            IsBroken = value;
            _remaining = 0f;
            surface.enabled = !value;
            if (warning != null) { warning.SetActive(false); }
            if (intact != null) { intact.SetActive(!value); }
            if (broken != null) { broken.SetActive(value); }
        }
    }
}
