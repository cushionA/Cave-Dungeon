using UnityEngine;

namespace Game.Core
{
    /// <summary>キャラクターの速度、物理空間、接地面。管理オブジェクトは番号に置き換えて持つ（16B）。</summary>
    public readonly struct ActorMotion3D
    {
        public readonly Vector3 velocity;
        /// <summary><see cref="PhysicsWorldSlots"/> の番号。0は物理空間なし。</summary>
        public readonly byte worldSlot;
        public readonly ActorMotionFlags flags;
        /// <summary><see cref="ColliderIdRegistry"/> の番号。0は接地面なし。</summary>
        public readonly ushort groundSurfaceId;

        public ActorMotion3D(Vector3 velocity, byte worldSlot, ActorMotionFlags flags, ushort groundSurfaceId)
        {
            this.velocity = velocity;
            this.worldSlot = worldSlot;
            this.flags = flags;
            this.groundSurfaceId = groundSurfaceId;
        }

        public bool IsSampled => (flags & ActorMotionFlags.Sampled) != 0;
        public bool IsGrounded => (flags & ActorMotionFlags.Grounded) != 0;
    }
}
