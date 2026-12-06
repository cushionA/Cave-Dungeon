using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class ExpeditionHud3D : MonoBehaviour
    {
        [SerializeField] private PlayerCharacterInput3D player;
        [SerializeField] private CompanionController3D sister;
        [SerializeField] private BossEncounter3D encounter;
        [SerializeField] private Collider arenaFloor;
        [SerializeField] private string bossName;

        private sealed class PartyMember
        {
            private readonly VisualElement _panel;
            private readonly Label _vitals;
            private readonly VisualElement _hp;
            private readonly StatusEffectIconStrip _effects;
            private readonly bool _showStamina;
            private (int hp, int maxHp, int mp, int maxMp, int stamina, int maxStamina)? _shown;

            internal PartyMember(VisualElement root, string id, bool showStamina)
            {
                _panel = root.Q($"hud-{id}");
                _vitals = _panel.Q<Label>($"hud-{id}-vitals");
                _hp = _panel.Q($"hud-{id}-hp");
                _effects = new StatusEffectIconStrip(_panel.Q($"hud-{id}-effects"));
                _showStamina = showStamina;
            }

            internal void Refresh(ActorRef actor)
            {
                bool visible = actor.IsValid && !GameManager.Data.GetFlags(actor.Hash).IsVanished;
                Show(_panel, visible);
                if (!visible) { if (_shown.HasValue) { _effects.Clear(); _shown = null; } return; }
                CharacterVitals v = GameManager.Data.GetVitals(actor.Hash);
                (int hp, int maxHp, int mp, int maxMp, int stamina, int maxStamina) values =
                    (v.currentHp, v.maxHp, Mathf.CeilToInt(v.currentMp), v.maxMp,
                    _showStamina ? Mathf.CeilToInt(v.currentStamina) : 0, _showStamina ? Mathf.CeilToInt(v.maxStamina) : 0);
                if (_shown != values)
                {
                    _shown = values;
                    _hp.style.width = Length.Percent(100f * HudDataProvider.CalculateBarRatio(v.currentHp, v.maxHp));
                    _vitals.text = $"HP {values.hp}/{values.maxHp}　MP {values.mp}/{values.maxMp}"
                        + (_showStamina ? $"　ST {values.stamina}/{values.maxStamina}" : string.Empty);
                }
                _effects.Sync(GameManager.StatusEffects?.Store, actor.Hash, GameManager.StatusEffectCatalog);
            }
        }

        private UIDocument _document;
        private CharacterActor3D _knight;
        private PlayerCombatLoadout3D _loadout;
        private VisualElement _root;
        private VisualElement _bossPanel, _bossHp;
        private PartyMember _knightRow, _sisterRow;
        private Label _currency, _cooperation, _order, _boss;
        private int? _balance;
        private BroadcastAction? _selection;
        private (int id, int seconds)? _cooldown;
        private (int hp, int maxHp, int phase)? _bossStatus;

        private void Awake()
        {
            _document = GetComponent<UIDocument>();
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
                _root = root;
                if (root != null)
                {
                    _knightRow = new PartyMember(root, "knight", true);
                    _sisterRow = new PartyMember(root, "sister", false);
                    _currency = root.Q<Label>("hud-currency");
                    _cooperation = root.Q<Label>("hud-cooperation");
                    _order = root.Q<Label>("hud-order");
                    _boss = root.Q<Label>("hud-boss");
                    _bossPanel = root.Q("hud-boss-panel");
                    _bossHp = root.Q("hud-boss-hp");
                    _balance = null;
                    _selection = null;
                    _cooldown = null;
                    _bossStatus = null;
                }
            }
            if (root == null || _knight == null || player == null) { return; }
            ActorRef knight = _knight.Actor;
            ActorRef companion = sister != null && sister.isActiveAndEnabled ? sister.Caster : default;
            _knightRow.Refresh(knight);
            _sisterRow.Refresh(companion);
            int balance = GameManager.Currency?.Balance ?? 0;
            if (_balance != balance) { _balance = balance; _currency.text = $"所持金 {balance}"; }
            BroadcastAction order = player.ActiveFieldOrder;
            if (_selection != order)
            {
                _selection = order;
                _order.text = $"号令　{GroupBattleHud3D.OrderName(order)}";
            }
            RefreshCooperation(companion);
            RefreshBoss();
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

        private void RefreshBoss()
        {
            CharacterActor3D boss = encounter != null ? encounter.ActiveBoss : null;
            if (boss == null || encounter.ActiveKnight != _knight || arenaFloor == null || !InArena())
            {
                Show(_bossPanel, false);
                _bossStatus = null;
                return;
            }
            CharacterVitals v = GameManager.Data.GetVitals(boss.Actor.Hash);
            int phase = encounter.CurrentPhase;
            Show(_bossPanel, true);
            if (_bossStatus == (v.currentHp, v.maxHp, phase)) { return; }
            _bossStatus = (v.currentHp, v.maxHp, phase);
            _bossHp.style.width = Length.Percent(100f * HudDataProvider.CalculateBarRatio(v.currentHp, v.maxHp));
            _boss.text = $"{bossName}　{encounter.CurrentPhaseName}　HP {v.currentHp}/{v.maxHp}";
        }

        private bool InArena()
        {
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null || !spatial.TryGetSampled(_knight.Actor, out ActorPose3D pose, out _, out _)) { return false; }
            Bounds bounds = arenaFloor.bounds;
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
