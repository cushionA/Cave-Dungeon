namespace Game.Core
{
    /// <summary>
    /// 作戦ルールの発動確率（0〜100%）を抽選する。判断の主体ごとに1つ持ち、抽選のたびに状態を進める。
    /// 0%は常に外れ、100%以上は乱数を消費せずに当たる。
    /// </summary>
    public sealed class AIRuleChance
    {
        private const byte k_AlwaysProbability = 100;

        private const uint k_DefaultSeed = 0x9E3779B9u;

        private uint _state;

        public AIRuleChance(uint seed) => _state = seed == 0 ? k_DefaultSeed : seed;

        /// <summary>主体のアクターキーから、主体ごとに異なる乱数列を作る。</summary>
        public static AIRuleChance ForOwner(int ownerHash) => new AIRuleChance(Mix((uint)ownerHash));

        public bool Passes(byte probability)
        {
            if (probability >= k_AlwaysProbability) { return true; }
            if (probability == 0) { return false; }
            return NextUInt() % k_AlwaysProbability < probability;
        }

        private uint NextUInt()
        {
            // xorshift32。Unity の乱数状態を共有せず、主体ごとに再現できる列を作る。
            uint x = _state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _state = x;
            return x;
        }

        private static uint Mix(uint value)
        {
            value ^= k_DefaultSeed;
            value ^= value >> 16;
            value *= 0x7FEB352Du;
            value ^= value >> 15;
            value *= 0x846CA68Bu;
            value ^= value >> 16;
            return value;
        }
    }
}
