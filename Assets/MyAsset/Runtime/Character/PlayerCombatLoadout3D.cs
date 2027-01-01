using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>騎士のセーブ済み装備と連携を、所持品と3Dの戦闘入力に接続する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed class PlayerCombatLoadout3D : MonoBehaviour
    {
        [Serializable]
        public sealed class WeaponOption
        {
            [SerializeField, Min(0)] private int itemId;
            [SerializeField] private string displayName;
            [SerializeField] private EquipmentDefinition equipment;
            [SerializeField] private AttackInfo attack;
            [SerializeField, Tooltip("騎士の表示リグに置く武器の子オブジェクト。")]
            private GameObject visual;
            [SerializeField] private bool startingOwned;
            [SerializeField, Tooltip("片手持ちの姿勢。空欄は基本クリップを維持する。")]
            private EquipmentStance3D oneHandedStance;
            [SerializeField, Tooltip("両手持ちの姿勢。空欄は基本クリップを維持する。")]
            private EquipmentStance3D twoHandedStance;

            public int ItemId => itemId;
            public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? attack?.attackName : displayName;
            internal EquipmentDefinition Equipment => equipment;
            internal AttackInfo Attack => attack;
            internal GameObject Visual => visual;
            [SerializeField] internal Material trailMaterial;
            [SerializeField] internal Vector3 trailOffset;

            internal EquipmentStance3D Stance(GripMode grip)
                => grip == GripMode.TwoHanded ? twoHandedStance : oneHandedStance;

            internal AttackInfo ResolveLight(EquipmentDefinition core, GripMode grip = GripMode.OneHanded)
            {
                AttackInfo[] chain = equipment != null ? equipment.ResolveWeaponActions(core, grip).lightCombo : null;
                return chain is { Length: > 0 } ? chain[0] : attack;
            }
            internal bool StartingOwned => startingOwned;
        }

        [Serializable]
        public sealed class ShieldOption
        {
            [SerializeField, Min(0)] private int itemId;
            [SerializeField] private string displayName;
            [SerializeField] private EquipmentDefinition equipment;
            [SerializeField, Tooltip("騎士の表示リグに置く盾の子オブジェクト。")]
            private GameObject visual;
            [SerializeField, Tooltip("武器スキル入力で使う任意の盾技。両手持ち時は武器側の技に切り替える。")]
            private AttackInfo technique;
            [SerializeField, Tooltip("盾を手に持つとき、指定した姿勢だけを武器より優先する。")]
            private EquipmentStance3D stance;

            internal EquipmentStance3D Stance => stance;

            public int ItemId => itemId;
            public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? equipment?.name : displayName;
            internal EquipmentDefinition Equipment => equipment;
            internal GameObject Visual => visual;
            internal AttackInfo Technique => technique;
        }

        [Serializable]
        public sealed class CoreOption
        {
            [SerializeField, Min(0)] private int itemId;
            [SerializeField] private string displayName;
            [SerializeField] private EquipmentDefinition equipment;
            [SerializeField] private bool startingOwned;

            public int ItemId => itemId;
            public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? equipment?.name : displayName;
            internal EquipmentDefinition Equipment => equipment;
            internal bool StartingOwned => startingOwned;
        }

        [Serializable]
        public sealed class SpellOption
        {
            [SerializeField, Min(0)] private int itemId;
            [SerializeField] private string displayName;
            [SerializeField] private AttackInfo attack;
            [SerializeField] private bool startingOwned;

            public int ItemId => itemId;
            public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? attack?.attackName : displayName;
            internal AttackInfo Attack => attack;
            internal bool StartingOwned => startingOwned;
        }

        public enum CooperationEffectKind { StatusEffect = 0, ReflectionShield = 1, Warp = 2, Fireball = 3 }

        internal readonly struct CooperationEffect
        {
            internal readonly CooperationEffectKind Kind;
            internal readonly StatusEffectInfo Status;
            internal readonly float ShieldDuration;
            internal readonly float ShieldRadius;
            internal readonly CooperationWarpDestination WarpDestination;

            internal CooperationEffect(CooperationEffectKind kind, StatusEffectInfo status, float shieldDuration, float shieldRadius,
                CooperationWarpDestination warpDestination = CooperationWarpDestination.BesideSister)
            {
                Kind = kind;
                Status = status;
                ShieldDuration = shieldDuration;
                ShieldRadius = shieldRadius;
                WarpDestination = warpDestination;
            }

            internal bool IsValid
            {
                get
                {
                    switch (Kind)
                    {
                        case CooperationEffectKind.Fireball: return true;
                        case CooperationEffectKind.ReflectionShield:
                            return ShieldDuration > 0f && float.IsFinite(ShieldDuration)
                                && ShieldRadius > 0f && float.IsFinite(ShieldRadius);
                        case CooperationEffectKind.Warp:
                            return WarpDestination is CooperationWarpDestination.BesideSister or CooperationWarpDestination.BehindLockedEnemy;
                        case CooperationEffectKind.StatusEffect:
                            return (Status.effect is StatusEffectId.AttackUp or StatusEffectId.DefenseUp)
                                && float.IsFinite(Status.duration) && Status.duration > 0f
                                && Status.modifier > 0f && Status.modifier <= 1f && Status.tickDamage == 0f
                                && float.IsFinite(Status.accumulateValue) && float.IsFinite(Status.tickInterval);
                        default:
                            return false;
                    }
                }
            }
        }

        [Serializable]
        public sealed class CooperationOption
        {
            [SerializeField, Min(0)] private int itemId;
            [SerializeField] private string displayName;
            [SerializeField] private CooperationEffectKind effectKind;
            [SerializeField] private StatusEffectInfo effect;
            [SerializeField, Min(0f)] private float shieldDuration;
            [SerializeField, Min(0f)] private float shieldRadius;
            [SerializeField] private bool startingOwned;

            public int ItemId => itemId;
            public string DisplayName => displayName;
            internal CooperationEffectKind Kind => effectKind;
            internal CooperationEffect GetEffect(CooperationWarpDestination destination = CooperationWarpDestination.BesideSister)
                => new(effectKind, effect, shieldDuration, shieldRadius, destination);
            internal bool StartingOwned => startingOwned;
        }

        [SerializeField, Tooltip("この身体の基本Controllerが待機・歩行・ガードで使う元のクリップ。")]
        private EquipmentStance3D baseStance;
        [SerializeField] private WeaponOption[] weapons = Array.Empty<WeaponOption>();
        [SerializeField] private CoreOption[] cores = Array.Empty<CoreOption>();
        [SerializeField] private SpellOption[] spells = Array.Empty<SpellOption>();
        [SerializeField] private CooperationOption[] cooperationOptions = Array.Empty<CooperationOption>();
        [SerializeField] private int startingWeaponId = PlayerCombatLoadoutSelection.k_EmptyItem;
        [SerializeField] private int startingCoreId = PlayerCombatLoadoutSelection.k_EmptyItem;
        [SerializeField] private int startingSpellId = PlayerCombatLoadoutSelection.k_EmptyItem;
        [SerializeField] private int startingCooperationId = PlayerCombatLoadoutSelection.k_EmptyItem;
        [SerializeField] private ShieldOption[] shields = Array.Empty<ShieldOption>();

        private readonly List<ActionExecution> _activeEquipmentActions = new();
        private CharacterActor3D _actor;
        private PlayerCharacterInput3D Controls => _actor != null ? _actor.PlayerControls : null;
        private SaveManager _saves;
        private ActorRef _equipmentOwner;
        private WeaponOption _gripWeapon;
        private bool _shouldResetGrip;
        private ActorRef _weaponVisualOwner;
        private WeaponOption _shownWeapon;
        private long _weaponVisualDeferredBy;
        private EquipmentDefinition _appliedWeapon;
        private EquipmentDefinition _appliedCore;
        private ActorRef _shieldVisualOwner;
        private ShieldOption _shownShield;
        private bool _shieldVisualSynchronized;
        private EquipmentDefinition _selectedShield;

        public IReadOnlyList<WeaponOption> Weapons => weapons;
        public IReadOnlyList<ShieldOption> Shields => shields ?? Array.Empty<ShieldOption>();
        public IReadOnlyList<CoreOption> Cores => cores;
        public IReadOnlyList<SpellOption> Spells => spells;
        public IReadOnlyList<CooperationOption> CooperationOptions => cooperationOptions ?? Array.Empty<CooperationOption>();
        public int CurrentWeaponId => GameManager.CombatLoadout?.WeaponId ?? PlayerCombatLoadoutSelection.k_EmptyItem;
        internal GripMode CurrentGrip => _equipmentOwner.IsValid && GameManager.Actors?.IsCurrent(_equipmentOwner) == true
            ? GameManager.Data.GetEquipmentStatus(_equipmentOwner.Hash).gripMode : GripMode.OneHanded;
        public int CurrentShieldId => GameManager.CombatLoadout?.ShieldId ?? PlayerCombatLoadoutSelection.k_EmptyItem;
        public int WeaponSlotCount => PlayerCombatLoadoutSelection.k_WeaponSlotCount;
        public int ActiveWeaponSlot => GameManager.CombatLoadout?.ActiveWeaponSlot ?? 0;
        public int GetWeaponId(int slot) => GameManager.CombatLoadout?.GetWeaponId(slot) ?? PlayerCombatLoadoutSelection.k_EmptyItem;
        public int CurrentCoreId => GameManager.CombatLoadout?.CoreId ?? PlayerCombatLoadoutSelection.k_EmptyItem;
        public int CurrentCooperationId => GameManager.CombatLoadout?.CooperationId ?? PlayerCombatLoadoutSelection.k_EmptyItem;
        public CooperationWarpDestination CurrentWarpDestination =>
            GameManager.CombatLoadout?.WarpDestination ?? CooperationWarpDestination.BesideSister;
        public bool IsWarpCooperationEquipped => FindCooperation(CurrentCooperationId)?.Kind == CooperationEffectKind.Warp
            && Owns(CurrentCooperationId, ItemCategory.CompanionMagic);
        internal bool HasCooperationOptions => cooperationOptions != null && cooperationOptions.Length > 0;
        public int SpellSlotCount => PlayerCombatLoadoutSelection.k_SpellSlotCount;
        public int ActiveSpellSlot => GameManager.CombatLoadout?.ActiveSpellSlot ?? 0;
        public int GetSpellId(int slot) => GameManager.CombatLoadout?.GetSpellId(slot) ?? PlayerCombatLoadoutSelection.k_EmptyItem;

        private void Awake()
        {
            _actor = GetComponent<CharacterActor3D>();
            _actor.CombatLoadout = this;
            if (Controls != null) { Controls.BindCombatLoadout(this); }
        }

        private void OnDestroy()
        {
            if (_actor == null || _actor.CombatLoadout != this) { return; }
            _actor.CombatLoadout = null;
            if (Controls != null) { Controls.BindCombatLoadout(null); }
        }

        private void OnEnable() => ObserveSaves();

        private void Start() => Synchronize();

        private void Update() => Synchronize();

        private TrailRenderer _trail;
        private Transform _focus;
        [SerializeField] private GameObject focusPrefab;
        private long _swing;

        private void LateUpdate()
        {
            WeaponOption weapon = _shownWeapon;
            if (weapon?.Visual == null || weapon.trailMaterial == null || _actor == null || !_actor.IsAlive)
            {
                HideWeaponEffects();
                return;
            }
            GameActionRuntime runtime = GameManager.Actions;
            ActionExecution action = default;
            bool attacking = runtime != null && runtime.Execution.GetPrimary(_actor.ObjectHash, out action)
                && runtime.TryGetAttackSettings(action.instanceId, out _);
            bool swing = attacking && action.phase == AnimationPhase.Active;
            bool charging = attacking && action.phase == AnimationPhase.Charging;
            bool focus = charging || (Controls != null && Controls.InWeaponStance);
            if (!swing && !focus) { HideWeaponEffects(); return; }

            if (_trail == null)
            {
                _trail = new GameObject("Weapon tip").AddComponent<TrailRenderer>();
                _trail.emitting = false;
                _trail.time = .14f;
                _trail.startWidth = .12f;
                _trail.endWidth = 0f;
                _trail.minVertexDistance = .025f;
                _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (focusPrefab != null)
                {
                    _focus = Instantiate(focusPrefab, _trail.transform).transform;
                    _focus.localPosition = Vector3.zero;
                }
            }
            if (_trail.transform.parent != weapon.Visual.transform)
            {
                _trail.transform.SetParent(weapon.Visual.transform, false);
                _trail.transform.localPosition = weapon.trailOffset;
                _trail.Clear();
            }
            if (_swing != action.instanceId)
            {
                _swing = action.instanceId;
                _trail.Clear();
            }
            _trail.sharedMaterial = weapon.trailMaterial;
            _trail.emitting = swing;
            if (_focus != null)
            {
                _focus.gameObject.SetActive(focus);
                _focus.localScale = Vector3.one * ((charging ? .23f : .15f) + .025f * Mathf.Sin(Time.time * 12f));
            }
        }

        private void HideWeaponEffects()
        {
            if (_trail != null) { _trail.emitting = false; }
            if (_focus != null) { _focus.gameObject.SetActive(false); }
        }

        private void OnDisable()
        {
            HideWeaponEffects();
            if (_saves != null) { _saves.Loaded -= OnSlotLoaded; }
            _saves = null;
            ActorRef equipmentOwner = _equipmentOwner;
            _equipmentOwner = default;
            _gripWeapon = null;
            _shouldResetGrip = false;
            if (_actor != null && _actor.AnimationController != null) { _actor.AnimationController.ClearStance(); }
            _weaponVisualOwner = default;
            _shownWeapon = null;
            _weaponVisualDeferredBy = 0;
            ApplyEquipment(equipmentOwner, null, null, null, GripMode.OneHanded);
            if (!_equipmentOwner.IsValid) { SynchronizeShieldVisual(default, null); }
        }

        public bool OwnsWeapon(int itemId) => FindWeapon(itemId) != null && Owns(itemId, ItemCategory.Weapon);
        public bool OwnsShield(int itemId) => FindShield(itemId) != null && Owns(itemId, ItemCategory.Shield);
        public bool OwnsCore(int itemId) => FindCore(itemId) != null && Owns(itemId, ItemCategory.Core);
        public bool OwnsSpell(int itemId) => FindSpell(itemId) != null && Owns(itemId, ItemCategory.PlayerMagic);
        public bool OwnsCooperation(int itemId) => FindCooperation(itemId) != null && Owns(itemId, ItemCategory.CompanionMagic);

        public bool TryEquipWeapon(int itemId)
        {
            if (!Synchronize() || !OwnsWeapon(itemId) || !GameManager.CombatLoadout.TryEquipWeapon(itemId)) { return false; }
            Synchronize();
            return true;
        }

        public bool TryEquipCore(int itemId)
        {
            if (!Synchronize() || (itemId != PlayerCombatLoadoutSelection.k_EmptyItem && !OwnsCore(itemId))
                || !GameManager.CombatLoadout.TryEquipCore(itemId)) { return false; }
            Synchronize();
            return true;
        }

        public bool TryAssignWeapon(int slot, int itemId)
        {
            if (!Synchronize() || !OwnsWeapon(itemId)) { return false; }
            int previous = CurrentWeaponId;
            if ((slot == ActiveWeaponSlot || itemId == previous) && IsEquipmentChangeLocked()) { return false; }
            if (!GameManager.CombatLoadout.TryAssignWeapon(slot, itemId)) { return false; }
            CompleteWeaponChange(previous);
            return true;
        }

        public bool TrySelectWeaponSlot(int slot)
        {
            if (!Synchronize() || !OwnsWeapon(GetWeaponId(slot)) || IsEquipmentChangeLocked()) { return false; }
            int previous = CurrentWeaponId;
            if (!GameManager.CombatLoadout.TrySelectWeaponSlot(slot)) { return false; }
            CompleteWeaponChange(previous);
            return true;
        }

        public bool TryClearWeaponSlot(int slot)
        {
            if (!Synchronize() || (slot == ActiveWeaponSlot && IsEquipmentChangeLocked())) { return false; }
            int previous = CurrentWeaponId;
            if (!GameManager.CombatLoadout.TryClearWeaponSlot(slot)) { return false; }
            CompleteWeaponChange(previous);
            return true;
        }

        public bool TryEquipShield(int itemId)
        {
            if (!Synchronize() || (itemId != PlayerCombatLoadoutSelection.k_EmptyItem && !OwnsShield(itemId))
                || IsEquipmentChangeLocked() || !GameManager.CombatLoadout.TryEquipShield(itemId)) { return false; }
            Synchronize();
            return true;
        }

        internal bool TrySwitchGrip(ActorRef owner)
        {
            if (!Synchronize() || _actor.Actor != owner || _gripWeapon == null || IsEquipmentChangeLocked()) { return false; }

            GripMode next = GameManager.Data.GetEquipmentStatus(owner.Hash).gripMode == GripMode.OneHanded
                ? GripMode.TwoHanded : GripMode.OneHanded;
            // 持ち方の変更は能力値の再導出を通し、両手持ちの攻撃力（STR 1.5 倍）を反映する。
            if (!GameManager.Equipment.Stats.SetGripMode(owner.Hash, next) || !isActiveAndEnabled || _actor.Actor != owner)
            {
                return false;
            }
            if (Controls != null) { Controls.ClearPendingWeaponInput(); }
            return Synchronize();
        }

        private bool IsEquipmentChangeLocked()
        {
            ActionExecutionSystem execution = GameManager.Actions?.Execution;
            if (execution == null) { return false; }
            const ActionGameplayFlags equipmentActions = ActionGameplayFlags.Attack | ActionGameplayFlags.Cast | ActionGameplayFlags.Guard;
            execution.CopyActive(_actor.Actor.Hash, _activeEquipmentActions);
            foreach (ActionExecution action in _activeEquipmentActions)
            {
                if (!action.definition.motionOnly && (action.definition.gameplay & equipmentActions) != 0) { return true; }
            }
            return false;
        }

        private void CompleteWeaponChange(int previous)
        {
            if (Controls != null && previous != CurrentWeaponId) { Controls.ClearLoadoutCombatInput(); }
            Synchronize();
        }

        public bool TryAssignSpell(int slot, int itemId)
        {
            if (!Synchronize() || !OwnsSpell(itemId)) { return false; }
            int previous = GetSpellId(ActiveSpellSlot);
            return CheckSelectedSpell(previous, GameManager.CombatLoadout.TryAssignSpell(slot, itemId));
        }

        public bool TrySelectSpellSlot(int slot)
        {
            if (!Synchronize()) { return false; }
            int previous = GetSpellId(ActiveSpellSlot);
            return CheckSelectedSpell(previous, GameManager.CombatLoadout.TrySelectSpellSlot(slot));
        }

        public bool TryClearSpell(int slot)
        {
            if (!Synchronize()) { return false; }
            int previous = GetSpellId(ActiveSpellSlot);
            return CheckSelectedSpell(previous, GameManager.CombatLoadout.TryClearSpell(slot));
        }

        private bool CheckSelectedSpell(int previous, bool accepted)
        {
            if (accepted && _appliedWeapon != null && _appliedWeapon.IsCatalyst && previous != GetSpellId(ActiveSpellSlot))
            {
                if (Controls != null) { Controls.ClearPendingSpellInput(); }
            }
            return accepted;
        }

        internal bool TryCycleCooperation()
        {
            if (!Synchronize() || !HasCooperationOptions) { return false; }
            int current = CurrentCooperationId;
            int start = -1;
            for (int i = 0; i < cooperationOptions.Length; i++)
            {
                if (cooperationOptions[i]?.ItemId == current) { start = i; break; }
            }
            for (int step = 1; step <= cooperationOptions.Length; step++)
            {
                CooperationOption option = cooperationOptions[(start + step) % cooperationOptions.Length];
                if (option != null && option.ItemId != current && OwnsCooperation(option.ItemId))
                {
                    return TryEquipCooperation(option.ItemId);
                }
            }
            return false;
        }

        public bool TryEquipCooperation(int itemId)
        {
            if (!Synchronize() || !OwnsCooperation(itemId)) { return false; }
            PlayerCombatLoadoutSelection selection = GameManager.CombatLoadout;
            int previous = selection.CooperationId;
            if (!selection.IsCooperationInitialized || !selection.TryEquipCooperation(itemId)) { return false; }
            if (Controls != null && previous != selection.CooperationId) { Controls.ClearPendingCooperation(); }
            return true;
        }

        public bool TrySetWarpDestination(CooperationWarpDestination destination)
        {
            if (!Synchronize() || !IsWarpCooperationEquipped) { return false; }
            PlayerCombatLoadoutSelection selection = GameManager.CombatLoadout;
            CooperationWarpDestination previous = selection.WarpDestination;
            if (!selection.TrySetWarpDestination(destination)) { return false; }
            if (Controls != null && previous != destination) { Controls.ClearPendingCooperation(); }
            return true;
        }

        internal bool TryResolveCooperation(out int itemId, out CooperationEffect effect)
        {
            itemId = PlayerCombatLoadoutSelection.k_EmptyItem;
            effect = default;
            PlayerCombatLoadoutSelection selection = GameManager.CombatLoadout;
            if (!isActiveAndEnabled || _actor == null || !_actor.IsAlive || selection == null || !HasCooperationOptions)
            {
                return false;
            }
            InitializeCooperation(selection);
            int equipped = selection.CooperationId;
            CooperationOption option = FindCooperation(equipped);
            if (option == null || !Owns(equipped, ItemCategory.CompanionMagic)) { return false; }
            itemId = equipped;
            effect = option.GetEffect(selection.WarpDestination);
            return true;
        }

        internal WeaponActions ResolveWeaponActions() => Synchronize() && _appliedWeapon != null
            ? _appliedWeapon.ResolveWeaponActions(_appliedCore, CurrentGrip) : default;

        internal AttackInfo ResolveWeaponAttack()
        {
            if (!Synchronize() || _gripWeapon == null) { return null; }
            return _gripWeapon.ResolveLight(_appliedCore, CurrentGrip);
        }

        internal JustGuardPresentation ResolveJustGuard(ref Vector3 position)
        {
            bool twoHanded = CurrentGrip == GripMode.TwoHanded;
            EquipmentDefinition equipment = twoHanded ? _appliedWeapon : _selectedShield;
            GameObject visual = twoHanded ? _shownWeapon?.Visual : _shownShield?.Visual;
            if (visual != null && visual.activeInHierarchy) { position = visual.transform.position; }
            return equipment != null ? equipment.JustGuard : default;
        }

        internal AttackInfo ResolveGuardAttack()
        {
            if (!Synchronize() || _appliedWeapon == null || !GameManager.Equipment.GetHolder(_actor.ObjectHash).HasShield
                || GameManager.Data.GetCombatValues(_actor.ObjectHash).guardStats.guardDirection == GuardDirection.None) { return null; }
            return _appliedWeapon.ResolveWeaponActions(_appliedCore, CurrentGrip).guardAttack;
        }

        internal AttackInfo ResolveTechnique(ActorRef owner)
        {
            if (!Synchronize() || _actor.Actor != owner || GameManager.Actors?.IsCurrent(owner) != true) { return null; }
            GripMode grip = CurrentGrip;
            if (grip == GripMode.OneHanded && !ReferenceEquals(GameManager.Equipment.GetHolder(owner.Hash).Shield, _selectedShield))
            {
                return null;
            }
            return SelectTechnique(_appliedWeapon, _appliedCore, grip, _selectedShield, FindShield(CurrentShieldId)?.Technique);
        }

        internal static AttackInfo SelectTechnique(EquipmentDefinition weapon, EquipmentDefinition core, GripMode grip,
            EquipmentDefinition shield, AttackInfo shieldTechnique)
        {
            if (grip == GripMode.TwoHanded || shield == null || shield.PreferWeaponTechnique)
            {
                return ResolveWeaponTechnique(weapon, core, grip);
            }
            return Has3DAttack(shieldTechnique) && shieldTechnique.equipmentSource == AttackEquipmentSource.Shield
                && MultiLockTargeting3D.GetRange(shieldTechnique) <= 0f ? shieldTechnique : null;
        }

        internal static AttackInfo ResolveWeaponTechnique(EquipmentDefinition weapon, EquipmentDefinition core, GripMode grip)
        {
            AttackInfo art = weapon != null ? weapon.ResolveWeaponActions(core, grip).technique : null;
            return art != null && art.attack3D.shape != AttackShape3D.None
                && art.equipmentSource != AttackEquipmentSource.Shield && MultiLockTargeting3D.GetRange(art) <= 0f ? art : null;
        }

        internal EquipmentDefinition ActiveWeapon => Synchronize() ? _appliedWeapon : null;
        internal int Intelligence => _actor != null && _actor.IsAlive ? GameManager.Data.GetAttributes(_actor.ObjectHash).intel : 0;

        internal AttackInfo ResolveSpellAttack()
        {
            if (ActiveWeapon == null || !_appliedWeapon.IsCatalyst) { return null; }
            int selected = GetSpellId(ActiveSpellSlot);
            return Owns(selected, ItemCategory.PlayerMagic) ? FindSpell(selected)?.Attack : null;
        }

        private void ObserveSaves()
        {
            SaveManager saves = GameManager.Saves;
            if (ReferenceEquals(saves, _saves)) { return; }
            if (_saves != null) { _saves.Loaded -= OnSlotLoaded; }
            _saves = saves;
            if (_saves != null) { _saves.Loaded += OnSlotLoaded; }
        }

        private void OnSlotLoaded(int _)
        {
            if (Controls != null)
            {
                Controls.ClearLoadoutCombatInput();
                Controls.ClearPendingCooperation();
            }
            _shouldResetGrip = true;
            Synchronize();
        }

        internal bool SynchronizeForRestore(ActorRef expected)
        {
            if (_actor == null || _actor.Actor != expected) { return false; }
            _shouldResetGrip = true;
            return Synchronize() && _equipmentOwner == expected;
        }

        private bool Synchronize()
        {
            if (!isActiveAndEnabled || _actor == null) { return false; }
            ActorRef owner = _actor.Actor;
            if (!owner.IsValid)
            {
                SynchronizeShieldVisual(default, null);
                return false;
            }
            if (!_actor.IsAlive || GameManager.CombatLoadout == null) { return false; }
            if ((GameManager.Data.GetFlags(owner.Hash).Feature & CharacterFeature.Player) == 0) { return false; }
            ObserveSaves();
            PlayerCombatLoadoutSelection selection = GameManager.CombatLoadout;
            if (!selection.IsInitialized) { AssignStartingLoadout(selection); }
            InitializeCooperation(selection);

            if (_equipmentOwner != owner)
            {
                _equipmentOwner = owner;
                _gripWeapon = null;
                _appliedWeapon = null;
                _appliedCore = null;
                _selectedShield = null;
            }
            int weaponId = selection.WeaponId;
            WeaponOption weapon = Owns(weaponId, ItemCategory.Weapon) ? FindWeapon(weaponId) : null;
            bool hasWeaponChanged = !ReferenceEquals(_gripWeapon, weapon);
            if (hasWeaponChanged)
            {
                _gripWeapon = weapon;
                _shouldResetGrip = true;
            }
            int coreId = selection.CoreId;
            EquipmentDefinition core = Owns(coreId, ItemCategory.Core) ? FindCore(coreId)?.Equipment : null;
            int shieldId = selection.ShieldId;
            GripMode grip = _shouldResetGrip ? GripMode.OneHanded : GameManager.Data.GetEquipmentStatus(owner.Hash).gripMode;
            ShieldOption selected = Owns(shieldId, ItemCategory.Shield) ? FindShield(shieldId) : null;
            ShieldOption shield = grip == GripMode.TwoHanded ? null : selected;
            if (Controls != null && (hasWeaponChanged || _appliedCore != core || !ReferenceEquals(_shownShield, shield)
                || (shield != null && _selectedShield != shield.Equipment)))
            {
                Controls.ClearPendingWeaponInput();
            }
            // 武器と同時に片手へ戻すときも、最終的に有効な盾を含めた上限だけで現在量を制限する。
            ApplyEquipment(owner, weapon?.Equipment, selected?.Equipment, core, grip);
            if (!isActiveAndEnabled || _actor.Actor != owner || !ReferenceEquals(_gripWeapon, weapon)
                || _selectedShield != selected?.Equipment || _appliedCore != core || CurrentGrip != grip
                || selection.WeaponId != weaponId || selection.ShieldId != shieldId || selection.CoreId != coreId)
            {
                return false;
            }
            _shouldResetGrip = false;
            SynchronizeWeaponVisual(owner, weapon);
            if (!isActiveAndEnabled || _actor.Actor != owner) { return false; }
            SynchronizeShieldVisual(owner, shield);
            if (!isActiveAndEnabled || _actor.Actor != owner) { return false; }
            if (!baseStance.IsEmpty && _actor.AnimationController != null && _weaponVisualDeferredBy == 0)
            {
                EquipmentStance3D stance = _shownWeapon?.Stance(grip) ?? default;
                if (_shownShield != null) { stance.Overlay(_shownShield.Stance); }
                _actor.AnimationController.ApplyStance(baseStance, stance);
            }
            return true;
        }

        private void SynchronizeWeaponVisual(ActorRef owner, WeaponOption weapon)
        {
            if (_weaponVisualOwner == owner)
            {
                if (ReferenceEquals(_shownWeapon, weapon))
                {
                    _weaponVisualDeferredBy = 0;
                    return;
                }
                // 持ち替え時の技が完了するか、新しい技に切り替わるまで旧武器を残す。
                if (GameManager.Actions?.Execution.GetPrimary(owner.Hash, out ActionExecution action) == true
                    && (action.definition.gameplay & (ActionGameplayFlags.Attack | ActionGameplayFlags.Cast)) != 0)
                {
                    if (_weaponVisualDeferredBy == 0) { _weaponVisualDeferredBy = action.instanceId; }
                    if (_weaponVisualDeferredBy == action.instanceId) { return; }
                }
            }

            _weaponVisualOwner = owner;
            _shownWeapon = weapon;
            _weaponVisualDeferredBy = 0;
            GameObject selected = weapon?.Visual;
            foreach (WeaponOption option in weapons)
            {
                GameObject visual = option?.Visual;
                if (visual == null || visual == gameObject || !visual.transform.IsChildOf(transform)) { continue; }
                bool visible = visual == selected;
                if (visual.activeSelf != visible) { visual.SetActive(visible); }
                if (_weaponVisualOwner != owner || !ReferenceEquals(_shownWeapon, weapon)) { return; }
            }
        }

        private void ApplyEquipment(ActorRef owner, EquipmentDefinition weapon, EquipmentDefinition shield,
            EquipmentDefinition core, GripMode grip)
        {
            EquipmentDefinition previousWeapon = _appliedWeapon;
            EquipmentDefinition previousShield = _selectedShield;
            EquipmentDefinition previousCore = _appliedCore;
            _appliedWeapon = weapon;
            _selectedShield = shield;
            _appliedCore = core;
            if (!owner.IsValid || GameManager.Actors?.IsCurrent(owner) != true) { return; }

            EquipmentStore store = GameManager.Equipment;
            IReadOnlyEquipmentHolder holder = store.GetHolder(owner.Hash);
            IEquippable nextWeapon = Resolve(weapon, previousWeapon, holder.Weapon);
            IEquippable nextShield = Resolve(shield, previousShield, holder.SelectedShield);
            IEquippable nextCore = Resolve(core, previousCore, holder.Core);
            if (ReferenceEquals(nextWeapon, holder.Weapon) && ReferenceEquals(nextShield, holder.SelectedShield)
                && ReferenceEquals(nextCore, holder.Core) && GameManager.Data.GetEquipmentStatus(owner.Hash).gripMode == grip)
            {
                return;
            }
            try { store.ApplyLoadout(owner.Hash, nextWeapon, nextShield, nextCore, grip); }
            catch
            {
                // 通知からの無効化に備えて先に保持した参照は、検証で枠が変わらなかったときだけ戻す。
                if (_equipmentOwner == owner && _appliedWeapon == weapon && _selectedShield == shield && _appliedCore == core
                    && (!ReferenceEquals(holder.Weapon, nextWeapon) || !ReferenceEquals(holder.SelectedShield, nextShield)
                        || !ReferenceEquals(holder.Core, nextCore)))
                {
                    _appliedWeapon = previousWeapon;
                    _selectedShield = previousShield;
                    _appliedCore = previousCore;
                }
                throw;
            }

            // 選択のない枠は、このコンポーネントが装着した品だけを外す。
            static IEquippable Resolve(EquipmentDefinition desired, EquipmentDefinition previous, IEquippable current)
                => desired != null ? desired : ReferenceEquals(previous, current) ? null : current;
        }

        private void SynchronizeShieldVisual(ActorRef owner, ShieldOption shield)
        {
            if (_shieldVisualSynchronized && _shieldVisualOwner == owner && ReferenceEquals(_shownShield, shield)) { return; }
            _shieldVisualSynchronized = true;
            _shieldVisualOwner = owner;
            _shownShield = shield;
            GameObject selected = shield?.Visual;
            foreach (ShieldOption option in Shields)
            {
                GameObject visual = option?.Visual;
                if (visual == null || visual == gameObject || !visual.transform.IsChildOf(transform)) { continue; }
                bool visible = visual == selected;
                if (visual.activeSelf != visible) { visual.SetActive(visible); }
                if (_shieldVisualOwner != owner || !ReferenceEquals(_shownShield, shield)) { return; }
            }
        }

        private void AssignStartingLoadout(PlayerCombatLoadoutSelection selection)
        {
            bool allGranted = true;
            foreach (WeaponOption option in weapons)
            {
                if (option?.StartingOwned == true && FindWeapon(option.ItemId) == option)
                {
                    allGranted &= selection.TryGrantStarter(option.ItemId, ItemCategory.Weapon);
                }
            }
            foreach (CoreOption option in cores)
            {
                if (option?.StartingOwned == true && FindCore(option.ItemId) == option)
                {
                    allGranted &= selection.TryGrantStarter(option.ItemId, ItemCategory.Core);
                }
            }
            foreach (SpellOption option in spells)
            {
                if (option?.StartingOwned == true && FindSpell(option.ItemId) == option)
                {
                    allGranted &= selection.TryGrantStarter(option.ItemId, ItemCategory.PlayerMagic);
                }
            }
            selection.ApplyStarterSelection(
                FindWeapon(startingWeaponId)?.ItemId ?? PlayerCombatLoadoutSelection.k_EmptyItem,
                FindCore(startingCoreId)?.ItemId ?? PlayerCombatLoadoutSelection.k_EmptyItem,
                FindSpell(startingSpellId)?.ItemId ?? PlayerCombatLoadoutSelection.k_EmptyItem,
                allGranted);
        }

        private void InitializeCooperation(PlayerCombatLoadoutSelection selection)
        {
            if (!HasCooperationOptions || selection.IsCooperationInitialized) { return; }
            InventoryManager inventory = GameManager.Inventory;
            if (inventory == null) { return; }
            int missingStarters = 0;
            foreach (CooperationOption option in cooperationOptions)
            {
                if (IsCooperationStarter(option) && !Owns(option.ItemId, ItemCategory.CompanionMagic))
                {
                    missingStarters++;
                }
            }
            if (missingStarters > InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount) { return; }
            foreach (CooperationOption option in cooperationOptions)
            {
                if (IsCooperationStarter(option) && !GrantStarter(option.ItemId, ItemCategory.CompanionMagic)) { return; }
            }
            if (!selection.TryInitializeCooperation()) { return; }
            if (FindCooperation(startingCooperationId) != null) { selection.TryEquipCooperation(startingCooperationId); }
        }

        private bool IsCooperationStarter(CooperationOption option) =>
            option?.StartingOwned == true && FindCooperation(option.ItemId) == option;

        private static bool Owns(int itemId, ItemCategory category) => itemId >= 0 && GameManager.Inventory?.GetCount(itemId, category) > 0;

        private static bool GrantStarter(int itemId, ItemCategory category) =>
            Owns(itemId, category) || GameManager.Inventory.Add(itemId, category, 1, 1) == 1;

        internal WeaponOption FindWeapon(int id)
        {
            WeaponOption option = FindUnique(weapons, id, static entry => entry.ItemId);
            return option != null && option.Equipment != null && option.Equipment.Slot == EquipSlot.Weapon
                && Has3DAttack(option.Attack) ? option : null;
        }

        internal CoreOption FindCore(int id)
        {
            CoreOption option = FindUnique(cores, id, static entry => entry.ItemId);
            return option != null && option.Equipment != null && option.Equipment.Slot == EquipSlot.Core ? option : null;
        }

        internal ShieldOption FindShield(int id)
        {
            ShieldOption option = FindUnique(shields, id, static entry => entry.ItemId);
            return option != null && option.Equipment != null && option.Equipment.Slot == EquipSlot.Shield ? option : null;
        }

        internal SpellOption FindSpell(int id)
        {
            SpellOption option = FindUnique(spells, id, static entry => entry.ItemId);
            return option != null && Has3DAttack(option.Attack) && option.Attack.category == AttackCategory.Magic ? option : null;
        }

        internal CooperationOption FindCooperation(int id)
        {
            if (!HasCooperationOptions) { return null; }
            CooperationOption option = FindUnique(cooperationOptions, id, static entry => entry.ItemId);
            return option != null && option.GetEffect().IsValid ? option : null;
        }

        private static bool Has3DAttack(AttackInfo attack) => attack != null && attack.attack3D.shape != AttackShape3D.None;

        private static T FindUnique<T>(T[] options, int id, Func<T, int> getId) where T : class
        {
            if (id < 0 || options == null) { return null; }
            T match = null;
            foreach (T option in options)
            {
                if (option == null || getId(option) != id) { continue; }
                if (match != null) { return null; }
                match = option;
            }
            return match;
        }
    }
}
