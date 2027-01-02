using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public interface IExpeditionQuestJournalSource
    {
        bool CanReadQuestJournal { get; }
        bool HasCompletedQuest(string questId);
        bool TryReadQuestJournal(List<(string title, bool completed)> quests);
    }

    public static partial class ExpeditionQuestJournalSources
    {
        [AutoStaticsCleanup]
        private static readonly List<IExpeditionQuestJournalSource> s_Sources = new();

        public static void Register(IExpeditionQuestJournalSource source)
        {
            if (!s_Sources.Contains(source)) { s_Sources.Add(source); }
        }

        public static void Unregister(IExpeditionQuestJournalSource source) => s_Sources.Remove(source);

        internal static IExpeditionQuestJournalSource FindUnique(UnityEngine.SceneManagement.Scene scene)
        {
            IExpeditionQuestJournalSource found = null;
            foreach (var source in s_Sources)
            {
                if (source is not MonoBehaviour owner || owner == null || owner.gameObject.scene != scene
                    || !source.CanReadQuestJournal) { continue; }
                if (found != null) { return null; }
                found = source;
            }
            return found;
        }
    }

    /// <summary>探索中の騎士の装備、連携、能力値を編集する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed partial class ExpeditionLoadoutPanel3D : MonoBehaviour
    {
        [SerializeField] private ExpeditionItemPresentationCatalog3D itemPresentation;

        private enum Section { Weapons, Cores, Growth, Cooperation, Shields, Journal, FieldOrders, Belt }

        [NoAutoStaticsCleanup]
        private static readonly (string id, string title)[] s_Sections =
        {
            ("weapons", "武器"), ("cores", "コア"), ("growth", "能力値"), ("cooperation", "連携"), ("shields", "盾"),
            ("journal", "依頼"), ("field-orders", "号令"), ("belt", "消耗品ベルト"),
        };

        [NoAutoStaticsCleanup]
        private static readonly (StatType stat, string title)[] s_Attributes =
        {
            (StatType.Str, "筋力"), (StatType.Dex, "技量"), (StatType.Intel, "知力"),
            (StatType.Vit, "生命力"), (StatType.Mnd, "精神力"), (StatType.End, "持久力"),
        };

        [SerializeField] private PlayerCombatLoadout3D loadout;
        [SerializeField] private StyleSheet configStyles;
        [SerializeField] private VisualTreeAsset configTemplate;

        private readonly Button[] _tabs = new Button[s_Sections.Length];
        private readonly ExpeditionConfigPanel _config = new();
        private readonly List<(string title, bool completed)> _quests = new();
        private IExpeditionQuestJournalSource _journal;
        private UIDocument _document;
        private CharacterActor3D _knight;
        private PlayerProgression3D _progression;
        private PlayerInput _input;
        private InputActionAsset _shortcutAsset;
        private InputAction _shortcut;
        private InputActionMap _gameplayMap;
        private InputActionMap _menuMap;
        private SaveManager _saves;
        private int _slot;
        private ulong _loadRevision;
        private ulong _slotRevision;
        private ActorRef _owner;
        private VisualElement _root;
        private VisualElement _overlay;
        private ScrollView _body;
        private Label _status;
        private Section _section;
        private int _weaponEditingSlot;
        private int _fieldOrderEditingSlot;
        private IDisposable _experienceChanges;
        private IDisposable _playTimeHold;
        private bool _growthChanged;
        private CooperationWarpDestination? _displayedWarpDestination;
        private ulong _displayedCooperationRevision;
        private bool _openPending;

        private void Awake()
        {
            _document = GetComponent<UIDocument>();
            if (loadout == null) { return; }
            _knight = loadout.GetComponent<CharacterActor3D>();
            _progression = loadout.GetComponent<PlayerProgression3D>();
            _input = loadout.GetComponent<PlayerInput>();
            if (loadout.TryGetComponent(out PlayerCharacterInput3D controls)) { _sister = controls.Companion; }
            foreach (GameObject obj in gameObject.scene.GetRootGameObjects())
            {
                if (obj.TryGetComponent(out ConsumableBeltPanel3D belt) && belt.BelongsTo(loadout))
                {
                    _belt = belt;
                    belt.BindPreparation(this);
                }
                if (obj.TryGetComponent(out CompanionAISettingsController editor)) { _tacticsEditor = editor; }
                if (obj.TryGetComponent(out ExpeditionSavePoint3D point)) { _savePoint = point; }
                if (obj.TryGetComponent(out ExpeditionShop3D shop)) { _shops.Add(shop); }
            }
        }

        private void OnEnable()
        {
            InputSystem.onActionChange += InvalidateMenuRequest;
            UpdateShortcut();
        }

        private void OnDisable()
        {
            InputSystem.onActionChange -= InvalidateMenuRequest;
            BindShortcut(null);
            Close();
        }

        private void LateUpdate()
        {
            if (_overlay != null && !CanEdit()) { Close(); }
            else if (_overlay != null && _page == PreparationPage.Loadout
                && ((_section == Section.Growth && _growthChanged) || (_section == Section.Cooperation
                    && (_displayedWarpDestination != EquippedWarpDestination()
                        || _displayedCooperationRevision != (GameManager.CombatLoadout?.CooperationSettingsRevision ?? 0)))))
            {
                Button focused = _body.panel?.focusController.focusedElement as Button;
                RenderPage(focused != null && _body.contentContainer.Contains(focused) ? focused.name : null);
            }
            if (_overlay != null)
            {
                RefreshJournalSource();
                UpdateNavigation();
            }
            UpdateShortcut();
            if (!_openPending) { return; }
            _openPending = false;
            if (OwnsShortcutMap()) { Open(); }
        }

        public void Open()
        {
            if (_overlay != null || Time.timeScale <= 0f || ConversationState.IsActive || !IsAvailable()) { return; }
            InputActionAsset actions = _input.actions;
            if (actions == null) { return; }
            InputActionMap gameplayMap = actions.FindActionMap("Player");
            InputActionMap menuMap = actions.FindActionMap("UI");
            if (gameplayMap == null || !gameplayMap.enabled || menuMap == null
                || !ReferenceEquals(_input.currentActionMap, gameplayMap)) { return; }

            if (GameManager.Saves == null) { return; }
            _gameplayMap = gameplayMap;
            _input.SwitchCurrentActionMap(menuMap.name);
            OpenPages(_document.rootVisualElement, menuMap);
        }

        private ConsumableBeltPanel3D _belt;
        private ExpeditionSavePoint3D _savePoint;
        private Action _resume;
        private VisualElement _host;
        private Section _beforeBelt;

        internal bool OpenPaused(VisualElement host, Action resume)
        {
            if (_overlay != null || !IsAvailable() || GameManager.Saves == null || _input.currentActionMap?.name != "UI") { return false; }
            _resume = resume;
            OpenPages(host, _input.currentActionMap);
            return true;
        }

        internal void ClosePaused()
        {
            if (_resume == null) { return; }
            _resume = null;
            Close();
        }

        private void OpenPages(VisualElement host, InputActionMap menuMap)
        {
            _saves = GameManager.Saves;
            _slot = _saves.ActiveSlotIndex;
            _loadRevision = _saves.LoadRevision;
            _slotRevision = _saves.ActiveSlotRevision;
            _owner = _knight.Actor;
            _experienceChanges = GameManager.Events.OnExpGained.Subscribe(change =>
            {
                if (change.characterHash == _owner.Hash) { _growthChanged = true; }
            });
            _menuMap = menuMap;
            _journal = FindQuestJournal();
            _weaponEditingSlot = loadout.ActiveWeaponSlot;
            if (!IsSectionAvailable(_section) || _section == Section.Belt) { _section = Section.Weapons; }
            _beforeBelt = _section;
            _statusIndex = 0;
            _host = host;
            _returnToStatus = false;
            Button close = BuildDocument(host);
            ShowPage(PreparationPage.Loadout);
            if (_resume != null) { close.Focus(); }
            _playTimeHold = GameManager.Instance.SuspendPlayTime();
        }

        public void Close()
        {
            Action resume = _resume;
            _resume = null;
            if (_overlay != null)
            {
                HideChildren();
                if (_belt != null) { _belt.DetachEditor(); }
            }
            _host = null;
            _playTimeHold?.Dispose();
            _playTimeHold = null;
            _experienceChanges?.Dispose();
            _experienceChanges = null;
            _config.Close(restoreFocus: false);
            _inventory.Close();
            Array.Clear(_pageTabs, 0, _pageTabs.Length);
            Array.Clear(_pages, 0, _pages.Length);
            _overlay?.RemoveFromHierarchy();
            _root = _overlay = null;
            _body = null;
            _journal = null;
            _quests.Clear();
            _status = null;
            _saves = null;
            _owner = default;
            Array.Clear(_tabs, 0, _tabs.Length);
            if (_gameplayMap != null && _input != null && _input.isActiveAndEnabled
                && ReferenceEquals(_input.currentActionMap, _menuMap))
            {
                if (_input.inputIsActive) { _input.SwitchCurrentActionMap(_gameplayMap.name); }
                else { _input.currentActionMap = null; }
            }
            _gameplayMap = _menuMap = null;
            resume?.Invoke();
        }

        private bool IsAvailable() => isActiveAndEnabled && PreparationTemplate != null && _document != null && _document.isActiveAndEnabled
            && _document.rootVisualElement != null && loadout != null && loadout.isActiveAndEnabled
            && loadout.gameObject.scene == gameObject.scene && _knight != null && _knight.IsAlive
            && _input != null && _input.isActiveAndEnabled && _input.inputIsActive;

        private bool CanEdit() => IsAvailable() && ReferenceEquals(_document.rootVisualElement, _root)
            && ReferenceEquals(_input.currentActionMap, _menuMap) && _owner == _knight.Actor
            && _saves != null && ReferenceEquals(_saves, GameManager.Saves) && _slot == _saves.ActiveSlotIndex
            && _loadRevision == _saves.LoadRevision && _slotRevision == _saves.ActiveSlotRevision;

        private void UpdateShortcut()
        {
            InputActionAsset actions = IsAvailable() ? _input.actions : null;
            if (!ReferenceEquals(actions, _shortcutAsset)) { BindShortcut(actions); }
        }

        private void BindShortcut(InputActionAsset actions)
        {
            if (_shortcut != null) { _shortcut.performed -= QueueOpen; }
            _openPending = false;
            _shortcutAsset = actions;
            _shortcut = actions != null ? actions.FindAction("Player/WeaponSwitch") : null;
            if (_shortcut != null) { _shortcut.performed += QueueOpen; }
        }

        private bool OwnsShortcutMap() => _shortcut != null && _shortcut.enabled && IsAvailable()
            && ReferenceEquals(_input.currentActionMap, _shortcut.actionMap);

        private void QueueOpen(InputAction.CallbackContext context)
        {
            if (_overlay == null && ReferenceEquals(context.action, _shortcut) && OwnsShortcutMap()) { _openPending = true; }
        }

        private void InvalidateMenuRequest(object source, InputActionChange change)
        {
            if (!_openPending || _shortcut == null) { return; }
            if ((change == InputActionChange.ActionMapDisabled && ReferenceEquals(source, _shortcut.actionMap))
                || (change == InputActionChange.ActionDisabled && ReferenceEquals(source, _shortcut)))
            {
                _openPending = false;
            }
        }

        private void Select(Section section, string focusName = null)
        {
            if (!CanEdit() || _page != PreparationPage.Loadout || !IsSectionAvailable(section)) { return; }
            if (section == Section.Belt && _section != section) { _beforeBelt = _section; }
            _section = section;
            ShowStatus(string.Empty);
            RenderPage(focusName);
        }

        private bool IsSectionAvailable(Section section) => section switch
        {
            Section.Cooperation => loadout.CooperationOptions.Count > 0,
            Section.Shields => loadout.Shields.Count > 0,
            Section.Journal => _journal != null,
            Section.Belt => _belt != null && _belt.isActiveAndEnabled && GameManager.ConsumableBelt != null,
            _ => true,
        };

        private void RenderPage(string focusName = null)
        {
            for (int i = 0; i < _tabs.Length; i++) { MarkSelected(_tabs[i], (int)_section == i); }
            if (_belt != null) { _belt.DetachEditor(); }
            _body.Clear();
            _preview.style.display = DisplayStyle.None;
            _previewHeader.Clear();
            _previewDetail.Clear();
            if (_section is Section.Weapons or Section.Cores or Section.Shields or Section.Cooperation)
            {
                RenderEquipmentSlots();
            }
            switch (_section)
            {
                case Section.Belt:
                    _belt.Embed(_body, ReturnFromBelt);
                    break;
                case Section.Weapons:
                    RenderWeapons();
                    break;
                case Section.Cores:
                    const string clear = "loadout-core-clear";
                    Button clearButton = NewButton(clear, "コアを外す",
                        () => Change(clear, () => loadout.TryEquipCore(PlayerCombatLoadoutSelection.k_EmptyItem)));
                    clearButton.SetEnabled(loadout.CurrentCoreId >= 0);
                    AddActions(clearButton);
                    AddChoices("core", ItemCategory.Core, loadout.Cores, option => option.ItemId, option => option.DisplayName,
                        loadout.OwnsCore, loadout.CurrentCoreId, loadout.TryEquipCore);
                    break;
                case Section.Growth:
                    RenderGrowth();
                    break;
                case Section.Cooperation:
                    RenderCooperation();
                    break;
                case Section.Shields:
                    RenderShields();
                    break;
                case Section.Journal:
                    RenderJournal();
                    break;
                case Section.FieldOrders:
                    RenderFieldOrders();
                    break;
            }

            if (_section is Section.Weapons or Section.Cores or Section.Shields)
            {
                var technique = new Label(ExpeditionEquipmentDescription.DescribeTechnique(loadout.ResolveTechnique(_knight.Actor)))
                {
                    name = "loadout-active-technique", pickingMode = PickingMode.Ignore,
                };
                technique.AddToClassList("gear-technique");
                _body.Add(technique);
                GuardStats stats = GameManager.Data.GetCombatValues(_knight.Actor.Hash).guardStats;
                Label guard = new Label(ExpeditionEquipmentDescription.DescribeActiveGuard(loadout, stats))
                {
                    name = "loadout-active-guard", pickingMode = PickingMode.Ignore,
                };
                _body.Add(guard);
            }

            if (focusName != null)
            {
                Button next = _body.Q<Button>(focusName);
                Focus(next != null && next.enabledInHierarchy ? next : _tabs[(int)_section]);
            }
        }

        private IExpeditionQuestJournalSource FindQuestJournal() => ExpeditionQuestJournalSources.FindUnique(gameObject.scene);

        private void RefreshJournalSource()
        {
            var source = FindQuestJournal();
            if (ReferenceEquals(source, _journal)) { return; }
            _journal = source;
            _tabs[(int)Section.Journal].style.display = source != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (_section != Section.Journal) { return; }
            if (source == null) { _section = Section.Weapons; }
            if (_page == PreparationPage.Loadout) { RenderPage(); }
        }

        private void RenderFieldOrders()
        {
            var selection = GameManager.CombatLoadout;
            for (int i = 0; i < PlayerCombatLoadoutSelection.k_FieldOrderSlotCount; i++)
            {
                int slot = i;
                string name = $"loadout-field-order-slot-{i}";
                Button button = NewButton(name, $"枠 {i + 1}　{GroupBattleHud3D.OrderName(selection.GetFieldOrder(i))}", () =>
                {
                    if (!CanEdit() || _section != Section.FieldOrders) { return; }
                    _fieldOrderEditingSlot = slot;
                    RenderPage(name);
                });
                MarkSelected(button, i == _fieldOrderEditingSlot);
                _body.Add(button);
            }
            foreach (BroadcastAction action in Enum.GetValues(typeof(BroadcastAction)))
            {
                if (!FieldOrderCatalog.Allows(action, FieldOrderIssuer.Player)) { continue; }
                string name = $"loadout-field-order-{action}";
                Button button = NewButton(name, GroupBattleHud3D.OrderName(action), () =>
                    Change(name, () => selection.TryAssignFieldOrder(_fieldOrderEditingSlot, action)));
                MarkSelected(button, action == selection.GetFieldOrder(_fieldOrderEditingSlot));
                _body.Add(button);
            }
        }

        private void RenderJournal()
        {
            _quests.Clear();
            if (_journal?.TryReadQuestJournal(_quests) != true || _quests.Count == 0)
            {
                _body.Add(new Label("表示できる依頼がありません") { name = "loadout-journal-empty", pickingMode = PickingMode.Ignore });
                return;
            }
            foreach ((string title, bool completed) in _quests)
            {
                var row = new Label($"{title}　{(completed ? "完了" : "進行中")}")
                    { name = "loadout-journal-quest", pickingMode = PickingMode.Ignore };
                row.style.whiteSpace = WhiteSpace.Normal;
                _body.Add(row);
            }
        }

        private void RenderEquipmentSlots()
        {
            var slots = new VisualElement { name = "loadout-slots" };
            slots.AddToClassList("gear-grid");
            _body.Add(slots);
            for (int i = 0; i < loadout.WeaponSlotCount; i++)
            {
                int id = loadout.GetWeaponId(i);
                string active = i == loadout.ActiveWeaponSlot ? "（使用中）" : string.Empty;
                AddSlot(Section.Weapons, $"weapon-slot-{i}", $"武器 {i + 1}{active}", ItemCategory.Weapon, id, WeaponName(id), i);
            }
            AddSlot(Section.Shields, "shield-slot", "盾", ItemCategory.Shield, loadout.CurrentShieldId,
                loadout.FindShield(loadout.CurrentShieldId)?.DisplayName);
            AddSlot(Section.Cores, "core-slot", "コア", ItemCategory.Core, loadout.CurrentCoreId,
                loadout.FindCore(loadout.CurrentCoreId)?.DisplayName);
            AddSlot(Section.Cooperation, "cooperation-slot", "連携", ItemCategory.CompanionMagic, loadout.CurrentCooperationId,
                loadout.FindCooperation(loadout.CurrentCooperationId)?.DisplayName);

            void AddSlot(Section section, string key, string label, ItemCategory category, int id, string title, int slot = -1)
            {
                if (!IsSectionAvailable(section)) { return; }
                string name = "loadout-" + key;
                Button button = NewButton(name, label, () =>
                {
                    if (!CanEdit() || _page != PreparationPage.Loadout || !IsSectionAvailable(section)) { return; }
                    if (slot >= 0) { _weaponEditingSlot = slot; }
                    Select(section, name);
                });
                button.AddToClassList("gear-slot");
                string caption = id < 0 ? "空き" : title ?? "不明";
                button.tooltip = $"{label}　{caption}";
                button.Add(ExpeditionItemDisplay.Artwork(itemPresentation, category, id, id < 0 ? "＋" : null));
                button.Add(new Label(caption) { pickingMode = PickingMode.Ignore });
                MarkSelected(button, _section == section && (slot < 0 || slot == _weaponEditingSlot));
                slots.Add(button);
            }
        }

        private void AddActions(params Button[] actions)
        {
            var bar = new VisualElement();
            bar.AddToClassList("gear-heading");
            string section = _section == Section.Weapons ? $"武器 {_weaponEditingSlot + 1}" : s_Sections[(int)_section].title;
            var heading = new Label($"交換候補　／　{section}") { pickingMode = PickingMode.Ignore };
            bar.Add(heading);
            foreach (Button action in actions) { bar.Add(action); }
            _body.Add(bar);
        }

        private void RenderWeapons()
        {
            int editedSlot = _weaponEditingSlot;
            int itemId = loadout.GetWeaponId(editedSlot);
            const string use = "loadout-weapon-activate";
            Button activate = NewButton(use, "この枠の武器を使う", () => Change(use, () => loadout.TrySelectWeaponSlot(editedSlot)));
            activate.SetEnabled(editedSlot != loadout.ActiveWeaponSlot && loadout.OwnsWeapon(itemId));
            const string clear = "loadout-weapon-clear";
            Button clearButton = NewButton(clear, "この枠を空にする", () => Change(clear, () => loadout.TryClearWeaponSlot(editedSlot)));
            clearButton.SetEnabled(itemId >= 0);
            AddActions(activate, clearButton);

            AddChoices("weapon", ItemCategory.Weapon, loadout.Weapons, option => option.ItemId, option => option.DisplayName,
                loadout.OwnsWeapon, itemId, id => loadout.TryAssignWeapon(editedSlot, id));
        }

        private string WeaponName(int id)
        {
            if (id < 0) { return "空き"; }
            foreach (PlayerCombatLoadout3D.WeaponOption option in loadout.Weapons)
            {
                if (option != null && option.ItemId == id) { return option.DisplayName; }
            }
            return "不明な武器";
        }

        private void RenderCooperation()
        {
            int equipped = loadout.CurrentCooperationId;
            AddActions();
            if (!loadout.OwnsCooperation(equipped))
            {
                _body.Add(new Label("連携が未装備です") { name = "loadout-cooperation-empty", pickingMode = PickingMode.Ignore });
            }
            AddChoices("cooperation", ItemCategory.CompanionMagic, loadout.CooperationOptions, option => option.ItemId, option => option.DisplayName,
                loadout.OwnsCooperation, equipped, loadout.TryEquipCooperation);
            foreach (PlayerCombatLoadout3D.CooperationOption option in loadout.CooperationOptions)
            {
                if (option?.Kind != PlayerCombatLoadout3D.CooperationEffectKind.Warp || loadout.OwnsCooperation(option.ItemId)) { continue; }
                _body.Add(new Label($"{option.DisplayName}は坑道拠点の商人から購入できます")
                    { name = "loadout-warp-hint", pickingMode = PickingMode.Ignore });
                break;
            }
            _displayedWarpDestination = EquippedWarpDestination();
            _displayedCooperationRevision = GameManager.CombatLoadout?.CooperationSettingsRevision ?? 0;
            if (loadout.FindCooperation(equipped)?.Kind == PlayerCombatLoadout3D.CooperationEffectKind.Fireball) { return; }
            if (loadout.OwnsCooperation(equipped)) { RenderCooperationSteps(_displayedWarpDestination.HasValue); }
            if (!_displayedWarpDestination.HasValue || GameManager.CombatLoadout.CooperationStepCount > 0) { return; }

            _body.Add(new Label("ワープ先") { pickingMode = PickingMode.Ignore });
            AddWarpDestination("loadout-warp-beside-sister", "シスターのそば", CooperationWarpDestination.BesideSister);
            AddWarpDestination("loadout-warp-behind-locked-enemy", "ロック中の敵の背後", CooperationWarpDestination.BehindLockedEnemy);
        }

        private static readonly CooperationTarget[] s_WarpTargets = {
            CooperationTarget.Sister, CooperationTarget.LockedEnemy, CooperationTarget.NearestEnemy, CooperationTarget.LowestHealthEnemy
        };
        private static readonly CooperationTarget[] s_SupportTargets = { CooperationTarget.Knight, CooperationTarget.Sister };

        private void RenderCooperationSteps(bool warp)
        {
            PlayerCombatLoadoutSelection selection = GameManager.CombatLoadout;
            CooperationTarget[] choices = warp ? s_WarpTargets : s_SupportTargets;
            int count = selection.CooperationStepCount;
            for (int i = 0; i < count; i++)
            {
                int index = i;
                CooperationTargetStep step = selection.GetCooperationStep(i);
                _body.Add(new Label($"連携 {i + 1} 段目") { pickingMode = PickingMode.Ignore });
                AddTargetButton("primary", "主対象", step.primary, true);
                AddTargetButton("backup", "予備対象", step.backup, false);
                _body.Add(NewButton($"loadout-coop-step-remove-{i}", "この段を外す", () =>
                    Change("loadout-coop-step-add", () => selection.TryRemoveCooperationStep(index))));

                void AddTargetButton(string key, string label, CooperationTarget target, bool primary)
                {
                    string name = $"loadout-coop-step-{key}-{index}";
                    var button = NewButton(name, label + "　" + TargetName(target), () => Change(name, () =>
                    {
                        var next = choices[(Array.IndexOf(choices, target) + 1) % choices.Length];
                        if (primary) { step.primary = next; } else { step.backup = next; }
                        return selection.TrySetCooperationStep(index, step);
                    }));
                    button.tooltip = primary ? "この段で最初に探す対象" : "主対象がいないときに使う対象。両方いなければシスターを選びます";
                    _body.Add(button);
                }
            }
            if (count < PlayerCombatLoadoutSelection.k_MaxCooperationSteps)
            {
                _body.Add(NewButton("loadout-coop-step-add", "連携の段を追加", () => Change($"loadout-coop-step-primary-{count}",
                    () => selection.TrySetCooperationStep(count, new CooperationTargetStep { primary = choices[0], backup = CooperationTarget.Sister }))));
            }
        }

        private static string TargetName(CooperationTarget target) => target switch
        {
            CooperationTarget.Knight => "騎士",
            CooperationTarget.LockedEnemy => "ロック中の敵",
            CooperationTarget.NearestEnemy => "最寄りの敵",
            CooperationTarget.LowestHealthEnemy => "残りHP割合が最も低い敵",
            _ => "シスター"
        };

        private CooperationWarpDestination? EquippedWarpDestination()
            => loadout.IsWarpCooperationEquipped ? loadout.CurrentWarpDestination : null;

        private void AddWarpDestination(string name, string title, CooperationWarpDestination destination)
        {
            bool selected = _displayedWarpDestination == destination;
            Button button = NewButton(name, selected ? title + "（選択中）" : title,
                () => Change(name, () => loadout.TrySetWarpDestination(destination)));
            MarkSelected(button, selected);
            _body.Add(button);
        }

        private void RenderShields()
        {
            const string clear = "loadout-shield-clear";
            int equipped = loadout.CurrentShieldId;
            Button clearButton = NewButton(clear, "盾を外す",
                () => Change(clear, () => loadout.TryEquipShield(PlayerCombatLoadoutSelection.k_EmptyItem)));
            clearButton.SetEnabled(equipped >= 0);
            AddActions(clearButton);
            AddChoices("shield", ItemCategory.Shield, loadout.Shields, option => option.ItemId, option => option.DisplayName,
                loadout.OwnsShield, equipped, loadout.TryEquipShield);
        }

        private void AddChoices<T>(string group, ItemCategory category, IReadOnlyList<T> options, Func<T, int> itemId, Func<T, string> displayName,
            Func<int, bool> owns, int equipped, Func<int, bool> change) where T : class
        {
            var choices = new VisualElement { name = "loadout-choices" };
            choices.AddToClassList("gear-grid");
            _body.Add(choices);
            foreach (T option in options)
            {
                if (option == null) { continue; }
                int id = itemId(option);
                if (!owns(id)) { continue; }
                string name = $"loadout-{group}-{id}";
                bool selected = id == equipped;
                string title = displayName(option);
                Button button = NewButton(name, title, () => Change(name, () => selected || change(id)));
                MarkSelected(button, selected);
                button.AddToClassList("gear-choice");
                button.tooltip = title;
                button.Add(ExpeditionItemDisplay.Artwork(itemPresentation, category, id));
                BindComparison(button, category, id, equipped, title, ExpeditionEquipmentDescription.Describe(option, loadout),
                    selected || choices.childCount == 0);
                choices.Add(button);
            }
            if (choices.childCount == 0) { _body.Add(new Label("所持している品がありません") { pickingMode = PickingMode.Ignore }); }
        }

        private void RenderGrowth()
        {
            _growthChanged = false;
            if (!CanEdit()) { return; }
            EquipmentStatus equipment = GameManager.Data.GetEquipmentStatus(_owner.Hash);
            if (equipment.usesDerivedWeightCapacity)
            {
                _body.Add(new Label($"重量 {equipment.totalWeight:0.##} / {equipment.maxWeightCapacity:0.##}")
                    { name = "loadout-equipment-weight", pickingMode = PickingMode.Ignore });
            }
            if (_progression == null || !_progression.isActiveAndEnabled)
            {
                _body.Add(new Label("能力値を表示できません") { pickingMode = PickingMode.Ignore });
                return;
            }
            int needed = _progression.ExpForNextLevel;
            _body.Add(new Label(needed > 0
                ? $"Lv. {_progression.Level}　経験値 {_progression.CurrentExp}/{needed}"
                : $"Lv. {_progression.Level}") { pickingMode = PickingMode.Ignore });
            CharacterVitalLimits limits = GameManager.Data.GetVitalLimits(_owner.Hash);
            _body.Add(new Label($"最大HP {limits.maxHp}　最大MP {limits.maxMp}　最大ST {limits.maxStamina:0.##}")
                { name = "loadout-growth-limits", pickingMode = PickingMode.Ignore });
            int points = _progression.AvailablePoints;
            _body.Add(new Label($"残り {points} pt") { name = "loadout-points", pickingMode = PickingMode.Ignore });
            StatModifier attributes = GameManager.Data.GetAttributes(_owner.Hash);
            foreach ((StatType stat, string title) in s_Attributes)
            {
                string name = $"loadout-stat-{stat}";
                Button button = NewButton(name, $"{title}　{AttributeValue(attributes, stat)}　+1",
                    () => Change(name, () => _progression.TryAllocatePoint(stat)));
                button.SetEnabled(_progression.CanAllocatePoint(stat));
                _body.Add(button);
            }
        }

        private static int AttributeValue(StatModifier attributes, StatType stat) => stat switch
        {
            StatType.Str => attributes.str, StatType.Dex => attributes.dex, StatType.Intel => attributes.intel,
            StatType.Vit => attributes.vit, StatType.Mnd => attributes.mnd, StatType.End => attributes.end,
            _ => 0,
        };

        private void Change(string focusName, Func<bool> change)
        {
            if (!CanEdit() || _page != PreparationPage.Loadout) { return; }
            bool accepted = change();
            if (!CanEdit()) { Close(); return; }
            if (!accepted) { _sounds.Reject(); }
            ShowStatus(accepted ? string.Empty : "変更できませんでした");
            RenderPage(focusName);
        }

        private void ShowStatus(string text)
        {
            _status.text = text;
            _status.style.display = text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static void Focus(Button button) => button.schedule.Execute(() =>
        {
            if (button.panel != null) { button.Focus(); }
        });

        private static void MarkSelected(Button button, bool selected)
            => button.EnableInClassList("expedition-menu-tab--selected", selected);

        private static Button NewButton(string name, string title, Action click)
        {
            var button = new Button(click) { name = name, text = title };
            button.AddToClassList("expedition-menu-button");
            return button;
        }
    }
}
