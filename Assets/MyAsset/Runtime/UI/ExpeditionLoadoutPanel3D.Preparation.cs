using System;
using Game.Core;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public sealed partial class ExpeditionLoadoutPanel3D
    {
        private enum PreparationPage : byte { Loadout, Items, Status, Settings }

        internal const string PreparationAddress = "ui/preparation/tabs";
        internal const string InventoryPageAddress = "ui/preparation/inventory-page";
        internal const string InventoryRowAddress = "ui/preparation/inventory-row";

        [SerializeField] private VisualTreeAsset preparationTemplate;
        [SerializeField] private VisualTreeAsset inventoryPageTemplate;
        [SerializeField] private VisualTreeAsset inventoryRowTemplate;
        private AddressableInitializer _templateOwner;
        private VisualTreeAsset _loadedPreparation;
        private VisualTreeAsset _loadedInventoryPage;
        private VisualTreeAsset _loadedInventoryRow;
        private VisualTreeAsset _loadedConfig;
        private readonly ExpeditionInventoryPage3D _inventory = new();
        private readonly Button[] _pageTabs = new Button[4];
        private readonly VisualElement[] _pages = new VisualElement[4];
        private PreparationPage _page;
        private PreparationPage _returnPage;
        private string _returnSelection;

        private VisualTreeAsset PreparationTemplate => ResolveTemplate(preparationTemplate, _loadedPreparation);
        private VisualTreeAsset InventoryPageTemplate => ResolveTemplate(inventoryPageTemplate, _loadedInventoryPage);
        private VisualTreeAsset InventoryRowTemplate => ResolveTemplate(inventoryRowTemplate, _loadedInventoryRow);
        private VisualTreeAsset ConfigTemplate => ResolveTemplate(configTemplate, _loadedConfig);

        internal bool HasPreparationTemplates => PreparationTemplate != null && InventoryPageTemplate != null
            && InventoryRowTemplate != null && ConfigTemplate != null;

        private void Start() => LoadTemplatesAsync().Forget();

        private async UniTask LoadTemplatesAsync()
        {
            if (HasPreparationTemplates) { return; }
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (streaming == null || !streaming.TryGetComponent(out AddressableInitializer owner)) { return; }

            _templateOwner = owner;
            (VisualTreeAsset preparation, VisualTreeAsset page, VisualTreeAsset row, VisualTreeAsset config) = await UniTask.WhenAll(
                LoadTemplateAsync(owner, preparationTemplate, PreparationAddress),
                LoadTemplateAsync(owner, inventoryPageTemplate, InventoryPageAddress),
                LoadTemplateAsync(owner, inventoryRowTemplate, InventoryRowAddress),
                LoadTemplateAsync(owner, configTemplate, ExpeditionConfigPanel.TemplateAddress));
            if (this == null || owner == null) { return; }
            _loadedPreparation = preparation;
            _loadedInventoryPage = page;
            _loadedInventoryRow = row;
            _loadedConfig = config;
        }

        private async UniTask<VisualTreeAsset> LoadTemplateAsync(AddressableInitializer owner, VisualTreeAsset authored, string address)
        {
            if (authored != null) { return null; }
            try { return await owner.LoadStartupAssetAsync<VisualTreeAsset>(address); }
            catch (OperationCanceledException) { return null; }
            catch (Exception error)
            {
                if (this != null) { Debug.LogException(error, this); }
                return null;
            }
        }

        private VisualTreeAsset ResolveTemplate(VisualTreeAsset authored, VisualTreeAsset loaded)
            => authored != null ? authored : _templateOwner != null ? loaded : null;

        private Button BuildDocument(VisualElement root)
        {
            _root = _document.rootVisualElement;
            _overlay = PreparationTemplate.Instantiate();
            _overlay.name = "expedition-loadout";
            _overlay.AddToClassList("expedition-preparation-overlay");
            _overlay.AddToClassList("expedition-menu-backdrop");
            _overlay.RegisterCallback<NavigationCancelEvent>(evt =>
            {
                evt.StopPropagation();
                if (_page == PreparationPage.Settings) { ReturnFromSettings(); }
                else if (_page == PreparationPage.Items && _inventory.Back()) { return; }
                else if (_page == PreparationPage.Loadout && _returnToStatus) { BackToStatus(); }
                else if (_page == PreparationPage.Loadout && _section == Section.Belt) { ReturnFromBelt(); }
                else { Close(); }
            });
            BindTab(PreparationPage.Loadout, "loadout");
            BindTab(PreparationPage.Items, "items");
            BindTab(PreparationPage.Status, "status");
            BindTab(PreparationPage.Settings, "settings");
            _pageTabs[(int)PreparationPage.Items].SetEnabled(InventoryPageTemplate != null && InventoryRowTemplate != null);
            _pageTabs[(int)PreparationPage.Settings].SetEnabled(ConfigTemplate != null);
            BindFieldSave();
            Button close = _overlay.Q<Button>("loadout-close");
            close.clicked += Close;
            if (_resume != null)
            {
                close.name = "pause-resume";
                close.text = "再開";
                close.RegisterCallback<NavigationMoveEvent>(evt =>
                {
                    if (evt.direction != NavigationMoveEvent.Direction.Right) { return; }
                    close.focusController.IgnoreEvent(evt);
                    evt.StopPropagation();
                    _pageTabs[(int)_page].Focus();
                });
            }
            _mapButton = _overlay.Q<Button>("pause-map");
            _mapButton.clicked += OpenMap;
            _mapButton.style.display = _belt != null && _belt.WorldMap != null ? DisplayStyle.Flex : DisplayStyle.None;
            _preview = _overlay.Q<ScrollView>("prep-preview");
            _previewHeader = _preview.Q("prep-preview-header");
            _previewDetail = _preview.Q("prep-preview-detail");
            _comparison = _preview.Q<Label>("prep-comparison");
            _hint = _overlay.Q<Label>("prep-hint");
            _overlay.RegisterCallback<PointerUpEvent>(_ =>
            {
                if (_overlay != null && !(_overlay.focusController?.focusedElement is VisualElement focused && _overlay.Contains(focused)))
                {
                    _pageTabs[(int)_page].Focus();
                }
            });
            _sounds = new ExpeditionMenuSounds(_overlay, gameObject);
            BindStatus();

            var sections = _overlay.Q("prep-loadout-sections");
            for (int i = 0; i < s_Sections.Length; i++)
            {
                var section = (Section)i;
                (string id, string label) = s_Sections[i];
                Button button = NewButton($"loadout-tab-{id}", label, () => Select(section));
                if (!IsSectionAvailable(section)) { button.style.display = DisplayStyle.None; }
                _tabs[i] = button;
                sections.Add(button);
            }
            _body = _overlay.Q<ScrollView>("prep-loadout-body");
            _status = _overlay.Q<Label>("loadout-status");
            root.Add(_overlay);
            return close;
        }

        private void BindFieldSave()
        {
            Button button = _overlay.Q<Button>("prep-save");
            Label result = _overlay.Q<Label>("prep-save-result");
            if (button == null || result == null) { return; }
            ExpeditionSavePoint3D point = _savePoint;
            if (point == null || !point.TryGetKnight(out ActorRef actor) || actor != _owner) { button.style.display = DisplayStyle.None; return; }
            button.clicked += () =>
            {
                if (!CanEdit() || point == null || result.panel == null) { return; }
                bool canSave = point.CanSaveAtCurrentPosition;
                bool isSaved = canSave && point.TrySaveAtCurrentPosition();
                if (!isSaved) { _sounds.Reject(); }
                result.text = !canSave
                    ? (ExpeditionSaveSafety3D.IsInCombat(_knight) ? "戦闘中はセーブできません。" : "今はセーブできません。")
                    : isSaved ? "現在地でセーブしました。" : "セーブに失敗しました。";
                result.style.display = DisplayStyle.Flex;
            };
        }

        private void BindTab(PreparationPage page, string id)
        {
            Button tab = _overlay.Q<Button>("prep-tab-" + id);
            int index = (int)page;
            _pageTabs[index] = tab;
            _pages[index] = _overlay.Q("prep-page-" + id);
            tab.clicked += () => { if (CanEdit() && _page != page && !_config.Capturing) { ShowPage(page); } };
            tab.RegisterCallback<NavigationMoveEvent>(evt =>
            {
                int offset = evt.direction switch
                {
                    NavigationMoveEvent.Direction.Left => -1,
                    NavigationMoveEvent.Direction.Right => 1,
                    _ => 0,
                };
                if (offset == 0) { return; }
                tab.focusController.IgnoreEvent(evt);
                evt.StopPropagation();
                int next = index;
                for (int i = 1; i < _pageTabs.Length; i++)
                {
                    next = (next + offset + _pageTabs.Length) % _pageTabs.Length;
                    if (!_pageTabs[next].enabledInHierarchy) { continue; }
                    ShowPage((PreparationPage)next);
                    _pageTabs[next].Focus();
                    break;
                }
            });
        }

        private void ShowPage(PreparationPage page)
        {
            if (page == PreparationPage.Settings)
            {
                _returnPage = _page;
                VisualElement focused = _overlay.focusController?.focusedElement as VisualElement;
                _returnSelection = focused != null && _pages[(int)_page].Contains(focused) ? focused.name : null;
            }
            else if (_page != PreparationPage.Settings || page != _returnPage) { _returnToStatus = false; }
            if (_belt != null) { _belt.DetachEditor(); }
            _config.Close(restoreFocus: false);
            _inventory.Close();
            _page = page;
            for (int i = 0; i < _pages.Length; i++)
            {
                bool active = i == (int)page;
                _pages[i].style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
                MarkSelected(_pageTabs[i], active);
            }

            VisualElement host = _pages[(int)page];
            Button tab = _pageTabs[(int)page];
            _hint.text = "← → 上段タブ  ／  LB・RB 切替　　 決定  Enter・A　　 戻る  Esc・B";
            switch (page)
            {
                case PreparationPage.Loadout:
                    ShowStatus(string.Empty);
                    RenderPage();
                    break;
                case PreparationPage.Items:
                    _inventory.Show(host, loadout, itemPresentation, InventoryPageTemplate, InventoryRowTemplate);
                    break;
                case PreparationPage.Status:
                    RenderStatus();
                    break;
                case PreparationPage.Settings:
                    _config.OpenEmbedded(host, tab, _input.actions, ConfigTemplate, configStyles, ReturnFromSettings);
                    return;
            }
            tab.Focus();
        }

        private void ReturnFromSettings()
        {
            if (!CanEdit()) { Close(); return; }
            ShowPage(_returnPage);
            VisualElement previous = string.IsNullOrEmpty(_returnSelection) ? null : _pages[(int)_page].Q(_returnSelection);
            if (previous != null && previous.focusable && previous.enabledInHierarchy) { previous.Focus(); }
            else { _pageTabs[(int)PreparationPage.Settings].Focus(); }
            _returnSelection = null;
        }

        private Button _mapButton;
        private ScrollView _preview;
        private VisualElement _previewHeader;
        private VisualElement _previewDetail;
        private Label _comparison;
        private Label _hint;
        private bool _inMap;
        private bool _inTactics;
        private ExpeditionMenuSounds _sounds;

        private VisualElement MenuView => _resume != null ? _host : _overlay;

        private void OpenMap()
        {
            if (!CanEdit() || _inMap || _belt == null || _belt.WorldMap == null) { return; }
            _inMap = true;
            MenuView.style.display = DisplayStyle.None;
            if (!_belt.WorldMap.TryOpenFromPause(ReturnFromMap)) { ReturnFromMap(); }
        }

        private void ReturnFromMap()
        {
            if (!_inMap) { return; }
            _inMap = false;
            MenuView.style.display = DisplayStyle.Flex;
            Focus(_mapButton);
        }

        private void HideChildren()
        {
            if (_inMap)
            {
                _inMap = false;
                if (_belt != null && _belt.WorldMap != null) { _belt.WorldMap.CloseOpenedFromPause(); }
            }
            if (_inTactics && _tacticsEditor != null) { _tacticsEditor.gameObject.SetActive(false); }
            _inTactics = false;
            _sounds = null;
            _mapButton = null;
            _preview = null;
            _previewHeader = _previewDetail = null;
            _comparison = _hint = null;
            ClearStatus();
        }

        private void ReturnFromBelt()
        {
            Select(IsSectionAvailable(_beforeBelt) ? _beforeBelt : Section.Weapons);
            Focus(_tabs[(int)Section.Belt]);
        }

        private void UpdateNavigation()
        {
            if (_inTactics)
            {
                if (_tacticsEditor == null || !_tacticsEditor.isActiveAndEnabled)
                {
                    _inTactics = false;
                    MenuView.style.display = DisplayStyle.Flex;
                    BackToStatus();
                }
                return;
            }
            if (_inMap || _config.Capturing) { return; }
            if (_page == PreparationPage.Status) { RefreshStatus(); }
            if (_page == PreparationPage.Loadout && _section == Section.Belt && !IsSectionAvailable(Section.Belt)) { Close(); return; }
            if (_overlay.focusController?.focusedElement is VisualElement focus && !_overlay.Contains(focus)) { return; }
            foreach (InputDevice device in _input.devices)
            {
                if (device is not Gamepad pad) { continue; }
                int delta = pad.rightShoulder.wasPressedThisFrame ? 1 : pad.leftShoulder.wasPressedThisFrame ? -1 : 0;
                if (delta == 0) { continue; }
                int next = (int)_page;
                do { next = (next + delta + _pages.Length) % _pages.Length; }
                while (!_pageTabs[next].enabledInHierarchy && next != (int)_page);
                if (next != (int)_page) { _sounds.Move(); ShowPage((PreparationPage)next); }
                break;
            }
        }
    }
}
