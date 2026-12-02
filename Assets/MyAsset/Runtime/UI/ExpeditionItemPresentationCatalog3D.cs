using System;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    [CreateAssetMenu(menuName = "Game/Expedition Item Presentation")]
    public sealed class ExpeditionItemPresentationCatalog3D : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            [SerializeField] private ItemCategory category;
            [SerializeField, Min(0)] private int itemId;
            [SerializeField] private string displayName;
            [SerializeField, TextArea] private string flavorText;
            [SerializeField] private Sprite icon;

            public ItemCategory Category => category;
            public int ItemId => itemId;
            public string DisplayName => displayName;
            public string FlavorText => flavorText;
            public Sprite Icon => icon;
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();

        public bool TryGet(ItemCategory category, int itemId, out Entry item)
        {
            foreach (Entry entry in entries)
            {
                if (entry != null && entry.Category == category && entry.ItemId == itemId)
                {
                    item = entry;
                    return true;
                }
            }
            item = null;
            return false;
        }
    }
}
