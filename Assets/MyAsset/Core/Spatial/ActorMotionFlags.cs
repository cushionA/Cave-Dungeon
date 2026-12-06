using System;

namespace Game.Core
{
    [Flags]
    public enum ActorMotionFlags : byte
    {
        None = 0,
        /// <summary>行の空間情報が同期されている。</summary>
        Sampled = 1 << 0,
        Grounded = 1 << 1,
        BodyEnabled = 1 << 2,
    }
}
