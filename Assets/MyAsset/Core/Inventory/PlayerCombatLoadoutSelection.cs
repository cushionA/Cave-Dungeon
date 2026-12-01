using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>騎士の装備と魔法枠をセーブスロットに保存する。</summary>
    public sealed class PlayerCombatLoadoutSelection : ISaveableWithMissingEntry
    {
        public const int k_SpellSlotCount = 3;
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
            public StarterSelection? pendingStarterSelections;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public StarterGrant[] resolvedStarterGrants;
            public int weaponId = k_EmptyItem;
            public int coreId = k_EmptyItem;
            public int activeSpellSlot;
            public int[] spellIds;
            public bool cooperationInitialized;
            public int? cooperationId;
        }

        private readonly InventoryManager _inventory;
        private readonly BeltShortcut _spellSlots = new BeltShortcut(k_SpellSlotCount);
        private readonly HashSet<StarterGrant> _resolvedStarterGrants = new();
        // 初期選択がすべて決まった後も、所持品への付与が残っていれば None で継続する。
        private StarterSelection? _pendingStarterSelections;
        public string SaveId => "PlayerCombatLoadout";
        public bool IsInitialized { get; private set; }
        public bool IsCooperationInitialized { get; private set; }
        public int WeaponId { get; private set; } = k_EmptyItem;
        public int CoreId { get; private set; } = k_EmptyItem;
        public int ActiveSpellSlot => _spellSlots.ActiveIndex;
        public int CooperationId { get; private set; } = k_EmptyItem;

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
                WeaponId = weaponId;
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

        public bool TryEquipWeapon(int itemId)
        {
            if (!Owns(itemId, ItemCategory.Weapon)) { return false; }
            WeaponId = itemId;
            RecordSelection(StarterSelection.Weapon);
            return true;
        }

        public bool TryEquipCore(int itemId)
        {
            if (!Owns(itemId, ItemCategory.Core)) { return false; }
            CoreId = itemId;
            RecordSelection(StarterSelection.Core);
            return true;
        }

        public bool TryEquipCooperation(int itemId)
        {
            if (!Owns(itemId, ItemCategory.CompanionMagic)) { return false; }
            CooperationId = itemId;
            IsCooperationInitialized = true;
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
            WeaponId = snapshot != null && Owns(snapshot.weaponId, ItemCategory.Weapon) ? snapshot.weaponId : k_EmptyItem;
            CoreId = snapshot != null && Owns(snapshot.coreId, ItemCategory.Core) ? snapshot.coreId : k_EmptyItem;
            IsCooperationInitialized = snapshot?.cooperationInitialized == true;
            int cooperationId = snapshot?.cooperationId ?? k_EmptyItem;
            CooperationId = IsCooperationInitialized && Owns(cooperationId, ItemCategory.CompanionMagic) ? cooperationId : k_EmptyItem;
            int[] spellIds = snapshot?.spellIds ?? Array.Empty<int>();
            for (int i = 0; i < k_SpellSlotCount; i++)
            {
                _spellSlots.SetSlot(i, i < spellIds.Length && Owns(spellIds[i], ItemCategory.PlayerMagic) ? spellIds[i] : k_EmptyItem);
            }
            int activeSlot = snapshot?.activeSpellSlot ?? 0;
            _spellSlots.Select(IsValidSlot(activeSlot) ? activeSlot : 0);
        }
    }
}
