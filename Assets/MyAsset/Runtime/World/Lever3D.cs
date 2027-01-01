using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Collections;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Pool;

namespace Game.Runtime
{
    /// <summary>
    /// 引くと、つないだ爆発物を起爆し、つないだ物体（扉など）の表示を切り替えるレバー。
    /// プレイヤーは調べるボタンで、許可された味方は操作地点まで歩いて引く。
    /// </summary>
    /// <remarks>状態は保存しない。エリアシーンを読み直すと初期状態に戻る。</remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NpcInteraction3D))]
    public sealed partial class Lever3D : MonoBehaviour
    {
        [AutoStaticsCleanup]
        private static readonly HashSet<Lever3D> s_Active = new();

        [SerializeField, Tooltip("AIが立って引く床の上の点。未設定ならこのオブジェクトの位置。")]
        private Transform operationPoint;
        [SerializeField, Min(0.1f), Tooltip("AIが操作地点からこの水平距離に入ると引ける。")]
        private float operationReach = 0.8f;
        [SerializeField, Tooltip("引いたときに起爆する爆発物。爆発物の連動も同じように起こる。")]
        private ExplosiveProp3D[] linkedExplosives = Array.Empty<ExplosiveProp3D>();
        [SerializeField, Tooltip("引くたびに表示（有効・無効）を切り替える物体。扉や足場など。")]
        private GameObject[] toggledObjects = Array.Empty<GameObject>();
        [SerializeField, Tooltip("一度引いたら戻らない。")]
        private bool singleUse;
        [SerializeField, Tooltip("近づいたときに操作案内へ現在のボタンを併記する。")]
        private bool showControl;
        [SerializeField, Min(0f), Tooltip("引いてから次に引けるまでの秒数。")]
        private float cooldownSeconds = 1f;
        [SerializeField, Tooltip("爆発物に接続したレバーは、味方AIを許可した場合だけ自律操作できる。")]
        private bool allowAllyAI;
        [SerializeField, Min(0f), Tooltip("遭遇AIが操作地点で味方の退避を待つ秒数。0なら味方のいる罠を選ばない。")]
        private float trapWaitSeconds;
        [SerializeField, Tooltip("プレイヤーとAIのどちらが引いたときも1回呼ぶ。レバーでは調べたときのイベント（NpcInteraction3D）は呼ばない。")]
        private UnityEvent onPulled = new UnityEvent();

        private NpcInteraction3D _interaction;
        private double _nextPullTime;

        public bool HasBeenPulled { get; private set; }
        public int PullCount { get; private set; }
        internal bool ShowControl => showControl;
        public UnityEvent OnPulled => onPulled;
        public Vector3 OperationPosition => operationPoint != null ? operationPoint.position : transform.position;
        internal float OperationReach => operationReach;
        internal float TrapWaitSeconds => float.IsFinite(trapWaitSeconds) ? trapWaitSeconds : 0f;

        private void Awake() => TryGetComponent(out _interaction);

        private void OnEnable() => s_Active.Add(this);

        private void OnDisable() => s_Active.Remove(this);

        /// <summary>引ける状態か（使い切り・間隔）。位置は見ない。</summary>
        public bool IsReady => isActiveAndEnabled && LeverUseLogic.IsReady(singleUse, HasBeenPulled, Time.timeAsDouble, _nextPullTime);

        internal bool AllowsAllyAI => allowAllyAI;

        /// <summary>AIの操作者が操作地点に立っているか。</summary>
        internal bool IsWithinOperationReach(CharacterActor3D actor)
            => actor != null && actor.gameObject.scene == gameObject.scene
                && LeverUseLogic.IsWithinReach(actor.Motor.FeetPosition, OperationPosition, operationReach);

