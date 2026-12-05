using System;
using System.Collections.Generic;
using Unity.Collections;
#if UNITY_INCLUDE_TESTS
using Unity.Collections.LowLevel.Unsafe;
#endif
using UnityEngine;

namespace Game.Core
{
    internal readonly struct AIActorIdentity
    {
        public readonly ActorRef actor;
        public readonly Vector2 position;
        public readonly CharacterFlags flags;
        public readonly int currentHp;

        public AIActorIdentity(in AIActorObservation observation)
        {
            actor = observation.actor;
            position = observation.position;
            flags = observation.flags;
            currentHp = observation.currentHp;
        }

        internal bool Matches(in AIActorObservation observation) => actor == observation.actor
            && position.x.Equals(observation.position.x) && position.y.Equals(observation.position.y)
            && flags.flags == observation.flags.flags && currentHp == observation.currentHp;
    }

    internal readonly struct AIActorVitals
    {
        public readonly float hpPercent;
        public readonly float hpFraction;
        public readonly float mpPercent;
        public readonly float staminaPercent;
        public readonly float armorPercent;
        public readonly float currentMp;
        public readonly float currentStamina;

        public AIActorVitals(in AIActorObservation observation)
        {
            hpPercent = observation.hpPercent;
            hpFraction = observation.hpFraction;
            mpPercent = observation.mpPercent;
            staminaPercent = observation.staminaPercent;
            armorPercent = observation.armorPercent;
            currentMp = observation.currentMp;
            currentStamina = observation.currentStamina;
        }

        internal bool Matches(in AIActorObservation observation) => hpPercent.Equals(observation.hpPercent)
            && hpFraction.Equals(observation.hpFraction) && mpPercent.Equals(observation.mpPercent)
            && staminaPercent.Equals(observation.staminaPercent) && armorPercent.Equals(observation.armorPercent)
            && currentMp.Equals(observation.currentMp) && currentStamina.Equals(observation.currentStamina);
    }

    internal readonly struct AIActorCombat
    {
        public readonly int attackPower;
        public readonly int defensePower;
        public readonly Element weakPoints;

        public AIActorCombat(in AIActorObservation observation)
        {
            attackPower = observation.attackPower;
            defensePower = observation.defensePower;
            weakPoints = observation.weakPoints;
        }

        internal bool Matches(in AIActorObservation observation) => attackPower == observation.attackPower
            && defensePower == observation.defensePower && weakPoints == observation.weakPoints;
    }

    /// <summary>観測が参照している間、個体の値を固定する。観測者によって変わる値は持たない。</summary>
    internal sealed class AIActorObservationTable : IDisposable
    {
        private const int k_InitialCapacity = 64;

        private readonly Dictionary<ActorRef, int> _latestRows = new();
        private readonly List<int> _references = new();
        private readonly Stack<int> _freeRows = new();
        private NativeList<AIActorIdentity> _identities;
        private NativeList<AIActorVitals> _vitals;
        private NativeList<AIActorCombat> _combat;
        private bool _disposed;

#if UNITY_INCLUDE_TESTS
        internal static int RowPayloadBytes => UnsafeUtility.SizeOf<AIActorIdentity>()
            + UnsafeUtility.SizeOf<AIActorVitals>() + UnsafeUtility.SizeOf<AIActorCombat>();
#endif

        internal int Retain(in AIActorObservation values, out bool added)
        {
            ThrowIfDisposed();
            if (_latestRows.TryGetValue(values.actor, out int row) && _identities[row].Matches(values)
                && _vitals[row].Matches(values) && _combat[row].Matches(values))
            {
                _references[row]++;
                added = false;
                return row;
            }

            row = AddRow(values);
            _latestRows[values.actor] = row;
            added = true;
            return row;
        }

        internal void Release(int row)
        {
            if (_disposed) { return; }
            int remaining = --_references[row];
            if (remaining > 0) { return; }

            ActorRef actor = _identities[row].actor;
            if (_latestRows.TryGetValue(actor, out int latest) && latest == row)
            {
                _latestRows.Remove(actor);
            }
            _freeRows.Push(row);
        }

        internal AIActorIdentity GetIdentity(int row)
        {
            ThrowIfDisposed();
            return _identities[row];
        }

        internal AIActorVitals GetVitals(int row)
        {
            ThrowIfDisposed();
            return _vitals[row];
        }

        internal AIActorCombat GetCombat(int row)
        {
            ThrowIfDisposed();
            return _combat[row];
        }

        internal AIActorObservation Read(int row, bool lockedByPlayer)
        {
            ThrowIfDisposed();
            AIActorIdentity identity = _identities[row];
            AIActorVitals vitals = _vitals[row];
            AIActorCombat combat = _combat[row];
            return new AIActorObservation(identity.actor, identity.position, identity.flags, identity.currentHp,
                vitals.hpPercent, vitals.hpFraction, vitals.mpPercent, vitals.staminaPercent, vitals.armorPercent,
                vitals.currentMp, vitals.currentStamina, combat.attackPower, combat.defensePower, combat.weakPoints,
                lockedByPlayer);
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            if (_identities.IsCreated) { _identities.Dispose(); }
            if (_vitals.IsCreated) { _vitals.Dispose(); }
            if (_combat.IsCreated) { _combat.Dispose(); }
            _latestRows.Clear();
            _references.Clear();
            _freeRows.Clear();
        }

        private int AddRow(in AIActorObservation values)
        {
            AIActorIdentity identity = new AIActorIdentity(values);
            AIActorVitals vitals = new AIActorVitals(values);
            AIActorCombat combat = new AIActorCombat(values);
            if (_freeRows.TryPop(out int row))
            {
                _identities[row] = identity;
                _vitals[row] = vitals;
                _combat[row] = combat;
                _references[row] = 1;
                return row;
            }

            row = _references.Count;
            EnsureColumnCapacity(ref _identities, row + 1);
            EnsureColumnCapacity(ref _vitals, row + 1);
            EnsureColumnCapacity(ref _combat, row + 1);
            _references.Add(1);
            _identities.AddNoResize(identity);
            _vitals.AddNoResize(vitals);
            _combat.AddNoResize(combat);
            return row;
        }

        private static void EnsureColumnCapacity<T>(ref NativeList<T> column, int requiredSize) where T : unmanaged
        {
            if (!column.IsCreated) { column = new NativeList<T>(k_InitialCapacity, Allocator.Persistent); }
            if (column.Capacity < requiredSize)
            {
                column.Capacity = Math.Max(requiredSize, column.Capacity * 2);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) { throw new ObjectDisposedException(nameof(AIActorObservationTable)); }
        }
    }
}
