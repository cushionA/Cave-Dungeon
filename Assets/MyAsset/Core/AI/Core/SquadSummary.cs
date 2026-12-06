using UnityEngine;

namespace Game.Core
{
    /// <summary>遭遇の一分隊を集計した値。広がりは重心からの水平二乗平均平方根、HPは各参加者の割合の平均。</summary>
    public readonly struct SquadSummary
    {
        public Vector3 Center { get; }
        public float Spread { get; }
        public int Count { get; }
        public int EngagedCount { get; }
        public float AverageHp { get; }

        internal SquadSummary(Vector3 center, float spread, int count, int engagedCount, float averageHp)
        {
            Center = center;
            Spread = spread;
            Count = count;
            EngagedCount = engagedCount;
            AverageHp = averageHp;
        }
    }
}
