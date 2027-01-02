using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using CooperationEffect = Game.Runtime.PlayerCombatLoadout3D.CooperationEffect;
using CooperationEffectKind = Game.Runtime.PlayerCombatLoadout3D.CooperationEffectKind;
using CooperationPress = Game.Runtime.PlayerCharacterInput3D.CooperationPress;

namespace Game.Runtime
{
    /// <summary>3Dのシスターが騎士に追従し、戦術と連携を同じ行動実行へ渡す。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed partial class CompanionController3D : MonoBehaviour
    {
        [SerializeField] private CharacterActor3D knight;
        [SerializeField] private EncounterCombat3D groupCombat;
        [SerializeField] private CompanionAIConfig tactics;
        [SerializeField, Tooltip("モード遷移の条件を固定して決定表で判断する。手動指定と号令はどちらの方式でも優先する。")]
        private bool useDecisionTable;
        [SerializeField, Tooltip("遠征スロットに確定戦術を保存する仲間の固定ID。空欄の仲間は配置設定を使います。")]
        private string persistentAiId;
        [SerializeField] private AttackInfo[] attacks = Array.Empty<AttackInfo>();
        [Serializable]
        private struct SavedAttackReplacement
        {
            public string previousId;
            public AttackInfo replacement;
        }
        [SerializeField, Tooltip("この仲間の保存済み戦術だけで、旧技の固定IDを装備中の後継技に読み替える。")]
        private SavedAttackReplacement[] savedAttackReplacements = Array.Empty<SavedAttackReplacement>();
        [SerializeField, Tooltip("戦術の「爆発物を撃つ」で使う直進の単発弾。")]
        private AttackInfo explosiveShot;
        [SerializeField, Tooltip("個別戦術で狙える同じシーンの爆発物。")]
        private ExplosiveProp3D[] explosiveProps;
        [SerializeField, Min(0.1f)] private float followDistance = 2.2f;
        [SerializeField, Min(0.1f)] private float sightRange = 15f;
        [SerializeField] private LayerMask obstructionLayers = 1;
        [SerializeField, Min(0.1f)] private float cooperationRange = 6f;
        [SerializeField, Min(0.05f)] private float cooperationDuration = 0.35f;
        [SerializeField, Min(1)] private int cooperationMpCost = 12;
        [SerializeField, Min(0f)] private float cooperationCooldown = 8f;
        [SerializeField, Min(0.1f)] private float wardDuration = 2f;
        [SerializeField, Range(0f, 1f)] private float wardDefense = 0.4f;
        [SerializeField, Min(0)] private int initialReserveMp = 175;
        [SerializeField] private CompanionMpSettings mpSettings = new CompanionMpSettings
        {
            baseRecoveryRate = 2f, mpRecoverActionRate = 4f, vanishRecoveryMultiplier = 1.2f, maxReserveMp = 175,
            exhaustedReturnRatio = 0.1f,
        };
        [SerializeField] private GameObject presentation;

        private readonly Dictionary<int, CoopCooldownTracker> _cooperationCooldowns = new();
        private CharacterActor3D _actor;
        private ActorRef _owner;
        private GameActionRuntime _actions;
        private CompanionMpManager _mp;
        private CompanionTactics3D _tactics;
        private CompanionAIConfig _authoredTactics;
        private SaveManager _observedAISaves;
        private SisterProgression _blessing;
        internal bool IsExpeditionSister => persistentAiId == "expedition.sister";
        private SaveManager _appliedAISaves;
        private ulong _aiLoadRevision;
        private ExpeditionSummonDeployment3D _deployment;
        private IDisposable _actorRemoved;
        private IDisposable _areaTransition;
        private bool _groupWasDriving;
        private bool _hasConfirmedTactics;
        [SerializeField, Tooltip("無料・MP消費の連携中にシスターの身体で再生するクリップ。")]
        private AnimationClip cooperationCastPose;

        private int _freeCast;
        private int _paidCast;
        private long _cast;
        private Vector3? _firePoint;

        internal bool UsesFireAim => TryResolveCooperation(out _, out CooperationEffect effect)
            && effect.Kind == CooperationEffectKind.Fireball;

        private void FinishFireCast(ActionExecutionEvent change)
        {
            if (!_firePoint.HasValue || change.execution.instanceId != _cast
                || change.kind is not (ActionSignalKind.Completed or ActionSignalKind.Interrupted)) { return; }
            Vector3 point = _firePoint.Value;
            _firePoint = null;
            if (change.kind == ActionSignalKind.Completed && _actor != null && _actor.Actor == _owner
                && _actor.IsAlive && !_mp.IsVanished && GameManager.Projectiles3D != null)
            {
                GameManager.Projectiles3D.LaunchCooperationFire(_actor, point, _cast);
            }
        }

        private bool _startingCooperation;
        private readonly CoopWarpLanding3D _warpLanding = new();
        private bool _vanishPresentation;
        private bool _bodyBeforeVanish;
        private bool _presentationBeforeVanish;

        internal ActorRef Caster => _actor != null ? _actor.Actor : default;
        internal CompanionMpManager Mp => _owner == Caster ? _mp : null;
        public bool IsCooperating => _actor != null && _actor.Actor == _owner && _cast != 0
            && _actions.Execution.TryGetInstance(_cast, out _);
        public int ActiveModeIndex => _tactics?.ActiveModeIndex ?? 0;
        public ModeDecisionInput SaveLastModeInput() => _tactics?.DecisionTable?.SaveLastInput();
        public bool ModeDecisionTimedOut => _tactics?.DecisionTable?.TimedOut == true;
        public float CooperationCooldownRemaining
        {
            get
            {
                PlayerCombatLoadout3D loadout = knight != null ? knight.CombatLoadout : null;
                int id = loadout != null && loadout.HasCooperationOptions
                    ? loadout.CurrentCooperationId : PlayerCombatLoadoutSelection.k_EmptyItem;
                return _cooperationCooldowns.TryGetValue(id, out CoopCooldownTracker cooldown)
                    ? cooldown.GetRemaining(Time.fixedTime) : 0f;
            }
        }
        public IReadOnlyList<AttackInfo> AvailableAttacks => attacks;
        internal bool HasExplosiveTacticSetup => explosiveShot != null && explosiveProps is { Length: > 0 };

        private void Awake()
        {
            _actor = GetComponent<CharacterActor3D>();
            tactics = AIConfigurationCopy.Clone(tactics);
            _authoredTactics = tactics;
            _deployment = GetComponent<ExpeditionSummonDeployment3D>();
            GetComponent<DamageReceiver>().BindCompanion(this);
        }

        private void OnEnable() => SynchronizeSavedAIConfig();

        private void Start() => SynchronizeSavedAIConfig();

        private void OnDisable()
        {
            UnbindAISettingsSave();
            InterruptFocus();
            if (gameObject.activeInHierarchy && _owner.IsValid && _actor != null && _actor.Actor == _owner
                && ReferenceEquals(_actions, GameManager.Actions))
            {
                // AIだけを止めても、同じ個体のMPと消滅表示は維持する。
                _actions.ReleaseHeldInputs(_owner.Hash);
                return;
            }
            ReleaseActor();
        }

        private void OnDestroy() => ReleaseActor();

        internal CompanionMpManager GetDamageBarrier(ActorRef target) =>
            _actor != null && _actor.Actor == target && BindActor() ? _mp : null;

        internal CharacterActor3D Knight => knight;

        internal CompanionMpManager GetRestorableReserve(CharacterActor3D player)
        {
            if (!isActiveAndEnabled || player != knight || player.gameObject.scene != gameObject.scene
                || _actor == null || !_actor.IsAlive || !_actor.Body.enabled || _owner != _actor.Actor
                || _mp == null || _mp.IsVanished || _mp.ReserveMp >= _mp.MaxReserveMp) { return null; }
            CharacterFlags flags = GameManager.Data.GetFlags(_owner.Hash);
            return (flags.Feature & CharacterFeature.Companion) != 0
                && (flags.Belong & GameManager.Data.GetFlags(player.Actor.Hash).Belong & CharacterBelong.Ally) != 0 ? _mp : null;
        }

        internal float FollowDistance => followDistance;

        public CompanionAIConfig GetAIConfig() => CaptureAIConfig(tactics);

        public void SetAIConfig(CompanionAIConfig config) => ApplyAIConfig(config, confirmed: true);

        private void ApplyAIConfig(CompanionAIConfig config, bool confirmed)
        {
            _hasConfirmedTactics = confirmed && config.modes is { Length: > 0 };
            tactics = CaptureAIConfig(config);
            _tactics?.SetConfig(tactics);
        }

        internal bool TryActivateTacticShortcut(CharacterActor3D requester, int direction)
        {
            if (direction < 0 || requester != knight || knight == null || knight.gameObject.scene != gameObject.scene
                || !isActiveAndEnabled || !BindActor() || tactics.shortcutModeBindings == null
                || direction >= tactics.shortcutModeBindings.Length) { return false; }
            int index = tactics.shortcutModeBindings[direction];
            if (index < 0 || index >= (tactics.modes?.Length ?? 0)) { return false; }
            if (!GameManager.Data.GetFlags(_owner.Hash).IsVanished)
            {
                _tactics.SetManualMode(tactics.modes[index].decisionModeId, tactics.manualOverrideTimeoutSeconds);
            }
            return true;
        }

        /// <summary>最後に戦術プリセットを切り替えた時刻（Time.timeAsDouble）と、知らせる文言。HUD が短く表示する。</summary>
        internal (double time, string text)? TacticPresetNotice { get; private set; }

        /// <summary>
        /// 保存済みの戦術プリセットを前後へ切り替え、確定戦術として反映する。
        /// 反映は <see cref="ConfirmAIConfig"/> と同じ経路で、号令中や行動の途中なら区切りまで待つ。
        /// </summary>
        internal bool TryStepTacticPreset(CharacterActor3D requester, int step)
        {
            if (step == 0 || requester != knight || knight == null || knight.gameObject.scene != gameObject.scene
                || !isActiveAndEnabled || string.IsNullOrWhiteSpace(persistentAiId)) { return false; }
            ExpeditionCompanionAISettings settings = GameManager.CompanionAISettings;
            if (settings == null) { return false; }
            if (!settings.TrySelectAdjacentPreset(persistentAiId, step, out CompanionAIConfig selected))
            {
                TacticPresetNotice = (Time.timeAsDouble, settings.Tactics.Count == 0
                    ? "保存した戦術がありません" : "ほかに切り替えられる戦術がありません");
                return false;
            }
            ConfirmAIConfig(selected);
            string name = string.IsNullOrEmpty(selected.configName) ? "(無名)" : selected.configName;
            TacticPresetNotice = (Time.timeAsDouble, $"戦術　{name}");
            return true;
        }

        internal bool TryResolveExplorationMode(string modeId, out int index)
        {
            index = -1;
            if (string.IsNullOrWhiteSpace(modeId) || tactics.modes == null) { return false; }
            for (int i = 0; i < tactics.modes.Length; i++)
            {
                if (!string.Equals(tactics.modes[i].modeId, modeId, System.StringComparison.Ordinal)) { continue; }
                if (index >= 0) { return false; }
                index = i;
            }
            return index >= 0;
        }

        internal void ConfirmAIConfig(CompanionAIConfig config)
        {
            CompanionAIConfig captured = CaptureAIConfig(config);
            GameManager.CompanionAISettings?.SetConfirmed(persistentAiId, captured);
            SetAIConfig(captured);
        }

        private CompanionAIConfig CaptureAIConfig(CompanionAIConfig config)
        {
            CompanionAIConfig captured = AIConfigurationCopy.Clone(config);
            if (captured.modes == null || attacks == null) { return captured; }
            string[] definitionIds = null;
            foreach (AIMode mode in captured.modes)
            {
                ActionSlot[] slots = mode.actions;
                if (slots == null) { continue; }
                for (int i = 0; i < slots.Length; i++)
                {
                    ref ActionSlot slot = ref slots[i];
                    if (slot.execType is not (ActionExecType.Attack or ActionExecType.Cast)) { continue; }
                    if (!string.IsNullOrEmpty(slot.actionDefinitionId))
                    {
                        foreach (SavedAttackReplacement alias in savedAttackReplacements)
                        {
                            if (alias.previousId != slot.actionDefinitionId || alias.replacement == null) { continue; }
                            definitionIds ??= Array.ConvertAll(attacks, attack => attack != null ? attack.PersistentId : null);
                            string next = alias.replacement.PersistentId;
                            if (Array.IndexOf(definitionIds, slot.actionDefinitionId) < 0 && !string.IsNullOrEmpty(next)
                                && ActionDefinitionReference.Resolve(next, -1, definitionIds, out int mapped) == ActionDispatchStatus.Accepted)
                            {
                                slot.actionDefinitionId = next;
                                slot.paramId = mapped;
                            }
                            break;
                        }
                        continue;
                    }
                    if ((uint)slot.paramId >= (uint)attacks.Length) { continue; }
                    definitionIds ??= Array.ConvertAll(attacks, attack => attack != null ? attack.PersistentId : null);
                    string definitionId = definitionIds[slot.paramId];
                    if (!string.IsNullOrEmpty(definitionId)
                        && ActionDefinitionReference.Resolve(definitionId, slot.paramId, definitionIds, out _) == ActionDispatchStatus.Accepted)
                    {
                        slot.actionDefinitionId = definitionId;
                    }
                }
            }
            return captured;
        }

        internal void SynchronizeSavedAIConfig()
        {
            if (!isActiveAndEnabled || string.IsNullOrWhiteSpace(persistentAiId)) { return; }
            SaveManager saves = GameManager.Saves;
            ExpeditionCompanionAISettings settings = GameManager.CompanionAISettings;
            if (saves == null || settings == null) { return; }
            if (!ReferenceEquals(_observedAISaves, saves))
            {
                UnbindAISettingsSave();
                _observedAISaves = saves;
                saves.Loaded += OnAISettingsLoaded;
                if (IsExpeditionSister)
                {
                    _blessing = GameManager.SisterProgression;
                    _blessing.Advanced += ApplyBlessing;
                }
            }
            if (ReferenceEquals(_appliedAISaves, saves) && _aiLoadRevision == saves.LoadRevision) { return; }

            bool confirmed = settings.TryGetConfirmed(persistentAiId, out CompanionAIConfig saved);
            ApplyAIConfig(confirmed ? saved : _authoredTactics, confirmed);
            _appliedAISaves = saves;
            _aiLoadRevision = saves.LoadRevision;
            ApplyBlessing();
        }

        private void ApplyBlessing()
        {
            if (_blessing == null || _blessing != GameManager.SisterProgression || !Caster.IsValid) { return; }
            int hash = Caster.Hash;
            CharacterGrowth growth = GameManager.Data.GetGrowth(hash);
            if (growth.isSister && growth.level == _blessing.Level) { return; }
            growth.isSister = true;
            growth.level = _blessing.Level;
            GameManager.Instance.ApplyCharacterGrowth(hash, growth);
        }

        private void OnAISettingsLoaded(int _) => SynchronizeSavedAIConfig();

        private void UnbindAISettingsSave()
        {
            if (_observedAISaves != null) { _observedAISaves.Loaded -= OnAISettingsLoaded; }
            if (_blessing != null) { _blessing.Advanced -= ApplyBlessing; }
            _blessing = null;
            _observedAISaves = null;
        }

        public static bool SupportsAIAction(ActionSlot slot) => CompanionTactics3D.Supports(ActionCommand.FromLegacySlot(slot).kind);

        public bool TryCooperate(CharacterActor3D requester)
        {
            if (requester == null || requester != knight) { return false; }
            PlayerCharacterInput3D input = requester.PlayerControls;
            return TryCooperate(requester, input != null ? input.CaptureCooperationPress(this) : default);
        }

        internal bool TryCooperate(CharacterActor3D requester, in CooperationPress press)
        {
            if (_startingCooperation) { return false; }
            _startingCooperation = true;
            try { return StartCooperation(requester, press); }
            finally { _startingCooperation = false; }
        }

        private bool StartCooperation(CharacterActor3D requester, in CooperationPress press)
        {
            if (!isActiveAndEnabled || requester != knight || !BindActor() || IsCooperating
                || !CanSupport(requester, out ActorRef target)) { return false; }

            ActorRef source = _owner;
            GameActionRuntime actions = _actions;
            if (!TryResolveCooperation(out int cooperationId, out CooperationEffect effect)
                || !IsCurrentCooperationSource(source, actions) || requester == null || requester.Actor != target
                || !press.IsCurrent(source, target)) { return false; }
            PlayerCombatLoadoutSelection settings = GameManager.CombatLoadout;
            ulong revision = settings?.CooperationSettingsRevision ?? 0;
            bool fire = effect.Kind == CooperationEffectKind.Fireball;
            if (fire && (!press.Point.HasValue || GameManager.Projectiles3D == null)) { return false; }
            int count = !fire && cooperationId >= 0 ? settings?.CooperationStepCount ?? 0 : 0;
            int stepIndex = count > 0 && revision == _comboRevision && Time.fixedTime <= _comboUntil ? _nextComboStep : 0;
            var selected = SelectCooperationTarget(requester, effect, press, settings, count, stepIndex);
            if (!CanApplyCooperation(requester, selected, effect)) { return false; }
            ActorRef selectedRef = selected.Actor;
            bool warp = effect.Kind == CooperationEffectKind.Warp;
            if (!_cooperationCooldowns.TryGetValue(cooperationId, out CoopCooldownTracker cooldown))
            {
                cooldown = new CoopCooldownTracker();
                _cooperationCooldowns.Add(cooperationId, cooldown);
            }

            float now = Time.fixedTime;
            int availableMp = Mathf.FloorToInt(_mp.CurrentMp);
            bool free = stepIndex > 0 || cooldown.IsCooldownReady(now);
            if (!free && availableMp < cooperationMpCost) { return false; }
            if (!actions.Execution.TryStart(new ActionRequest
            {
                ownerHash = source.Hash, ownerRef = source,
                targetHash = warp ? target.Hash : selectedRef.Hash, targetRef = warp ? target : selectedRef,
                // ワープのMPは開始通知後、着地が成功してから精算する。
                definitionId = free || warp ? _freeCast : _paidCast, speedMultiplier = 1f,
            }, out long cast)) { return false; }

            if (warp && requester != null && requester.Actor == target && requester.Motor.HasPendingPlayerJump
                && IsCurrentCast(actions, cast, source, requester, target, press)
                && (free || _mp.CurrentMp >= cooperationMpCost) && CanSupport(requester, out _)
                && IsEquippedWarp(cooperationId, effect.WarpDestination)
                && IsCurrentCooperationTarget(requester, selected, selectedRef, effect, press, settings, revision, count, stepIndex)
                && CanApplyCooperation(requester, selected, effect))
            {
                // ジャンプの終了通知が入力・個体・足場を変えることがある。配置の前に通知を済ませる。
                requester.Motor.FinishPlayerJump();
            }
            if (!IsCurrentCast(actions, cast, source, requester, target, press)
                || !IsCurrentCooperationTarget(requester, selected, selectedRef, effect, press, settings, revision, count, stepIndex)
                || (!warp && (!CanSupport(requester, out _) || !CanApplyCooperation(requester, selected, effect))))
            {
                actions.Execution.Cancel(cast, force: true);
                return false;
            }
            _cast = cast;
            bool applied;
            if (fire)
            {
                _firePoint = press.Point;
                applied = true;
            }
            else if (warp)
            {
                availableMp = Mathf.FloorToInt(_mp.CurrentMp);
                applied = (free || availableMp >= cooperationMpCost) && CanSupport(requester, out _)
                    && IsEquippedWarp(cooperationId, effect.WarpDestination)
                    && _warpLanding.TryWarp(requester, selected, selected != _actor);
            }
            else
            {
                applied = effect.Kind == CooperationEffectKind.ReflectionShield
                    ? ProjectileReflectionShield3D.TryActivate(_actor, selected, effect.ShieldDuration, effect.ShieldRadius)
                    : GameManager.StatusEffects.Apply(selectedRef.Hash, effect.Status, source.Hash);
            }
            if (!applied)
            {
                if (_cast == cast) { _cast = 0; }
                actions.Execution.Cancel(cast, force: true);
                return false;
            }
            InterruptFocus();
            CoopCooldownTracker.ActivationResult payment = stepIndex == 0
                ? cooldown.TryActivate(now, cooperationMpCost, availableMp, cooperationCooldown) : default;
            if (count > 0)
            {
                _comboRevision = revision;
                _nextComboStep = (stepIndex + 1) % count;
                _comboUntil = now + cooperationDuration + cooperationComboInputWindow;
            }
            if (warp && payment.mpConsumed > 0) { _mp.ConsumeMp(payment.mpConsumed); }
            return true;
        }

        private bool IsCurrentCast(GameActionRuntime actions, long cast, ActorRef source,
            CharacterActor3D requester, ActorRef target, in CooperationPress press)
            => this != null && isActiveAndEnabled && IsCurrentCooperationSource(source, actions)
                && requester != null && requester == knight && requester.Actor == target && requester.IsAlive
                && actions.Execution.CanApplyExecutionEffects(cast) && press.IsCurrent(source, target);

        private bool IsEquippedWarp(int expectedId, CooperationWarpDestination destination)
            => TryResolveCooperation(out int equipped, out CooperationEffect current) && equipped == expectedId
                && current.Kind == CooperationEffectKind.Warp && current.WarpDestination == destination;

        private bool CanApplyCooperation(CharacterActor3D requester, CharacterActor3D selected, in CooperationEffect effect)
        {
            if (selected == null || !selected.IsAlive) { return false; }
            if (effect.Kind == CooperationEffectKind.Fireball) { return true; }
            if (effect.Kind == CooperationEffectKind.Warp)
            {
                return _warpLanding.TryFind(requester, selected, selected != _actor, out _);
            }
            return effect.Kind == CooperationEffectKind.ReflectionShield
                ? ProjectileReflectionShield3D.CanActivate(_actor, selected, effect.ShieldDuration, effect.ShieldRadius)
                : !GameManager.Data.GetStatusDefense(selected.Actor.Hash).Resolve(effect.Status.effect).immune;
        }

        private bool TryResolveCooperation(out int id, out CooperationEffect effect)
        {
            PlayerCombatLoadout3D loadout = knight != null ? knight.CombatLoadout : null;
            if (loadout != null && loadout.HasCooperationOptions)
            {
                if (loadout.TryResolveCooperation(out id, out effect)) { return true; }
                if (GameManager.CombatLoadout?.IsCooperationInitialized != false) { return false; }
            }

            id = PlayerCombatLoadoutSelection.k_EmptyItem;
            StatusEffectInfo ward = new StatusEffectInfo
            {
                effect = StatusEffectId.DefenseUp, modifier = wardDefense, duration = wardDuration, maxStack = 1,
            };
            effect = new CooperationEffect(CooperationEffectKind.StatusEffect, ward, 0f, 0f);
            return true;
        }

        private bool IsCurrentCooperationSource(ActorRef source, GameActionRuntime actions)
            => _owner == source && _actor != null && _actor.Actor == source
                && ReferenceEquals(_actions, actions) && ReferenceEquals(GameManager.Actions, actions);

        private bool CanSupport(CharacterActor3D requester, out ActorRef target)
        {
            target = requester != null ? requester.Actor : default;
            if (!target.IsValid || !requester.IsAlive || !requester.Body.enabled || !_actor.Body.enabled
                || requester.gameObject.scene != gameObject.scene) { return false; }
            CharacterFlags owner = GameManager.Data.GetFlags(_owner.Hash);
            CharacterFlags player = GameManager.Data.GetFlags(target.Hash);
            return !owner.IsVanished && !player.IsVanished && (owner.Feature & CharacterFeature.Companion) != 0
                && (player.Feature & CharacterFeature.Player) != 0 && (owner.Belong & player.Belong & CharacterBelong.Ally) != 0
                && CompanionTactics3D.CanSee(_actor, requester, cooperationRange, obstructionLayers);
        }

        internal void InterruptFocus() => _tactics?.InterruptFocus();

        private void FixedUpdate()
        {
            if (!BindActor()) { return; }
            float delta = Time.fixedDeltaTime;
            bool groupDriving = groupCombat != null && groupCombat.Drives(_actor);
            if (_mp.IsRecovering && (!CompanionTactics3D.CanPray || groupDriving != _groupWasDriving || IsCooperating
                || GameManager.Data.GetStatusEffects(_owner.Hash).BlocksActions || _actions.IsMovementBlocked(_owner.Hash)
                || _actions.Execution.GetPrimary(_owner.Hash, out _))) { InterruptFocus(); }
            _mp.Tick(delta);
            if (!_mp.IsRecovering) { InterruptFocus(); }
            if (groupDriving && !_groupWasDriving)
            {
                HandOffLeverJump(groupCombat);
                _tactics.Stop();
            }
            _groupWasDriving = groupDriving;
            if (groupDriving)
            {
                // 行動は遭遇側に任せる。怯み・号令・連携で戦術評価が止まっても提案の期限は進める。
                _tactics.AdvanceModeClock();
                StopLever();
                return;
            }
            if (_mp.IsVanished || _actor.Motor.IsFinishingEncounterJump)
            {
                StopLever();
                _tactics.AdvanceModeClock();
                return;
            }

            bool canChangeMode = !IsCooperating && !GameManager.Data.GetStatusEffects(_owner.Hash).BlocksActions;
            bool movementBlocked = !canChangeMode || _actions.IsMovementBlocked(_owner.Hash);
            float rallyDistance = 0f;
            bool rally = _deployment != null && _deployment.TryGetSisterRally(_actor, knight, movementBlocked, out rallyDistance);
            if (rally) { InterruptFocus(); StopLever(); }
            if (TryContinueLeverJump(movementBlocked, delta))
            {
                _tactics.AdvanceModeClock();
                return;
            }
            int orderMode = 0;
            long modeAttempt = _deployment != null && _deployment.ActiveExplorationOrder == BroadcastAction.ModeSync
                ? _deployment.GetSisterModeSync(_actor, out orderMode) : 0;

            // レバーへ向かう間は、次の行動で上書きしないよう行動の評価を止める。
            bool operatingLever = _tactics.CurrentLever != null;
            bool modeAccepted = _tactics.Evaluate(delta, modeAttempt, orderMode, canChangeMode,
                evaluateActions: !movementBlocked && !rally && !operatingLever, evaluateAutonomous: !rally);
            if (modeAttempt != 0 && _deployment != null) { _deployment.ReportSisterModeSync(_actor, modeAttempt, modeAccepted); }
            if (TryContinueDodge(delta)) { return; }
            if (movementBlocked)
            {
                _actor.Motor.Simulate(Vector3.zero, false, delta);
                return;
            }

            if (rally)
            {
                _actor.Motor.Simulate(CompanionTactics3D.FollowDirection(_actor, knight, rallyDistance), false, delta);
                return;
            }

            if (TryDriveLever(delta)) { return; }
            Vector3 direction = _tactics.TryGetMovement(out Vector3 commanded) ? commanded
                : CompanionTactics3D.FollowKnight(_actor, knight, followDistance, _actor.Motor.GroundLayers, obstructionLayers);
            _actor.Motor.Simulate(_actions.IsMovementBlocked(_owner.Hash) ? Vector3.zero : direction, false, delta);
        }

        internal bool TryContinueDodge(float delta)
        {
            if (!isActiveAndEnabled || _tactics == null || _mp.IsVanished
                || !_tactics.TryGetDodgeVelocity(out Vector3 velocity)) { return false; }
            _actor.Motor.SimulateVelocityStep(velocity, delta);
            return true;
        }

        // 集団戦では遭遇側だけが移動を進める。未編集のシスターには従来の隊列判断を使う。
        internal bool TryDriveEncounterTactics(EncounterCombat3D encounter, float delta)
        {
            if (!_hasConfirmedTactics || !_groupWasDriving || groupCombat != encounter
                || !isActiveAndEnabled || !BindActor() || _mp.IsVanished || IsCooperating) { return false; }

            _tactics.EvaluateEncounter(encounter, delta);
            if (_tactics == null || !encounter.Drives(_actor) || TryContinueDodge(delta)) { return true; }
            Vector3 direction = _tactics.TryGetMovement(out Vector3 commanded) ? commanded
                : CompanionTactics3D.FollowDirection(_actor, knight, followDistance);
            _actor.Motor.SimulateFixedStep(_actions.IsMovementBlocked(_owner.Hash) ? Vector3.zero : direction, false, delta);
            return true;
        }

        private bool BindActor()
        {
            ActorRef actor = _actor.Actor;
            if (_owner == actor && actor.IsValid && _actor.IsAlive && ReferenceEquals(_actions, GameManager.Actions))
            {
                _tactics.SetDecisionTable(useDecisionTable);
                return true;
            }
            ReleaseActor();
            if (!actor.IsValid || !_actor.IsAlive || GameManager.Actions == null) { return false; }
            SynchronizeSavedAIConfig();
            _owner = actor;
            _actions = GameManager.Actions;
            ApplyBlessing();
            ExpeditionCompanionReserve reserve = IsExpeditionSister ? GameManager.CompanionReserve : null;
            _mp = new CompanionMpManager(new SoAExecutionWorld(GameManager.Data), actor.Hash, initialReserveMp, mpSettings, reserve, _blessing);
            if (reserve != null) { _areaTransition = GameManager.Events.OnAreaTransition.Subscribe(OnAreaTransition); }
            _mp.OnVanish += OnVanish;
            _mp.OnReturn += RestorePresentation;
            // 遠征の旧戦術に残る仕掛けの操作は実行せず、次のルールを判定する。専用試験シーンは #709 で整理する。
            _tactics = IsExpeditionSister
                ? new CompanionTactics3D(_actor, knight, _actions, attacks, sightRange, obstructionLayers, followDistance, mp: _mp)
                : new CompanionTactics3D(_actor, knight, _actions, attacks, sightRange, obstructionLayers,
                    followDistance, explosiveShot, explosiveProps, levers, _mp);
            _tactics.SetDecisionTable(useDecisionTable);
            _tactics.SetConfig(tactics);
            _actions.Execution.Changed += FinishFireCast;
            _freeCast = _actions.RegisterCooperationCast(CastDefinition(0), cooperationCastPose);
            _paidCast = _actions.RegisterCooperationCast(CastDefinition(cooperationMpCost), cooperationCastPose);
            _actorRemoved = GameManager.Events.OnCharacterRemoved.Subscribe(OnActorRemoved);
            if (_mp.IsVanished) { OnVanish(); }
            return true;
        }

        private void OnAreaTransition((string fromAreaId, string toAreaId) change)
        {
            // タイトルからの復元では補給しない。探索区画から野営地へ戻った時だけ満たす。
            LevelStreamingOrchestrator streaming = GameManager.LevelStreaming?.Orchestrator;
            if (streaming != null && change.toAreaId == streaming.PersistentScene
                && !string.IsNullOrEmpty(change.fromAreaId) && change.fromAreaId != change.toAreaId)
            {
                _mp.RestoreReserveMp(_mp.MaxReserveMp);
            }
        }

        private void OnActorRemoved(int hash)
        {
            if (_owner.Hash == hash && GameManager.Actors?.IsCurrent(_owner) != true) { ReleaseActor(); }
        }

        private ActionDefinitionData CastDefinition(int cost) => new ActionDefinitionData
        {
            resources = ActionResources.Hands | ActionResources.HorizontalMovement | ActionResources.Facing,
            priority = 15, mpCost = cost, cancelPoint = -1f, cancelAfter = -1f,
            endMode = ActionEndMode.Timed, durationMode = ActionDurationMode.Fixed, duration = cooperationDuration,
            actState = ActState.AttackPrep, gameplay = ActionGameplayFlags.Cast,
        };

        private void OnVanish()
        {
            InterruptFocus();
            if (_vanishPresentation) { return; }
            ActorRef owner = _owner;
            GameActionRuntime actions = _actions;
            _vanishPresentation = true;
            _bodyBeforeVanish = _actor.Body.enabled;
            _actor.Body.enabled = false;
            GameManager.SampleCharacterSpatial(_actor);
            if (presentation != null)
            {
                _presentationBeforeVanish = presentation.activeSelf;
                presentation.SetActive(false);
            }
            // 受理済みの魔法・連携は共有実行に任せ、保持入力だけを解除する。
            if (_owner == owner && _actor != null && _actor.Actor == owner && ReferenceEquals(_actions, actions))
            {
                actions.ReleaseHeldInputs(owner.Hash);
            }
        }

        private void RestorePresentation()
        {
            if (!_vanishPresentation) { return; }
            _vanishPresentation = false;
            if (_actor != null && _actor.Body != null)
            {
                _actor.Body.enabled = _bodyBeforeVanish;
                GameManager.SampleCharacterSpatial(_actor);
            }
            if (presentation != null) { presentation.SetActive(_presentationBeforeVanish); }
        }

        private void CancelCast()
        {
            if (_cast != 0) { _actions.Execution.Cancel(_cast, force: true); }
            _cast = 0;
            _firePoint = null;
        }

        private void ReleaseActor()
        {
            _areaTransition?.Dispose();
            _areaTransition = null;
            _actorRemoved?.Dispose();
            _actorRemoved = null;
            RestorePresentation();
            _tactics?.Dispose();
            _tactics = null;
            _mp?.Dispose();
            _mp = null;
            if (_actions != null)
            {
                CancelCast();
                _actions.Execution.Changed -= FinishFireCast;
                _actions.UnregisterCooperationCast(_freeCast);
                _actions.UnregisterCooperationCast(_paidCast);
            }
            _actions = null;
            _leverRoutes?.Release(_owner);
            _leverRoutes = null;
            _owner = default;
            _groupWasDriving = false;
            _cooperationCooldowns.Clear();
            _nextComboStep = 0;
        }

#if UNITY_INCLUDE_TESTS
        internal void ConfigureForTest(CharacterActor3D leader) => knight = leader;
#endif
    }
}
