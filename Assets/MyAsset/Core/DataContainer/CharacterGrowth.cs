using System;
using UnityEngine;

namespace Game.Core
{

    [Serializable]
    public struct CharacterGrowth
    {
        public int level;
        public StatModifier allocatedStats;
        public bool isSister;

        public readonly float MagicMultiplier => isSister ? SisterProgressionTable.MagicMultiplier(level) : 1f;
    }
}
