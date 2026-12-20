using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>同じ標的に向かう作戦行動を、受理された実行グループの寿命に合わせて調整する。</summary>
    internal sealed class MissionAttackSlots3D : IDisposable
    {
        internal readonly struct ObservedGeometry
        {
            private readonly bool _checkGroundedAttack;
            private readonly Collider _support;
            private readonly float _attackRangeSquared;
            private readonly float _sightRangeSquared;

            internal ObservedGeometry(Collider support, float attackRange, float sightRange)
            {
                _checkGroundedAttack = true;
                _support = support;
                _attackRangeSquared = attackRange * attackRange;
                _sightRangeSquared = sightRange * sightRange;
            }

            internal bool IsCurrent(CharacterActor3D owner, ActorRef target)
            {
                if (!_checkGroundedAttack) { return true; }
                if (_support == null || !_support.enabled || !_support.gameObject.activeInHierarchy
                    || owner.Motor.Ground.Surface != _support
                    || !MultiLockTargeting3D.TryGetActor(target, out CharacterActor3D defender)) { return false; }

                Scene floorScene = _support.gameObject.scene;
                Vector3 origin = owner.Body.transform.TransformPoint(owner.Body.center);
                Vector3 center = defender.Body.transform.TransformPoint(defender.Body.center);
                return floorScene.isLoaded && floorScene.GetPhysicsScene() == owner.gameObject.scene.GetPhysicsScene()
                    && (defender.Motor.FeetPosition - owner.Motor.FeetPosition).sqrMagnitude <= _attackRangeSquared
                    && (center - origin).sqrMagnitude <= _sightRangeSquared;
            }
        }

        private sealed class Reservation
        {
            public readonly ActorRef Owner;
            public readonly ActorRef Target;
            public readonly ExplosiveProp3D Prop;
            public long GroupId;
            public bool Invalidated;

            public Reservation(ActorRef owner, ActorRef target, ExplosiveProp3D prop)
            {
                Owner = owner;
                Target = target;
                Prop = prop;
            }
        }

        private readonly GameActionRuntime _actions;
        private readonly ActionExecutionSystem _execution;
        private readonly Dictionary<ActorRef, Reservation> _reservations = new();
        private readonly IDisposable _removal;
        private readonly IDisposable _death;
        private bool _refreshing;
        private bool _disposed;

        internal MissionAttackSlots3D(GameActionRuntime actions, GameEvents events)
        {
            _actions = actions ?? throw new ArgumentNullException(nameof(actions));
            if (events == null) { throw new ArgumentNullException(nameof(events)); }

            _execution = actions.Execution;
            _execution.GroupChanged += ReleaseFinishedGroup;
            _removal = events.OnCharacterRemoved.Subscribe(_ => Refresh());
            _death = events.OnCharacterDeathResolved.Subscribe(death => Invalidate(death.Dead));
        }

        internal int ActiveCount => _reservations.Count;

        internal bool IsTargetReserved(ActorRef target) => _reservations.ContainsKey(target);

        internal bool IsTargetReservedByOther(ActorRef target, ActorRef owner)
            => _reservations.TryGetValue(target, out Reservation reservation) && reservation.Owner != owner;

        internal bool TryExecute(CharacterActor3D owner, ActorRef target, AttackInfo attack, out long instanceId,
            bool allowDetonation = true, ObservedGeometry geometry = default,
            EncounterCombat3D.FocusAttackAdmission focusAttack = default)
            => TryExecute(owner, target, attack, default, out instanceId, allowDetonation, geometry, focusAttack);

        internal bool TryExecuteExplosive(CharacterActor3D owner, AttackInfo attack,
            in EncounterExplosiveAim3D.Selection selection, out long instanceId, ObservedGeometry geometry = default,
            EncounterCombat3D.FocusAttackAdmission focusAttack = default)
            => TryExecute(owner, selection.Enemy, attack, selection, out instanceId, true, geometry, focusAttack);

        private bool TryExecute(CharacterActor3D owner, ActorRef target, AttackInfo attack,
            in EncounterExplosiveAim3D.Selection selection, out long instanceId, bool allowDetonation, ObservedGeometry geometry,
            EncounterCombat3D.FocusAttackAdmission focusAttack)
        {
            instanceId = 0;
            bool explosive = selection.Enemy.IsValid;
            if (_disposed || !ReferenceEquals(_actions, GameManager.Actions) || owner == null || attack == null
                || (explosive && selection.Prop == null))
            {
                return false;
            }
            Refresh();

            ActorRef attacker = owner.Actor;
            if (_disposed || IsTargetReserved(target) || !CanShareWorldAndFight(attacker, target)
                || (attack.targetPolicy.Resolve(attack.magicType) & AttackTargetRelation.Hostile) == 0)
            {
                return false;
            }

            foreach (Reservation existing in _reservations.Values)
            {
                if (existing.Owner == attacker || (explosive && existing.Prop == selection.Prop)) { return false; }
            }
            if (!focusAttack.IsCurrent(attacker, target) || !geometry.IsCurrent(owner, target)) { return false; }

            // 行動開始の通知は同期なので、その通知から再度要求されても枠を奪えないよう先に確保する。
            Reservation pending = new Reservation(attacker, target, selection.Prop);
            _reservations.Add(target, pending);
            bool accepted = false;
            try
            {
                accepted = explosive
                    ? _actions.TryExecuteExplosiveShot3D(owner, attack, selection, out instanceId)
                    : allowDetonation ? _actions.Execute3D(owner, attack, target, out instanceId)
                        : _actions.Execute3DWithoutDetonation(owner, attack, target, out instanceId);
                return accepted;
            }
            finally
            {
                bool active = _execution.TryGetGroupId(instanceId, out pending.GroupId)
                    && _execution.IsGroupActive(pending.GroupId);
                if (!active || !accepted || _disposed || pending.Invalidated
                    || !CanShareWorldAndFight(attacker, target, allowVanishedSource: true))
                {
                    Release(pending, cancelExecution: active);
                }
            }
        }

        internal void Refresh()
        {
            if (_disposed || _refreshing) { return; }
            _refreshing = true;
            try
            {
                while (!_disposed)
                {
                    Reservation invalid = null;
                    foreach (Reservation reservation in _reservations.Values)
                    {
                        if (reservation.GroupId != 0 && (reservation.Invalidated
                            || !_execution.IsGroupActive(reservation.GroupId)
                            || !CanShareWorldAndFight(reservation.Owner, reservation.Target, allowVanishedSource: true)))
                        {
                            invalid = reservation;
                            break;
                        }
                    }

                    if (invalid == null) { return; }
                    Release(invalid, cancelExecution: true);
                }
            }
            finally
            {
                _refreshing = false;
            }
        }

        internal void Invalidate(ActorRef actor)
        {
            if (!actor.IsValid) { return; }
            foreach (Reservation reservation in _reservations.Values)
            {
                if (reservation.Owner == actor || reservation.Target == actor) { reservation.Invalidated = true; }
            }
            Refresh();
        }

        internal void ReleaseMissedInterrupt(in ActionExecution strike)
        {
            if (strike.phase == AnimationPhase.Recovery && _reservations.TryGetValue(strike.targetRef, out Reservation slot)
                && slot.Owner == strike.ownerRef && slot.GroupId == strike.groupId)
            {
                Release(slot, cancelExecution: false);
            }
        }

        private void ReleaseFinishedGroup(ActionGroupEvent notification)
        {
            Reservation finished = null;
            foreach (Reservation reservation in _reservations.Values)
            {
                if (reservation.GroupId == notification.groupId && reservation.Owner == notification.ownerRef)
                {
                    finished = reservation;
                    break;
                }
            }
            if (finished != null) { Release(finished, cancelExecution: false); }
        }

        private void Release(Reservation reservation, bool cancelExecution)
        {
            if (_reservations.TryGetValue(reservation.Target, out Reservation current) && current == reservation)
            {
                _reservations.Remove(reservation.Target);
            }
            if (cancelExecution && reservation.GroupId != 0) { _execution.CancelGroup(reservation.GroupId); }
        }

        private static bool CanShareWorldAndFight(ActorRef attacker, ActorRef target, bool allowVanishedSource = false)
        {
            if (!TryGetSource(attacker, allowVanishedSource, out CharacterActor3D owner)
                || !MultiLockTargeting3D.TryGetActor(target, out CharacterActor3D defender)
                || owner.gameObject.scene.GetPhysicsScene() != defender.gameObject.scene.GetPhysicsScene())
            {
                return false;
            }

            CharacterFlags sourceFlags = GameManager.Data.GetFlags(attacker.Hash);
            CharacterFlags targetFlags = GameManager.Data.GetFlags(target.Hash);
            return sourceFlags.ActState != ActState.Dead && targetFlags.ActState != ActState.Dead
                && AttackTargetRules.CanAffect(attacker, sourceFlags.Belong,
                    target, targetFlags.Belong, AttackTargetRelation.Hostile);
        }

        private static bool TryGetSource(ActorRef attacker, bool allowVanished, out CharacterActor3D owner)
        {
            if (MultiLockTargeting3D.TryGetActor(attacker, out owner)) { return true; }
            // 受理済みの行動だけ、消滅中の同じ個体が持つ枠を完了まで保持する。
            if (!allowVanished || GameManager.Actors?.IsCurrent(attacker) != true) { return false; }
            owner = GameManager.Data.GetManaged(attacker.Hash) as CharacterActor3D;
            return owner != null && owner.Actor == attacker && owner.IsAlive
                && GameManager.Data.GetFlags(attacker.Hash).IsVanished;
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            _execution.GroupChanged -= ReleaseFinishedGroup;
            _death.Dispose();
            _removal.Dispose();

            List<Reservation> current = new List<Reservation>(_reservations.Values);
            _reservations.Clear();
            foreach (Reservation reservation in current)
            {
                if (reservation.GroupId != 0) { _execution.CancelGroup(reservation.GroupId); }
            }
        }
    }
}
