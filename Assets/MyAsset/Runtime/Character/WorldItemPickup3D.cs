using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>床置き・宝箱・敵ドロップを騎士の操作から所持品へ移す。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NpcInteraction3D))]
    public sealed class WorldItemPickup3D : MonoBehaviour
    {
        private const float k_DropMarkerSize = 0.35f;
        private static readonly List<WorldItemPickup3D> s_Active = new List<WorldItemPickup3D>();

        [SerializeField] private string placementId;
        [SerializeField] private ItemEntry[] items;
        [SerializeField] private bool chest;
        [SerializeField] private bool respawnOnAreaReload;
        [SerializeField] private GameObject availableVisual;

        private ItemEntry[] _items;
        private int[] _remaining;
        private bool _spawnedDrop;
        private NpcInteraction3D _interaction;
        private SaveManager _saves;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_Active.Clear();

        /// <summary>敵ドロップを現在の区画に置く。取得するまで、または区画・スロットの再読込まで残る。</summary>
        public static WorldItemPickup3D Spawn(Scene scene, Vector3 position, ItemEntry item)
        {
            if (!scene.IsValid() || !scene.isLoaded || !CanPlace(item)
                || !float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)) { return null; }

            GameObject root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            root.SetActive(false);
            root.name = "[PLACEHOLDER] Dropped item";
            SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.position = position + Vector3.up * (k_DropMarkerSize * 0.5f);
            root.transform.localScale = Vector3.one * k_DropMarkerSize;
            root.GetComponent<Collider>().enabled = false;
            WorldItemPickup3D pickup = root.AddComponent<WorldItemPickup3D>();
            pickup.items = new[] { item };
            pickup.respawnOnAreaReload = true;
            pickup._spawnedDrop = true;
            root.SetActive(true);
            return pickup;
        }

        internal static bool CanPlace(in ItemEntry item) => WorldItemCollection.CanPlace(item);

        private void Awake()
        {
            if (items == null || items.Length == 0 || (!respawnOnAreaReload && string.IsNullOrWhiteSpace(placementId))) { return; }
            HashSet<(ItemCategory, int)> ids = new HashSet<(ItemCategory, int)>();
            foreach (ItemEntry item in items)
            {
                if (!CanPlace(item) || !ids.Add((item.category, item.itemId))) { return; }
            }
            _items = (ItemEntry[])items.Clone();
            if (respawnOnAreaReload)
            {
                _remaining = new int[_items.Length];
                ResetRemaining();
            }
            _interaction = GetComponent<NpcInteraction3D>();
            _interaction.BindPickup(this, chest);
        }

        private void OnEnable()
        {
            if (_items == null) { return; }
            s_Active.Add(this);
            RefreshSaveBinding();
            RefreshVisual();
        }

        private void Start()
        {
            if (_items == null) { return; }
            RefreshSaveBinding();
            RefreshVisual();
        }

        private void OnDisable()
        {
            s_Active.Remove(this);
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
            _saves = null;
        }

        internal static bool TryFindInteraction(CharacterActor3D knight, ref float bestDistance, out NpcInteraction3D target)
        {
            target = null;
            foreach (WorldItemPickup3D pickup in s_Active)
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
                WorldItemCollection collection = GameManager.WorldItems;
                if (!isActiveAndEnabled || _items == null || collection == null
                    || GameManager.Saves.IsApplyingLoad) { return false; }
                for (int index = 0; index < _items.Length; index++)
                {
                    if (GetRemaining(collection, index) > 0) { return true; }
                }
                return false;
            }
        }

        internal bool TryCollect()
        {
            if (!HasItems) { return false; }
            WorldItemCollection collection = GameManager.WorldItems;
            bool added = false;
            for (int index = 0; index < _items.Length; index++)
            {
                ItemEntry item = _items[index];
                if (respawnOnAreaReload)
                {
                    int amount = collection.CollectTransient(item, _remaining[index]);
                    _remaining[index] -= amount;
                    added |= amount > 0;
                }
                else { added |= collection.Collect(placementId, item) > 0; }
            }
            if (added)
            {
                if (_spawnedDrop && !HasItems) { RemoveDrop(); }
                else { RefreshVisual(); }
            }
            return added;
        }

        private int GetRemaining(WorldItemCollection collection, int index) => respawnOnAreaReload
            ? _remaining[index] : collection.GetRemaining(placementId, _items[index]);

        private void ResetRemaining()
        {
            for (int index = 0; index < _items.Length; index++) { _remaining[index] = _items[index].count; }
        }

        private void RefreshSaveBinding()
        {
            SaveManager saves = GameManager.Saves;
            if (ReferenceEquals(saves, _saves)) { return; }
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
            _saves = saves;
            if (_saves != null) { _saves.Loaded += OnSaveLoaded; }
        }

        private void OnSaveLoaded(int _)
        {
            if (_spawnedDrop) { RemoveDrop(); return; }
            if (respawnOnAreaReload) { ResetRemaining(); }
            RefreshVisual();
        }

        private void RefreshVisual()
        {
            if (availableVisual != null && availableVisual != gameObject && availableVisual.transform.IsChildOf(transform))
            {
                availableVisual.SetActive(HasItems);
            }
        }

        private void RemoveDrop()
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }
}
