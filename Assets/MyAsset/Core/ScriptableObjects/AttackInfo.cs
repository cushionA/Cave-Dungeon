using System;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace Game.Core
{
    /// <summary>
    /// 攻撃・魔法・スキルを1つのアセットで完全に定義するScriptableObject。
    /// </summary>
    [CreateAssetMenu(fileName = "NewAttackInfo", menuName = "Game/AttackInfo")]
    public class AttackInfo : ActionDefinition
    {
        [TitleGroup("基本情報")]
        public string attackName;

        [Tooltip("当身の受付中に近接攻撃を受けた場合、攻撃者の背後に移動してこの技を出す。")]
        public AttackInfo counterStrike;
        [Tooltip("強攻撃を押している間だけ移動し、通過した敵を一度ずつ斬る。")]
        public bool heldSweep;

        [TitleGroup("基本情報")]
        [EnumToggleButtons]
        public AttackCategory category;

        [TitleGroup("ダメージ")]
        [Tooltip("技が使う属性と基礎値。正の値を持つ属性が技の属性になる。全属性0ならキャラクターの全属性の攻撃力を使う。")]
        public ElementalStatus baseDamage;
        [Tooltip("3Dで正の基礎値を設定した技は、指定した装備元とコアの攻撃補正だけを加える。")]
        public bool useEquipmentDamageSource;

        [TitleGroup("ダメージ")]
        [InlineProperty]
        [Tooltip("正の基礎値に掛ける能力値の係数。装備の攻撃補正と同じ式で、発動時の能力値を使う。基礎値が全属性0の技には効かない。")]
        public AttackAttributeScaling attributeScaling;

        [TitleGroup("ダメージ")]
        [MinValue(0)]
        public float damageMultiplier;

        [TitleGroup("エフェクト・サウンド")]
        [InlineProperty]
        public EffectSoundInfo effectSoundInfo;

        [TitleGroup("飛翔体")]
        [InlineProperty]
        public ProjectileInfo projectileInfo;

        [TitleGroup("飛翔体"), Tooltip("近接攻撃と同時に発生する独立した直射弾。威力・判定・知力補正・命中演出は弾側、行動コストは本体側で指定。")]
        public AttackInfo companionProjectile;
        [TitleGroup("飛翔体"), ShowIf(nameof(companionProjectile)), Range(0f, 1f)]
        [Tooltip("0なら通常攻撃でも発射。正の値なら溜め攻撃でのみ発射。")]
        public float projectileChargeThreshold;
        [TitleGroup("飛翔体"), ShowIf(nameof(companionProjectile)), Min(0)]
        public int projectileExtraMp;

        [TitleGroup("吹き飛ばし")]
        [InlineProperty]
        public KnockbackInfo knockbackInfo;

        [TitleGroup("状態異常・バフ付与")]
        public StatusEffectApplication[] statusEffects = Array.Empty<StatusEffectApplication>();

        [TitleGroup("状態異常・バフ付与")]
        public AttackEquipmentSource equipmentSource = AttackEquipmentSource.Weapon;

        [TitleGroup("AI認識用")]
        [InlineProperty]
        public AIAttackEvaluation aiEvaluation;

        [TitleGroup("対象条件")]
        [InlineProperty]
        [Tooltip("既定は攻撃・支援が敵対、回復が味方と自分。上書き時は発射元から見た対象を指定")]
        public AttackTargetPolicy targetPolicy;

        [TitleGroup("対象条件")]
        [MinValue(0)]
        [Tooltip("マルチロックの射程。0なら通常の攻撃対象を使用")]
        public float multiLockRange;
        [TitleGroup("対象条件"), Range(.01f, .5f), Tooltip("捕捉リング半径。画面の高さに対する割合")]
        public float lockRadiusRatio = .22f;
        [TitleGroup("対象条件"), MinValue(.01f)] public float lockSeconds = .5f;
        [TitleGroup("対象条件"), Range(1, ActionTargetSelection.MaxTargets)]
        public int lockLimit = ActionTargetSelection.MaxTargets;

        [TitleGroup("3Dの命中判定")]
        public AttackProfile3D attack3D;

        [TitleGroup("持続ヒット")]
        [InlineProperty]
        [Tooltip("近接や直接の床範囲攻撃が有効な間に、同じ個体へ繰り返し命中させる設定")]
        public HitRepeatSettings repeatHits;

        [TitleGroup("攻撃移動")]
        [Tooltip("空中攻撃時の移動方向（正規化済み）。yを正にすると上昇")]
        public Vector2 aerialMoveDirection;

        [TitleGroup("空中攻撃")]
        [Tooltip("空中攻撃中の浮遊時間（秒）")]
        [MinValue(0)]
        public float airHangDuration = 0.3f;

        [TitleGroup("空中攻撃")]
        [Tooltip("空中攻撃中の重力スケール（通常に対する倍率）")]
        [MinValue(0)]
        public float airHangGravityScale = 0.1f;

        [TitleGroup("空中攻撃")]
        [Tooltip("空中移動速度のデフォルト値（移動プロファイル未設定時）")]
        [MinValue(0)]
        public float aerialMoveSpeedDefault = 3f;

        [TitleGroup("落下攻撃")]
        [Tooltip("落下攻撃として使用する場合の重力倍率")]
        [MinValue(1)]
        public float divingGravityMultiplier = 3f;

        [TitleGroup("落下攻撃")]
        [Tooltip("落下攻撃中の前方移動速度")]
        [MinValue(0)]
        public float divingForwardSpeed = 1f;

        [TitleGroup("落下攻撃")]
        [Tooltip("落下攻撃の着地後リカバリー時間（秒）。0なら即完了")]
        [MinValue(0)]
        public float divingLandingRecoveryDuration = 0.3f;

        [TitleGroup("ガード")]
        [MinValue(0)]
        public float guardDamage;

        [TitleGroup("ガード")]
        [MinValue(0)]
        public float armorBreakValue;

        [TitleGroup("攻撃特性")]
        [EnumToggleButtons]
        public AttackFeature feature;

        [TitleGroup("属性")]
        [EnumToggleButtons]
        [DisableIf(nameof(HasAuthoredElements))]
        [Tooltip("基礎値を設定した技では、正の基礎値を持つ属性から自動で決まる。全属性0の技だけ手動で設定する。")]
        public Element attackElement;

        [TitleGroup("コンボ")]
        [MinValue(0)]
        public float inputWindow;

        [TitleGroup("コンボ")]
        [Tooltip("地上で前進した直後の弱初段に加える踏み込み時間（秒）。0なら延長なし。")]
        [MinValue(0)] public float forwardLightExtraTime;

        [TitleGroup("コンボ")]
        [Tooltip("地上で疾走した直後の弱初段に加える踏み込み時間（秒）。通常前進分とは重複しない。")]
        [MinValue(0)] public float sprintLightExtraTime;
        [LabelText("向きを保って後退")] public bool retreat;

        [TitleGroup("コンボ")]
        [Tooltip("地上攻撃の復帰を回避で中断できるようにし、判定終了の何秒前から短押しを予約するか指定。0なら両方無効。")]
        [MinValue(0)] public float dodgeBufferBeforeRecovery;

        [TitleGroup("コンボ")]
        [LabelText("ジャストガード抵抗（％）"), Range(0f, 100f)]
        [Tooltip("近接攻撃を弾かれたとき、攻撃者が受けるアーマー削りの軽減率。100でもジャストガード自体は成立する。")]
        public float justGuardResistance;

        [TitleGroup("魔法")]
        public MagicType magicType = MagicType.Attack;

        [TitleGroup("魔法")]
        [MinValue(0)] public int healAmount;

        private bool HasAuthoredElements => CombatDataHelper.UsesAuthoredAttackChannels(baseDamage);

        /// <summary>
        /// 技の属性。正の基礎値があればその属性、全属性0なら手動で設定した攻撃属性。
        /// 属性ゲート・アイテム・表示はこの値を使い、ダメージの属性と食い違わない。
        /// </summary>
        public Element ResolveAttackElement() =>
            HasAuthoredElements ? CombatDataHelper.ElementsOf(baseDamage) : attackElement;

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            // 保存されるアセット上の値も、ダメージの属性に揃えておく。
            if (HasAuthoredElements) { attackElement = CombatDataHelper.ElementsOf(baseDamage); }
        }
#endif
    }

    [Serializable]
    public struct EffectSoundInfo
    {
        [FoldoutGroup("エフェクト")]
        [Tooltip("3Dの被弾時に再生する、combat-presentation ラベル付きのPrefab。")]
        public AssetReferenceGameObject hitEffectReference;
        [FoldoutGroup("エフェクト")]
        public GameObject hitEffect;
        [FoldoutGroup("エフェクト")]
        public GameObject castEffect;

        [FoldoutGroup("サウンド")]
        public AudioClip attackSound;
        [FoldoutGroup("サウンド")]
        public AudioClip hitSound;
        [FoldoutGroup("サウンド")]
        public AudioClip chargeSound;
        [FoldoutGroup("サウンド")]
        public AudioClip chargeCompleteSound;
        [FoldoutGroup("サウンド")]
        [Tooltip("落下攻撃着地時のSE")]
        public AudioClip landingSound;
        [FoldoutGroup("サウンド")]
        [Tooltip("ジャストガード不可の近接攻撃が予備動作に入った時の警告SE")]
        public AudioClip guardWarningSound;
    }

    [Serializable]
    public struct ProjectileInfo
    {
        [ToggleGroup("hasProjectile", "飛翔体設定")]
        public bool hasProjectile;

        [ToggleGroup("hasProjectile")]
        [Tooltip("3D飛翔体の表示に使う、combat-presentation ラベル付きのPrefab。")]
        public AssetReferenceGameObject projectilePrefabReference;
        [ToggleGroup("hasProjectile")]
        [Tooltip("飛翔体の表示Prefab。未指定の場合はProjectileManagerの既定Prefabを使用")]
        public GameObject projectilePrefab;
        [ToggleGroup("hasProjectile")]
        public BulletMoveType trajectory;
        [ToggleGroup("hasProjectile")]
        [MinValue(0)] public float speed;
        [ToggleGroup("hasProjectile")]
        [MinValue(0)] public float lifetime;
        [ToggleGroup("hasProjectile")]
        [MinValue(0)] public float homingStrength;
        [ToggleGroup("hasProjectile")]
        [Tooltip("追尾強度の毎秒変化量。0なら一定。負なら徐々に弱まり、強度が尽きると直進する。")]
        public float homingAcceleration;
        [ToggleGroup("hasProjectile")]
        [Tooltip("3D追尾弾が現在位置から自動で標的を探す半径。0は自動索敵なし。")]
        [MinValue(0)] public float homingSearchRadius3D;
        [ToggleGroup("hasProjectile")]
        [Tooltip("弾が見えるまでの秒数。待機中は射出口に追従し、寿命と命中判定を開始しない。")]
        [MinValue(0)] public float appearDelay;
        [ToggleGroup("hasProjectile")]
        [Tooltip("出現後、移動と命中判定を開始するまでの秒数。")]
        [MinValue(0)] public float moveStartDelay;
        [ToggleGroup("hasProjectile")]
        [Tooltip("有効な標的がいれば射出口の代わりに標的の中心から開始。")]
        public bool spawnAtTarget;
        [ToggleGroup("hasProjectile")]
        [Tooltip("基本の射撃に加えて同じアクションで放つ弾。各設定につき1発。")]
        public BulletProfile[] additionalShots;
        [ToggleGroup("hasProjectile")]
        [Tooltip("親弾の位置から一段だけ発射。子弾の出現・移動待ちは0、標的からの発射は無効にする。")]
        public ChildBulletConfig childBullet;
        [ToggleGroup("hasProjectile")]
        [Tooltip("直接命中の後に通り抜けられる個体数。0は初撃停止。壁は貫通しない。")]
        [MinValue(0)] public int pierceCount;
        [ToggleGroup("hasProjectile")]
        [Tooltip("接触爆発または地面着弾の半径。0は直接命中のみ。")]
        [MinValue(0)] public float aoeRadius;
        [ToggleGroup("hasProjectile")]
        [Tooltip("指定地点で爆発する単発弾の照準距離。0は通常の接触爆発")]
        [MinValue(0)] public float groundImpactRange;
        [ToggleGroup("hasProjectile")]
        [MinValue(1)] public int projectileCount;
        [ToggleGroup("hasProjectile")]
        [Range(0f, 360f)] public float spreadAngle;

        public string ProjectilePrefabGuid => projectilePrefabReference?.AssetGUID;
        public bool HasVisualPrefab => projectilePrefab != null || !string.IsNullOrEmpty(ProjectilePrefabGuid);
    }

    [Serializable]
    public struct KnockbackInfo
    {
        [ToggleGroup("hasKnockback", "ノックバック設定")]
        public bool hasKnockback;

        [ToggleGroup("hasKnockback")]
        public Vector2 force;
    }

    [Serializable]
    public struct AIAttackEvaluation
    {
        [MinValue(0)] public float effectiveRangeMax;
    }
}
