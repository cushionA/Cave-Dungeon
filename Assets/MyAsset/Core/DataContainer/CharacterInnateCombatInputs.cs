namespace Game.Core
{
    /// <summary>武器やアイテムの効果を計算するときに読む、素体の攻撃値と能力値。</summary>
    public readonly struct CharacterInnateCombatInputs
    {
        internal readonly ElementalStatus Attack;
        internal readonly StatModifier Attributes;

        internal CharacterInnateCombatInputs(in CharacterBaseStats basis)
        {
            Attack = basis.combat.attack;
            Attributes = basis.attributes;
        }
    }
}
