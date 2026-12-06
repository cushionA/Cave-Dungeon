namespace Game.Core
{
    /// <summary>攻撃・被弾・ガードで使う数値。状態異常耐性は別の列に持つ。</summary>
    public struct CombatValues
    {
        public ElementalStatus attack;
        public ElementalStatus defense;
        public GuardStats guardStats;
        public float knockbackResistance;
    }
}