        /// <summary>引いたときの爆風の範囲を集める。起爆できる爆発物がなければ0件。</summary>
        internal void CopyBlastAreas(List<(Vector3 center, float radiusSquared)> areas)
        {
            areas.Clear();
            if (linkedExplosives == null) { return; }
            using (ListPool<ExplosiveProp3D>.Get(out List<ExplosiveProp3D> chain))
            {
                foreach (ExplosiveProp3D prop in linkedExplosives)
                {
                    if (prop == null || prop.gameObject.scene != gameObject.scene) { continue; }
                    prop.CaptureChain(chain);
                    foreach (ExplosiveProp3D linked in chain)
                    {
                        if (linked.TryGetBlast(out Vector3 center, out float radiusSquared)
                            && !areas.Contains((center, radiusSquared)))
                        {
                            areas.Add((center, radiusSquared));
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 操作者として引く。AIは <paramref name="requireOperationPoint"/> で操作地点に立っていることを確かめる。
        /// プレイヤーは調べる範囲（<see cref="NpcInteraction3D"/>）で確かめてから呼ぶ。
        /// </summary>
        internal bool TryPull(CharacterActor3D actor, bool requireOperationPoint)
        {
            if (!IsReady || actor == null || !actor.isActiveAndEnabled || !actor.IsAlive || !actor.Actor.IsValid
                || (requireOperationPoint && !IsWithinOperationReach(actor))) { return false; }
            SoACharaDataDic data = GameManager.Data;
            if (data == null || GameManager.Actors == null) { return false; }

            // 操作そのものを止め、敵が一回限りのレバーや連動する扉を消費しないようにする。
            if (linkedExplosives is { Length: > 0 }
                && data.GetFlags(actor.Actor.Hash).OriginalBelong == CharacterBelong.Enemy) { return false; }

            HasBeenPulled = true;
            PullCount++;
            _nextPullTime = LeverUseLogic.NextPullTime(Time.timeAsDouble, cooldownSeconds);
            ToggleObjects();
            DetonateLinked(actor, data.GetFlags(actor.Actor.Hash).Belong);
            if (this != null)
            {
                try { onPulled?.Invoke(); }
                catch (Exception exception) { Debug.LogException(exception, this); }
            }
            return true;
        }

        /// <summary>
        /// 爆風の範囲にいる、指定した陣営の生きている個体を数える。遭遇の参加者でない個体も含め、
        /// 同じ物理シーンの全員を空間表のサンプルから数える。
        /// </summary>
        internal static int CountActorsInBlast(List<(Vector3 center, float radiusSquared)> areas, CharacterBelong faction,
            PhysicsScene world)
        {
            SoACharaDataDic data = GameManager.Data;
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (areas == null || areas.Count == 0 || data == null || spatial == null) { return 0; }
            int count = 0;
            NativeArray<ActorRef>.ReadOnly actors = spatial.Actors;
            NativeArray<ActorMotion3D>.ReadOnly motions = spatial.Motions;
            NativeArray<ActorBody3D>.ReadOnly bodies = spatial.Bodies;
            for (int slot = 0; slot < spatial.Count; slot++)
            {
                ActorMotion3D motion = motions[slot];
                if (!motion.IsBodyEnabled || !data.TryGetValue(actors[slot].Hash, out int index)
                    || data.GetCharacterResourcesByIndex(index).currentHp <= 0
                    || data.GetCharacterFlagsByIndex(index).IsVanished
                    || (data.GetCharacterFlagsByIndex(index).Belong & (CharacterBelong.Ally | CharacterBelong.Enemy)) != faction
                    || !spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene actorWorld)
                    || actorWorld != world) { continue; }
                if (LeverUseLogic.IsInsideAny(bodies[slot].center, areas)) { count++; }
            }
            return count;
        }

        /// <summary>プレイヤーが調べるボタンを押したときに、調べる範囲の最も近いレバーを探す。</summary>
        internal static bool TryFindInteraction(CharacterActor3D player, ref float bestDistance, out NpcInteraction3D target)
        {
            target = null;
            foreach (Lever3D lever in s_Active)
            {
                if (lever == null || lever._interaction == null || lever._interaction.InteractionType != InteractionType.Switch
                    || !lever.IsReady
                    || !lever._interaction.TryGetDistanceSquared(player, out float distance) || distance >= bestDistance) { continue; }
                bestDistance = distance;
                target = lever._interaction;
            }
            return target != null;
        }

        private void ToggleObjects()
        {
            if (toggledObjects == null) { return; }
            foreach (GameObject target in toggledObjects)
            {
                if (target != null && target.scene == gameObject.scene) { target.SetActive(!target.activeSelf); }
            }
        }

        private void DetonateLinked(CharacterActor3D actor, CharacterBelong belong)
        {
            if (linkedExplosives == null || linkedExplosives.Length == 0) { return; }
            // 爆風は引いた個体の攻撃として扱い、その陣営の相手にだけ当たる。
            AttackContext strike = AttackContext.Capture(actor.Actor, default, 1f, belong, null);
            UnityEngine.SceneManagement.Scene room = gameObject.scene;
            foreach (ExplosiveProp3D prop in linkedExplosives)
            {
                if (this == null || !room.isLoaded) { return; }
                if (prop == null || prop.gameObject.scene != room || prop.HasDetonated) { continue; }
                prop.TryDetonate(strike, room.GetPhysicsScene());
            }
        }
    }
}
