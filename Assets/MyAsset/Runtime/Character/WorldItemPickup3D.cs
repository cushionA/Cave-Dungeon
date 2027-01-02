using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>床置き・宝箱・敵ドロップを騎士の操作から所持品へ移す。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NpcInteraction3D))]
    public sealed partial class WorldItemPickup3D : MonoBehaviour
    {
        private const float k_DropMarkerSize = 0.35f;
        [AutoStaticsCleanup]
        private static readonly List<WorldItemPickup3D> s_Active = new List<WorldItemPickup3D>();

        [Serializable]
        private struct PlacementItem
        {
            [SerializeField] private int itemId;
            [SerializeField] private ItemCategory category;
            [SerializeField, Min(1)] private int count;
            [SerializeField] private int maxStack;
            [SerializeField] private bool useConsumableDefinition;
            [SerializeField] private ConsumableDefinition consumable;

            internal bool TryResolve(out ItemEntry item, out string error)
            {
                item = default;
                if (useConsumableDefinition && consumable == null)
                {
                    error = "requires a consumable definition.";
                    return false;
                }
                ItemCategory resolvedCategory = useConsumableDefinition ? ItemCategory.Consumable : category;
                int resolvedMaxStack = useConsumableDefinition
                    ? consumable.MaxStack
                    : (!InventoryManager.CanStack(resolvedCategory) && maxStack == 0 ? 1 : maxStack);
                item = new ItemEntry
                {
                    itemId = useConsumableDefinition ? consumable.ItemId : itemId,
                    category = resolvedCategory,
                    count = count,
                    maxStack = resolvedMaxStack,
                };
                return WorldItemCollection.TryValidatePlacement(item, out error);
            }
        }

        [SerializeField] private string placementId;
        [SerializeField] private PlacementItem[] items;
        [SerializeField] private bool chest;
        [SerializeField] private bool respawnOnAreaReload;
        [SerializeField] private GameObject availableVisual;
        [SerializeField, Tooltip("任意。残数が初期値を下回ったとき IsOpen を立てる。")]
        private Animator lidAnimator;

        private ItemEntry[] _items;
        private int[] _remaining;
        private bool _spawnedDrop;
        private bool _dropRemoved;
        private NpcInteraction3D _interaction;
        private SaveManager _saves;
        private ulong _loadRevision;
        private ulong _slotRevision;

        /// <summary>敵ドロップを現在の区画に置く。取得するまで、または区画・スロットの再読込まで残る。</summary>
        public static WorldItemPickup3D Spawn(Scene scene, Vector3 position, ItemEntry item) =>
            Spawn(scene, position, new[] { item });

        internal static WorldItemPickup3D Spawn(Scene scene, Vector3 position, ItemEntry[] items)
        {
            if (!scene.IsValid() || !scene.isLoaded || items == null || items.Length == 0
                || !float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)) { return null; }
            foreach (ItemEntry item in items)
            {
                if (!CanPlace(item)) { return null; }
            }

            GameObject root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            root.SetActive(false);
            root.name = "[PLACEHOLDER] Dropped item";
            SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.position = position + Vector3.up * (k_DropMarkerSize * 0.5f);
            root.transform.localScale = Vector3.one * k_DropMarkerSize;
            root.GetComponent<Collider>().enabled = false;
            WorldItemPickup3D pickup = root.AddComponent<WorldItemPickup3D>();
            pickup._items = items;
            pickup.respawnOnAreaReload = true;
            pickup._spawnedDrop = true;
            root.SetActive(true);
            return pickup;
        }

        internal static bool CanPlace(in ItemEntry item) => WorldItemCollection.CanPlace(item);

        private void Awake()
        {
            _interaction = GetComponent<NpcInteraction3D>();
            _interaction.BindPickup(this, chest);
            if (!_spawnedDrop)
            {
                if (!ResolvePlacement(out _items, out string problem))
                {
                    WarnInvalidPlacement(problem);
                    return;
                }
            }
            if (respawnOnAreaReload)
            {
                _remaining = new int[_items.Length];
                ResetRemaining();
            }
        }

#if UNITY_EDITOR
        public bool ValidatePlacement(out string problem) => ResolvePlacement(out _, out problem);
