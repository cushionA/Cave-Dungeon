using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Runtime
{
    /// <summary>3Dの身体を、世代付き個体と共通の戦闘データへ接続する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterMotor3D), typeof(DamageReceiver))]
    public sealed partial class CharacterActor3D : ManagedCharacter
    {
        // 出撃時に固定する通常召喚の指揮先。単一隊・増援・非召喚は従来の陣営号令を使う。
        internal int OrderTeam { get; set; } = -1;

        [AutoStaticsCleanup]
        private static readonly Dictionary<Transform, CharacterActor3D> s_ColliderOwners = new();

        [SerializeField] private CharacterInfo characterInfo;
        [SerializeField, Tooltip("モデルと ShotAnchor をまとめる見た目のルート。静止モデルを付ける場合はここが親。")]
        private Transform visualRoot;
        [SerializeField, Tooltip("共通アクションを表示するモデル側のアニメーション制御。")]
        private CharacterAnimationController animationController;

        private GameManager _world;
        private Transform _colliderOwnerTransform;
        private DamageReceiver _damageReceiver;
        private EntityId _objectId;
        private int _objectHash;
        private ActorRef _animationOwner;
        private bool _collisionSuppressedOnDeath;
        private float _lastStamina;
        private float _staminaRecoveryWait;

        public override int ObjectHash => _objectHash;
        public DamageReceiver Damageable => _damageReceiver != null ? _damageReceiver : null;
        public string DefinitionName => characterInfo != null ? characterInfo.name : string.Empty;
        internal CharacterInfo Definition => characterInfo;
        public ActorRef Actor => _world != null && _world.TryGetRegisteredActor(this, out ActorRef actor) ? actor : default;
        public event System.Action InventoryPickupFull;
        public event System.Action InventoryPickupAlreadyOwned;

        internal void ReportInventoryPickupFull() => InventoryPickupFull?.Invoke();
        internal void ReportInventoryPickupAlreadyOwned() => InventoryPickupAlreadyOwned?.Invoke();

        // 任意の騎士用部品。各部品から登録するので、生成順やシスターの初期化順に依存しない。
        internal PlayerCharacterInput3D PlayerControls { get; set; }
        internal PlayerCombatLoadout3D CombatLoadout { get; set; }

        public CharacterMotor3D Motor { get; private set; }
        public CharacterController Body { get; private set; }
        public Transform VisualRoot => visualRoot;
        public CharacterAnimationController AnimationController => animationController;

        public bool IsAlive
        {
            get
            {
                ActorRef actor = Actor;
                return actor.IsValid && GameManager.Data.GetResources(actor.Hash).currentHp > 0;
            }
        }

        private void Awake()
        {
            _objectId = gameObject.GetEntityId();
            _objectHash = ActorObjectKeys.Acquire(_objectId);
            _damageReceiver = GetComponent<DamageReceiver>();
            Motor = GetComponent<CharacterMotor3D>();
            Motor.BindStatusOwner(this);
            Body = Motor.GetBody();
            _colliderOwnerTransform = transform;
            s_ColliderOwners.Add(_colliderOwnerTransform, this);
        }

        // 本体の登録前に取り付ける。既存の静止モデル用クリップは Visual/Body の相対パスを使う。
        internal void MountVisual(GameObject model)
        {
            Animator animator = model.GetComponentInChildren<Animator>(true);
            if (animator == null && visualRoot != null)
            {
                model.transform.SetParent(visualRoot, false);
                if (model.transform.Find("ShotAnchor") != null) { visualRoot = model.transform; }
                return;
            }

            if (visualRoot != null && visualRoot != transform) { visualRoot.gameObject.SetActive(false); }
            visualRoot = model.transform;
            if (animator == null) { return; }
            if (!animator.TryGetComponent(out animationController))
            {
                animationController = animator.gameObject.AddComponent<CharacterAnimationController>();
            }
        }

        internal void UnmountVisual(GameObject model)
        {
            if (model.transform != visualRoot) { return; }
            visualRoot = null;
            if (animationController == null || !animationController.transform.IsChildOf(model.transform)) { return; }
            ReleaseAnimation();
            animationController.ResetForReuse();
            animationController = null;
        }

        private void OnEnable() => Register();

        private void Start() => Register();

        private void OnDisable()
        {
            GameManager world = _world;
            ActorRef actor = Actor;
            if (world != null && actor.IsValid) { world.EnsureCanUnregisterCharacter(actor.Hash); }
            SyncDeathCollision(false);
            _world = null;
            ReleaseAnimation();
            if (world != null && actor.IsValid)
            {
                if (Motor != null) { Motor.ResetMotion(); }
                world.UnregisterCharacter(this, actor);
            }
        }

        private void Register()
        {
            if (Actor.IsValid || GameManager.Instance == null || characterInfo == null) { return; }
            _world = GameManager.Instance;
            _world.RegisterCharacter(this, characterInfo);
            ActorRef actor = Actor;
            if (!actor.IsValid) { return; }
            _lastStamina = GameManager.Data.GetResources(actor.Hash).currentStamina;
            _staminaRecoveryWait = 0f;
            if (animationController != null)
            {
                CaptureBodyMotions();
                _animationOwner = actor;
                animationController.Initialize3D(this, actor);
            }
        }

        private void OnDestroy()
        {
            if (!ReferenceEquals(_colliderOwnerTransform, null)) { s_ColliderOwners.Remove(_colliderOwnerTransform); }
            ActorObjectKeys.Release(_objectId);
        }

        internal static bool TryGetColliderOwner(Transform contact, out CharacterActor3D owner)
        {
            for (Transform candidate = contact; candidate != null; candidate = candidate.parent)
            {
                if (s_ColliderOwners.TryGetValue(candidate, out owner)) { return true; }
            }
            owner = null;
            return false;
        }

        internal void SyncDeathCollision(bool isDead)
        {
            if (isDead == _collisionSuppressedOnDeath || Body == null) { return; }
            if (isDead && (characterInfo == null || characterInfo.belong != CharacterBelong.Enemy || !Body.enabled))
            {
                return;
            }
            // 死亡前から衝突を無効にしていた個体は復活時にも変更しない。
            Body.enabled = !isDead;
            _collisionSuppressedOnDeath = isDead;
        }

        internal void PrepareObservationTick(float deltaTime)
        {
            if (_damageReceiver != null && _damageReceiver.isActiveAndEnabled)
            {
                _damageReceiver.TickRecovery(deltaTime);
            }
        }

        internal void RecoverStamina(float deltaTime, bool dodging)
        {
            SoACharaDataDic data = GameManager.Data;
            if (!data.TryGetValue(_objectHash, out int index)) { return; }
            ref CharacterResources vitals = ref data.GetCharacterResourcesByIndex(index);
            if (vitals.currentHp <= 0) { return; }

            float current = vitals.currentStamina;
            float maximum = data.GetCharacterVitalLimitsByIndex(index).maxStamina;
            ref readonly CharacterStaminaRecovery recovery = ref data.GetCharacterStaminaRecoveryByIndex(index);
            // 装備で上限が下がっても、上限に収めた分は消費扱いにしない。
            bool spent = current < Mathf.Min(_lastStamina, maximum);
            if (spent)
            {
                _staminaRecoveryWait = current <= 0f
                    ? Mathf.Max(0f, characterInfo.staminaExhaustionPenalty)
                    : recovery.delay > 0f ? recovery.delay : 1f;
            }
            else
            {
                float recoveryTime = Mathf.Max(0f, deltaTime - _staminaRecoveryWait);
                _staminaRecoveryWait = Mathf.Max(0f, _staminaRecoveryWait - deltaTime);
                if (!dodging && recovery.rate > 0f && current < maximum)
                {
                    float multiplier = WeightStaminaRecoveryMultiplier();
                    if (data.GetDefenseState(_objectHash).isGuarding && GameManager.Equipment.GetHolder(_objectHash).HasShield)
                    {
                        float guardRate = characterInfo.shieldGuardStaminaRecoveryMultiplier;
                        if (guardRate is >= 0f and < 1f) { multiplier *= guardRate; }
                    }
                    float next = multiplier == 1f
                        ? current + recovery.rate * recoveryTime
                        : (float)(current + (double)recovery.rate * recoveryTime * multiplier);
                    vitals.currentStamina = Mathf.Min(maximum, next);
                }
            }
            _lastStamina = vitals.currentStamina;
        }

        private float WeightStaminaRecoveryMultiplier()
        {
            AnimationCurve curve = characterInfo.staminaRecoveryByWeightRatio;
            if (curve == null || curve.length == 0) { return 1f; }

            EquipmentStatus equipment = GameManager.Data.GetEquipmentStatus(_objectHash);
            if (!equipment.usesDerivedWeightCapacity || !float.IsFinite(equipment.weightRatio)) { return 1f; }
            float multiplier = curve.Evaluate(equipment.weightRatio);
            return multiplier > 0f && float.IsFinite(multiplier) ? multiplier : 1f;
        }

        internal void ReleaseAnimation()
        {
            if (animationController != null && _animationOwner.IsValid)
            {
                animationController.Release3D(this, _animationOwner);
            }
            _animationOwner = default;
        }

#if UNITY_INCLUDE_TESTS
        public void SetCharacterInfoForTest(CharacterInfo info) { characterInfo = info; }
#endif
    }
}
