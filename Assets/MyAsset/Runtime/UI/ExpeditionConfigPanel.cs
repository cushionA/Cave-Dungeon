using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>タイトルの設定画面と戦闘準備の設定タブは同じビューと入力を使用する。</summary>
    internal sealed partial class ExpeditionConfigPanel
    {
        internal const string TemplateAddress = "ui/config/expedition-config";

        private enum Page { Home, Keys, Audio, Display }
        private (VisualElement content, Label heading)[] _pages;
        private Page _page;
        private VisualElement _view;
        private VisualElement _returnPanel;
        private StyleEnum<DisplayStyle> _previousDisplay;
        private Button _opener;
        private Action _returnToTabs;
        private VisualElement _tabBar;
        private bool _tabBarWasEnabled;
        private VisualElement _bindingControls;
        private ScrollView _list;
        private VisualTreeAsset _rowTemplate;
        private Label _help;
        private Label _result;
        private Button _keyboard;
        private Button _gamepadButton;
        private string _keyboardLabel;
        private string _gamepadLabel;
        private Button _cancelCapture;
        private ExpeditionKeyBindings _bindings;
        private bool _gamepad;
        private int _captureFinishedFrame = -1;

        internal bool IsOpen => _view != null;
        internal bool Capturing => _bindings?.IsListening == true || (_view != null && _captureFinishedFrame == Time.frameCount);

        internal void Open(VisualElement root, VisualElement returnPanel, Button opener, InputActionAsset actions,
            VisualTreeAsset template, StyleSheet styles)
        {
            if (returnPanel == null || !Mount(root, actions, template, styles, embedded: false)) { return; }
            _returnPanel = returnPanel;
            _previousDisplay = returnPanel.style.display;
            _opener = opener;
            _returnPanel.style.display = DisplayStyle.None;
            ShowHome();
        }

        internal void OpenEmbedded(VisualElement host, Button opener, InputActionAsset actions,
            VisualTreeAsset template, StyleSheet styles, Action returnToTabs)
        {
            if (!Mount(host, actions, template, styles, embedded: true)) { return; }
            _tabBar = opener?.parent;
            _returnToTabs = returnToTabs;
            ShowHome();
        }

        private bool Mount(VisualElement host, InputActionAsset actions, VisualTreeAsset template, StyleSheet styles, bool embedded)
        {
            if (IsOpen || host?.panel == null || template == null || actions == null) { return false; }
            TemplateContainer view = template.Instantiate();
            view.name = "config-panel";
            view.AddToClassList(embedded ? "config-embedded" : "config-overlay");
            if (!embedded) { view.AddToClassList("expedition-menu-backdrop"); }
            if (styles != null) { view.styleSheets.Add(styles); }
            var row = view.Q<TemplateContainer>("config-binding-row-template");
            if (row?.templateSource == null)
            {
                Debug.LogError("設定テンプレートに入力割当行のテンプレートがありません。", template);
                return false;
            }
            _rowTemplate = row.templateSource;
            row.RemoveFromHierarchy();
            _view = view;
            _pages = new[]
            {
                (view.Q("config-home"), view.Q<Label>("config-title")),
                (view.Q("config-keys"), view.Q<Label>("config-keys-title")),
                (view.Q("config-audio-page"), view.Q<Label>("config-audio-title")),
                (view.Q("config-display-page"), view.Q<Label>("config-display-title")),
            };
            _bindingControls = view.Q("config-binding-controls");
            _list = view.Q<ScrollView>("config-binding-list");
            _help = view.Q<Label>("config-help");
            _result = view.Q<Label>("config-binding-status");
            _bindings = new ExpeditionKeyBindings(actions);
            _gamepad = false;
            BindDeviceSettings();
            Bind("config-bindings", ShowBindings);
            Bind("config-close", Leave);
            _keyboard = Bind("config-keyboard", () => SelectDevice(false));
            _gamepadButton = Bind("config-gamepad", () => SelectDevice(true));
            _keyboardLabel = _keyboard.text;
            _gamepadLabel = _gamepadButton.text;
            Bind("config-back", ShowHome);
            Bind("config-reset", () =>
            {
                _bindings.ResetToDefaults();
                FillBindings();
                _result.text = "割り当てを初期設定に戻しました。";
            });
            _cancelCapture = Bind("config-cancel-binding", () => _bindings.Cancel());
            view.RegisterCallback<NavigationCancelEvent>(OnCancel, TrickleDown.TrickleDown);
            view.RegisterCallback<NavigationSubmitEvent>(evt =>
            {
                if (_captureFinishedFrame == Time.frameCount) { evt.StopImmediatePropagation(); }
            }, TrickleDown.TrickleDown);
            view.RegisterCallback<DetachFromPanelEvent>(evt =>
            {
                if (ReferenceEquals(evt.target, _view)) { FinishClose(restoreFocus: false, removeView: false); }
            });
            host.Add(view);
            return true;
        }

        private Button Bind(string id, Action action)
        {
            Button button = _view.Q<Button>(id);
            Bind(button, action);
            return button;
        }

        private void Bind(Button button, Action action)
        {
            button.clicked += action;
            BindHelp(button);
        }

        private void BindHelp(VisualElement control)
        {
            control.RegisterCallback<PointerEnterEvent>(_ => _help.text = control.tooltip);
            control.RegisterCallback<FocusInEvent>(_ => _help.text = control.tooltip);
        }

        private void OnCancel(NavigationCancelEvent evt)
        {
            evt.StopImmediatePropagation();
            if (_captureFinishedFrame == Time.frameCount) { return; }
            if (_bindings.IsListening) { _bindings.Cancel(); }
            else if (_page != Page.Home) { ShowHome(); }
            else { Leave(); }
        }

        private void Leave()
        {
            Action resume = _returnToTabs;
            Close();
            resume?.Invoke();
        }

        internal void Close(bool restoreFocus = true) => FinishClose(restoreFocus, removeView: true);

        private void FinishClose(bool restoreFocus, bool removeView)
        {
            if (!IsOpen) { return; }
            VisualElement view = _view;
            Button opener = _opener;
            UnbindDeviceSettings();
            _view = null;
            if (_bindings.IsListening) { _tabBar?.SetEnabled(_tabBarWasEnabled); }
            _bindings.Dispose();
            _bindings = null;
            if (removeView) { view.RemoveFromHierarchy(); }
            else
            {
                // UIDocument が退避したツリーを再接続した場合も、終了済みのウィンドウを残さない。
                view.style.display = DisplayStyle.None;
                view.RegisterCallback<AttachToPanelEvent>(_ => view.schedule.Execute(view.RemoveFromHierarchy));
            }
            if (_returnPanel != null) { _returnPanel.style.display = _previousDisplay; }
            _returnPanel = _tabBar = _bindingControls = null;
            _pages = null;
            _page = Page.Home;
            _opener = _keyboard = _gamepadButton = _cancelCapture = null;
            _returnToTabs = null;
            _list = null;
            _rowTemplate = null;
            _help = _result = null;
            _keyboardLabel = _gamepadLabel = null;
            _captureFinishedFrame = -1;
            if (restoreFocus) { Focus(opener); }
        }

        private void ShowHome()
        {
            string opener = _page switch { Page.Audio => "config-audio", Page.Display => "config-display", _ => "config-bindings" };
            SetPage(Page.Home);
            Focus(_view.Q<Button>(opener));
        }

        private void SetPage(Page page)
        {
            if (_page == Page.Audio || _page == Page.Display) { ExpeditionDeviceSettings.SavePending(); }
            _page = page;
            var card = _view.Q("config-card");
            card.EnableInClassList("config-card--audio", page == Page.Audio);
            card.EnableInClassList("config-card--display", page == Page.Display);
            for (int i = 0; i < _pages.Length; i++)
            {
                var visibility = i == (int)page ? DisplayStyle.Flex : DisplayStyle.None;
                _pages[i].content.style.display = visibility;
                _pages[i].heading.style.display = visibility;
            }
        }

        private void ShowBindings()
        {
            SetPage(Page.Keys);
            _result.text = string.Empty;
            _cancelCapture.style.display = DisplayStyle.None;
            SelectDevice(_gamepad);
        }

        private void SelectDevice(bool gamepad)
        {
            _gamepad = gamepad;
            _keyboard.text = gamepad ? _keyboardLabel : $"{_keyboardLabel}（選択中）";
            _gamepadButton.text = gamepad ? $"{_gamepadLabel}（選択中）" : _gamepadLabel;
            _keyboard.EnableInClassList("expedition-menu-tab--selected", !gamepad);
            _gamepadButton.EnableInClassList("expedition-menu-tab--selected", gamepad);
            FillBindings();
            Focus(gamepad ? _gamepadButton : _keyboard);
        }

        private void FillBindings()
        {
            _list.Clear();
            foreach (var binding in _bindings.GetBindings(_gamepad))
            {
                TemplateContainer row = _rowTemplate.Instantiate();
                Button button = row.Q<Button>("binding-button");
                button.name = $"config-binding-{binding.Id:N}";
                button.text = $"{binding.Label}　{binding.DisplayName}";
                button.tooltip = $"{binding.Description}　現在の割り当ては{binding.DisplayName}です。選択すると変更できます。";
                Bind(button, () => Listen(binding.Id, binding.Label, button.name));
                _list.Add(row);
            }
        }

        private void Listen(Guid bindingId, string label, string rowId)
        {
            if (_bindings.IsListening) { return; }
            if (!_bindings.BeginRebind(bindingId, message =>
            {
                if (!IsOpen) { return; }
                _captureFinishedFrame = Time.frameCount;
                _bindingControls.SetEnabled(true);
                _tabBar?.SetEnabled(_tabBarWasEnabled);
                _cancelCapture.style.display = DisplayStyle.None;
                _result.text = message;
                FillBindings();
                Focus(_list.Q<Button>(rowId));
            }, PointerOverCancel))
            {
                _result.text = "この割り当ては今は変更できません。";
                return;
            }
            _bindingControls.SetEnabled(false);
            if (_tabBar != null) { _tabBarWasEnabled = _tabBar.enabledSelf; _tabBar.SetEnabled(false); }
            _cancelCapture.style.display = DisplayStyle.Flex;
            _result.text = $"{label}に割り当てるキー・ボタンを押して離してください。スティックは倒して中央に戻してください。Esc・パッド戻るで取り消せます。";
            Focus(_cancelCapture);
        }

        private bool PointerOverCancel()
        {
            if (_cancelCapture?.panel == null || Mouse.current == null) { return false; }
            Vector2 screen = Mouse.current.position.ReadValue();
            var point = RuntimePanelUtils.ScreenToPanel(_cancelCapture.panel, new Vector2(screen.x, Screen.height - screen.y));
            var picked = _cancelCapture.panel.Pick(point);
            return picked == _cancelCapture || (picked != null && _cancelCapture.Contains(picked));
        }

        private static void Focus(VisualElement control)
        {
            if (control?.panel == null) { return; }
            control.Focus();
            control.schedule.Execute(() =>
            {
                if (control.panel != null && control.panel.focusController.focusedElement == null
                    && control.enabledInHierarchy && control.resolvedStyle.display != DisplayStyle.None) { control.Focus(); }
            });
        }
    }
}
