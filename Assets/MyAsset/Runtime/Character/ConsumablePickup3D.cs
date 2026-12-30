using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>野営地の補給品を、保存枠ごとの未受領分だけ渡す。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NpcInteraction3D))]
    public sealed class ConsumablePickup3D : MonoBehaviour
    {
        [SerializeField] private string placementId;
        [SerializeField] private ConsumableDefinition item;
        [SerializeField, Min(1)] private int count = 1;

        private ItemEntry _stock;
        private SaveManager _saves;
        private NpcInteraction3D _interaction;
        private bool _depleted;

        private void Awake()
        {
            _interaction = GetComponent<NpcInteraction3D>();
            if (item != null)
            {
                _stock = new ItemEntry
                {
                    itemId = item.ItemId, category = ItemCategory.Consumable, count = count, maxStack = item.MaxStack
                };
            }
            if (string.IsNullOrWhiteSpace(placementId) || !WorldItemCollection.CanPlace(_stock) || _interaction == null)
            {
                Debug.LogWarning($"ConsumablePickup3D on '{name}' requires a placementId, valid item, count and NpcInteraction3D.", this);
                gameObject.SetActive(false);
                return;
            }
            _saves = GameManager.Saves;
            if (_saves == null) { return; }
            _saves.Loaded += OnSaveLoaded;
            RefreshSupply();
        }

        // 受領済みで非表示になった後も、別の保存枠の読み込みで残量を戻す。
        private void OnDestroy()
        {
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
        }

        private void OnSaveLoaded(int _) => RefreshSupply();

        private void RefreshSupply()
        {
            bool depleted = GameManager.WorldItems.GetRemaining(placementId, _stock) == 0;
            if (_depleted == depleted) { return; }
            _depleted = depleted;
            gameObject.SetActive(!depleted);
        }

        public void Collect()
        {
            if (!isActiveAndEnabled || _saves == null || _saves.IsApplyingLoad || _depleted) { return; }
            WorldItemCollection collection = GameManager.WorldItems;
            int added = collection.Collect(placementId, _stock);
            if (added == 0 && collection.RejectedByRegularCapacity(_stock) && _interaction.InteractingPlayer != null)
            {
                _interaction.InteractingPlayer.ReportInventoryPickupFull();
            }
            RefreshSupply();
        }
    }
}
