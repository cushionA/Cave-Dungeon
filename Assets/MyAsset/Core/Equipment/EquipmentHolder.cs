using System;
using System.Collections.Generic;

namespace Game.Core
{
    public interface IReadOnlyEquipmentHolder
    {
        IEquippable Weapon { get; }
        /// <summary>装備欄に残る盾。Shield は構えているときだけ有効。</summary>
        IEquippable SelectedShield { get; }
        IEquippable Shield { get; }
        IEquippable Core { get; }
        bool HasWeapon { get; }
        bool HasShield { get; }
        bool HasCore { get; }
        AbilityFlag GetCombinedAbilityFlags();
        int GetTotalWeight();
    }

    /// <summary>
    /// 装備スロット管理のピュアロジック。3スロット（Weapon/Shield/Core）を管理。
    /// 重量・能力フラグ・数値補正・命中時効果は装着時の値を写し取り、外すまで変えない。
    /// 定義を変えた装備を反映するには、同じ装備を付け直す。
    /// 着脱の通知（OnEquip / OnUnequip）は状態を確定してから呼び、通知中の着脱は拒否する。
    /// </summary>
    public class EquipmentHolder : IReadOnlyEquipmentHolder
    {
        /// <summary>装着時に写し取った装備定義。値だけを持ち、定義の後からの変更を受けない。</summary>
        private struct EquippedEntry
        {
            public IEquippable item;
            public int weight;
            public AbilityFlag grantedFlags;
            public EquipmentStatModifiers statModifiers;
            public StatusEffectApplicationData[] onHitEffects;
            public StatusEffectApplicationData[] justGuardEffects;

            public static EquippedEntry Capture(IEquippable item, EquipSlot slot)
            {
                if (item == null) { return Empty; }
                if (item.Slot != slot) { throw new ArgumentException("装備の種類が変更先の枠と一致しません。", nameof(item)); }
                EquipmentStatModifiers modifiers = item is IEquipmentStatsProvider provider ? provider.StatModifiers : default;
                modifiers.statusDefense.Validate();
                // 防御用の効果を発射済みの弾や通常攻撃の命中効果に含めない。
                StatusEffectApplicationData[] effects = item.OnHitEffects ?? Array.Empty<StatusEffectApplicationData>();
                return new EquippedEntry
                {
                    item = item,
                    weight = item.Weight,
                    grantedFlags = item.GrantedFlags.WithoutRetiredBits(),
                    statModifiers = modifiers,
                    onHitEffects = Array.FindAll(effects, e => e.guardRule != StatusEffectGuardRule.JustGuard),
                    justGuardEffects = Array.FindAll(effects, e => e.guardRule == StatusEffectGuardRule.JustGuard),
                };
            }

            public static EquippedEntry Empty => new EquippedEntry
            {
                onHitEffects = Array.Empty<StatusEffectApplicationData>(),
                justGuardEffects = Array.Empty<StatusEffectApplicationData>(),
            };
        }

        private EquippedEntry _weapon = EquippedEntry.Empty;
        private EquippedEntry _shield = EquippedEntry.Empty;
        private EquippedEntry _core = EquippedEntry.Empty;
        private readonly int _ownerHash;
        private bool _isNotifying;
        private IReadOnlyList<StatusEffectApplicationData> _weaponGuardEffects = Array.Empty<StatusEffectApplicationData>();
        private IReadOnlyList<StatusEffectApplicationData> _shieldGuardEffects = Array.Empty<StatusEffectApplicationData>();
        private IReadOnlyList<StatusEffectApplicationData> _coreEffectView = Array.Empty<StatusEffectApplicationData>();
        private IReadOnlyList<StatusEffectApplicationData> _weaponEffectView = Array.Empty<StatusEffectApplicationData>();
        private IReadOnlyList<StatusEffectApplicationData> _shieldEffectView = Array.Empty<StatusEffectApplicationData>();

        // 着脱時の写しは保持し、持ち替え時には有効な装備だけを切り替える。
        internal bool IsTwoHanded { get; set; }
        public IEquippable Weapon => _weapon.item;
        public IEquippable SelectedShield => _shield.item;
        public IEquippable Shield => IsTwoHanded ? null : SelectedShield;
        public IEquippable Core => _core.item;
        public bool HasWeapon => _weapon.item != null;
        public bool HasShield => Shield != null;
        public bool HasCore => _core.item != null;

