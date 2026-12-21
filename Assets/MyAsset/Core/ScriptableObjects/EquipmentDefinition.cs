using System;
using UnityEngine;

namespace Game.Core
{
    [Serializable]
    public struct WeaponActions
    {
        public AttackInfo[] lightCombo;
        public AttackInfo heavy;
        public AttackInfo technique;
        public AttackInfo guardAttack;
    }

    [Serializable]
    public struct CoreWeaponActions
    {
        public EquipmentDefinition core;
        public WeaponActions actions;
    }

    [CreateAssetMenu(fileName = "Equipment", menuName = "Game/Equipment Definition")]
    public sealed class EquipmentDefinition : ScriptableObject, IEquippable, IEquipmentStatsProvider
    {
        [SerializeField] private EquipSlot _slot;
        [SerializeField, Min(0)] private int _weight;
        [SerializeField] private AbilityFlag _grantedFlags;
        [SerializeField] private EquipmentStatModifiers _statModifiers;
        [SerializeField] private StatusEffectApplication[] _onHitStatusEffects = Array.Empty<StatusEffectApplication>();

        [SerializeField, Tooltip("武器用。弱攻撃の列が空なら装備候補の通常攻撃を使う。")]
        private WeaponActions _weaponActions;
        [SerializeField, Tooltip("武器用。装着中のコアと一致する最初の組で、指定した技だけを置き換える。")]
        private CoreWeaponActions[] _coreActions = Array.Empty<CoreWeaponActions>();
        [SerializeField, Tooltip("盾用。片手持ちでも武器の固有技を使う。")]
        private bool _preferWeaponTechnique;

        public bool PreferWeaponTechnique => _slot == EquipSlot.Shield && _preferWeaponTechnique;

        public WeaponActions ResolveWeaponActions(EquipmentDefinition core)
        {
            if (_slot != EquipSlot.Weapon) { return default; }
            WeaponActions result = _weaponActions;
            if (core == null || core.Slot != EquipSlot.Core || _coreActions == null) { return result; }
            foreach (CoreWeaponActions entry in _coreActions)
            {
                if (entry.core != core) { continue; }
                WeaponActions overrides = entry.actions;
                if (overrides.lightCombo is { Length: > 0 }) { result.lightCombo = overrides.lightCombo; }
                if (overrides.heavy != null) { result.heavy = overrides.heavy; }
                if (overrides.technique != null) { result.technique = overrides.technique; }
                if (overrides.guardAttack != null) { result.guardAttack = overrides.guardAttack; }
                break;
            }
            return result;
        }

        public EquipSlot Slot => _slot;
        public int Weight => _weight;
        public AbilityFlag GrantedFlags => _grantedFlags;
        public EquipmentStatModifiers StatModifiers => _statModifiers;
        public StatusEffectApplicationData[] OnHitEffects => StatusEffectApplicationLogic.Resolve(_onHitStatusEffects);

        public void OnEquip(int ownerHash) { }
        public void OnUnequip(int ownerHash) { }
    }
}
