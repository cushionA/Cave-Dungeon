using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    public enum CooperationWarpDestination { BesideSister = 0, BehindLockedEnemy = 1 }

    public enum CooperationTarget { Sister, LockedEnemy, NearestEnemy, LowestHealthEnemy, Knight }

    [Serializable]
    public struct CooperationTargetStep
    {
        public CooperationTarget primary;
        public CooperationTarget backup;

        public bool IsValid => (uint)primary <= (uint)CooperationTarget.Knight && (uint)backup <= (uint)CooperationTarget.Knight;
    }

    /// <summary>騎士の装備と魔法枠をセーブスロットに保存する。</summary>
    public sealed class PlayerCombatLoadoutSelection : ISaveableWithMissingEntry, ISaveableWithLoadRollback
    {
        public const int k_MaxCooperationSteps = 3;
        public const int k_FieldOrderSlotCount = 4;
        private static readonly BroadcastAction[] s_DefaultFieldOrders =
            { BroadcastAction.Rally, BroadcastAction.FocusFire, BroadcastAction.DefendPoint, BroadcastAction.ReleaseOrder };

        public const int k_SpellSlotCount = 3;
        public const int k_WeaponSlotCount = 2;
        public const int k_EmptyItem = -1;

        [Flags]
        private enum StarterSelection { None = 0, Weapon = 1, Core = 2, Spell = 4, All = Weapon | Core | Spell }

        [Serializable]
        private struct StarterGrant : IEquatable<StarterGrant>
        {
            public int itemId;
            public ItemCategory category;

            public bool Equals(StarterGrant other) => itemId == other.itemId && category == other.category;
            public override bool Equals(object obj) => obj is StarterGrant other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(itemId, category);
        }

        [Serializable]
        private sealed class Snapshot
        {
            public bool initialized;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public StarterSelection? pendingStarterSelections { get; set; }
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public StarterGrant[] resolvedStarterGrants;
            public int weaponId = k_EmptyItem;
            public int coreId = k_EmptyItem;
            public int activeSpellSlot;
            public int[] spellIds;
            public bool cooperationInitialized;
            public int? cooperationId { get; set; }
            public int? warpDestination { get; set; }
            public JToken cooperationSteps { get; set; }
            public int[] weaponIds;
            public int activeWeaponSlot = -1;
            public int shieldId = k_EmptyItem;
            public int[] fieldOrders;
        }

        private readonly Dictionary<int, CooperationTargetStep[]> _cooperationSteps = new();
        public ulong CooperationSettingsRevision { get; private set; }
        public int CooperationStepCount => _cooperationSteps.TryGetValue(CooperationId, out var steps) ? steps.Length : 0;

        private readonly BroadcastAction[] _fieldOrders = (BroadcastAction[])s_DefaultFieldOrders.Clone();
        private readonly InventoryManager _inventory;
        private readonly BeltShortcut _spellSlots = new BeltShortcut(k_SpellSlotCount);
        private readonly BeltShortcut _weaponSlots = new BeltShortcut(k_WeaponSlotCount);
        private readonly HashSet<StarterGrant> _resolvedStarterGrants = new();
        // 初期選択がすべて決まった後も、所持品への付与が残っていれば None で継続する。
        private StarterSelection? _pendingStarterSelections;
        public string SaveId => "PlayerCombatLoadout";
        public bool IsInitialized { get; private set; }
        public bool IsCooperationInitialized { get; private set; }
        public int ActiveWeaponSlot => _weaponSlots.ActiveIndex;
        public int WeaponId => _weaponSlots.ActiveItemId;
        public int ShieldId { get; private set; } = k_EmptyItem;
        public int CoreId { get; private set; } = k_EmptyItem;
        public int ActiveSpellSlot => _spellSlots.ActiveIndex;
        public int CooperationId { get; private set; } = k_EmptyItem;
        public CooperationWarpDestination WarpDestination { get; private set; }

        public PlayerCombatLoadoutSelection(InventoryManager inventory) =>
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));

        public bool TryInitialize()
        {
            if (IsInitialized) { return false; }
            IsInitialized = true;
            _pendingStarterSelections = null;
            _resolvedStarterGrants.Clear();
            return true;
        }

        public bool TryGrantStarter(int itemId, ItemCategory category)
        {
            if (IsInitialized || itemId < 0 || !IsStarterCategory(category)) { return false; }
            _pendingStarterSelections ??= StarterSelection.All;
            StarterGrant grant = new StarterGrant { itemId = itemId, category = category };
            if (_resolvedStarterGrants.Contains(grant)) { return true; }
            if (!Owns(itemId, category) && _inventory.Add(itemId, category, 1, 1) != 1) { return false; }
            _resolvedStarterGrants.Add(grant);
            return true;
        }

        public void ApplyStarterSelection(int weaponId, int coreId, int spellId, bool allStartersGranted)
        {
            if (IsInitialized) { return; }
            StarterSelection pending = _pendingStarterSelections ?? StarterSelection.All;
            if ((pending & StarterSelection.Weapon) != 0 && Owns(weaponId, ItemCategory.Weapon))
            {
                _weaponSlots.SetSlot(ActiveWeaponSlot, weaponId);
                pending &= ~StarterSelection.Weapon;
            }
            if ((pending & StarterSelection.Core) != 0 && Owns(coreId, ItemCategory.Core))
            {
                CoreId = coreId;
                pending &= ~StarterSelection.Core;
            }
            if ((pending & StarterSelection.Spell) != 0 && Owns(spellId, ItemCategory.PlayerMagic))
            {
                _spellSlots.SetSlot(0, spellId);
                pending &= ~StarterSelection.Spell;
            }
            if (allStartersGranted) { TryInitialize(); }
            else { _pendingStarterSelections = pending; }
        }

        public bool TryInitializeCooperation()
        {
            if (IsCooperationInitialized) { return false; }
            IsCooperationInitialized = true;
            return true;
        }

        public bool TryEquipWeapon(int itemId) => TryAssignWeapon(ActiveWeaponSlot, itemId);

        public int GetWeaponId(int slot) => IsValidWeaponSlot(slot) ? _weaponSlots.GetItemId(slot) : k_EmptyItem;

        public bool TryAssignWeapon(int slot, int itemId)
        {
            if (!IsValidWeaponSlot(slot) || !Owns(itemId, ItemCategory.Weapon)) { return false; }
            int other = 1 - slot;
            int displaced = GetWeaponId(slot);
            bool swaps = GetWeaponId(other) == itemId;
            if (swaps) { _weaponSlots.SetSlot(other, displaced); }
            _weaponSlots.SetSlot(slot, itemId);
            if (swaps && other == ActiveWeaponSlot && displaced == k_EmptyItem) { _weaponSlots.Select(slot); }
            RecordSelection(StarterSelection.Weapon);
            return true;
        }

        public bool TrySelectWeaponSlot(int slot)
        {
            if (!IsValidWeaponSlot(slot) || !Owns(GetWeaponId(slot), ItemCategory.Weapon)) { return false; }
            _weaponSlots.Select(slot);
            RecordSelection(StarterSelection.Weapon);
            return true;
        }

        public bool TryClearWeaponSlot(int slot)
        {
            if (!IsValidWeaponSlot(slot)) { return false; }
            _weaponSlots.ClearSlot(slot);
            if (slot == ActiveWeaponSlot && Owns(GetWeaponId(1 - slot), ItemCategory.Weapon)) { _weaponSlots.Select(1 - slot); }
            RecordSelection(StarterSelection.Weapon);
            return true;
        }

        public bool TryEquipShield(int itemId)
        {
            if (itemId != k_EmptyItem && !Owns(itemId, ItemCategory.Shield)) { return false; }
            // 盾の保存は武器・コア・魔法の初期付与を完了させない。
            ShieldId = itemId;
            return true;
        }

        public bool TryEquipCore(int itemId)
        {
            if (itemId != k_EmptyItem && !Owns(itemId, ItemCategory.Core)) { return false; }
            CoreId = itemId;
            RecordSelection(StarterSelection.Core);
            return true;
        }

        public bool TryEquipCooperation(int itemId)
        {
            if (!Owns(itemId, ItemCategory.CompanionMagic)) { return false; }
            if (CooperationId != itemId) { CooperationSettingsRevision++; }
            CooperationId = itemId;
            IsCooperationInitialized = true;
            return true;
        }

        public bool TrySetWarpDestination(CooperationWarpDestination destination)
        {
            if (!Owns(CooperationId, ItemCategory.CompanionMagic)
                || destination is not (CooperationWarpDestination.BesideSister or CooperationWarpDestination.BehindLockedEnemy))
            {
                return false;
            }
            if (WarpDestination != destination) { CooperationSettingsRevision++; }
            WarpDestination = destination;
            return true;
        }

        public CooperationTargetStep GetCooperationStep(int index) => _cooperationSteps[CooperationId][index];

        public bool TrySetCooperationStep(int index, CooperationTargetStep step)
        {
            int count = CooperationStepCount;
            if (!Owns(CooperationId, ItemCategory.CompanionMagic) || !step.IsValid
                || index < 0 || index > count || index >= k_MaxCooperationSteps) { return false; }
            var updated = new CooperationTargetStep[Math.Max(index + 1, count)];
            if (count > 0) { Array.Copy(_cooperationSteps[CooperationId], updated, count); }
            updated[index] = step;
            _cooperationSteps[CooperationId] = updated;
            CooperationSettingsRevision++;
            return true;
        }

        public bool TryRemoveCooperationStep(int index)
        {
            if (!Owns(CooperationId, ItemCategory.CompanionMagic) || (uint)index >= CooperationStepCount) { return false; }
            var steps = new List<CooperationTargetStep>(_cooperationSteps[CooperationId]);
            steps.RemoveAt(index);
            if (steps.Count == 0) { _cooperationSteps.Remove(CooperationId); }
            else { _cooperationSteps[CooperationId] = steps.ToArray(); }
            CooperationSettingsRevision++;
            return true;
        }

        public static BroadcastAction GetDefaultFieldOrder(int slot) => s_DefaultFieldOrders[slot];
        public BroadcastAction GetFieldOrder(int slot) => _fieldOrders[slot];

        public bool TryAssignFieldOrder(int slot, BroadcastAction action)
        {
            if ((uint)slot >= k_FieldOrderSlotCount || !FieldOrderCatalog.Allows(action, FieldOrderIssuer.Player)) { return false; }
            int previous = Array.IndexOf(_fieldOrders, action);
            if (previous >= 0) { _fieldOrders[previous] = _fieldOrders[slot]; }
            _fieldOrders[slot] = action;
            return true;
        }

        public int GetSpellId(int slot) => IsValidSlot(slot) ? _spellSlots.GetItemId(slot) : k_EmptyItem;

        public bool TryAssignSpell(int slot, int itemId)
        {
            if (!IsValidSlot(slot) || !Owns(itemId, ItemCategory.PlayerMagic)) { return false; }
            _spellSlots.SetSlot(slot, itemId);
            RecordSelection(slot == 0 ? StarterSelection.Spell : StarterSelection.None);
            return true;
        }

        public bool TryClearSpell(int slot)
        {
            if (!IsValidSlot(slot)) { return false; }
            _spellSlots.ClearSlot(slot);
            RecordSelection(slot == 0 ? StarterSelection.Spell : StarterSelection.None);
            return true;
        }

        public bool TrySelectSpellSlot(int slot)
        {
            if (!IsValidSlot(slot)) { return false; }
            _spellSlots.Select(slot);
            RecordSelection(StarterSelection.None);
            return true;
        }

        private void RecordSelection(StarterSelection selected)
        {
            if (_pendingStarterSelections is StarterSelection pending) { _pendingStarterSelections = pending & ~selected; }
            else { TryInitialize(); }
        }

        private bool Owns(int itemId, ItemCategory category) => itemId >= 0 && _inventory.GetCount(itemId, category) > 0;

        private static bool IsValidSlot(int slot) => (uint)slot < k_SpellSlotCount;

        private static bool IsValidWeaponSlot(int slot) => (uint)slot < k_WeaponSlotCount;

        private static bool IsStarterCategory(ItemCategory category) =>
            category is ItemCategory.Weapon or ItemCategory.Core or ItemCategory.PlayerMagic;

        object ISaveable.Serialize()
        {
            int[] spellIds = new int[k_SpellSlotCount];
            for (int i = 0; i < spellIds.Length; i++) { spellIds[i] = GetSpellId(i); }
            StarterGrant[] grants = null;
            if (_resolvedStarterGrants.Count > 0)
            {
                grants = new StarterGrant[_resolvedStarterGrants.Count];
                _resolvedStarterGrants.CopyTo(grants);
            }
            return new Snapshot
            {
                initialized = IsInitialized,
                pendingStarterSelections = _pendingStarterSelections,
                resolvedStarterGrants = grants,
                weaponId = WeaponId,
                coreId = CoreId,
                activeSpellSlot = ActiveSpellSlot,
                spellIds = spellIds,
                cooperationInitialized = IsCooperationInitialized,
                cooperationId = CooperationId,
                warpDestination = (int)WarpDestination,
                cooperationSteps = _cooperationSteps.Count > 0 ? JObject.FromObject(_cooperationSteps) : null,
                weaponIds = new[] { GetWeaponId(0), GetWeaponId(1) },
                activeWeaponSlot = ActiveWeaponSlot,
                shieldId = ShieldId,
                fieldOrders = Array.ConvertAll(_fieldOrders, action => (int)action),
            };
        }

        void ISaveable.Deserialize(object data)
        {
            Snapshot snapshot = data as Snapshot;
            if (data is JObject json)
            {
                try { snapshot = json.ToObject<Snapshot>(); }
                catch (JsonException) { snapshot = null; }
            }
            Restore(snapshot, initialized: snapshot?.initialized ?? true);
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry() => Restore(null, initialized: false);

        object ISaveableWithLoadRollback.CaptureLoadRollback()
            => (((ISaveable)this).Serialize(), CooperationSettingsRevision);

        void ISaveableWithLoadRollback.RestoreLoadRollback(object original)
        {
            (object selection, ulong revision) = ((object, ulong))original;
            ((ISaveable)this).Deserialize(selection);
            CooperationSettingsRevision = revision;
        }

        private void Restore(Snapshot snapshot, bool initialized)
        {
            // Legacy slots and campaigns that have never initialized the loadout can receive the starters.
            IsInitialized = initialized;
            _pendingStarterSelections = initialized ? null : snapshot?.pendingStarterSelections;
            _resolvedStarterGrants.Clear();
            if (!initialized && snapshot?.resolvedStarterGrants != null)
            {
                foreach (StarterGrant grant in snapshot.resolvedStarterGrants)
                {
                    if (grant.itemId >= 0 && IsStarterCategory(grant.category)) { _resolvedStarterGrants.Add(grant); }
                }
            }
            RestoreFieldOrders(snapshot?.fieldOrders);
            RestoreWeapons(snapshot);
            int shieldId = snapshot?.shieldId ?? k_EmptyItem;
            ShieldId = Owns(shieldId, ItemCategory.Shield) ? shieldId : k_EmptyItem;
            CoreId = snapshot != null && Owns(snapshot.coreId, ItemCategory.Core) ? snapshot.coreId : k_EmptyItem;
            IsCooperationInitialized = snapshot?.cooperationInitialized == true;
            int cooperationId = snapshot?.cooperationId ?? k_EmptyItem;
            CooperationId = IsCooperationInitialized && Owns(cooperationId, ItemCategory.CompanionMagic) ? cooperationId : k_EmptyItem;
            WarpDestination = snapshot?.warpDestination == (int)CooperationWarpDestination.BehindLockedEnemy
                ? CooperationWarpDestination.BehindLockedEnemy : CooperationWarpDestination.BesideSister;
            CooperationSettingsRevision++;
            _cooperationSteps.Clear();
            if (snapshot?.cooperationSteps is JObject storedSteps)
            {
                foreach (var pair in storedSteps.Properties())
                {
                    if (!int.TryParse(pair.Name, out int id) || id < 0
                        || pair.Value is not JArray entries || entries.Count == 0 || entries.Count > k_MaxCooperationSteps) { continue; }
                    try
                    {
                        var steps = entries.ToObject<CooperationTargetStep[]>();
                        if (steps != null && Array.TrueForAll(steps, step => step.IsValid)) { _cooperationSteps[id] = steps; }
                    }
                    catch (JsonException) { /* Ignore an unreadable combo without discarding the rest of the loadout. */ }
                }
            }
            int[] spellIds = snapshot?.spellIds ?? Array.Empty<int>();
            for (int i = 0; i < k_SpellSlotCount; i++)
            {
                _spellSlots.SetSlot(i, i < spellIds.Length && Owns(spellIds[i], ItemCategory.PlayerMagic) ? spellIds[i] : k_EmptyItem);
            }
            int activeSlot = snapshot?.activeSpellSlot ?? 0;
            _spellSlots.Select(IsValidSlot(activeSlot) ? activeSlot : 0);
        }

        private void RestoreFieldOrders(int[] saved)
        {
            Array.Copy(s_DefaultFieldOrders, _fieldOrders, k_FieldOrderSlotCount);
            if (saved == null || saved.Length != k_FieldOrderSlotCount) { return; }
            for (int i = 0; i < saved.Length; i++)
            {
                if ((uint)saved[i] > byte.MaxValue || !FieldOrderCatalog.Allows((BroadcastAction)saved[i], FieldOrderIssuer.Player)
                    || Array.IndexOf(saved, saved[i]) != i) { return; }
            }
            for (int i = 0; i < saved.Length; i++) { _fieldOrders[i] = (BroadcastAction)saved[i]; }
        }

        private void RestoreWeapons(Snapshot snapshot)
        {
            int first = snapshot?.weaponId ?? k_EmptyItem;
            int second = k_EmptyItem;
            if (snapshot?.weaponIds is int[] stored)
            {
                first = stored.Length > 0 ? stored[0] : k_EmptyItem;
                second = stored.Length > 1 ? stored[1] : k_EmptyItem;
            }
            _weaponSlots.SetSlot(0, Owns(first, ItemCategory.Weapon) ? first : k_EmptyItem);
            _weaponSlots.SetSlot(1, second != first && Owns(second, ItemCategory.Weapon) ? second : k_EmptyItem);
            int active = snapshot?.activeWeaponSlot ?? -1;
            // 明示した空枠と、未所持・重複などの検証で空になった枠は区別する。
            if (IsValidWeaponSlot(active) && (GetWeaponId(active) != k_EmptyItem
                || (snapshot.weaponIds is int[] ids && active < ids.Length && ids[active] == k_EmptyItem)))
            {
                _weaponSlots.Select(active);
                return;
            }
            _weaponSlots.Select(GetWeaponId(0) == k_EmptyItem && GetWeaponId(1) != k_EmptyItem ? 1 : 0);
        }
    }
}
