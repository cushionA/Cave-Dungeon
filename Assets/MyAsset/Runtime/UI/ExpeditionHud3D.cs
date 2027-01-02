using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    [DefaultExecutionOrder(110)] // ミニマップの表示切替後に、同じフレームでボス欄の余白を更新する。
    [RequireComponent(typeof(UIDocument))]
    public sealed partial class ExpeditionHud3D : MonoBehaviour
    {
        [SerializeField] private PlayerCharacterInput3D player;
        [SerializeField] private CompanionController3D sister;
        [SerializeField] private BossEncounter3D encounter;
        [SerializeField] private Collider arenaFloor;
        [SerializeField] private string bossName;
        [SerializeField] private Landmark[] landmarks = Array.Empty<Landmark>();

        [Serializable]
        private struct Landmark
        {
            public Transform anchor;
            public string hint;
            [Min(.1f)] public float radius;
        }

        private Label _guide;

        private sealed class PartyMember
        {
            private const string k_HpPrefix = "HP ";
            private const string k_MpPrefix = "　MP ";
            private const string k_ReservePrefix = "予備 ";
            private const string k_StaminaPrefix = "　ST ";
            private const int k_MaxInt32TextLength = 11;
            private const int k_RatioTextLength = 2 * k_MaxInt32TextLength + 1;

            private readonly VisualElement _panel;
            private readonly Label _hpValue, _mpValue, _staminaValue, _reserveValue, _returnTime;
            private readonly VisualElement _hpFill, _mpFill, _staminaFill, _reserveFill;
            private readonly StatusEffectIconStrip _effects;
            private (int current, int maximum)? _shownHp, _shownMp, _shownStamina;
            private (float current, int maximum)? _shownReserve;
            private int? _returnSeconds;

            internal PartyMember(VisualElement root, string id)
            {
                _panel = root.Q($"hud-{id}");
                _hpValue = _panel.Q<Label>($"hud-{id}-hp-value");
                _mpValue = _panel.Q<Label>($"hud-{id}-mp-value");
                _staminaValue = _panel.Q<Label>($"hud-{id}-stamina-value");
                _hpValue.EnsureTextCapacity(k_HpPrefix.Length + k_RatioTextLength);
                _mpValue.EnsureTextCapacity(k_MpPrefix.Length + k_RatioTextLength);
                _staminaValue?.EnsureTextCapacity(k_StaminaPrefix.Length + k_RatioTextLength);
                _hpFill = _panel.Q($"hud-{id}-hp");
                _mpFill = _panel.Q($"hud-{id}-mp");
                _staminaFill = _panel.Q($"hud-{id}-stamina");
                _reserveValue = _panel.Q<Label>($"hud-{id}-reserve-value");
                _reserveValue?.EnsureTextCapacity(k_ReservePrefix.Length + k_RatioTextLength);
                _reserveFill = _panel.Q($"hud-{id}-reserve");
                _returnTime = _panel.Q<Label>($"hud-{id}-return");
                _effects = new StatusEffectIconStrip(_panel.Q($"hud-{id}-effects"));
            }

            internal void Refresh(ActorRef actor, CompanionMpManager barrier = null)
            {
                SoACharaDataDic data = GameManager.Data;
                int index = -1;
                bool visible = actor.IsValid && data.TryGetValue(actor.Hash, out index)
                    && (barrier != null || !data.GetCharacterFlagsByIndex(index).IsVanished);
                Show(_panel, visible);
                if (!visible)
                {
                    if (_shownHp.HasValue)
                    {
                        _effects.Clear();
                        _shownHp = _shownMp = _shownStamina = null;
                        _shownReserve = null;
                    }
                    return;
                }
                CharacterResources v = data.GetCharacterResourcesByIndex(index);
                CharacterVitalLimits limits = data.GetCharacterVitalLimitsByIndex(index);
                if (_shownHp != (v.currentHp, limits.maxHp))
                {
                    _shownHp = (v.currentHp, limits.maxHp);
                    if (_reserveValue == null)
                    {
                        _panel.EnableInClassList("vital-critical", limits.maxHp > 0
                            && v.currentHp <= limits.maxHp * BattlefieldSituationTracker.k_CriticalHpRatio);
                    }
                    SetVitalFill(_hpFill, v.currentHp, limits.maxHp);
                    SetVitalText(_hpValue, k_HpPrefix, v.currentHp, limits.maxHp);
                }
                int mp = Mathf.CeilToInt(v.currentMp);
                if (_shownMp != (mp, limits.maxMp))
                {
                    _shownMp = (mp, limits.maxMp);
                    if (_reserveValue != null)
                    {
                        _panel.EnableInClassList("vital-critical", limits.maxMp > 0
                            && mp <= limits.maxMp * BattlefieldSituationTracker.k_CriticalHpRatio);
                    }
                    SetVitalFill(_mpFill, mp, limits.maxMp);
                    SetVitalText(_mpValue, k_MpPrefix, mp, limits.maxMp);
                }
                if (_staminaValue != null)
                {
                    int stamina = Mathf.CeilToInt(v.currentStamina);
                    int maxStamina = Mathf.CeilToInt(limits.maxStamina);
                    if (_shownStamina != (stamina, maxStamina))
                    {
                        _shownStamina = (stamina, maxStamina);
                        SetVitalFill(_staminaFill, stamina, maxStamina);
                        SetVitalText(_staminaValue, k_StaminaPrefix, stamina, maxStamina);
                    }
                }
                if (barrier != null)
                {
                    float reserve = barrier.ReserveMp;
                    if (_shownReserve != (reserve, barrier.MaxReserveMp))
                    {
                        int shown = ReserveLabel(reserve, barrier.MaxReserveMp);
                        if (!_shownReserve.HasValue || _shownReserve.Value.maximum != barrier.MaxReserveMp
                            || ReserveLabel(_shownReserve.Value.current, barrier.MaxReserveMp) != shown)
                        {
                            SetVitalText(_reserveValue, k_ReservePrefix, shown, barrier.MaxReserveMp);
                        }
                        _shownReserve = (reserve, barrier.MaxReserveMp);
                        SetVitalFill(_reserveFill, reserve, barrier.MaxReserveMp);
                    }
                    int? seconds = data.GetCharacterFlagsByIndex(index).IsVanished
                        ? Mathf.CeilToInt(barrier.ReturnSecondsRemaining) : null;
                    if (_returnSeconds != seconds)
                    {
                        _returnSeconds = seconds;
                        Show(_returnTime, seconds.HasValue);
                        if (seconds.HasValue) { _returnTime.text = seconds > 0 ? $"復帰まで {seconds}秒" : "撤退中"; }
                    }
                }
                _effects.Sync(GameManager.StatusEffects?.Store, actor.Hash, GameManager.StatusEffectCatalog);
            }

            // 少量でも残っていれば切り上げ、薬を使える間は満タンの数値を出さない。
            private static int ReserveLabel(float reserve, int maximum)
                => reserve >= maximum ? maximum : Mathf.Min(Mathf.CeilToInt(reserve), maximum - 1);

            private static void SetVitalText(Label label, string prefix, int current, int maximum)
            {
                Span<char> text = stackalloc char[prefix.Length + k_RatioTextLength];
                prefix.AsSpan().CopyTo(text);
                current.TryFormat(text[prefix.Length..], out int currentLength, provider: CultureInfo.InvariantCulture);
                int separator = prefix.Length + currentLength;
                text[separator] = '/';
                maximum.TryFormat(text[(separator + 1)..], out int maximumLength, provider: CultureInfo.InvariantCulture);
                label.SetText(text[..(separator + 1 + maximumLength)]);
            }
        }

        private UIDocument _document;
        private CharacterActor3D _knight;
        private PlayerCombatLoadout3D _loadout;
        private bool _showingStance;
        private VisualElement _root;
        private VisualElement _bossPanel, _bossHp, _minimap, _cyclePanel;
        private PartyMember _knightRow, _sisterRow;
        private const double k_TacticNoticeSeconds = 2d;
        private const double k_CombatNoticeSeconds = 0.75d;
        private const double k_DamageMergeSeconds = 0.25d;
        private GameEvents _damageEvents;
        private IDisposable _factionChange;
        private ActorRef _guardOwner;
        private GuardResult _guardResult;
        private double _guardUntil;
        private Label _guardLabel;
        private Label _shardNotice;
        private readonly List<Label> _shardDrops = new();
        private (int count, int total) _shardNoticeState;
        private VisualElement _reactionLayer;
        // 混乱は持続する状態。短い撃破・被弾表示との合計がロック数を超えても、各世代に一つの表示を保つ。
        private EnemyReaction[] _reactions = new EnemyReaction[PartyManager.k_MaxConfusedEnemies];
        private readonly List<int> _reactionOwners = new();

        private struct EnemyReaction
        {
            internal ActorRef target;
            internal Label label;
            internal Vector3 deathPosition;
            internal double deathUntil;
            internal Label damageLabel;
            internal Vector3 impact;
            internal double lastHit;
            internal long damage;
        }

        private Label _currency, _cooperation, _order, _tactic, _boss, _interaction;
        private (double time, string text)? _tacticNotice;
        private int? _balance;
        private BroadcastAction? _selection;
        private (int id, int seconds)? _cooldown;
        private (ActorRef actor, int hp, int maxHp, int phase)? _bossStatus;

        private void Awake()
        {
            _document = GetComponent<UIDocument>();
            if (sister != null)
            {
                _summonDeployment = sister.GetComponent<ExpeditionSummonDeployment3D>();
            }
            if (player == null) { return; }
            _knight = player.GetComponent<CharacterActor3D>();
            _loadout = player.GetComponent<PlayerCombatLoadout3D>();
        }

        private void LateUpdate()
        {
            VisualElement root = _document.isActiveAndEnabled && _document.visualTreeAsset != null
                ? _document.rootVisualElement : null;
            if (!ReferenceEquals(_root, root))
            {
                BindDamageEvents(null);
                _root = root;
                if (root == null)
                {
                    CleanupBattlefieldPresentation();
                }
                else
                {
                    _knightRow = new PartyMember(root, "knight");
                    _sisterRow = new PartyMember(root, "sister");
                    _currency = root.Q<Label>("hud-currency");
                    _cooperation = root.Q<Label>("hud-cooperation");
                    _order = root.Q<Label>("hud-order");
                    _tactic = root.Q<Label>("hud-tactic");
                    _interaction = root.Q<Label>("hud-interaction");
                    _guide = root.Q<Label>("hud-mine-guide");
                    _reactionLayer = root.Q("hud-reactions");
                    _guardLabel = root.Q<Label>("hud-guard-result");
                    _shardNotice = root.Q<Label>("hud-blessing-shard");
                    _shardNoticeState = default;
                    _boss = root.Q<Label>("hud-boss");
                    _bossPanel = root.Q("hud-boss-panel");
                    _bossHp = root.Q("hud-boss-hp");
                    _balance = null;
                    _selection = null;
                    _cooldown = null;
                    _minimap = _cyclePanel = null;
                    _bossStatus = null;
                    _tacticNotice = null;
                    BindBattlefieldHud(root);
                }
            }
            BindDamageEvents(root != null ? GameManager.Events : null);
            if (root == null || _knight == null || player == null) { return; }
            ActorRef knight = _knight.Actor;
            RefreshCombatFeedback(knight);
            RefreshShardPickup();
            ActorRef companion = sister != null && sister.isActiveAndEnabled ? sister.Caster : default;
            _knightRow.Refresh(knight);
            CompanionMpManager barrier = companion.IsValid ? sister.Mp : null;
            _sisterRow.Refresh(companion, barrier);
            int balance = GameManager.Currency?.Balance ?? 0;
            if (_balance != balance) { _balance = balance; _currency.text = $"所持金 {balance}"; }
            BroadcastAction order = player.ActiveFieldOrder;
            if (_selection != order || _showingStance != player.InWeaponStance)
            {
                _selection = order;
                _showingStance = player.InWeaponStance;
                WeaponActions moves = _showingStance && _loadout != null ? _loadout.ResolveWeaponActions() : default;
                _order.text = _showingStance ? $"弱 {moves.stanceLight?.attackName}　強 {moves.stanceHeavy?.attackName}"
                    : $"号令　{GroupBattleHud3D.OrderName(order)}";
            }
            string prompt = player.GetInteractionPrompt(out bool lever, out string objective);
            SetPrompt(_interaction, lever || objective != null ? prompt : null);
            SetPrompt(_guide, lever ? null : objective ?? prompt ?? NearbyLandmark());
            RefreshCooperation(barrier?.IsVanished == true ? default : companion);
            RefreshTacticNotice();
            RefreshBoss();
            RefreshBattlefieldHud(knight, companion, barrier);
        }

        private static void SetPrompt(Label label, string text)
        {
            if (label == null) { return; }
            Show(label, !string.IsNullOrEmpty(text));
            if (text != null && label.text != text) { label.text = text; }
        }

        private string NearbyLandmark()
        {
            if (!player.CanShowFieldGuide || EncounterSession3D.IsRunningIn(gameObject.scene)) { return null; }
            Vector3 feet = _knight.transform.position;
            string hint = null;
            float nearest = float.PositiveInfinity;
            foreach (Landmark site in landmarks)
            {
                if (site.anchor == null || !site.anchor.gameObject.activeInHierarchy) { continue; }
                float distance = (site.anchor.position - feet).sqrMagnitude;
                if (distance >= nearest || distance > site.radius * site.radius) { continue; }
                nearest = distance;
                hint = site.hint;
            }
            return hint;
        }

        private void OnDisable()
        {
            BindDamageEvents(null);
            CleanupBattlefieldPresentation();
            if (_guardLabel != null) { Show(_guardLabel, false); }
            if (_shardNotice != null) { Show(_shardNotice, false); }
        }

        private void BindDamageEvents(GameEvents events)
        {
            if (ReferenceEquals(_damageEvents, events)) { return; }
            if (_damageEvents != null) { _damageEvents.OnDamageDealtEvent -= RecordCombatHit; }
            _factionChange?.Dispose();
            _factionChange = events?.OnCombatFactionChanged.Subscribe(TrackConfusion);
            BindOrderReceiptEvents(events);
            foreach (Label drop in _shardDrops) { drop.RemoveFromHierarchy(); }
            _shardDrops.Clear();
            _damageEvents = events;
            _guardOwner = default;
            for (int i = 0; i < _reactions.Length; i++)
            {
                _reactions[i].label?.RemoveFromHierarchy();
                _reactions[i].damageLabel?.RemoveFromHierarchy();
                _reactions[i] = default;
            }
            if (_damageEvents == null) { return; }
            _damageEvents.OnDamageDealtEvent += RecordCombatHit;
            _reactionOwners.Clear();
            GameManager.Data.GetAllHashes(_reactionOwners);
            foreach (int hash in _reactionOwners)
            {
                if (GameManager.Actors.TryGet(hash, out ActorRef actor)) { TrackConfusion(actor); }
            }
        }

        private void RecordCombatHit(DamageResult hit, int attackerHash, int defenderHash)
        {
            if (_knight == null || !hit.defenderRef.IsValid || !_knight.Actor.IsValid) { return; }
            if (hit.attackerRef == _knight.Actor && (hit.totalDamage > 0 || hit.isKill || hit.hitReaction != HitReaction.None))
            {
                TrackEnemyReaction(hit.defenderRef, hit.isKill, hit.totalDamage);
            }
            if (hit.guardResult == GuardResult.NoGuard || hit.defenderRef != _knight.Actor) { return; }
            _guardOwner = hit.defenderRef;
            _guardResult = hit.guardResult;
            _guardUntil = Time.timeAsDouble + k_CombatNoticeSeconds;
        }

        private void TrackConfusion(ActorRef target)
        {
            if (GameManager.Actors?.IsCurrent(target) == true && GameManager.Data.GetFlags(target.Hash).IsConfusedEnemy)
            {
                TrackEnemyReaction(target, false);
            }
        }

        private void TrackEnemyReaction(ActorRef target, bool defeated, int damage = 0)
        {
            if (_reactionLayer == null || GameManager.Actors?.IsCurrent(target) != true
                || (GameManager.Data.GetFlags(target.Hash).OriginalBelong & CharacterBelong.Enemy) == 0
                || GameManager.Data.GetManaged(target.Hash) is not CharacterActor3D actor
                || actor == null || actor.Actor != target) { return; }

            int slot = -1;
            for (int i = 0; i < _reactions.Length; i++)
            {
                if (_reactions[i].target == target) { slot = i; break; }
                if (slot < 0 && !_reactions[i].target.IsValid) { slot = i; }
            }
            if (slot < 0)
            {
                slot = _reactions.Length;
                Array.Resize(ref _reactions, slot * 2);
            }
            ref EnemyReaction reaction = ref _reactions[slot];
            reaction.label ??= CreateCombatLabel($"hud-reaction-{slot}", "enemy-reaction");
            reaction.target = target;
            double now = Time.timeAsDouble;
            // 死亡通知の直後に敵が回収されても、再利用された敵の位置へ表示を移さない。
            reaction.deathUntil = defeated ? now + k_CombatNoticeSeconds : 0d;
            if (defeated) { reaction.deathPosition = AboveHead(actor); }
            if (damage <= 0) { return; }
            reaction.damageLabel ??= CreateCombatLabel($"hud-damage-{slot}", "enemy-damage");
            reaction.damage = now - reaction.lastHit <= k_DamageMergeSeconds ? reaction.damage + damage : damage;
            reaction.lastHit = now;
            reaction.impact = actor.Body.bounds.center;
            const int maxDamageDigits = 19;
            Span<char> text = stackalloc char[maxDamageDigits];
            reaction.damage.TryFormat(text, out int length, provider: CultureInfo.InvariantCulture);
            reaction.damageLabel.SetText(text[..length]);
        }

        private Label CreateCombatLabel(string name, string styleClass)
        {
            Label label = new Label
            {
                name = name, pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform,
            };
            label.AddToClassList(styleClass);
            _reactionLayer.Add(label);
            return label;
        }

        private static Vector3 AboveHead(CharacterActor3D actor)
        {
            Bounds body = actor.Body.bounds;
            return body.center + Vector3.up * body.extents.y;
        }

        private void RefreshEnemyReactions(bool live)
        {
            Camera camera = player.GameplayCamera;
            foreach (ref EnemyReaction reaction in _reactions.AsSpan())
            {
                if (!reaction.target.IsValid) { continue; }
                string caption = null;
                Vector3 world = reaction.deathPosition;
                if (reaction.deathUntil > Time.timeAsDouble) { caption = "撃破"; }
                else if (MultiLockTargeting3D.TryGetActor(reaction.target, out CharacterActor3D actor))
                {
                    world = AboveHead(actor);
                    CharacterFlags flags = GameManager.Data.GetFlags(reaction.target.Hash);
                    caption = flags.IsConfusedEnemy ? "混乱" : flags.ActState switch
                    {
                        ActState.Flinch => "怯み",
                        ActState.GuardBroken => "ガード崩れ",
                        ActState.Knockbacked => "吹き飛び",
                        ActState.WakeUp => "起き上がり",
                        _ => null,
                    };
                }
                bool hasDamage = reaction.damage > 0 && Time.timeAsDouble < reaction.lastHit + k_CombatNoticeSeconds;
                if (reaction.damageLabel != null)
                {
                    PositionFeedback(reaction.damageLabel, camera, reaction.impact, live && hasDamage);
                }
                if (!hasDamage)
                {
                    reaction.damage = 0;
                    if (caption == null) { reaction.target = default; }
                }
                if (caption != null && reaction.label.text != caption) { reaction.label.text = caption; }
                PositionFeedback(reaction.label, camera, world, live && caption != null);
            }
        }

        private void RefreshShardPickup()
        {
            if (_shardNotice == null || _reactionLayer == null) { return; }
            GameManager world = GameManager.Instance;
            IReadOnlyList<(double time, Vector3 feet)> drops = world != null ? world.RecentShardDrops : null;
            int count = drops?.Count ?? 0;
            Show(_shardNotice, count > 0);
            if (count == 0 && _shardNoticeState.count == 0) { return; }
            int total = count > 0 ? GameManager.SisterProgression.ShardCount : 0;
            if (_shardNoticeState != (count, total))
            {
                _shardNoticeState = (count, total);
                if (count > 0) { _shardNotice.text = $"{ExpeditionItemDisplay.k_BlessingShardName} ×{count}　計{total}個"; }
            }

            // 落下は演出だけ。画面外や撃破直後の退場でも取得は確定済み。
            for (int i = 0; i < count; ++i)
            {
                if (i == _shardDrops.Count) { _shardDrops.Add(CreateCombatLabel($"hud-shard-drop-{i}", "shard-drop")); }
                Label drop = _shardDrops[i];
                float age = (float)(Time.timeAsDouble - drops[i].time);
                if (age >= 1f) { Show(drop, false); continue; }
                float fall = Mathf.Min(1f, age / .65f);
                Vector3 point = drops[i].feet + Vector3.up * (1.25f - .95f * fall * fall);
                drop.style.opacity = Mathf.Clamp01((1f - age) / .35f);
                PositionFeedback(drop, player.GameplayCamera, point, true);
            }
            for (int i = count; i < _shardDrops.Count; ++i) { Show(_shardDrops[i], false); }
        }

        private void PositionFeedback(Label label, Camera camera, Vector3 world, bool visible)
        {
            if (!visible || camera == null || _reactionLayer.panel == null
                || !PlayerCharacterInput3D.TryProjectMark(camera, world, out Vector2 screen))
            {
                Show(label, false);
                return;
            }
            Vector2 panel = RuntimePanelUtils.ScreenToPanel(_reactionLayer.panel, new Vector2(screen.x, Screen.height - screen.y));
            Vector2 position = _reactionLayer.WorldToLocal(panel);
            label.style.translate = new Translate(position.x, position.y, 0f);
            Show(label, true);
        }

        private void RefreshCombatFeedback(ActorRef knight)
        {
            bool live = knight.IsValid && _knight.IsAlive;
            RefreshEnemyReactions(live);
            if (_guardLabel != null)
            {
                bool visible = live && _guardOwner == knight && Time.timeAsDouble < _guardUntil;
                Show(_guardLabel, visible);
                if (visible)
                {
                    string result = _guardResult switch
                    {
                        GuardResult.JustGuard => "ジャストガード",
                        GuardResult.GuardBreak => "ガード崩れ",
                        _ => "ガード",
                    };
                    if (_guardLabel.text != result)
                    {
                        _guardLabel.text = result;
                        _guardLabel.EnableInClassList("just-guard", _guardResult == GuardResult.JustGuard);
                        _guardLabel.EnableInClassList("guard-break", _guardResult == GuardResult.GuardBreak);
                    }
                }
            }
        }

        private void RefreshCooperation(ActorRef companion)
        {
            int id = _loadout != null ? _loadout.CurrentCooperationId : PlayerCombatLoadoutSelection.k_EmptyItem;
            bool visible = companion.IsValid && _loadout != null && id != PlayerCombatLoadoutSelection.k_EmptyItem;
            Show(_cooperation, visible);
            if (!visible) { _cooldown = null; return; }
            int seconds = Mathf.CeilToInt(sister.CooperationCooldownRemaining);
            if (_cooldown == (id, seconds)) { return; }
            _cooldown = (id, seconds);
            string name = _loadout.FindCooperation(id)?.DisplayName;
            _cooperation.text = seconds > 0 ? $"{name}　無料まで {seconds}秒" : $"{name}　無料";
        }

        // 戦術プリセットを切り替えたときだけ、名前を短く表示する。
        private void RefreshTacticNotice()
        {
            if (_tactic == null) { return; }
            (double time, string text)? notice = sister != null && sister.isActiveAndEnabled ? sister.TacticPresetNotice : null;
            bool visible = notice.HasValue && Time.timeAsDouble - notice.Value.time < k_TacticNoticeSeconds;
            Show(_tactic, visible);
            if (!visible || _tacticNotice == notice) { return; }
            _tacticNotice = notice;
            _tactic.text = notice.Value.text;
        }

        private void RefreshBoss()
        {
            bool streamed = EncounterSession3D.TryGetStreamedBoss(_knight, out BossEncounter3D battle, out Collider floor);
            if (!streamed)
            {
                battle = encounter;
                floor = arenaFloor;
            }
            CharacterActor3D boss = battle != null ? battle.ActiveBoss : null;
            bool fighting = boss != null && battle.ActiveKnight == _knight && floor != null && InArena(floor);
            ProjectileManager3D shots = GameManager.Projectiles3D;
            bool warning = !fighting && shots != null && shots.HasPendingBossImpact(_knight);
            Show(_bossPanel, fighting || warning);
            if (!fighting && !warning)
            {
                _bossStatus = null;
                return;
            }
            Show(_bossHp.parent, fighting);
            if (_minimap == null || _minimap.panel != _root.panel)
            {
                _minimap = _root.panel?.visualTree.Q("expedition-minimap");
            }
            if (_cyclePanel == null || _cyclePanel.panel != _root.panel)
            {
                _cyclePanel = _root.panel?.visualTree.Q("next-cycle-panel");
            }
            // 暁鐘を鳴らした後は次周ボタンや保存状態の表示で周回欄の高さが変わる。
            float top = 80f;
            if (_cyclePanel != null && _cyclePanel.style.display.value != DisplayStyle.None)
            {
                float belowCycle = _cyclePanel.worldBound.yMax + 12f - _bossPanel.parent.worldBound.yMin;
                if (belowCycle > top) { top = belowCycle; }
            }
            if (_bossPanel.style.marginTop.value.value != top) { _bossPanel.style.marginTop = top; }
            bool hasMap = _minimap != null && _minimap.style.display.value != DisplayStyle.None;
            float inset = hasMap ? ExpeditionWorldMap3D.MinimapInset : 0f;
            if (_bossPanel.style.marginRight.value.value != inset) { _bossPanel.style.marginRight = inset; }
            if (warning)
            {
                _bossStatus = null;
                const string message = "番人撃破　残る攻撃に注意";
                if (_boss.text != message) { _boss.text = message; }
                return;
            }
            SoACharaDataDic data = GameManager.Data;
            int hash = boss.Actor.Hash;
            int hp = data.GetResources(hash).currentHp;
            int maxHp = data.GetVitalLimits(hash).maxHp;
            int phase = battle.CurrentPhase;
            if (_bossStatus == (boss.Actor, hp, maxHp, phase)) { return; }
            if (!_bossStatus.HasValue || _bossStatus.Value.hp != hp || _bossStatus.Value.maxHp != maxHp)
            {
                SetVitalFill(_bossHp, hp, maxHp);
            }
            _bossStatus = (boss.Actor, hp, maxHp, phase);
            _boss.text = $"{(streamed ? battle.name : bossName)}　{battle.CurrentPhaseName}　HP {hp}/{maxHp}";
        }

        private static void SetVitalFill(VisualElement fill, float current, int maximum)
        {
            if (fill == null) { return; }
            float ratio = HudDataProvider.CalculateBarRatio(current, maximum);
            fill.style.scale = new Scale(new Vector3(ratio, 1f, 1f));
        }

        private bool InArena(Collider floor)
        {
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null || !spatial.TryGetSampled(_knight.Actor, out ActorPose3D pose, out _, out _)) { return false; }
            Bounds bounds = floor.bounds;
            Vector3 feet = pose.feet;
            return feet.y >= bounds.min.y && feet.x >= bounds.min.x && feet.x <= bounds.max.x
                && feet.z >= bounds.min.z && feet.z <= bounds.max.z;
        }

        private static void Show(VisualElement element, bool visible)
        {
            DisplayStyle display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (element.style.display.value != display || element.style.display.keyword != StyleKeyword.Undefined)
            {
                element.style.display = display;
            }
        }
    }

    internal sealed class StatusEffectIconStrip
    {
        private sealed class Entry
        {
            public VisualElement root;
            public VisualElement icon;
            public Label shortName;
            public Label time;
            public Label stack;
            public StatusEffectId id;
            public int seconds = -1;
            public int stackCount = -1;
            public StatusEffectPresentation presentation;
        }

        private readonly VisualElement _root;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<ActiveEffect> _effects = new List<ActiveEffect>();

        public StatusEffectIconStrip(VisualElement root)
        {
            _root = root;
        }

        public void Sync(StatusEffectStore store, int targetHash, StatusEffectCatalog catalog)
        {
            if (_root == null)
            {
                return;
            }

            _effects.Clear();
            store?.CopyActiveEffects(targetHash, _effects);
            int count = _effects.Count;
            while (_entries.Count > count)
            {
                int last = _entries.Count - 1;
                _entries[last].root.RemoveFromHierarchy();
                _entries.RemoveAt(last);
            }

            for (int i = 0; i < count; i++)
            {
                if (i == _entries.Count)
                {
                    Entry created = CreateEntry();
                    _entries.Add(created);
                    _root.Add(created.root);
                }

                Entry entry = _entries[i];
                ActiveEffect effect = _effects[i];
                StatusEffectPresentation presentation = null;
                if (catalog != null)
                {
                    catalog.TryGet(effect.id, out presentation);
                }

                if (entry.id != effect.id || entry.presentation != presentation)
                {
                    entry.id = effect.id;
                    entry.presentation = presentation;
                    entry.root.tooltip = !string.IsNullOrEmpty(presentation?.displayName)
                        ? presentation.displayName : effect.id.ToString();
                    entry.icon.style.backgroundColor = presentation != null
                        ? presentation.tint : StatusEffectCatalog.GetDefaultTint(effect.id);
                    bool hasIcon = presentation?.icon != null;
                    entry.icon.style.backgroundImage = hasIcon
                        ? new StyleBackground(presentation.icon) : new StyleBackground(StyleKeyword.None);
                    entry.shortName.text = StatusEffectCatalog.GetShortName(effect.id);
                    entry.shortName.style.display = hasIcon ? DisplayStyle.None : DisplayStyle.Flex;
                }

                int seconds = Mathf.CeilToInt(effect.remainTime);
                if (entry.seconds != seconds)
                {
                    entry.seconds = seconds;
                    entry.time.text = seconds.ToString();
                }
                if (entry.stackCount != effect.stackCount)
                {
                    entry.stackCount = effect.stackCount;
                    entry.stack.text = effect.stackCount > 1 ? effect.stackCount.ToString() : "";
                }
            }

            _root.style.display = count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void Clear()
        {
            _root?.Clear();
            _entries.Clear();
            _effects.Clear();
            if (_root != null)
            {
                _root.style.display = DisplayStyle.None;
            }
        }

        private static Entry CreateEntry()
        {
            Entry entry = new Entry
            {
                root = new VisualElement(),
                icon = new VisualElement(),
                shortName = new Label { name = "effect-short-name" },
                time = new Label { name = "effect-time" },
                stack = new Label { name = "effect-stack" }
            };
            entry.root.AddToClassList("status-effect");
            entry.icon.AddToClassList("status-effect-icon");
            entry.shortName.AddToClassList("status-effect-short-name");
            entry.time.AddToClassList("status-effect-time");
            entry.stack.AddToClassList("status-effect-stack");
            entry.icon.Add(entry.shortName);
            entry.icon.Add(entry.stack);
            entry.root.Add(entry.icon);
            entry.root.Add(entry.time);
            return entry;
        }
    }
}
