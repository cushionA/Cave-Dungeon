using System;
using UnityEngine;

namespace Game.Core
{

    /// <summary>
    /// 装備由来のステータス合計。SoAコンテナで管理。
    /// </summary>
    [Serializable]
    public struct EquipmentStatus
    {
        public int weaponId;
        public int shieldId;
        public int coreId;
        public GripMode gripMode;
        public StatModifier attributeModifiers;
        public AbilityFlag activeFlags;
        public float weightRatio;
        public float totalWeight;
        public float maxWeightCapacity;
        /// <summary>素体から導出した容量を使用中。事前設定の容量や比率との区別に使う。</summary>
        public bool usesDerivedWeightCapacity;
        public float justGuardStartTime;
        public float justGuardDuration;
    }
}
