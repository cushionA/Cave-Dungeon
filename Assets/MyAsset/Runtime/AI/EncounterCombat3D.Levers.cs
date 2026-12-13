using System.Collections.Generic;
using Game.Core;
using Unity.Collections;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>遭遇の個体が、相手だけを巻き込めるレバーまで歩いて引く（#327）。</summary>
    public sealed partial class EncounterCombat3D
    {
        private const int k_MaxLevers = 12;
        private const float k_LeverRetryDelay = 1f;

        [SerializeField, Tooltip("遭遇の個体が操作地点まで行って引けるレバー。最大12個。爆発物をつないだものだけを使う。")]
        private Lever3D[] levers;

        private readonly Dictionary<Lever3D, ActorRef> _leverOperators = new();
        private readonly Dictionary<ActorRef, Lever3D> _reservedLevers = new();
        private readonly Dictionary<ActorRef, float> _leverRetryAt = new();
        private readonly List<(Vector3 center, float radiusSquared)> _leverAreas = new(4);

        private bool HasLevers => levers != null && levers.Length > 0;

        /// <summary>
        /// この固定更新でレバーへ向かうか引いたら true。移動量とジャンプ入力を返す。
        /// 号令を受けていない個体だけが、既に攻撃できる相手がいないときに使う。
        /// </summary>
        private bool TryOperateLever(EncounterCombatant3D member, CharacterActor3D actor, CharacterBelong faction,
            GameActionRuntime actions, out Vector3 move, out bool jumpPressed)
        {
            if (DriveLever(member, actor, faction, actions, out move, out jumpPressed)) { return true; }
            // レバーをやめた個体の予約と経路は、通常の接近経路と混ぜずに捨てる。
            if (HasLevers) { ReleaseLeversOf(actor.Actor); }
            _approachRoutes?.DropOperationRoute(actor.Actor);
            return false;
        }

        private bool DriveLever(EncounterCombatant3D member, CharacterActor3D actor, CharacterBelong faction,
            GameActionRuntime actions, out Vector3 move, out bool jumpPressed)
        {
            move = Vector3.zero;
            jumpPressed = false;
            ActorRef owner = actor.Actor;
            if (!HasLevers || _approachRoutes == null || actions.IsPrimaryExecuting(owner.Hash)
                || _orders.ContainsKey(faction) || actor.Motor.IsGuarding
                || (_leverRetryAt.TryGetValue(owner, out float retryAt) && Time.fixedTime < retryAt)
                || CanAttackNow(member, actor, owner)) { return false; }

            Lever3D lever = ChooseLever(actor, faction);
            if (lever == null) { return false; }
            EncounterJumpLink3D[] links = member.CanUseJumpLinks ? approachJumpLinks : null;
            if (!_approachRoutes.TryMoveToOperationPoint(actor, lever.OperationPosition, lever.OperationReach,
                approachWaypoints, links, approachGroundLayers, obstructionLayers, out move, out jumpPressed, out bool arrived))
            {
                // 経路がないときは通常の行動に戻り、しばらく同じ個体ではレバーを探さない。
                ReleaseLever(lever, owner);
                _leverRetryAt[owner] = Time.fixedTime + k_LeverRetryDelay;
                return false;
            }
            if (!arrived) { return true; }

            // 引く直前にも、相手だけが範囲にいることを確かめる。
            // 引けなかったときは、同じ地点で立ち止まり続けず、しばらく通常の行動に戻る。
            if (!WouldHitOnlyOpponents(lever, faction, owner) || !lever.TryPull(actor, requireOperationPoint: true))
            {
                _leverRetryAt[owner] = Time.fixedTime + k_LeverRetryDelay;
            }
            ReleaseLever(lever, owner);
            move = Vector3.zero;
            jumpPressed = false;
            return true;
        }

        private bool CanAttackNow(EncounterCombatant3D member, CharacterActor3D actor, ActorRef owner)
            => member.Attack != null && _observation.TryChooseSighting(owner, default, out EncounterSighting3D sighting)
                && (sighting.Position - actor.Motor.FeetPosition).sqrMagnitude <= member.AttackRange * member.AttackRange;

        private Lever3D ChooseLever(CharacterActor3D actor, CharacterBelong faction)
        {
            ActorRef owner = actor.Actor;
            Lever3D best = null;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < Mathf.Min(levers.Length, k_MaxLevers); i++)
            {
                Lever3D lever = levers[i];
                if (lever == null || !lever.IsReady || lever.gameObject.scene != gameObject.scene || !lever.AllowsAI(faction)
                    || (_leverOperators.TryGetValue(lever, out ActorRef reserved) && reserved != owner && IsLeverOperator(reserved, lever))
                    || !WouldHitOnlyOpponents(lever, faction, owner)) { continue; }
                float distance = (lever.OperationPosition - actor.Motor.FeetPosition).sqrMagnitude;
                if (!float.IsFinite(distance) || distance >= nearest) { continue; }
                nearest = distance;
                best = lever;
            }
            if (best == null) { return null; }
            // 別のレバーへ乗り換えたら、前の予約を外す。
            if (_reservedLevers.TryGetValue(owner, out Lever3D previous) && previous != best) { ReleaseLever(previous, owner); }
            if (_leverOperators.TryGetValue(best, out ActorRef stale) && stale != owner) { _reservedLevers.Remove(stale); }
            _leverOperators[best] = owner;
            _reservedLevers[owner] = best;
            return best;
        }

        private bool IsLeverOperator(ActorRef actor, Lever3D lever)
            => _participants.Contains(actor) && lever.IsReady && MultiLockTargeting3D.TryGetActor(actor, out CharacterActor3D live)
                && live.IsAlive;

        private void ReleaseLeversOf(ActorRef owner)
        {
            if (_reservedLevers.TryGetValue(owner, out Lever3D lever)) { ReleaseLever(lever, owner); }
        }

        private void ReleaseLever(Lever3D lever, ActorRef owner)
        {
            if (_reservedLevers.TryGetValue(owner, out Lever3D reservedLever) && reservedLever == lever)
            {
                _reservedLevers.Remove(owner);
            }
            if (!ReferenceEquals(lever, null) && _leverOperators.TryGetValue(lever, out ActorRef reserved) && reserved == owner)
            {
                _leverOperators.Remove(lever);
            }
        }

        /// <summary>爆風に、陣営が知っている相手が1体以上いて、同じ陣営の参加者が1体もいないか。</summary>
        private bool WouldHitOnlyOpponents(Lever3D lever, CharacterBelong faction, ActorRef owner)
        {
            lever.CopyBlastAreas(_leverAreas);
            if (_leverAreas.Count == 0) { return false; }
            int opponents = 0;
            foreach (EncounterSighting3D sighting in _observation.KnownTargetsFor(faction))
            {
                if (_observation.CanUseReport(owner, sighting) && LeverUseLogic.IsInsideAny(sighting.TargetCenter, _leverAreas))
                {
                    opponents++;
                }
            }
            if (opponents == 0) { return false; }
            // 味方は遭遇に参加していない個体も含めて、実際に爆風が届く同じ物理シーンの全員を数える。
            // 位置は観測の取得時に全員分を記録した空間表のサンプルを使う。
            int allies = 0;
            SoACharaDataDic data = GameManager.Data;
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null) { return false; }
            PhysicsScene world = lever.gameObject.scene.GetPhysicsScene();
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
                if (LeverUseLogic.IsInsideAny(bodies[slot].center, _leverAreas)) { allies++; }
            }
            return LeverUseLogic.ShouldAIPull(opponents, allies);
        }

        private void ClearLeverAssignments()
        {
            _leverOperators.Clear();
            _reservedLevers.Clear();
            _leverRetryAt.Clear();
        }
    }
}
