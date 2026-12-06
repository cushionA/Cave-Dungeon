using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>現在の遭遇観測から、指揮官ごとの分隊要約と陣営ごとの疎な水平格子を一定間隔で更新する。</summary>
    public sealed class EncounterCommandSummary3D
    {
        private const int k_InitialCellCapacity = 48;
        private const int k_InitialSquadCapacity = 4;
        private const float k_CellSize = 2f;
        private const double k_CaptureInterval = 0.25d;

        private readonly float _cellSize;
        private readonly double _captureInterval;
        private readonly Dictionary<Vector2Int, FactionInfluenceCell> _alliedCells = new(k_InitialCellCapacity);
        private readonly Dictionary<Vector2Int, FactionInfluenceCell> _enemyCells = new(k_InitialCellCapacity);
        private readonly Dictionary<SquadKey, SquadAccumulator> _captureSquads = new(k_InitialSquadCapacity);
        private readonly Dictionary<SquadKey, SquadSummary> _squads = new(k_InitialSquadCapacity);
        private double _lastCaptureTime = double.NegativeInfinity;

        public EncounterCommandSummary3D(float cellSize = k_CellSize, double captureInterval = k_CaptureInterval)
        {
            if (!float.IsFinite(cellSize) || cellSize <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(cellSize));
            }
            if (!double.IsFinite(captureInterval) || captureInterval <= 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(captureInterval));
            }

            _cellSize = cellSize;
            _captureInterval = captureInterval;
        }

        /// <summary>指定時刻の更新が始まった場合、現在の観測行を投入できる。</summary>
        public bool TryBeginCapture(double fixedTime)
        {
            if (!double.IsFinite(fixedTime)
                || (fixedTime >= _lastCaptureTime && fixedTime < _lastCaptureTime + _captureInterval))
            {
                return false;
            }

            _lastCaptureTime = fixedTime;
            ClearCapture();
            return true;
        }

        public void AddParticipant(CharacterBelong faction, ActorRef commander, Vector3 position, float hpFraction, bool engaged)
        {
            Dictionary<Vector2Int, FactionInfluenceCell> cells = CellsFor(faction);
            if (cells == null || !float.IsFinite(position.y)
                || !FactionInfluenceView.TryGetIndex(position, _cellSize, out Vector2Int index))
            {
                return;
            }

            SquadKey key = new(faction, commander);
            _captureSquads.TryGetValue(key, out SquadAccumulator accumulator);
            accumulator.Add(position, hpFraction, engaged);
            _captureSquads[key] = accumulator;
            IncrementCell(cells, index, isThreat: false);
        }

        /// <summary>報告した陣営の格子に、報告が記録した敵の位置を反映する。</summary>
        public void AddThreat(CharacterBelong observerFaction, Vector3 reportedPosition)
        {
            Dictionary<Vector2Int, FactionInfluenceCell> cells = CellsFor(observerFaction);
            if (cells != null && FactionInfluenceView.TryGetIndex(reportedPosition, _cellSize, out Vector2Int index))
            {
                IncrementCell(cells, index, isThreat: true);
            }
        }

        public void CompleteCapture()
        {
            _squads.Clear();
            foreach (KeyValuePair<SquadKey, SquadAccumulator> squad in _captureSquads)
            {
                _squads.Add(squad.Key, squad.Value.ToSummary());
            }
        }

        public void Clear()
        {
            _lastCaptureTime = double.NegativeInfinity;
            _squads.Clear();
            ClearCapture();
        }

        /// <summary>世代が一致する指揮官の分隊要約を返す。無効な参照は未配属を指す。</summary>
        public SquadSummary SquadFor(CharacterBelong faction, ActorRef commander)
            => _squads.TryGetValue(new SquadKey(faction, commander), out SquadSummary squad) ? squad : default;

        public FactionInfluenceView InfluenceFor(CharacterBelong faction) => new(CellsFor(faction), _cellSize);

        private Dictionary<Vector2Int, FactionInfluenceCell> CellsFor(CharacterBelong faction) => faction switch
        {
            CharacterBelong.Ally => _alliedCells,
            CharacterBelong.Enemy => _enemyCells,
            _ => null,
        };

        private void ClearCapture()
        {
            _captureSquads.Clear();
            _alliedCells.Clear();
            _enemyCells.Clear();
        }

        private static void IncrementCell(Dictionary<Vector2Int, FactionInfluenceCell> cells, Vector2Int index, bool isThreat)
        {
            cells.TryGetValue(index, out FactionInfluenceCell cell);
            cells[index] = isThreat
                ? new FactionInfluenceCell(cell.Presence, (ushort)Math.Min(ushort.MaxValue, cell.Threat + 1))
                : new FactionInfluenceCell((ushort)Math.Min(ushort.MaxValue, cell.Presence + 1), cell.Threat);
        }

        private readonly struct SquadKey : IEquatable<SquadKey>
        {
            private readonly CharacterBelong _faction;
            private readonly ActorRef _commander;

            public SquadKey(CharacterBelong faction, ActorRef commander)
            {
                _faction = faction;
                _commander = commander.IsValid ? commander : default;
            }

            public bool Equals(SquadKey other) => _faction == other._faction && _commander == other._commander;
            public override bool Equals(object obj) => obj is SquadKey other && Equals(other);
            public override int GetHashCode() => unchecked((int)_faction * 397 ^ _commander.GetHashCode());
        }

        private struct SquadAccumulator
        {
            private Vector3 _center;
            private float _spreadSquaredSum;
            private float _hpSum;
            private int _count;
            private int _engagedCount;

            public void Add(Vector3 position, float hpFraction, bool engaged)
            {
                _count++;
                if (engaged)
                {
                    _engagedCount++;
                }

                _hpSum += float.IsFinite(hpFraction) ? Mathf.Clamp01(hpFraction) : 0f;
                Vector3 offset = position - _center;
                _center += offset / _count;
                // 原点から離れていても桁落ちしにくいよう、重心の更新前後の差から分散を求める。
                _spreadSquaredSum += offset.x * (position.x - _center.x) + offset.z * (position.z - _center.z);
            }

            public readonly SquadSummary ToSummary() => _count == 0 ? default : new SquadSummary(_center,
                Mathf.Sqrt(Mathf.Max(0f, _spreadSquaredSum / _count)), _count, _engagedCount, _hpSum / _count);
        }
    }
}
