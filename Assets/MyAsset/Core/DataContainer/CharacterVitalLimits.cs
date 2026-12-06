namespace Game.Core
{
    /// <summary>成長と装備で更新するリソースの上限とレベル。</summary>
    public struct CharacterVitalLimits
    {
        public int maxHp;
        public int maxMp;
        public float maxStamina;
        public float maxArmor;
        public int level;
    }
}
