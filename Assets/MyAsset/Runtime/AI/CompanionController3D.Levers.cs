using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>戦術の行動「レバーを引く」で、上下移動を含む経路を通って操作地点まで行く（#327）。</summary>
    public sealed partial class CompanionController3D
    {
        [SerializeField, Tooltip("戦術の「レバーを引く」で使える同じシーンのレバー。設定したシスターだけが戦術画面で選べる。")]
        private Lever3D[] levers;
        [SerializeField, Tooltip("レバーの操作地点へ向かう経路の中継点。最大12個。")]
        private Transform[] leverWaypoints;
        [SerializeField, Tooltip("操作地点へ向かう途中で使える跳躍。段差の上り下りに使う。")]
        private EncounterJumpLink3D[] leverJumpLinks;
        [SerializeField, Tooltip("経路で足場として扱う層。")]
        private LayerMask leverGroundLayers = 1;

        private readonly List<ActorRef> _leverParticipants = new(1);
        private EncounterApproachRoutes3D _leverRoutes;
        private long _leverTick;

        internal bool HasLeverTacticSetup => levers is { Length: > 0 };

        /// <summary>跳躍中なら着地まで空中の移動を続ける。</summary>
        private bool TryContinueLeverJump(bool movementBlocked, float delta)
        {
            if (_leverRoutes == null || !_leverRoutes.TryContinueJump(_actor, movementBlocked, out Vector3 airborne)) { return false; }
            _actor.Motor.SimulateFixedStep(airborne, false, delta);
            return true;
        }

        /// <summary>レバーへ向かう行動中なら、操作地点へ進むか引いて true を返す。</summary>
        private bool TryDriveLever(float delta)
        {
            Lever3D lever = _tactics.CurrentLever;
            if (lever == null || !lever.IsReady)
            {
                // 向かう途中で他の個体が引くなどして引けなくなったら、すぐ次の行動へ戻る。
                StopLever();
                return false;
            }
            _leverRoutes ??= new EncounterApproachRoutes3D();
            _leverParticipants.Clear();
            _leverParticipants.Add(_owner);
            _leverRoutes.BeginObservation(++_leverTick, _leverParticipants);
            if (!_leverRoutes.TryMoveToOperationPoint(_actor, lever.OperationPosition, lever.OperationReach, leverWaypoints,
                leverJumpLinks, leverGroundLayers, obstructionLayers, out Vector3 direction, out bool jumpPressed, out bool arrived))
            {
                _tactics.EndLever(pulled: false);
                _leverRoutes.DropOperationRoute(_owner);
                return false;
            }
            if (arrived)
            {
                _tactics.PullLeverOnArrival();
                _leverRoutes.DropOperationRoute(_owner);
                direction = Vector3.zero;
                jumpPressed = false;
            }
            _actor.Motor.SimulateFixedStep(direction, jumpPressed, delta);
            return true;
        }

        internal void HandOffLeverJump(EncounterCombat3D encounter)
        {
            if (groupCombat != encounter || _leverRoutes == null) { return; }
            _leverRoutes.Release(_owner);
            _tactics?.EndLever(pulled: false, onlyIfActive: true);
        }

        /// <summary>レバーへの行動をやめ、跳躍中でない経路を捨てる。</summary>
        private void StopLever()
        {
            _tactics?.EndLever(pulled: false, onlyIfActive: true);
            _leverRoutes?.DropOperationRoute(_owner);
        }
    }
}
