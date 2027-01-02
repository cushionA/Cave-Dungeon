using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public sealed partial class ExpeditionLoadoutPanel3D
    {
        private enum PreparationPage { Loadout, Items, Settings }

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
        private readonly Button[] _pageTabs = new Button[3];
        private readonly VisualElement[] _pages = new VisualElement[3];
        private PreparationPage _page;
        private PreparationPage _returnPage;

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

        private void BuildDocument(VisualElement root)
        {
            _root = root;
            _overlay = PreparationTemplate.Instantiate();
            _overlay.name = "expedition-loadout";
            _overlay.AddToClassList("expedition-preparation-overlay");
            _overlay.AddToClassList("expedition-menu-backdrop");
            _overlay.RegisterCallback<NavigationCancelEvent>(evt =>
            {
                evt.StopPropagation();
                if (_page == PreparationPage.Settings) { ReturnFromSettings(); }
                else { Close(); }
            });
            BindTab(PreparationPage.Loadout, "loadout");
            BindTab(PreparationPage.Items, "items");
            BindTab(PreparationPage.Settings, "settings");
            _pageTabs[(int)PreparationPage.Items].SetEnabled(InventoryPageTemplate != null && InventoryRowTemplate != null);
            _pageTabs[(int)PreparationPage.Settings].SetEnabled(ConfigTemplate != null);
            BindFieldSave();
            _overlay.Q<Button>("loadout-close").clicked += Close;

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
        }

        private void BindFieldSave()
        {
            Button button = _overlay.Q<Button>("prep-save");
            Label result = _overlay.Q<Label>("prep-save-result");
            if (button == null || result == null) { return; }
            ExpeditionSavePoint3D point = null;
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                if (root.TryGetComponent(out ExpeditionSavePoint3D owner) && owner.TryGetKnight(out var actor) && actor == _owner)
                {
                    point = owner;
                    break;
                }
            }
            if (point == null) { button.style.display = DisplayStyle.None; return; }
            button.clicked += () =>
            {
                if (!CanEdit() || point == null || result.panel == null) { return; }
                result.text = !point.CanSaveAtCurrentPosition
                    ? (ExpeditionSaveSafety3D.IsInCombat(_knight) ? "戦闘中はセーブできません。" : "今はセーブできません。")
                    : point.TrySaveAtCurrentPosition() ? "現在地でセーブしました。" : "セーブに失敗しました。";
                result.style.display = DisplayStyle.Flex;
            };
        }

        private void BindTab(PreparationPage page, string id)
        {
            Button tab = _overlay.Q<Button>("prep-tab-" + id);
            int index = (int)page;
            _pageTabs[index] = tab;
            _pages[index] = _overlay.Q("prep-page-" + id);
            tab.clicked += () => { if (CanEdit() && _page != page) { ShowPage(page); } };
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
                    _pageTabs[next].Focus();
                    break;
                }
            });
        }

        private void ShowPage(PreparationPage page)
        {
            if (page == PreparationPage.Settings) { _returnPage = _page; }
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
            switch (page)
            {
                case PreparationPage.Loadout:
                    ShowStatus(string.Empty);
                    RenderPage();
                    break;
                case PreparationPage.Items:
                    _inventory.Show(host, loadout, itemPresentation, InventoryPageTemplate, InventoryRowTemplate);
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
            _pageTabs[(int)PreparationPage.Settings].Focus();
        }
    }
}
