using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>シスターの戦術の行動「レバーを引く」（#327）。操作地点までの移動は CompanionController3D が行う。</summary>
    internal sealed partial class CompanionTactics3D
    {
        private const float k_LeverTimeout = 8f;
        private const float k_LeverRetryDelay = 1f;

        private readonly Lever3D[] _levers;
        private readonly List<(Vector3 center, float radiusSquared)> _leverAreas = new(4);
        private Lever3D _lever;
        private Lever3D _selectedLever;
        private long _leverObservationTick = -1;
        private int _leverTargetHash;
        private float _leverRetryAt;

        /// <summary>向かっている途中のレバー。なければ null。</summary>
        internal Lever3D CurrentLever => _motion == ActionCommandKind.PullLever && Time.fixedTime < _motionEnd ? _lever : null;

        private bool TrySelectLever(int targetHash)
        {
            if (_levers.Length == 0 || IsExecuting || Time.fixedTime < _leverRetryAt) { return false; }
            long tick = _observation.Tick;
            if (_leverObservationTick == tick && _leverTargetHash == targetHash) { return _selectedLever != null; }
            _leverObservationTick = tick;
            _leverTargetHash = targetHash;
            _selectedLever = null;
            if (!_observation.TryGetActor(targetHash, out AIActorObservation target)) { return false; }

            float nearest = float.PositiveInfinity;
            Vector3 feet = _owner.Motor.FeetPosition;
            foreach (Lever3D lever in _levers)
            {
                if (lever == null || lever.gameObject.scene != _owner.gameObject.scene || !WouldHitOnly(lever, target.actor))
                {
                    continue;
                }
                float distance = (lever.OperationPosition - feet).sqrMagnitude;
                if (!float.IsFinite(distance) || distance >= nearest) { continue; }
                nearest = distance;
                _selectedLever = lever;
            }
            return _selectedLever != null;
        }

        private bool TryStartLever(int targetHash, ActorRef target)
        {
            if ((_selectedLever == null || _leverObservationTick != _observation.Tick || _leverTargetHash != targetHash)
                && !TrySelectLever(targetHash)) { return false; }
            _lever = _selectedLever;
            _motion = ActionCommandKind.PullLever;
            _motionTarget = target;
            _motionEnd = Time.fixedTime + k_LeverTimeout;
            return true;
        }

        /// <summary>操作地点に着いたら、狙った敵だけが爆風にいることを確かめて引き、行動を終える。</summary>
        internal void PullLeverOnArrival()
        {
            Lever3D lever = _lever;
            bool pulled = lever != null && WouldHitOnly(lever, _motionTarget) && lever.TryPull(_owner, requireOperationPoint: true);
            EndLever(pulled);
        }

        /// <summary>レバーへの移動を終える。引けなかったときは、しばらく同じ行動を選ばない。</summary>
        internal void EndLever(bool pulled, bool onlyIfActive = false)
        {
            if (onlyIfActive && _motion != ActionCommandKind.PullLever && _lever == null) { return; }
            if (!pulled) { _leverRetryAt = Time.fixedTime + k_LeverRetryDelay; }
            _lever = null;
            _selectedLever = null;
            if (_motion == ActionCommandKind.PullLever)
            {
                _motion = ActionCommandKind.Unsupported;
                _motionTarget = default;
                _motionEnd = 0f;
            }
        }

        /// <summary>引けるレバーの爆風に狙った敵が入り、シスターの陣営の個体が1体も入らないか。</summary>
        private bool WouldHitOnly(Lever3D lever, ActorRef target)
        {
            if (!lever.IsReady) { return false; }
            lever.CopyBlastAreas(_leverAreas);
            if (_leverAreas.Count == 0 || !GameManager.TryGetTargetSpatial(target, out _, out _, out ActorBody3D body)
                || !LeverUseLogic.IsInsideAny(body.center, _leverAreas)) { return false; }
            SoACharaDataDic data = GameManager.Data;
            CharacterBelong faction = data.GetFlags(_ownerRef.Hash).Belong & (CharacterBelong.Ally | CharacterBelong.Enemy);
            if (!AttackTargetRules.CanAffect(_ownerRef, data.GetFlags(_ownerRef.Hash).Belong, target,
                data.GetFlags(target.Hash).Belong, AttackTargetRelation.Hostile)) { return false; }
            return Lever3D.CountActorsInBlast(_leverAreas, faction, lever.gameObject.scene.GetPhysicsScene()) == 0;
        }
    }
}
