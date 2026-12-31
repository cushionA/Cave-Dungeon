using System;

namespace Game.Core
{
    [Serializable]
    public struct CharacterDefenseState
    {
        public bool isGuarding;
        public float guardElapsedTime;
        /// <summary>成功後に次の構えの発生待ちを省ける期限。現在の構えの判定には使わない。</summary>
        public float continuousJustGuardUntil;
        public bool skipJustGuardStartup;
        public bool justGuardReadySignaled;
        public float actionElapsedTime;
        public float actionArmorConsumed;
        public float armorRecoveryTimer;
        public float armorRecoveryDelay;
        public float armorRecoveryRate;
        public ActState previousActState;
    }
}
