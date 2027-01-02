using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>配置した敵一体の世代ごとに、撃破報酬を一度だけ確定する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed partial class DefeatExperience3D : MonoBehaviour
    {
        [Serializable]
        private struct ItemDrop
        {
            public DropEntry entry;
            public ItemCategory category;
            [Min(1)] public int maxStack;
        }

        [AutoStaticsCleanup]
        private static System.Random s_LootRandom = new();

        [SerializeField, Min(0)] private int experience;
        [SerializeField, Min(0)] private int currencyMin;
        [SerializeField, Min(0)] private int currencyMax;
        [SerializeField] private ItemDrop[] itemDrops;

        private CharacterActor3D _actor;
        private ActorRef _claimed;
        internal string StrongEnemyPlacement { get; set; }

        private void Awake() => _actor = GetComponent<CharacterActor3D>();

        internal bool TryClaim(ActorRef defeated, out int amount)
        {
            amount = 0;
            if (!isActiveAndEnabled || !defeated.IsValid
                || _actor.Actor != defeated || _claimed == defeated) { return false; }
            _claimed = defeated;
            amount = Math.Max(0, experience);
            return true;
        }

        internal int RollCurrency() => DropTableEvaluator.RollCurrencyInclusive(currencyMin, currencyMax, s_LootRandom);

        internal void SpawnItemDrops()
        {
            if (itemDrops == null) { return; }

            List<ItemEntry> rolled = null;
            foreach (ItemDrop drop in itemDrops)
            {
                ItemEntry item = new ItemEntry
                {
                    itemId = drop.entry.itemId,
                    category = drop.category,
                    count = drop.entry.minCount,
                    maxStack = drop.maxStack,
                };
                if (!WorldItemPickup3D.CanPlace(item)
                    || (InventoryManager.IsSingleAcquisition(drop.category) && drop.entry.maxCount != 1))
                {
                    continue;
                }
                item.count = DropTableEvaluator.RollItem(drop.entry, s_LootRandom);
                if (item.count > 0 && WorldItemPickup3D.CanPlace(item))
                {
                    (rolled ??= new List<ItemEntry>()).Add(item);
                }
            }

            if (rolled != null)
            {
                WorldItemPickup3D.Spawn(gameObject.scene, _actor.Motor.FeetPosition, rolled.ToArray());
            }
        }
    }
}