        /// <summary>OnEquip / OnUnequip の通知中か。通知中の着脱は拒否される。</summary>
        public bool IsNotifying => _isNotifying;

        public EquipmentHolder(int ownerHash)
        {
            _ownerHash = ownerHash;
        }

        internal readonly struct Changes
        {
            public readonly IEquippable PreviousWeapon;
            public readonly IEquippable PreviousShield;
            public readonly IEquippable PreviousCore;
            public readonly bool WeaponChanged;
            public readonly bool ShieldChanged;
            public readonly bool CoreChanged;
            public bool Any => WeaponChanged || ShieldChanged || CoreChanged;

            public Changes(EquipmentHolder holder, IEquippable weapon, IEquippable shield, IEquippable core,
                EquipSlot? refresh)
            {
                PreviousWeapon = holder.Weapon;
                PreviousShield = holder.SelectedShield;
                PreviousCore = holder.Core;
                WeaponChanged = refresh == EquipSlot.Weapon || !ReferenceEquals(weapon, PreviousWeapon);
                ShieldChanged = refresh == EquipSlot.Shield || !ReferenceEquals(shield, PreviousShield);
                CoreChanged = refresh == EquipSlot.Core || !ReferenceEquals(core, PreviousCore);
            }

            public IEquippable Previous(EquipSlot slot) => slot switch
            {
                EquipSlot.Weapon => PreviousWeapon,
                EquipSlot.Shield => PreviousShield,
                EquipSlot.Core => PreviousCore,
                _ => throw new ArgumentOutOfRangeException(nameof(slot)),
            };
        }

        public IEquippable Equip(IEquippable item)
        {
            if (item == null) { throw new ArgumentNullException(nameof(item)); }
            return ChangeSlot(item.Slot, item);
        }

        public IEquippable Unequip(EquipSlot slot) => ChangeSlot(slot, null);

        private IEquippable ChangeSlot(EquipSlot slot, IEquippable item)
        {
            Changes changes = ReplaceSlot(slot, item);
            NotifyChanges(changes);
            return changes.Previous(slot);
        }

        internal Changes ReplaceSlot(EquipSlot slot, IEquippable item)
        {
            // 明示的な再装着では同じ定義でも写しを取り直す。
            EquipSlot? refresh = item == null ? null : slot;
            return slot switch
            {
                EquipSlot.Weapon => ReplaceLoadout(item, SelectedShield, Core, refresh),
                EquipSlot.Shield => ReplaceLoadout(Weapon, item, Core, refresh),
                EquipSlot.Core => ReplaceLoadout(Weapon, SelectedShield, item, refresh),
                _ => throw new ArgumentOutOfRangeException(nameof(slot)),
            };
        }

        internal Changes ReplaceLoadout(IEquippable weapon, IEquippable shield, IEquippable core, EquipSlot? refresh = null)
        {
            ThrowIfNotifying();
            Changes changes = new Changes(this, weapon, shield, core, refresh);
            if (!changes.Any) { return changes; }

            // どの枠で検証に失敗しても、それ以前の枠の写しを失わない。
            EquippedEntry nextWeapon = changes.WeaponChanged ? EquippedEntry.Capture(weapon, EquipSlot.Weapon) : _weapon;
            EquippedEntry nextShield = changes.ShieldChanged ? EquippedEntry.Capture(shield, EquipSlot.Shield) : _shield;
            EquippedEntry nextCore = changes.CoreChanged ? EquippedEntry.Capture(core, EquipSlot.Core) : _core;
            _weapon = nextWeapon;
            _shield = nextShield;
            _core = nextCore;
            RebuildEffectSnapshots();
            return changes;
        }

