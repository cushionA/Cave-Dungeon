using System;
using System.Collections.Generic;

namespace Game.Core
{
    public enum AttackEquipmentSource : byte
    {
        None,
        Weapon,
        Shield,
    }

    public sealed class EquipmentStore : IDisposable
    {
        private readonly Dictionary<int, EquipmentHolder> _holders = new Dictionary<int, EquipmentHolder>();
        private readonly GameEvents _events;
        public CharacterStatsSystem Stats { get; }

        public EquipmentStore(GameEvents events = null, IEquipmentWorld world = null)
        {
            _events = events;
            Stats = new CharacterStatsSystem(world, this, events);
        }

        public void Register(int ownerHash)
        {
            if (!_holders.ContainsKey(ownerHash))
            {
                EquipmentHolder holder = new EquipmentHolder(ownerHash);
                _holders.Add(ownerHash, holder);
                Stats.Register(ownerHash);
            }
        }

        internal void EnsureCanUnregister(int ownerHash)
        {
            if (_holders.TryGetValue(ownerHash, out EquipmentHolder holder) && holder.IsNotifying)
            {
                // 着脱通知の中から登録を外すと、通知中の装備が外れたことにならないまま持ち主が消える。
                throw new InvalidOperationException(
                    "装備の着脱通知（OnEquip / OnUnequip）の中から、その持ち主の登録を外すことはできません。");
            }
        }

        public void Unregister(int ownerHash)
        {
            EnsureCanUnregister(ownerHash);
            if (!_holders.TryGetValue(ownerHash, out EquipmentHolder holder)) { return; }
            EquipmentHolder.Changes changes = holder.ReplaceLoadout(null, null, null);
            Stats.Unregister(ownerHash);
            // 通知中も同じ持ち主への再入を検出できるよう、空の登録を最後まで保つ。
            try
            {
                Stats.ClearEquipment(ownerHash);
                holder.NotifyChanges(changes, isRemovingOwner: true);
            }
            finally { _holders.Remove(ownerHash); }
        }

        /// <summary>着脱を公開しない装備の読み取り専用view。</summary>
        public IReadOnlyEquipmentHolder GetHolder(int ownerHash) => _holders[ownerHash];

        public IEquippable Equip(int ownerHash, IEquippable item)
        {
            if (item == null) { throw new ArgumentNullException(nameof(item)); }
            return ChangeSlot(ownerHash, item.Slot, item);
        }

        public IEquippable Unequip(int ownerHash, EquipSlot slot) => ChangeSlot(ownerHash, slot, null);

        private IEquippable ChangeSlot(int ownerHash, EquipSlot slot, IEquippable item)
        {
            EquipmentHolder holder = _holders[ownerHash];
            EquipmentHolder.Changes changes = holder.ReplaceSlot(slot, item);
            if (changes.Any) { CommitChanges(ownerHash, holder, changes, null); }
            return changes.Previous(slot);
        }

        /// <summary>選択中の全枠と持ち方を一括反映する。同じ定義の枠は装着時の写しを保つ。</summary>
        public void ApplyLoadout(int ownerHash, IEquippable weapon, IEquippable shield, IEquippable core, GripMode grip)
        {
            if (grip != GripMode.OneHanded && grip != GripMode.TwoHanded)
            {
                throw new ArgumentOutOfRangeException(nameof(grip));
            }
            EquipmentHolder holder = _holders[ownerHash];
            EquipmentHolder.Changes changes = holder.ReplaceLoadout(weapon, shield, core);
            if (!changes.Any && holder.IsTwoHanded == (grip == GripMode.TwoHanded)) { return; }
            CommitChanges(ownerHash, holder, changes, grip);
        }