#endif

        private bool ResolvePlacement(out ItemEntry[] resolved, out string problem)
        {
            resolved = null;
            if (items == null || items.Length == 0)
            {
                problem = "items must contain at least one entry.";
                return false;
            }
            if (!respawnOnAreaReload && string.IsNullOrWhiteSpace(placementId))
            {
                problem = "placementId is required when respawnOnAreaReload is disabled.";
                return false;
            }
            var rows = new ItemEntry[items.Length];
            HashSet<(ItemCategory, int)> ids = new();
            for (int index = 0; index < items.Length; index++)
            {
                if (!items[index].TryResolve(out ItemEntry item, out string error))
                {
                    problem = $"items[{index}] {error}";
                    return false;
                }
                if (!ids.Add((item.category, item.itemId)))
                {
                    problem = $"items[{index}] repeats category {item.category} and item ID {item.itemId}.";
                    return false;
                }
                rows[index] = item;
            }
            resolved = rows;
            problem = null;
            return true;
        }

        private void WarnInvalidPlacement(string reason) =>
            Debug.LogWarning($"WorldItemPickup3D on '{name}': {reason}", this);

        private void OnEnable()
        {
            if (_items == null || _dropRemoved) { return; }
            s_Active.Add(this);
            TrySynchronizeSlot();
            RefreshVisual();
        }

        private void Start()
        {
            if (_items == null) { return; }
            TrySynchronizeSlot();
            RefreshVisual();
        }

        private void OnDisable() => s_Active.Remove(this);

        // フラグで無効になった配置もスロット切替を受ける。
        private void OnDestroy()
        {
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
        }

        internal static bool TryFindInteraction(CharacterActor3D knight, ref float bestDistance, out NpcInteraction3D target)
        {
            target = null;
            // スロット同期で古いドロップを破棄すると、有効な配置の一覧が変わる。
            using var candidatesLease = ListPool<WorldItemPickup3D>.Get(out List<WorldItemPickup3D> candidates);
            candidates.AddRange(s_Active);
            foreach (WorldItemPickup3D pickup in candidates)
            {
                if (pickup == null || !pickup._interaction.TryGetDistanceSquared(knight, out float distance)
                    || distance >= bestDistance) { continue; }
                bestDistance = distance;
                target = pickup._interaction;
            }
            return target != null;
        }

        internal bool HasItems
        {
            get
            {
                return isActiveAndEnabled && _items != null && TrySynchronizeSlot()
                    && !_saves.IsApplyingLoad && HasRemaining(GameManager.WorldItems);
            }
        }

        internal bool TryCollect(out bool depleted, out bool capacityBlocked, out bool alreadyOwned)
        {
            depleted = false;
            capacityBlocked = false;
            alreadyOwned = false;
            if (!HasItems) { return false; }
            WorldItemCollection collection = GameManager.WorldItems;
            bool granted = false;
            bool acknowledged = false;
            for (int index = 0; index < _items.Length; index++)
            {
                ItemEntry item = _items[index];
                if (respawnOnAreaReload)
                {
                    int amount = collection.CollectTransient(item, _remaining[index]);
                    _remaining[index] -= amount;
                    granted |= amount > 0;
                }
                else if (chest && collection.TryAcknowledgeOwnedChestItem(placementId, item))
                {
                    acknowledged = true;
                }
                else
                {
                    granted |= collection.Collect(placementId, item) > 0;
                }
            }
            if (!granted)
            {
                for (int index = 0; index < _items.Length; index++)
                {
                    if (GetRemaining(collection, index) <= 0) { continue; }
                    ItemEntry item = _items[index];
                    if (collection.RejectedByRegularCapacity(item))
                    {
                        capacityBlocked = true;
                        break;
                    }
                    alreadyOwned |= !chest && collection.IsAlreadyOwnedUniqueItem(item);
                }
            }
            if (!granted && !acknowledged) { return false; }
            depleted = !HasRemaining(collection);
            if (_spawnedDrop && depleted) { RemoveDrop(); }
            else { RefreshVisual(); }
            return true;
        }

        private bool HasRemaining(WorldItemCollection collection)
        {
            for (int index = 0; index < _items.Length; index++)
            {
                if (GetRemaining(collection, index) > 0) { return true; }
            }
            return false;
        }

        private int GetRemaining(WorldItemCollection collection, int index) => respawnOnAreaReload
            ? _remaining[index] : collection.GetRemaining(placementId, _items[index]);

        private void ResetRemaining()
        {
            for (int index = 0; index < _items.Length; index++) { _remaining[index] = _items[index].count; }
        }

        private bool TrySynchronizeSlot()
        {
            if (_dropRemoved) { return false; }
            SaveManager saves = GameManager.Saves;
            if (saves == null) { return false; }
            bool sameManager = ReferenceEquals(saves, _saves);
            if (sameManager && saves.LoadRevision == _loadRevision && saves.ActiveSlotRevision == _slotRevision) { return true; }

            bool hadSlot = _saves != null;
            if (!sameManager)
            {
                if (hadSlot) { _saves.Loaded -= OnSaveLoaded; }
                _saves = saves;
                _saves.Loaded += OnSaveLoaded;
            }
            _loadRevision = saves.LoadRevision;
            _slotRevision = saves.ActiveSlotRevision;
            if (!hadSlot) { return true; }
            if (_spawnedDrop)
            {
                RemoveDrop();
                return false;
            }
            if (respawnOnAreaReload) { ResetRemaining(); }
            return true;
        }

        private void OnSaveLoaded(int _)
        {
            if (TrySynchronizeSlot() && isActiveAndEnabled) { RefreshVisual(); }
        }

        private void RefreshVisual()
        {
            if (availableVisual != null && availableVisual != gameObject && availableVisual.transform.IsChildOf(transform))
            {
                availableVisual.SetActive(HasItems);
            }
            if (!chest || lidAnimator == null || !lidAnimator.isActiveAndEnabled || !lidAnimator.transform.IsChildOf(transform)
                || _items == null || !TrySynchronizeSlot() || _saves.IsApplyingLoad) { return; }
            bool opened = false;
            for (int i = 0; i < _items.Length; i++)
            {
                if (GetRemaining(GameManager.WorldItems, i) < _items[i].count) { opened = true; break; }
            }
            lidAnimator.SetBool("IsOpen", opened);
        }

        private void RemoveDrop()
        {
            // 破棄の完了を待たず、他の拾得操作からも利用不可にする。
            _dropRemoved = true;
            Destroy(gameObject);
        }
    }
}
