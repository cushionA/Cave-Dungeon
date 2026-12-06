using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>一度の同期的な指揮判断で参照する陣営の水平格子。更新をまたいで保持しない。</summary>
    public readonly struct FactionInfluenceView
    {
        private readonly Dictionary<Vector2Int, FactionInfluenceCell> _cells;

        public float CellSize { get; }
        public int OccupiedCellCount => _cells?.Count ?? 0;

        internal FactionInfluenceView(Dictionary<Vector2Int, FactionInfluenceCell> cells, float cellSize)
        {
            _cells = cells;
            CellSize = cellSize;
        }

        /// <summary>自陣営の参加者か敵の報告があるセルの値を取得する。</summary>
        public bool TryGetCell(Vector3 position, out FactionInfluenceCell cell)
        {
            cell = default;
            return _cells != null && TryGetIndex(position, CellSize, out Vector2Int index) && _cells.TryGetValue(index, out cell);
        }

        internal static bool TryGetIndex(Vector3 position, float cellSize, out Vector2Int index)
        {
            index = default;
            if (!float.IsFinite(position.x) || !float.IsFinite(position.z))
            {
                return false;
            }

            double x = Math.Floor((double)position.x / cellSize);
            double z = Math.Floor((double)position.z / cellSize);
            if (x < int.MinValue || x > int.MaxValue || z < int.MinValue || z > int.MaxValue)
            {
                return false;
            }

            index = new Vector2Int((int)x, (int)z);
            return true;
        }
    }
}