        private void CommitChanges(int ownerHash, EquipmentHolder holder, in EquipmentHolder.Changes changes, GripMode? grip)
        {
            if (!IsCurrentHolder(ownerHash, holder)) { return; }
            if (grip.HasValue) { holder.IsTwoHanded = grip.Value == GripMode.TwoHanded; }
            Stats.Recalculate(ownerHash, false, grip);
            IEquippable committedCore = holder.Core;
            IEquippable committedShield = holder.SelectedShield;
            try { holder.NotifyChanges(changes); }
            finally
            {
                // 着脱フックが例外でも確定済みの変更を公開する。購読から再登録された世代には送らない。
                if (changes.WeaponChanged) { PublishSlot(ownerHash, holder, EquipSlot.Weapon); }
                // 先の通知から置き換えられた枠は、置き換えた処理が既に通知している。
                if (changes.CoreChanged && ReferenceEquals(holder.Core, committedCore))
                {
                    PublishSlot(ownerHash, holder, EquipSlot.Core);
                }
                if (changes.ShieldChanged && ReferenceEquals(holder.SelectedShield, committedShield))
                {
                    PublishSlot(ownerHash, holder, EquipSlot.Shield);
                }
                Stats.PublishChanges(ownerHash, holder);
            }
        }

        private void PublishSlot(int ownerHash, EquipmentHolder holder, EquipSlot slot)
        {
            if (_events != null && IsCurrentHolder(ownerHash, holder)) { _events.FireEquipmentChanged(ownerHash, slot); }
        }

        /// <summary>互換入口。恒久能力の原本と再導出はStatsが所有する。</summary>
        public bool GrantAbilityFlags(int ownerHash, AbilityFlag flags) => Stats.GrantAbilityFlags(ownerHash, flags);

        /// <summary>互換入口。キャラ能力の再計算はStatsへ委譲する。</summary>
        public void Recalculate(int ownerHash)
        {
            _ = _holders[ownerHash];
            Stats.Recalculate(ownerHash);
        }

        internal bool TryGetMutableHolder(int ownerHash, out EquipmentHolder holder) =>
            _holders.TryGetValue(ownerHash, out holder);

        internal bool IsCurrentHolder(int ownerHash, EquipmentHolder holder) =>
            _holders.TryGetValue(ownerHash, out EquipmentHolder current) && ReferenceEquals(current, holder);

        public IReadOnlyList<StatusEffectApplicationData> GetOnHitEffects(int ownerHash, AttackEquipmentSource source)
        {
            return _holders.TryGetValue(ownerHash, out EquipmentHolder holder)
                ? holder.GetOnHitEffects(source) : Array.Empty<StatusEffectApplicationData>();
        }

        public IReadOnlyList<StatusEffectApplicationData> GetJustGuardEffects(int ownerHash)
            => _holders.TryGetValue(ownerHash, out EquipmentHolder holder)
                ? holder.JustGuardEffects : Array.Empty<StatusEffectApplicationData>();

        internal void CaptureAttackBonuses(int ownerHash, AttackEquipmentSource source, in StatModifier attributes,
            GripMode grip, out ElementalStatus equipmentBonus, out ElementalStatus coreBonus)
        {
            _holders.TryGetValue(ownerHash, out EquipmentHolder holder);
            EquipmentStatModifiers selected = source switch
            {
                AttackEquipmentSource.Weapon => CharacterStatsSystem.GetModifiers(holder, EquipSlot.Weapon),
                AttackEquipmentSource.Shield => CharacterStatsSystem.GetModifiers(holder, EquipSlot.Shield),
                _ => default,
            };
            // 両手持ちの STR 補正は武器の攻撃力だけに使う。
            StatModifier selectedAttributes = source == AttackEquipmentSource.Weapon
                ? CharacterStatCalculator.ApplyGripToWeaponAttributes(attributes, grip) : attributes;
            equipmentBonus = CharacterStatCalculator.ScaleAttackBonus(selected, selectedAttributes);
            coreBonus = CharacterStatCalculator.ScaleAttackBonus(
                CharacterStatsSystem.GetModifiers(holder, EquipSlot.Core), attributes);
        }

        public void Clear()
        {
            List<int> owners = new List<int>(_holders.Keys);
            for (int i = 0; i < owners.Count; i++)
            {
                Unregister(owners[i]);
            }
        }

        public void Dispose() => Clear();
    }
}
