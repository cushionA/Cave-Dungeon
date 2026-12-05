using System;

namespace Game.Core
{
    [Flags]
    public enum ActorMotionFlags : byte
    {
        None = 0,
        /// <summary>行に値が書かれている。登録直後や3D以外のキャラクターでは立たない。</summary>
        Sampled = 1 << 0,
        Grounded = 1 << 1,
        BodyEnabled = 1 << 2,
    }
}
