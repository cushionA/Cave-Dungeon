using System;
using UnityEngine;

namespace Game.Core
{
    /// <summary>キャラクターの速度、所属シーン、接地面。管理オブジェクトは番号に置き換えて持つ（16B）。</summary>
    public readonly struct ActorMotion3D
    {
        // Unityのレイヤー番号0〜31をフラグと同じバイトに格納する。
        private const int k_LayerShift = 3;
        private const int k_FlagMask = (1 << k_LayerShift) - 1;
        private const int k_MaxBodyLayer = byte.MaxValue >> k_LayerShift;

        public readonly Vector3 velocity;
        /// <summary><see cref="SceneSlots"/> の番号。0はシーンなし。</summary>
        public readonly byte sceneSlot;
        private readonly byte _flagsAndBodyLayer;
        /// <summary><see cref="ColliderIdRegistry"/> の番号。0は接地面なし。</summary>
        public readonly ushort groundSurfaceId;

        public ActorMotion3D(Vector3 velocity, byte sceneSlot, ActorMotionFlags flags, ushort groundSurfaceId,
            int bodyLayer = 0)
        {
            if (bodyLayer < 0 || bodyLayer > k_MaxBodyLayer)
            {
                throw new ArgumentOutOfRangeException(nameof(bodyLayer));
            }
            this.velocity = velocity;
            this.sceneSlot = sceneSlot;
            _flagsAndBodyLayer = (byte)(((int)flags & k_FlagMask) | (bodyLayer << k_LayerShift));
            this.groundSurfaceId = groundSurfaceId;
        }

        public ActorMotionFlags flags => (ActorMotionFlags)(_flagsAndBodyLayer & k_FlagMask);
        public int BodyLayer => _flagsAndBodyLayer >> k_LayerShift;
        public bool IsSampled => (flags & ActorMotionFlags.Sampled) != 0;
        public bool IsBodyEnabled => (flags & ActorMotionFlags.BodyEnabled) != 0;
        public bool IsGrounded => (flags & ActorMotionFlags.Grounded) != 0;
    }
}
