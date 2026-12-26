using System;
using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEngine;

namespace Game.Core
{

    public struct DamageResult
    {
        public ActorRef attackerRef;
        public ActorRef defenderRef;
        public long actionInstanceId;
        /// <summary>表示・従来の採点用の整数。直撃の超過分、バリアの端数切り上げを含む。</summary>
        public int totalDamage;
        /// <summary>命中時点の上限と実際に失われた資源。後の回復や個体交代で読み替えない。</summary>
        public int defenderMaxHp;
        public int hpLost;
        public float mpLost;
        public GuardResult guardResult;
        public HitReaction hitReaction;
        public SituationalBonus situationalBonus;
        public bool isCritical;
        public bool isKill;
        public float guardDamage;
        public float armorDamage;
        public float actionArmorDamage;
        public StatusEffectId appliedEffect;
    }
}
