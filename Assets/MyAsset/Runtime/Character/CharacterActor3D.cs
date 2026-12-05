using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Runtime
{
    /// <summary>3Dの身体を、世代付き個体と共通の戦闘データへ接続する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterMotor3D), typeof(DamageReceiver))]
    public sealed partial class CharacterActor3D : ManagedCharacter
    {
        [SerializeField] private CharacterInfo characterInfo;
        [SerializeField, Tooltip("共通アクションを表示するモデル側のアニメーション制御。")]
        private CharacterAnimationController animationController;

        private GameManager _world;
        private GameManager _colliderWorld;
        private readonly List<Collider> _ownedColliders = new List<Collider>();
        private DamageReceiver _damageReceiver;
        private int _objectHash;
        private ActorRef _animationOwner;
        private float _lastStamina;
        private float _staminaRecoveryWait;

        public override int ObjectHash => _objectHash;
        public override IDamageable Damageable => _damageReceiver != null ? _damageReceiver : null;
        public override bool Uses3DPhysics => true;
        internal CharacterInfo Definition => characterInfo;
        public ActorRef Actor => _world != null && _world.TryGetRegisteredActor(this, out ActorRef actor) ? actor : default;
        public event System.Action InventoryPickupFull;
        public event System.Action InventoryPickupAlreadyOwned;

        internal void ReportInventoryPickupFull() => InventoryPickupFull?.Invoke();
        internal void ReportInventoryPickupAlreadyOwned() => InventoryPickupAlreadyOwned?.Invoke();

        public CharacterMotor3D Motor { get; private set; }
        public CharacterController Body { get; private set; }
        public CharacterAnimationController AnimationController => animationController;

        public bool IsAlive
        {
            get
            {
                ActorRef actor = Actor;
                return actor.IsValid && GameManager.Data.GetVitals(actor.Hash).currentHp > 0;
            }
        }

        private void Awake()
        {
            _objectHash = gameObject.GetHashCode();
            _damageReceiver = GetComponent<DamageReceiver>();
            Motor = GetComponent<CharacterMotor3D>();
            Motor.BindStatusOwner(this);
            Body = GetComponent<CharacterController>();
            if (!enabled && GameManager.Instance != null) { BindColliders(GameManager.Instance, default); }
        }

        private void OnEnable() => Register();

        private void Start() => Register();

        private void OnDisable()
        {
            GameManager world = _world;
            ActorRef actor = Actor;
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
            if (Actor.IsValid || GameManager.Instance == null) { return; }
            if (characterInfo == null)
            {
                if (_colliderWorld != GameManager.Instance) { BindColliders(GameManager.Instance, default); }
                return;
            }
            _world = GameManager.Instance;
            _world.RegisterCharacter(this, characterInfo);
            ActorRef actor = Actor;
            if (!actor.IsValid) { return; }
            _lastStamina = GameManager.Data.GetVitals(actor.Hash).currentStamina;
            _staminaRecoveryWait = 0f;
            if (animationController != null)
            {
                CaptureBodyMotions();
                _animationOwner = actor;
                animationController.Initialize3D(this, actor);
            }
        }

        private void OnDestroy() => ReleaseColliders(keepOwnership: false);

        private void OnTransformChildrenChanged() => RefreshColliders();

        /// <summary>既存の子への Collider 追加や、下位階層を移動した後に対応表を更新する。</summary>
        public void RefreshColliders()
        {
            if (_colliderWorld == null || !gameObject.activeInHierarchy) { return; }
            BindColliders(_colliderWorld, Actor);
        }

        internal void BindColliders(GameManager world, ActorRef actor)
        {
            ReleaseColliders(keepOwnership: false);
            _colliderWorld = world;
            GetComponentsInChildren(includeInactive: true, result: _ownedColliders);
            foreach (Collider collider in _ownedColliders)
            {
                if (collider.GetComponentInParent<CharacterActor3D>(includeInactive: true) == this)
                {
                    world.BindCharacterCollider(collider, this, actor);
                }
            }
        }

        internal void ReleaseColliders(bool keepOwnership)
        {
            if (_colliderWorld != null)
            {
                foreach (Collider collider in _ownedColliders)
                {
                    _colliderWorld.ReleaseCharacterCollider(collider, this, keepOwnership);
                }
            }
            if (keepOwnership) { return; }
            _ownedColliders.Clear();
            _colliderWorld = null;
        }

        internal void PrepareObservationTick(float deltaTime)
        {
            if (_damageReceiver != null && _damageReceiver.isActiveAndEnabled)
            {
                _damageReceiver.TickRecovery(deltaTime);
            }
        }

        internal void RecoverPlayerStamina(float deltaTime, bool dodging)
        {
            ref CharacterVitals vitals = ref GameManager.Data.GetVitals(_objectHash);
            if (vitals.currentHp <= 0) { return; }

            float current = vitals.currentStamina;
            // 装備で上限が下がっても、上限に収めた分は消費扱いにしない。
            bool spent = current < Mathf.Min(_lastStamina, vitals.maxStamina);
            if (spent)
            {
                _staminaRecoveryWait = current <= 0f
                    ? Mathf.Max(0f, characterInfo.staminaExhaustionPenalty)
                    : vitals.staminaRecoveryDelay > 0f ? vitals.staminaRecoveryDelay : 1f;
            }
            else
            {
                float recoveryTime = Mathf.Max(0f, deltaTime - _staminaRecoveryWait);
                _staminaRecoveryWait = Mathf.Max(0f, _staminaRecoveryWait - deltaTime);
                if (!dodging && vitals.staminaRecoveryRate > 0f && current < vitals.maxStamina)
                {
                    float multiplier = WeightStaminaRecoveryMultiplier();
                    float next = multiplier == 1f
                        ? current + vitals.staminaRecoveryRate * recoveryTime
                        : (float)(current + (double)vitals.staminaRecoveryRate * recoveryTime * multiplier);
                    vitals.currentStamina = Mathf.Min(vitals.maxStamina, next);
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
