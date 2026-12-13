using System;
using Sirenix.OdinInspector;

namespace Game.Core
{
    /// <summary>
    /// 技の基礎値（AttackInfo.baseDamage）に掛ける能力値の係数。
    /// 装備の攻撃補正と同じ式 bonus × (1 + (STR係数×STR + DEX係数×DEX + INT係数×INT) / 100) を使う。
    /// 能力値は発動時の最終値（素体・成長・装備の合計）を読む。
    /// </summary>
    [Serializable]
    public struct AttackAttributeScaling
    {
        [LabelText("STR係数")]
        public float strength;

        [LabelText("DEX係数")]
        public float dexterity;

        [LabelText("INT係数")]
        public float intelligence;

        public readonly bool IsZero => strength == 0f && dexterity == 0f && intelligence == 0f;

        /// <summary>技の基礎値に能力値の係数を掛ける。係数がすべて0なら基礎値のまま。</summary>
        public readonly ElementalStatus Apply(in ElementalStatus authoredBase, in StatModifier attributes)
        {
            if (IsZero) { return authoredBase; }
            return CharacterStatCalculator.ScaleAttackBonus(new EquipmentStatModifiers
            {
                attackBonus = authoredBase,
                strengthScaling = strength,
                dexterityScaling = dexterity,
                intelligenceScaling = intelligence,
            }, attributes);
        }
    }
}
