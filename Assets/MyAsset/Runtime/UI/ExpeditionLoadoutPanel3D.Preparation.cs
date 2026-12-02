using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public sealed partial class ExpeditionLoadoutPanel3D
    {
        private enum PreparationPage { Loadout, Items, Settings }

        [SerializeField] private VisualTreeAsset preparationTemplate;
        [SerializeField] private VisualTreeAsset inventoryPageTemplate;
        [SerializeField] private VisualTreeAsset inventoryRowTemplate;
        private readonly ExpeditionInventoryPage3D _inventory = new();
        private readonly Button[] _pageTabs = new Button[3];
        private readonly VisualElement[] _pages = new VisualElement[3];
        private PreparationPage _page;
        private PreparationPage _returnPage;

        private void BuildDocument(VisualElement root)
        {
            _root = root;
            _overlay = preparationTemplate.Instantiate();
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
                _pageTabs[(index + offset + _pageTabs.Length) % _pageTabs.Length].Focus();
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
                _pageTabs[i].EnableInClassList("expedition-menu-tab--selected", active);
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
                    _inventory.Show(host, loadout, itemPresentation, inventoryPageTemplate, inventoryRowTemplate);
                    break;
                case PreparationPage.Settings:
                    _config.OpenEmbedded(host, tab, _input.actions, configTemplate, configStyles, ReturnFromSettings);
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
