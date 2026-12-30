using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// Definition of a magic spell including cost, timing, bullet profile, and effects.
    /// </summary>
    [Serializable]
    public struct MagicDefinition
    {
        [NonSerialized] public AttackContext attackContext;
        public AttackTargetPolicy targetPolicy;
        public long actionInstanceId;
        public string magicName;
        public int magicId;
        public MagicType magicType;
        public int mpCost;
        public float cooldownDuration;
        public CastType castType;
        public FireType fireType;
        public float castTime;
        public int bulletCount;
        public float groundImpactRange;
        public BulletProfile bulletProfile;
        public BulletProfile[] additionalShots;
        /// <summary>登録時に固定した表示Prefab。未指定時はProjectileManagerの既定Prefabを使う。</summary>
        public GameObject projectilePrefab;
        public string projectilePrefabGuid;
        public float motionValue;
        public Element attackElement;
        public float guardDamage;
        public float armorBreakValue;
        public float justGuardResistance;
        public AttackFeature feature;
        public Vector2 knockbackForce;
        public StatusEffectApplicationData[] statusEffects;
        [NonSerialized] public IReadOnlyList<StatusEffectApplicationData> equipmentStatusEffects;
        public AttackEquipmentSource equipmentSource;
        public int healAmount;
        public ChildBulletConfig childBullet;
    }
}
