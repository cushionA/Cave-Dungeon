using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>タイトルと戦闘準備で共用する設定画面。開いた画面が引き続きUI入力を所有する。</summary>
    internal sealed class ExpeditionConfigPanel
    {
        private VisualElement _overlay;
        private VisualElement _returnPanel;
        private StyleEnum<DisplayStyle> _previousDisplay;
        private Button _opener;
        private VisualElement _card;
        private Label _help;
        private Label _result;
        private VisualElement _bindingControls;
        private ScrollView _list;
        private Button _cancelCapture;
        private ExpeditionKeyBindings _bindings;
        private bool _keyboardPage;
        private bool _gamepad;
        private int _captureFinishedFrame = -1;

        internal bool IsOpen => _overlay != null;

        internal void Open(VisualElement root, VisualElement returnPanel, Button opener, InputActionAsset actions)
        {
            if (IsOpen || root?.panel == null || returnPanel == null || opener == null || actions == null) { return; }
            _returnPanel = returnPanel;
            _previousDisplay = returnPanel.style.display;
            _opener = opener;
            _gamepad = false;
            _bindings = new ExpeditionKeyBindings(actions);
            _overlay = new VisualElement { name = "config-panel" };
            _overlay.style.position = Position.Absolute;
            _overlay.style.left = _overlay.style.top = _overlay.style.right = _overlay.style.bottom = 0;
            _overlay.style.alignItems = Align.Center;
            _overlay.style.justifyContent = Justify.Center;
            _overlay.style.backgroundColor = new Color(0.02f, 0.04f, 0.06f, 0.88f);
            _overlay.RegisterCallback<NavigationCancelEvent>(evt =>
            {
                evt.StopImmediatePropagation();
                if (_captureFinishedFrame == Time.frameCount) { return; }
                if (_bindings.IsListening) { _bindings.Cancel(); }
                else if (_keyboardPage) { ShowSettings(); }
                else { Close(); }
            }, TrickleDown.TrickleDown);
            _overlay.RegisterCallback<NavigationSubmitEvent>(evt =>
            {
                if (_captureFinishedFrame == Time.frameCount) { evt.StopImmediatePropagation(); }
            }, TrickleDown.TrickleDown);

            _card = new VisualElement();
            _card.style.width = Length.Percent(92f);
            _card.style.maxWidth = 590f;
            _card.style.maxHeight = Length.Percent(90f);
            _card.style.paddingTop = _card.style.paddingBottom = 14f;
            _card.style.paddingLeft = _card.style.paddingRight = 18f;
            _card.style.backgroundColor = new Color(0.075f, 0.10f, 0.14f);
            _card.style.color = Color.white;
            _overlay.Add(_card);
            returnPanel.style.display = DisplayStyle.None;
            root.Add(_overlay);
            _overlay.RegisterCallback<DetachFromPanelEvent>(evt =>
            {
                if (ReferenceEquals(evt.target, _overlay)) { FinishClose(restoreFocus: false, removeOverlay: false); }
            });
            ShowSettings();
        }

        internal void Close(bool restoreFocus = true) => FinishClose(restoreFocus, removeOverlay: true);

        private void FinishClose(bool restoreFocus, bool removeOverlay)
        {
            if (!IsOpen) { return; }
            var overlay = _overlay;
            var opener = _opener;
            _overlay = null;
            _bindings.Dispose();
            _bindings = null;
            if (removeOverlay) { overlay.RemoveFromHierarchy(); }
            else
            {
                // UIDocument が退避したツリーを再接続した場合も、終了済みのウィンドウを残さない。
                overlay.style.display = DisplayStyle.None;
                overlay.RegisterCallback<AttachToPanelEvent>(_ => overlay.schedule.Execute(overlay.RemoveFromHierarchy));
            }
            _returnPanel.style.display = _previousDisplay;
            _returnPanel = null;
            _opener = _cancelCapture = null;
            _card = _bindingControls = null;
            _list = null;
            _help = _result = null;
            _captureFinishedFrame = -1;
            if (restoreFocus && opener.panel != null) { Focus(opener); }
        }

        private void BeginPage(string title, string help)
        {
            _card.Clear();
            var heading = new Label(title) { pickingMode = PickingMode.Ignore };
            heading.style.fontSize = 22f;
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            _card.Add(heading);
            var controls = new Label("クリックで選択。方向キー・十字キーで移動し、Enter・パッド決定で選択、Esc・パッド戻るで戻ります。")
                { pickingMode = PickingMode.Ignore };
            controls.style.whiteSpace = WhiteSpace.Normal;
            _card.Add(controls);
            _help = new Label(help) { name = "config-help", pickingMode = PickingMode.Ignore };
            _help.style.whiteSpace = WhiteSpace.Normal;
            _help.style.minHeight = 36f;
            _card.Add(_help);
        }

        private void ShowSettings() => ShowSettings("config-bindings");

        private void ShowSettings(string focusId)
        {
            _keyboardPage = false;
            BeginPage("設定", "クリックまたは方向キー・十字キーで項目を選び、決定で変更します。");
            AddButton(_card, "config-bindings", "キーコンフィグ",
                "キーボード・マウス、ゲームパッドの探索・戦闘操作を確認・変更します。", ShowBindings);
            var label = new Label("アイテム表示") { pickingMode = PickingMode.Ignore };
            label.style.marginTop = 10f;
            _card.Add(label);
            var choices = new VisualElement();
            choices.style.flexDirection = FlexDirection.Row;
            _card.Add(choices);
            AddDisplayChoice(choices, ExpeditionItemDisplayMode.Details, "詳細", "効果・能力などの詳細を表示します。");
            AddDisplayChoice(choices, ExpeditionItemDisplayMode.IconAndFlavor, "アイコン＋フレーバー",
                "アイコンとアイテムにまつわる説明を表示します。");
            AddButton(_card, "config-close", "閉じる", "設定を閉じて元の画面に戻ります。", () => Close());
            Focus(_card.Q<Button>(focusId));
        }

        private void AddDisplayChoice(VisualElement parent, ExpeditionItemDisplayMode mode, string title, string help)
        {
            string id = mode == ExpeditionItemDisplayMode.Details ? "config-item-details" : "config-item-flavor";
            bool selected = ExpeditionItemDisplaySettings.Mode == mode;
            Button choice = AddButton(parent, id, selected ? $"{title}（選択中）" : title, help, () =>
            {
                ExpeditionItemDisplaySettings.Mode = mode;
                ShowSettings(id);
            });
            choice.style.flexGrow = 1;
        }

        private void ShowBindings()
        {
            _keyboardPage = true;
            BeginPage("キーコンフィグ", "変更する操作を選んでください。");
            _bindingControls = new VisualElement();
            _bindingControls.style.flexShrink = 1;
            _card.Add(_bindingControls);
            var devices = new VisualElement();
            devices.style.flexDirection = FlexDirection.Row;
            _bindingControls.Add(devices);
            foreach (bool gamepad in new[] { false, true })
            {
                string id = gamepad ? "config-gamepad" : "config-keyboard";
                string name = gamepad ? "ゲームパッド" : "キーボード・マウス";
                Button device = AddButton(devices, id, _gamepad == gamepad ? $"{name}（選択中）" : name,
                    $"{name}に割り当てた操作を表示します。", () =>
                    {
                        _gamepad = gamepad;
                        ShowBindings();
                    });
                device.style.flexGrow = 1;
            }
            _list = new ScrollView { name = "config-binding-list" };
            _list.style.flexShrink = 1;
            _list.style.minHeight = 48f;
            _bindingControls.Add(_list);
            FillBindings();
            AddButton(_bindingControls, "config-reset", "両方の割り当てを初期化",
                "キーボード・マウスとゲームパッドの操作を初期設定に戻します。", () =>
                {
                    _bindings.ResetToDefaults();
                    FillBindings();
                    _result.text = "割り当てを初期設定に戻しました。";
                });
            AddButton(_bindingControls, "config-back", "設定に戻る", "キーコンフィグを閉じます。", ShowSettings);
            _result = new Label { name = "config-binding-status", pickingMode = PickingMode.Ignore };
            _result.style.whiteSpace = WhiteSpace.Normal;
            _card.Add(_result);
            _cancelCapture = AddButton(_card, "config-cancel-binding", "入力待ちを取り消す",
                "この変更を取り消し、前の割り当てを使います。", () => _bindings.Cancel());
            _cancelCapture.style.display = DisplayStyle.None;
            Focus(_card.Q<Button>(_gamepad ? "config-gamepad" : "config-keyboard"));
        }

        private void FillBindings()
        {
            _list.Clear();
            foreach (var binding in _bindings.GetBindings(_gamepad))
            {
                string id = $"config-binding-{binding.Id:N}";
                AddButton(_list, id, $"{binding.Label}　{binding.DisplayName}",
                    $"{binding.Description}　現在の割り当ては{binding.DisplayName}です。選択すると変更できます。",
                    () => Listen(binding.Id, binding.Label, id));
            }
        }

        private void Listen(Guid bindingId, string label, string rowId)
        {
            if (_bindings.IsListening) { return; }
            if (!_bindings.BeginRebind(bindingId, message =>
            {
                if (!IsOpen || !_keyboardPage) { return; }
                _captureFinishedFrame = Time.frameCount;
                _bindingControls.SetEnabled(true);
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

        private Button AddButton(VisualElement parent, string id, string text, string help, Action clicked)
        {
            var button = new Button(clicked) { name = id, text = text, tooltip = help };
            button.style.minHeight = 29f;
            button.RegisterCallback<PointerEnterEvent>(_ => _help.text = help);
            button.RegisterCallback<FocusInEvent>(_ => _help.text = help);
            parent.Add(button);
            return button;
        }

        private static void Focus(Button button)
        {
            if (button?.panel == null) { return; }
            button.Focus();
            button.schedule.Execute(() =>
            {
                if (button.panel != null && button.panel.focusController.focusedElement == null
                    && button.enabledInHierarchy && button.resolvedStyle.display != DisplayStyle.None)
                {
                    button.Focus();
                }
            });
        }
    }
}
