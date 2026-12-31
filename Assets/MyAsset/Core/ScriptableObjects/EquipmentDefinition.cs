using System;
using UnityEngine;

namespace Game.Core
{
    [Serializable]
    public struct WeaponActions
    {
        public AttackInfo[] lightCombo;
        public AttackInfo heavy;
        [Tooltip("未指定時は1段目と同じ技で追撃する。")]
        public AttackInfo heavyFollowUp;
        [Tooltip("構え中の弱・強派生。設定した武器はスキル短押しで通常の固有技を出す。")]
        public AttackInfo stanceLight;
        public AttackInfo stanceHeavy;
        public AttackInfo technique;
        public AttackInfo guardAttack;

        internal void ApplyOverrides(in WeaponActions overrides)
        {
            if (overrides.lightCombo is { Length: > 0 }) { lightCombo = overrides.lightCombo; }
            if (overrides.heavy != null)
            {
                heavy = overrides.heavy;
                heavyFollowUp = overrides.heavyFollowUp;
            }
            else if (overrides.heavyFollowUp != null) { heavyFollowUp = overrides.heavyFollowUp; }
            // 固有技を入れ替えたとき、元の構えの派生で新しい技の入力を奪わない。
            if (overrides.technique != null)
            {
                technique = overrides.technique;
                stanceLight = overrides.stanceLight;
                stanceHeavy = overrides.stanceHeavy;
            }
            else
            {
                if (overrides.stanceLight != null) { stanceLight = overrides.stanceLight; }
                if (overrides.stanceHeavy != null) { stanceHeavy = overrides.stanceHeavy; }
            }
            if (overrides.guardAttack != null) { guardAttack = overrides.guardAttack; }
        }
    }

    [Serializable]
    public struct CoreWeaponActions
    {
        public EquipmentDefinition core;
        public WeaponActions actions;
        [Tooltip("このコアを装着して両手で持つときに限り、指定した技を優先する。")]
        public WeaponActions twoHandedActions;
    }

    [CreateAssetMenu(fileName = "Equipment", menuName = "Game/Equipment Definition")]
    public sealed class EquipmentDefinition : ScriptableObject, IEquippable, IEquipmentStatsProvider
    {
        [SerializeField] private EquipSlot _slot;
        [SerializeField, Min(0)] private int _weight;
        [SerializeField] private AbilityFlag _grantedFlags;
        [SerializeField] private EquipmentStatModifiers _statModifiers;
        [Tooltip("ジャストガード成功時はガードに使った装備とコアが発動。Source は装備者、HitTarget は攻撃者。")]
        [SerializeField] private StatusEffectApplication[] _onHitStatusEffects = Array.Empty<StatusEffectApplication>();

        [SerializeField, Tooltip("武器用。弱攻撃の列が空なら装備候補の通常攻撃を使う。")]
        private WeaponActions _weaponActions;
        [SerializeField, Tooltip("武器用。両手持ちで指定した技だけを置き換える。コア側の指定があればそちらを優先する。")]
        private WeaponActions _twoHandedActions;
        [SerializeField, Tooltip("武器用。装着中のコアと一致する最初の組で、指定した技だけを置き換える。")]
        private CoreWeaponActions[] _coreActions = Array.Empty<CoreWeaponActions>();
        [SerializeField, Tooltip("盾用。片手持ちでも武器の固有技を使う。")]
        private bool _preferWeaponTechnique;
        [SerializeField, Tooltip("この盾・両手持ち武器で受けたときの音と光。空欄はキャラクターの設定を引き継ぐ。")]
        private JustGuardPresentation _justGuard;

        [SerializeField, Tooltip("魔法技に武器の知力補正を適用する。")]
        private bool _isCatalyst;
        [SerializeField, Min(0), Tooltip("この武器の強化段階。0が未強化。")]
        private int _catalystLevel;
        [SerializeField, Tooltip("強化段階ごとの知力補正。未設定の倍率は1。")]
        private CatalystScaling[] _catalystScaling = Array.Empty<CatalystScaling>();

        public bool IsCatalyst => _slot == EquipSlot.Weapon && _isCatalyst;
        public CatalystModifiers EvaluateCatalyst(int intelligence)
        {
            if (!IsCatalyst || _catalystScaling == null || _catalystScaling.Length == 0) { return CatalystModifiers.Identity; }
            int level = Mathf.Clamp(_catalystLevel, 0, _catalystScaling.Length - 1);
            return _catalystScaling[level]?.Evaluate(intelligence) ?? CatalystModifiers.Identity;
        }

        public bool PreferWeaponTechnique => _slot == EquipSlot.Shield && _preferWeaponTechnique;
        public JustGuardPresentation JustGuard => _justGuard;

        public WeaponActions ResolveWeaponActions(EquipmentDefinition core, GripMode grip = GripMode.OneHanded)
        {
            if (_slot != EquipSlot.Weapon) { return default; }
            WeaponActions result = _weaponActions;
            if (grip == GripMode.TwoHanded) { result.ApplyOverrides(_twoHandedActions); }
            if (core == null || core.Slot != EquipSlot.Core || _coreActions == null) { return result; }
            foreach (CoreWeaponActions entry in _coreActions)
            {
                if (entry.core != core) { continue; }
                result.ApplyOverrides(entry.actions);
                if (grip == GripMode.TwoHanded) { result.ApplyOverrides(entry.twoHandedActions); }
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
