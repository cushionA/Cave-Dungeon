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

            public static EquippedEntry Capture(IEquippable item)
            {
                StatusEffectApplicationData[] effects = item.OnHitEffects;
                return new EquippedEntry
                {
                    item = item,
                    weight = item.Weight,
                    grantedFlags = item.GrantedFlags.WithoutRetiredBits(),
                    statModifiers = item is IEquipmentStatsProvider provider ? provider.StatModifiers : default,
                    onHitEffects = effects == null || effects.Length == 0
                        ? Array.Empty<StatusEffectApplicationData>()
                        : (StatusEffectApplicationData[])effects.Clone(),
                };
            }

            public static EquippedEntry Empty => new EquippedEntry
            {
                onHitEffects = Array.Empty<StatusEffectApplicationData>(),
            };
        }

        private EquippedEntry _weapon = EquippedEntry.Empty;
        private EquippedEntry _shield = EquippedEntry.Empty;
        private EquippedEntry _core = EquippedEntry.Empty;
        private readonly int _ownerHash;
        private bool _isNotifying;
        private int _slotChangeCount;
        private StatusEffectApplicationData[] _weaponCombinedEffects = Array.Empty<StatusEffectApplicationData>();
        private StatusEffectApplicationData[] _shieldCombinedEffects = Array.Empty<StatusEffectApplicationData>();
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

        /// <summary>スロットの中身を確定した回数。通知が例外で抜けたときに、スロットが変わったかを判別する。</summary>
        internal int SlotChangeCount => _slotChangeCount;

        public EquipmentHolder(int ownerHash)
        {
            _ownerHash = ownerHash;
        }

        /// <summary>
        /// 指定スロットに装備をセットする。装着時の定義を写し取り、状態を確定してから
        /// 前の装備のOnUnequip、新装備のOnEquipの順に呼ぶ。
        /// </summary>
        /// <param name="item">装備するアイテム</param>
        /// <returns>前の装備（なければnull）</returns>
        /// <exception cref="InvalidOperationException">OnEquip / OnUnequip の通知中に呼ばれた</exception>
        public IEquippable Equip(IEquippable item)
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }
            ThrowIfNotifying();
            EquippedEntry entry = EquippedEntry.Capture(item);
            entry.statModifiers.statusDefense.Validate();

            IEquippable previous;
            switch (item.Slot)
            {
                case EquipSlot.Weapon:
                    previous = _weapon.item;
                    _weapon = entry;
                    break;

                case EquipSlot.Shield:
                    previous = _shield.item;
                    _shield = entry;
                    break;

                case EquipSlot.Core:
                    previous = _core.item;
                    _core = entry;
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(item), $"Unknown EquipSlot: {item.Slot}");
            }

            _slotChangeCount++;
            RebuildEffectSnapshots();
            Notify(previous, item);
            return previous;
        }

        /// <summary>
        /// 指定スロットの装備を外す。状態を確定してからOnUnequipを呼ぶ。
        /// </summary>
        /// <param name="slot">外すスロット</param>
        /// <returns>外した装備（なければnull）</returns>
        /// <exception cref="InvalidOperationException">OnEquip / OnUnequip の通知中に呼ばれた</exception>
        public IEquippable Unequip(EquipSlot slot)
        {
            ThrowIfNotifying();
            IEquippable removed;

            switch (slot)
            {
                case EquipSlot.Weapon:
                    removed = _weapon.item;
                    _weapon = EquippedEntry.Empty;
                    break;

                case EquipSlot.Shield:
                    removed = _shield.item;
                    _shield = EquippedEntry.Empty;
                    break;

                case EquipSlot.Core:
                    removed = _core.item;
                    _core = EquippedEntry.Empty;
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(slot), $"Unknown EquipSlot: {slot}");
            }

            if (removed != null) { _slotChangeCount++; }
            RebuildEffectSnapshots();
            Notify(removed, null);
            return removed;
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

        private void ThrowIfNotifying()
        {
            if (_isNotifying)
            {
                throw new InvalidOperationException(
                    "装備の着脱通知（OnEquip / OnUnequip）の中から、同じ持ち主の装備を着脱することはできません。");
            }
        }

        private void Notify(IEquippable removed, IEquippable added)
        {
            _isNotifying = true;
            try
            {
                // スロットは確定済み。前の装備の OnUnequip が例外で抜けても、新しい装備の OnEquip は呼ぶ。
                try
                {
                    if (removed != null)
                    {
                        removed.OnUnequip(_ownerHash);
                    }
                }
                finally
                {
                    if (added != null)
                    {
                        added.OnEquip(_ownerHash);
                    }
                }
            }
            finally
            {
                _isNotifying = false;
            }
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

        private void RebuildEffectSnapshots()
        {
            _weaponCombinedEffects = Combine(_weapon.onHitEffects, _core.onHitEffects);
            _shieldCombinedEffects = Combine(_shield.onHitEffects, _core.onHitEffects);
            _coreEffectView = Array.AsReadOnly(_core.onHitEffects);
            _weaponEffectView = Array.AsReadOnly(_weaponCombinedEffects);
            _shieldEffectView = Array.AsReadOnly(_shieldCombinedEffects);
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
        public int GetTotalWeight() => _weapon.weight + (IsTwoHanded ? 0 : _shield.weight) + _core.weight;
    }
}