        internal void NotifyChanges(in Changes changes, bool isRemovingOwner = false)
        {
            if (!changes.Any) { return; }
            Exception failure = null;
            _isNotifying = true;
            try
            {
                if (changes.WeaponChanged) { Notify(changes.PreviousWeapon, Weapon, ref failure); }
                // 登録解除は従来の武器→盾→コア、装備選択は武器→コア→盾の順を守る。
                if (isRemovingOwner && changes.ShieldChanged) { Notify(changes.PreviousShield, SelectedShield, ref failure); }
                if (changes.CoreChanged) { Notify(changes.PreviousCore, Core, ref failure); }
                if (!isRemovingOwner && changes.ShieldChanged) { Notify(changes.PreviousShield, SelectedShield, ref failure); }
            }
            finally { _isNotifying = false; }
            if (failure != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw(); }
        }

        /// <summary>装着時に写し取った数値補正。空のスロットは補正なし。</summary>
        internal EquipmentStatModifiers GetStatModifiers(EquipSlot slot)
        {
            switch (slot)
            {
                case EquipSlot.Weapon: return _weapon.statModifiers;
                case EquipSlot.Shield: return IsTwoHanded ? default : _shield.statModifiers;
                case EquipSlot.Core: return _core.statModifiers;
                default: throw new ArgumentOutOfRangeException(nameof(slot));
            }
        }

        internal void ThrowIfNotifying()
        {
            if (_isNotifying)
            {
                throw new InvalidOperationException(
                    "装備の着脱通知（OnEquip / OnUnequip）の中から、同じ持ち主の装備を着脱することはできません。");
            }
        }

        private void Notify(IEquippable removed, IEquippable added, ref Exception failure)
        {
            // 確定した枠は戻さない。旧装備の通知が失敗しても次の装備と残りの枠へ通知する。
            try { if (removed != null) { removed.OnUnequip(_ownerHash); } }
            catch (Exception exception) { failure ??= exception; }
            try { if (added != null) { added.OnEquip(_ownerHash); } }
            catch (Exception exception) { failure ??= exception; }
        }

        public IReadOnlyList<StatusEffectApplicationData> GetOnHitEffects(AttackEquipmentSource source)
        {
            switch (source)
            {
                case AttackEquipmentSource.None: return _coreEffectView;
                case AttackEquipmentSource.Weapon: return _weaponEffectView;
                case AttackEquipmentSource.Shield: return IsTwoHanded ? _coreEffectView : _shieldEffectView;
                default: throw new ArgumentOutOfRangeException(nameof(source));
            }
        }

        internal IReadOnlyList<StatusEffectApplicationData> JustGuardEffects =>
            IsTwoHanded ? _weaponGuardEffects : _shieldGuardEffects;

        private void RebuildEffectSnapshots()
        {
            _coreEffectView = Array.AsReadOnly(_core.onHitEffects);
            _weaponEffectView = Array.AsReadOnly(Combine(_weapon.onHitEffects, _core.onHitEffects));
            _shieldEffectView = Array.AsReadOnly(Combine(_shield.onHitEffects, _core.onHitEffects));
            _weaponGuardEffects = Array.AsReadOnly(Combine(_weapon.justGuardEffects, _core.justGuardEffects));
            _shieldGuardEffects = Array.AsReadOnly(Combine(_shield.justGuardEffects, _core.justGuardEffects));
        }

        private static StatusEffectApplicationData[] Combine(StatusEffectApplicationData[] first,
            StatusEffectApplicationData[] second)
        {
            if (first.Length == 0)
            {
                return second;
            }
            if (second.Length == 0)
            {
                return first;
            }
            StatusEffectApplicationData[] result = new StatusEffectApplicationData[first.Length + second.Length];
            Array.Copy(first, 0, result, 0, first.Length);
            Array.Copy(second, 0, result, first.Length, second.Length);
            return result;
        }

        /// <summary>
        /// 全装備のAbilityFlag（装着時の値）を合算して返す。
        /// </summary>
        public AbilityFlag GetCombinedAbilityFlags() =>
            _weapon.grantedFlags | (IsTwoHanded ? AbilityFlag.None : _shield.grantedFlags) | _core.grantedFlags;

        /// <summary>
        /// 全装備の合計重量（装着時の値）を返す。
        /// </summary>
        public int GetTotalWeight() => (int)Math.Clamp(
            (long)_weapon.weight + (IsTwoHanded ? 0 : _shield.weight) + _core.weight, int.MinValue, int.MaxValue);
    }
}
