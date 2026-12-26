using System;
using UnityEngine;

namespace Game.Core
{

    /// <summary>
    /// Movement parameters for a character.
    /// </summary>
    [Serializable]
    public struct MoveParams
    {
        public float moveSpeed;
        public float dashSpeed;
        public float weightRatio;
        public float jumpStaminaCost;
        public float dodgeStaminaCost;
        public float sprintStaminaPerSecond;
        /// <summary>回避（ドッジ）持続時間（秒）。</summary>
        public float dodgeDuration;
        /// <summary>回避時の moveSpeed 倍率。</summary>
        public float dodgeSpeedMultiplier;
        /// <summary>スプリント時の moveSpeed 倍率。</summary>
        public float sprintSpeedMultiplier;
        /// <summary>接地を離れた後でもジャンプを許容する秒数。</summary>
        public float coyoteTime;
    }
}
