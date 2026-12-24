using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Game.Core;

namespace Game.Runtime
{
    /// <summary>
    /// 仲間AI設定画面のMonoBehaviourコントローラ。
    /// CompanionAISettingsLogic をラップし、UXML要素のバインドとイベントハンドリングを担う。
    /// ToolTip はカスタム実装（パッド操作時のフォーカスにも反応する）。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public partial class CompanionAISettingsController : MonoBehaviour
    {
        [Header("Style Sheet (explicit load)")]
        [SerializeField] private StyleSheet _styleSheet;

        [Header("Registries (optional injection)")]
        [SerializeField] private bool _useSharedRegistries = false;

        [Header("Attack Catalog (Attack/Cast の候補元)")]
        [Tooltip("仲間が使える AttackInfo の一覧。Attack/Cast の行動ピッカーで参照される。")]
        [SerializeField] private AttackInfo[] _attackCatalog;

        [Header("Item Catalog (アイテム使用 タブの候補元)")]
        [Tooltip("仲間が使えるアイテムの一覧（UI用プレースホルダー）。将来 ItemInfo テーブルに差し替え。")]
        [SerializeField] private CompanionItemEntry[] _itemCatalog;

        [Header("Action Type Registry (任意注入)")]
        [Tooltip("解放済みアクションを参照するレジストリ。null の場合はデフォルト（全 Instant/Sustained を許可）で動作")]
        [SerializeField] private bool _useActionTypeRegistry = false;

        [Header("Input (パッド/キーボード ショートカット)")]
        [Tooltip("Cancel/MenuSave/MenuSaveAsPreset を購読する InputActionAsset。未設定なら入力購読をスキップし、マウス/クリックのみで動作する。")]
        [SerializeField] private InputActionAsset _inputActionAsset;

        [SerializeField] private CompanionController3D companion3D;
        private CharacterActor3D _companionActor3D;
        private ActorRef _editedActor3D;

        // 純ロジック
        private CompanionAISettingsLogic _logic;
        private ModePresetRegistry _modeRegistry;
        private TacticalPresetRegistry _tacticalRegistry;
        private TacticalPresetRegistry _ownedTacticalRegistry;
        private SaveManager _presetSaves;
        private ActionTypeRegistry _actionTypeRegistry;

        // UI参照
        private UIDocument _uiDocument;
        private VisualElement _root;
        private Button _backButton;
        private Label _dirtyIndicator;
        private Button _tacticTabButton;
        private Button _shortcutTabButton;
        private VisualElement _tacticTab;
        private VisualElement _shortcutTab;

        // 戦術リスト
        private VisualElement _currentTacticContainer;
        private Label _presetSectionLabel;
        private ScrollView _presetScroll;
        private Button _addPresetButton;
        private VisualElement _tacticListEmptyState;

        // エディタ
        private TextField _configNameField;
        private Button _saveButton;
        private Button _applyPresetButton;
        private Button _saveAsPresetButton;
        private VisualElement _modeSlotsContainer;
        private VisualElement _modesEmptyState;
        private VisualElement _transitionList;

        // ショートカット
        private DropdownField[] _shortcutDropdowns = new DropdownField[k_ShortcutSlotCount];

        // ダイアログ・ツールチップ
        private VisualElement _dialogLayer;
        private VisualElement _tooltipPanel;
        private Label _tooltipText;
        private VisualElement _hoveredHelp;
        private VisualElement _focusedHelp;
        private VisualElement _displayedHelp;

        // トースト
        private Label _toastLabel;
        private IVisualElementScheduledItem _toastHideScheduled;

        // 入力
        private VisualElement _footerBar;
        private InputAction _cancelAction;
        private IDisposable _menuInput;
        private PlayerCharacterInput3D _menuOwner;
        private bool _enabledCancel, _enabledSave, _enabledSavePreset;
        private InputAction _menuSaveAction;
        private InputAction _menuSaveAsPresetAction;

        // 動的ハンドラ退避用（購読解除のため）
        private readonly List<Action> _unsubscribeActions = new List<Action>();

        private const int k_ShortcutSlotCount = 4;

        // 新規モード追加時のデフォルト判定間隔（min/max 秒）。ゆらぎ範囲。
        private const float k_DefaultJudgeIntervalMin = 0.4f;
        private const float k_DefaultJudgeIntervalMax = 0.6f;

        // トースト通知の表示時間（ミリ秒）。USSトランジションのフェードアウトと重ならないよう余裕を取る。
        private const int k_ToastVisibleDurationMs = 2200;
        // 保存ボタンのフラッシュ持続時間（ミリ秒）。transition-duration(--dur-base=0.15s)×2〜3 くらいが自然。
        private const int k_SaveFlashDurationMs = 380;
        // ダイアログ表示後に初期フォーカスを遷移させるまでの遅延（ミリ秒）。
        // VisualElement が表示完了→レイアウト確定→フォーカス可能になるまでの猶予。
        // 短すぎると Focus() が no-op になる、長すぎるとユーザーが先に入力してしまう。
        private const long k_DialogFocusDelayMs = 50;

        /// <summary>
        /// トースト通知の種別。色アクセント（success=緑/error=赤/info=青）の切替に使う。
        /// </summary>
        public enum ToastKind
        {
            Success,
            Error,
            Info,
        }

        // =========================================================================
        // Lifecycle
        // =========================================================================

        private void Awake()
        {
            _uiDocument = GetComponent<UIDocument>();

            if (!_useSharedRegistries || _modeRegistry == null || _tacticalRegistry == null)
            {
                _modeRegistry = new ModePresetRegistry();
                _tacticalRegistry = new TacticalPresetRegistry(_modeRegistry);
                _ownedTacticalRegistry = _tacticalRegistry;
            }
            _logic = new CompanionAISettingsLogic(_modeRegistry, _tacticalRegistry);

            // 外部注入済みなら尊重し、そうでない場合のみデフォルトを生成する。
            if (_actionTypeRegistry == null && _useActionTypeRegistry)
            {
                _actionTypeRegistry = new ActionTypeRegistry();
            }
        }

        private void OnEnable()
        {
            _root = _uiDocument.rootVisualElement;
            VisualElement uxmlRoot = _root?.Q("companion-ai-settings-root");
            if (uxmlRoot == null)
            {
                _root = null;
                return;
            }

            // StyleSheet を明示ロード（UXML の <Style src> に依存しない）
            if (_styleSheet != null && !_root.styleSheets.Contains(_styleSheet))
            {
                _root.styleSheets.Add(_styleSheet);
            }

            // UXML のルート要素が画面全体を覆うよう保険を入れる（USS が効かない場合の fallback）
            uxmlRoot.style.position = Position.Absolute;
            uxmlRoot.style.left = 0;
            uxmlRoot.style.top = 0;
            uxmlRoot.style.right = 0;
            uxmlRoot.style.bottom = 0;
            uxmlRoot.style.flexDirection = FlexDirection.Column;

            QueryElements();
            RegisterEventHandlers();
            BindMenuInput();
            LoadCompanionTactic();
            RefreshAll();
        }

        private void Start()
        {
            if (_root != null && !_editedActor3D.IsValid && LoadCompanionTactic()) { RefreshAll(); }
        }

        private void OnDisable()
        {
            if (_presetSaves != null) { _presetSaves.Loaded -= OnPresetSlotLoaded; }
            _presetSaves = null;
            ReleaseMenuInput();
            UnregisterEventHandlers();
        }

        private void OnDestroy()
        {
            _ownedTacticalRegistry?.Dispose();
        }

        // =========================================================================
        // Query / Register
        // =========================================================================

        private void QueryElements()
        {
            _backButton = _root.Q<Button>("back-button");
            _dirtyIndicator = _root.Q<Label>("dirty-indicator");
            _tacticTabButton = _root.Q<Button>("tactic-tab-button");
            _shortcutTabButton = _root.Q<Button>("shortcut-tab-button");
            _tacticTab = _root.Q<VisualElement>("tactic-tab");
            _shortcutTab = _root.Q<VisualElement>("shortcut-tab");

            _currentTacticContainer = _root.Q<VisualElement>("current-tactic-container");
            _presetSectionLabel = _root.Q<Label>("preset-section-label");
            _presetScroll = _root.Q<ScrollView>("preset-scroll");
            _addPresetButton = _root.Q<Button>("add-preset-button");
            _tacticListEmptyState = _root.Q<VisualElement>("tactic-list-empty-state");

            _configNameField = _root.Q<TextField>("config-name-field");
            _saveButton = _root.Q<Button>("save-button");
            _applyPresetButton = _root.Q<Button>("apply-preset-button");
            _saveAsPresetButton = _root.Q<Button>("save-as-preset-button");
            _modeSlotsContainer = _root.Q<VisualElement>("mode-slots-container");
            _modesEmptyState = _root.Q<VisualElement>("modes-empty-state");
            _transitionList = _root.Q<VisualElement>("transition-list");

            for (int i = 0; i < k_ShortcutSlotCount; i++)
            {
                _shortcutDropdowns[i] = _root.Q<DropdownField>("shortcut-dropdown-" + i);
            }

            _dialogLayer = _root.Q<VisualElement>("dialog-layer");
            _tooltipPanel = _root.Q<VisualElement>("tooltip-panel");
            _tooltipText = _root.Q<Label>("tooltip-text");
            _toastLabel = _root.Q<Label>("toast-label");
            _footerBar = _root.Q<VisualElement>("footer-bar");
        }

        private void RegisterEventHandlers()
        {
            RegisterClick(_backButton, OnBackClicked);
            RegisterClick(_tacticTabButton, () => SwitchTab(CompanionAISettingsLogic.TabId.TacticEdit));
            RegisterClick(_shortcutTabButton, () => SwitchTab(CompanionAISettingsLogic.TabId.Shortcut));
            RegisterClick(_addPresetButton, OnAddPresetClicked);
            RegisterClick(_saveButton, OnSaveClicked);
            RegisterClick(_applyPresetButton, () => SaveTactic(applyPreset: true));
            RegisterClick(_saveAsPresetButton, OnSaveAsPresetClicked);

            if (_configNameField != null)
            {
                EventCallback<ChangeEvent<string>> handler = OnConfigNameChanged;
                _configNameField.RegisterValueChangedCallback(handler);
                _unsubscribeActions.Add(() => _configNameField.UnregisterValueChangedCallback(handler));
            }

            for (int i = 0; i < k_ShortcutSlotCount; i++)
            {
                int slotIndex = i;
                DropdownField dropdown = _shortcutDropdowns[i];
                if (dropdown == null)
                {
                    continue;
                }
                EventCallback<ChangeEvent<string>> handler = evt => OnShortcutChanged(slotIndex, evt.newValue);
                dropdown.RegisterValueChangedCallback(handler);
                _unsubscribeActions.Add(() => dropdown.UnregisterValueChangedCallback(handler));
            }

            _root.RegisterCallback<PointerOverEvent>(OnHelpPointerOver, TrickleDown.TrickleDown);
            _root.RegisterCallback<PointerOutEvent>(OnHelpPointerOut, TrickleDown.TrickleDown);
            _root.RegisterCallback<FocusInEvent>(OnHelpFocusIn, TrickleDown.TrickleDown);
            _root.RegisterCallback<FocusOutEvent>(OnHelpFocusOut, TrickleDown.TrickleDown);
            _tooltipPanel?.RegisterCallback<GeometryChangedEvent>(OnHelpGeometryChanged);
        }

        private void UnregisterEventHandlers()
        {
            for (int i = 0; i < _unsubscribeActions.Count; i++)
            {
                _unsubscribeActions[i]?.Invoke();
            }
            _unsubscribeActions.Clear();
            _root?.UnregisterCallback<PointerOverEvent>(OnHelpPointerOver, TrickleDown.TrickleDown);
            _root?.UnregisterCallback<PointerOutEvent>(OnHelpPointerOut, TrickleDown.TrickleDown);
            _root?.UnregisterCallback<FocusInEvent>(OnHelpFocusIn, TrickleDown.TrickleDown);
            _root?.UnregisterCallback<FocusOutEvent>(OnHelpFocusOut, TrickleDown.TrickleDown);
            _tooltipPanel?.UnregisterCallback<GeometryChangedEvent>(OnHelpGeometryChanged);
            ClearTooltip();
        }

        private void RegisterClick(Button button, Action action)
        {
            if (button == null || action == null)
            {
                return;
            }
            button.clicked += action;
            _unsubscribeActions.Add(() => button.clicked -= action);
        }

        // =========================================================================
        // Tooltip Handling
        // =========================================================================

        private VisualElement FindHelpOwner(VisualElement target)
        {
            VisualElement scope = _dialogLayer != null && _dialogLayer.childCount > 0
                ? _dialogLayer[_dialogLayer.childCount - 1] : _root;
            if (target == null || scope == null || !scope.Contains(target)) { return null; }
            for (VisualElement current = target; current != scope; current = current.parent)
            {
                if (!string.IsNullOrWhiteSpace(current.tooltip)) { return current; }
            }
            return null;
        }

        private void OnHelpPointerOver(PointerOverEvent evt) => SetHoveredHelp(FindHelpOwner(evt.target as VisualElement));
        private void OnHelpPointerOut(PointerOutEvent evt) => SetHoveredHelp(null);
        private void OnHelpFocusIn(FocusInEvent evt) => SetFocusedHelp(FindHelpOwner(evt.target as VisualElement));
        private void OnHelpFocusOut(FocusOutEvent evt) => SetFocusedHelp(null);

        private void SetHoveredHelp(VisualElement owner)
        {
            if (_hoveredHelp != owner)
            {
                _hoveredHelp?.UnregisterCallback<DetachFromPanelEvent>(OnHoverOwnerDetached);
                _hoveredHelp = owner;
                owner?.RegisterCallback<DetachFromPanelEvent>(OnHoverOwnerDetached);
            }
            DisplayTooltip(owner ?? _focusedHelp);
        }

        private void SetFocusedHelp(VisualElement owner)
        {
            if (_focusedHelp != owner)
            {
                _focusedHelp?.UnregisterCallback<DetachFromPanelEvent>(OnFocusOwnerDetached);
                _focusedHelp = owner;
                owner?.RegisterCallback<DetachFromPanelEvent>(OnFocusOwnerDetached);
            }
            DisplayTooltip(owner ?? _hoveredHelp);
        }

        private void OnHoverOwnerDetached(DetachFromPanelEvent evt)
        {
            if (evt.target == _hoveredHelp) { SetHoveredHelp(null); }
        }

        private void OnFocusOwnerDetached(DetachFromPanelEvent evt)
        {
            if (evt.target == _focusedHelp) { SetFocusedHelp(null); }
        }

        private void ClearTooltip()
        {
            SetHoveredHelp(null);
            SetFocusedHelp(null);
        }

        private void DisplayTooltip(VisualElement owner)
        {
            _displayedHelp = owner;
            if (_tooltipPanel == null || _tooltipText == null) { return; }
            _tooltipText.text = owner?.tooltip ?? string.Empty;
            _tooltipPanel.EnableInClassList("tooltip-panel--visible", owner != null);
            PositionTooltip();
        }

        private void OnHelpGeometryChanged(GeometryChangedEvent evt) => PositionTooltip();

        private void PositionTooltip()
        {
            if (_displayedHelp == null || _tooltipPanel?.parent == null) { return; }
            VisualElement parent = _tooltipPanel.parent;
            Rect anchor = parent.WorldToLocal(_displayedHelp.worldBound);
            Rect bounds = parent.contentRect;
            float width = _tooltipPanel.layout.width;
            float height = _tooltipPanel.layout.height;
            if (!float.IsFinite(width) || !float.IsFinite(height)) { return; }
            float top = anchor.yMax + 4f;
            if (top + height > bounds.yMax) { top = anchor.yMin - height - 4f; }
            _tooltipPanel.style.left = Mathf.Clamp(anchor.xMin, bounds.xMin, Mathf.Max(bounds.xMin, bounds.xMax - width));
            _tooltipPanel.style.top = Mathf.Clamp(top, bounds.yMin, Mathf.Max(bounds.yMin, bounds.yMax - height));
        }

        // =========================================================================
        // Toast / Flash
        // =========================================================================

        /// <summary>
        /// 一時的なフィードバック（保存・削除等）を右上にトースト表示する。
        /// ブロッキングが必要なエラー（上限到達等）はダイアログを使い分ける。
        /// </summary>
        private void ShowToast(string message, ToastKind kind = ToastKind.Success)
        {
            if (_toastLabel == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            _toastLabel.text = message;
            _toastLabel.RemoveFromClassList("toast--success");
            _toastLabel.RemoveFromClassList("toast--error");
            _toastLabel.RemoveFromClassList("toast--info");
            _toastLabel.AddToClassList(GetToastKindClass(kind));
            _toastLabel.AddToClassList("toast--visible");

            // 前回の自動フェードアウトスケジュールが走っていたら停止し、今回の表示時間でタイマーを引き直す。
            // Pause した IVisualElementScheduledItem は _toastLabel（VisualElement）のスケジューラに
            // ぶら下がったまま生き残るが、_toastLabel 自体は永続 UI なのでアプリ終了までの上限は
            // 「表示回数」≒ユーザーの手動操作回数 で十分小さく、実用上の蓄積リスクは無視できる。
            // より厳密に破棄したい場合は VisualElement ごと入れ替える必要があり、そこまでの価値はない。
            _toastHideScheduled?.Pause();
            _toastHideScheduled = _toastLabel.schedule.Execute(() =>
            {
                _toastLabel.RemoveFromClassList("toast--visible");
            }).StartingIn(k_ToastVisibleDurationMs);
        }

        private static string GetToastKindClass(ToastKind kind)
        {
            switch (kind)
            {
                case ToastKind.Error:
                    return "toast--error";
                case ToastKind.Info:
                    return "toast--info";
                case ToastKind.Success:
                default:
                    return "toast--success";
            }
        }

        /// <summary>
        /// 保存成功時に保存ボタンを一時的に緑系背景でフラッシュする。
        /// トーストだけだと視線移動が必要なので、ボタン自体の反応で成功を即伝える。
        /// </summary>
        private void FlashSaveButton()
        {
            if (_saveButton == null)
            {
                return;
            }
            _saveButton.AddToClassList("primary-button--flash");
            _saveButton.schedule.Execute(() =>
            {
                _saveButton.RemoveFromClassList("primary-button--flash");
            }).StartingIn(k_SaveFlashDurationMs);
        }

        // =========================================================================
        // Input (Pad / Keyboard shortcut)
        // =========================================================================

        private void BindMenuInput()
        {
            CharacterActor3D knight = companion3D != null ? companion3D.Knight : null;
            _menuOwner = knight != null ? knight.GetComponent<PlayerCharacterInput3D>() : null;
            _menuInput = _menuOwner != null ? _menuOwner.SuspendGameplayForMenu() : null;
            InputActionAsset actions = knight != null ? knight.GetComponent<PlayerInput>()?.actions : null;
            actions ??= _inputActionAsset;
            _cancelAction = actions?.FindAction("UI/Cancel");
            _menuSaveAction = actions?.FindAction("UI/MenuSave");
            _menuSaveAsPresetAction = actions?.FindAction("UI/MenuSaveAsPreset");
            _enabledCancel = BindShortcut(_cancelAction, OnCancelPerformed);
            _enabledSave = BindShortcut(_menuSaveAction, OnMenuSavePerformed);
            _enabledSavePreset = BindShortcut(_menuSaveAsPresetAction, OnMenuSaveAsPresetPerformed);
            SetFooterVisible(_cancelAction != null && _menuSaveAction != null && _menuSaveAsPresetAction != null);
        }

        private static bool BindShortcut(InputAction action, Action<InputAction.CallbackContext> callback)
        {
            if (action == null) { return false; }
            bool enable = !action.enabled;
            action.performed += callback;
            if (enable) { action.Enable(); }
            return enable;
        }

        private static void UnbindShortcut(InputAction action, Action<InputAction.CallbackContext> callback, bool enabledHere)
        {
            if (action == null) { return; }
            action.performed -= callback;
            if (enabledHere) { action.Disable(); }
        }

        private void ReleaseMenuInput()
        {
            UnbindShortcut(_cancelAction, OnCancelPerformed, _enabledCancel);
            UnbindShortcut(_menuSaveAction, OnMenuSavePerformed, _enabledSave);
            UnbindShortcut(_menuSaveAsPresetAction, OnMenuSaveAsPresetPerformed, _enabledSavePreset);
            _cancelAction = _menuSaveAction = _menuSaveAsPresetAction = null;
            _menuInput?.Dispose();
            _menuInput = null;
            _menuOwner = null;
        }

        /// <summary>
        /// フッターバーの表示切替。入力アセット未設定時は誤認識防止に非表示を維持する。
        /// </summary>
        private void SetFooterVisible(bool visible)
        {
            if (_footerBar == null)
            {
                return;
            }
            if (visible)
            {
                _footerBar.RemoveFromClassList("hidden");
            }
            else
            {
                _footerBar.AddToClassList("hidden");
            }
        }

        private void OnCancelPerformed(InputAction.CallbackContext ctx)
        {
            // ダイアログが開いていれば閉じる。なければ画面を閉じる（Backボタン相当）。
            // TextField 編集中の Cancel は EventSystem が先に処理するため、ここには来ないはず。
            if (_dialogLayer != null && _dialogLayer.childCount > 0)
            {
                CloseDialog();
                return;
            }
            OnBackClicked();
        }

        private void OnMenuSavePerformed(InputAction.CallbackContext ctx)
        {
            // ダイアログ表示中は誤操作防止で無視（ダイアログ外の保存ショートカットのみ有効）。
            if (_dialogLayer != null && _dialogLayer.childCount > 0)
            {
                return;
            }
            OnSaveClicked();
        }

        private void OnMenuSaveAsPresetPerformed(InputAction.CallbackContext ctx)
        {
            if (_dialogLayer != null && _dialogLayer.childCount > 0)
            {
                return;
            }
            OnSaveAsPresetClicked();
        }

        // =========================================================================
        // Refresh
        // =========================================================================

        private void RefreshAll()
        {
            RefreshDirtyIndicator();
            RefreshTabVisibility();
            RefreshTacticList();
            RefreshEditor();
            RefreshShortcutDropdowns();
        }

        private void RefreshDirtyIndicator()
        {
            if (_dirtyIndicator == null)
            {
                return;
            }
            if (_logic.IsDirty)
            {
                _dirtyIndicator.AddToClassList("dirty-indicator--visible");
            }
            else
            {
                _dirtyIndicator.RemoveFromClassList("dirty-indicator--visible");
            }
        }

        private void RefreshTabVisibility()
        {
            bool isTactic = _logic.ActiveTab == CompanionAISettingsLogic.TabId.TacticEdit;
            if (_tacticTab != null)
            {
                _tacticTab.style.display = isTactic ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_shortcutTab != null)
            {
                _shortcutTab.style.display = isTactic ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (_tacticTabButton != null)
            {
                if (isTactic)
                {
                    _tacticTabButton.AddToClassList("tab-button--active");
                }
                else
                {
                    _tacticTabButton.RemoveFromClassList("tab-button--active");
                }
            }
            if (_shortcutTabButton != null)
            {
                if (!isTactic)
                {
                    _shortcutTabButton.AddToClassList("tab-button--active");
                }
                else
                {
                    _shortcutTabButton.RemoveFromClassList("tab-button--active");
                }
            }
        }

        private void RefreshTacticList()
        {
            // 現在の戦術項目
            if (_currentTacticContainer != null)
            {
                _currentTacticContainer.Clear();
                Button currentItem = CreateTacticListItem(
                    string.IsNullOrEmpty(_logic.CurrentTactic.configName) ? "現在の戦術" : _logic.CurrentTactic.configName,
                    isCurrent: true,
                    isSelected: string.IsNullOrEmpty(_logic.EditingConfigId));
                currentItem.clicked += OnCurrentTacticClicked;
                _currentTacticContainer.Add(currentItem);
            }

            // プリセット一覧
            if (_presetScroll != null)
            {
                _presetScroll.Clear();
                CompanionAIConfig[] presets = _tacticalRegistry.GetAll();
                for (int i = 0; i < presets.Length; i++)
                {
                    CompanionAIConfig preset = presets[i];
                    string configId = preset.configId;
                    bool isSelected = configId == _logic.EditingConfigId;
                    Button item = CreateTacticListItem(
                        string.IsNullOrEmpty(preset.configName) ? "(無名)" : preset.configName,
                        isCurrent: false,
                        isSelected: isSelected);
                    item.clicked += () => OnPresetClicked(configId);
                    _presetScroll.Add(item);
                }
            }

            if (_presetSectionLabel != null)
            {
                _presetSectionLabel.text = $"プリセット ({_tacticalRegistry.Count}/20)";
            }

            // プリセットが0件のとき空状態CTAを表示
            SetEmptyStateVisible(_tacticListEmptyState, _tacticalRegistry.Count == 0);
        }

        /// <summary>
        /// 空状態UI要素の表示切替。
        /// インラインで style.display を直接書き換えず USSクラス切替で行うのは、
        /// テーマやバリアント（empty-state--modes / empty-state--inline 等）ごとの
        /// 見え方を USS 側に集約し、Controller から display の詳細を切り離すため。
        /// </summary>
        private static void SetEmptyStateVisible(VisualElement element, bool visible)
        {
            if (element == null)
            {
                return;
            }
            if (visible)
            {
                element.AddToClassList("empty-state--visible");
            }
            else
            {
                element.RemoveFromClassList("empty-state--visible");
            }
        }

        private Button CreateTacticListItem(string name, bool isCurrent, bool isSelected)
        {
            Button item = new Button
            {
                text = name,
                tooltip = isCurrent ? "シスターが現在使っている戦術を編集したり、プリセットに保存したりします。"
                    : "保存した戦術を選びます。シスターへの適用、編集、複製、削除ができます。",
            };
            item.AddToClassList("tactic-list-item");
            if (isCurrent)
            {
                item.AddToClassList("tactic-list-item--current");
            }
            if (isSelected)
            {
                item.AddToClassList("tactic-list-item--selected");
            }
            item.focusable = true;
            return item;
        }

        private void RefreshEditor()
        {
            CompanionAIConfig buffer = _logic.EditingBuffer;
            bool preset = !string.IsNullOrEmpty(_logic.EditingConfigId);
            _saveButton.text = preset ? "プリセットを保存" : "保存して反映";
            _saveButton.tooltip = preset ? "プリセットだけを更新します。シスターの戦術は変わりません。"
                : "変更を保存し、シスターの行動に反映します。";
            _saveButton.EnableInClassList("primary-button", !preset);
            _saveButton.EnableInClassList("secondary-button", preset);
            _applyPresetButton.style.display = preset ? DisplayStyle.Flex : DisplayStyle.None;
            _root.Q<Label>("footer-save").text = _saveButton.text;
            _root.Q<Label>("editing-target").text = preset ? "プリセットを編集中" : "使用中の戦術を編集中";

            // 戦術名
            if (_configNameField != null)
            {
                _configNameField.SetValueWithoutNotify(buffer.configName ?? "");
            }

            // モードスロット
            int modeCount = buffer.modes?.Length ?? 0;
            _root.Q<Label>("modes-title").text = $"行動モード　{modeCount} / 4";
            if (_modeSlotsContainer != null)
            {
                _modeSlotsContainer.Clear();
                for (int i = 0; i < modeCount; i++)
                {
                    _modeSlotsContainer.Add(CreateModeSlot(buffer.modes[i], i));
                }

                if (modeCount < 4)
                {
                    Button addButton = new Button { text = "＋ モードを追加" };
                    addButton.AddToClassList("mode-slot");
                    addButton.AddToClassList("mode-slot--add");
                    addButton.tooltip = "モードを追加";
                    addButton.clicked += OnAddModeClicked;
                    _modeSlotsContainer.Add(addButton);
                }

                SetEmptyStateVisible(_modesEmptyState, modeCount == 0);
            }

            // 遷移ルール
            if (_transitionList != null)
            {
                _transitionList.Clear();
                int ruleCount = buffer.modeTransitionRules != null ? buffer.modeTransitionRules.Length : 0;
                _root.Q<Label>("transition-hint").text = modeCount < 2
                    ? "モードを2つ以上作ると、状況に応じて切り替えられます。"
                    : ruleCount == 0 ? "自動切り替えは未設定です。例えば、MPが少なくなった時に防御へ切り替える条件を作れます。"
                    : "切り替え条件を選ぶと、条件と切り替え先を変更できます。";
                for (int i = 0; i < ruleCount; i++)
                {
                    int ruleIndex = i;
                    ModeTransitionRule rule = buffer.modeTransitionRules[i];
                    Button row = new Button(() => ShowModeTransitionDialog(ruleIndex));
                    row.text = FormatTransitionRuleSummary(rule, buffer.modes);
                    row.tooltip = "この切り替えが起きる条件と、切り替え前後のモードを編集します。";
                    row.AddToClassList("transition-row");
                    row.AddToClassList("transition-row--clickable");
                    _transitionList.Add(row);
                }

                Button addRuleButton = new Button(() => ShowModeTransitionDialog(-1));
                addRuleButton.text = "＋ 切り替え条件を追加";
                addRuleButton.tooltip = "どのモードから、どんな時に、どのモードへ切り替えるかを決めます。";
                addRuleButton.SetEnabled(modeCount >= 2);
                addRuleButton.AddToClassList("transition-row");
                addRuleButton.AddToClassList("transition-row--add");
                _transitionList.Add(addRuleButton);

            }
        }

        /// <summary>
        /// 遷移ルール行のサマリー表示を組み立てる。
        /// 例: "[警戒] → [攻撃] (HP < 30% AND 距離 < 5)"
        /// </summary>
        private string FormatTransitionRuleSummary(ModeTransitionRule rule, AIMode[] modes)
        {
            string NameAt(int index) => modes != null && (uint)index < modes.Length
                ? ModeTitle(modes[index], index) : "未設定";
            string source = rule.sourceModeIndex < 0 ? "どのモードからでも" : NameAt(rule.sourceModeIndex);
            return $"{source}　→　{NameAt(rule.targetModeIndex)}　　　{SummarizeConditions(rule.conditions)}";
        }

        private string SummarizeConditions(AICondition[] conditions)
        {
            if (conditions == null || conditions.Length == 0) { return "常時"; }
            string first = FormatConditionSummary(conditions[0]);
            return conditions.Length == 1 ? first : $"{first} ほか{conditions.Length - 1}件";
        }

        /// <summary>
        /// ショートカット割り当てのドロップダウンを再描画する（読み取り専用）。
        /// 範囲外 binding のクリーンアップは Logic 側（Switch/Add/Remove 経由の
        /// <see cref="CompanionAISettingsLogic.ClearInvalidShortcutBindings"/>) が事前に済ませている前提。
        /// 万一データが範囲外を指していても「未割当として表示する」だけで bindings 配列は書き換えない。
        /// 描画関数が副作用でデータを変えると、レイアウトパス中の不意な再評価・Dirty 管理の
        /// 乱れを招くため、データ変更は必ずイベントハンドラ経由に限定する。
        /// </summary>
        private void RefreshShortcutDropdowns()
        {
            List<string> choices = new List<string>();
            choices.Add("(未割当)");
            AIMode[] modes = _logic.EditingBuffer.modes;
            int modesCount = modes != null ? modes.Length : 0;
            for (int i = 0; i < modesCount; i++)
            {
                string modeName = string.IsNullOrEmpty(modes[i].modeName) ? "Mode" + i : modes[i].modeName;
                choices.Add(modeName);
            }

            int[] bindings = _logic.EditingBuffer.shortcutModeBindings;
            for (int i = 0; i < k_ShortcutSlotCount; i++)
            {
                DropdownField dropdown = _shortcutDropdowns[i];
                if (dropdown == null)
                {
                    continue;
                }
                dropdown.choices = choices;
                int boundIndex = bindings != null && i < bindings.Length ? bindings[i] : -1;
                // 範囲外は「未割当」として表示する（データ側の書き換えはしない）。
                // Logic.ClearInvalidShortcutBindings が Switch/Add/Remove 時に既に処理済み。
                int displayIndex = (boundIndex < 0 || boundIndex >= modesCount) ? 0 : boundIndex + 1;
                dropdown.SetValueWithoutNotify(choices[displayIndex]);
            }
        }

        // =========================================================================
        // Event Handlers
        // =========================================================================

        private void OnBackClicked()
        {
            if (_logic.IsDirty)
            {
                ShowUnsavedDiscardDialog(() => CloseScreen());
                return;
            }
            CloseScreen();
        }

        private void CloseScreen()
        {
            gameObject.SetActive(false);
        }

        private void SwitchTab(CompanionAISettingsLogic.TabId tab)
        {
            ClearTooltip();
            _logic.SwitchTab(tab);
            RefreshTabVisibility();
        }

        private void OnCurrentTacticClicked()
        {
            ShowCurrentTacticActionDialog();
        }

        private void OnPresetClicked(string configId)
        {
            ShowPresetActionDialog(configId);
        }

        private void OnAddPresetClicked()
        {
            CompanionAIConfig empty = new CompanionAIConfig
            {
                configName = "新規戦術",
                modes = new AIMode[0],
                modeTransitionRules = new ModeTransitionRule[0],
                shortcutModeBindings = CompanionAISettingsLogic.CreateDefaultShortcutBindings(),
            };
            string newId = _tacticalRegistry.Save("新規戦術", empty);
            if (newId == null)
            {
                // 上限超過: ダイアログで告知
                ShowInfoDialog("戦術プリセットが上限（20個）に達しています。");
                return;
            }
            _logic.SwitchEditingTarget(newId, force: true);
            RefreshAll();
            ShowToast("新規プリセットを作成しました");
        }

        private void OnSaveClicked() => SaveTactic(applyPreset: false);

        private void SaveTactic(bool applyPreset)
        {
            bool appliesToCurrentTactic = applyPreset || string.IsNullOrEmpty(_logic.EditingConfigId);
            if (appliesToCurrentTactic && !CanApplyCurrentTactic()) { return; }

            bool ok = _logic.SaveBufferToEditingPreset();
            if (!ok)
            {
                ShowToast("保存に失敗しました", ToastKind.Error);
                return;
            }
            if (applyPreset) { _logic.ApplyBufferToCurrentTactic(); }
            if (appliesToCurrentTactic) { ApplyCompanionTactic(); }
            RefreshAll();
            FlashSaveButton();
            ShowToast(appliesToCurrentTactic ? "シスターの戦術に反映しました" : "プリセットを保存しました");
        }

        private void OnSaveAsPresetClicked()
        {
            ShowNamingDialog(
                title: "プリセットとして保存",
                description: "この戦術を新しいプリセットとして保存します。",
                defaultValue: _logic.EditingBuffer.configName,
                onConfirm: name =>
                {
                    string id = _logic.SaveBufferAsNewPreset(name);
                    if (id == null)
                    {
                        ShowInfoDialog("戦術プリセットが上限（20個）に達しています。");
                        return;
                    }
                    RefreshAll();
                    ShowToast("プリセットとして保存しました");
                });
        }

        private void OnConfigNameChanged(ChangeEvent<string> evt)
        {
            _logic.SetEditingName(evt.newValue);
            RefreshDirtyIndicator();
        }

        private void OnShortcutChanged(int slotIndex, string value)
        {
            // choices[0] が "(未割当)" なので、-1 相当として 0 を bindingに保存する運用
            int choiceIndex = Mathf.Max(0, _shortcutDropdowns[slotIndex].index);
            int bindingValue = choiceIndex - 1; // "(未割当)" → -1
            _logic.SetShortcutBinding(slotIndex, bindingValue);
            RefreshDirtyIndicator();
        }

        private void OnAddModeClicked()
        {
            // モードプリセット一覧から選ぶダイアログを表示
            AIMode[] available = _modeRegistry.GetAll();
            if (available.Length == 0)
            {
                // UI単独で即動作する最小構成: Enemy を近距離順に狙う targetSelect 1件 + 無条件ルール 1件。
                // actions は Idle スロットを先頭に入れて default が指す先を保証する（棒立ち防止）。
                AIMode emptyMode = new AIMode
                {
                    modeName = "新規モード",
                    modeId = "",
                    actions = new ActionSlot[] { CompanionAISettingsLogic.CreateDefaultIdleSlot() },
                    actionRules = new AIRule[0],
                    targetSelects = new AITargetSelect[]
                    {
                        new AITargetSelect
                        {
                            sortKey = TargetSortKey.Distance,
                            isDescending = false,
                            filter = new TargetFilter
                            {
                                belong = CharacterBelong.Enemy,
                                includeSelf = false,
                            },
                        },
                    },
                    targetRules = new AIRule[]
                    {
                        new AIRule
                        {
                            conditions = new AICondition[0],
                            actionIndex = 0,
                            probability = 100,
                        },
                    },
                    defaultActionIndex = 0,
                    judgeInterval = new Vector2(k_DefaultJudgeIntervalMin, k_DefaultJudgeIntervalMax),
                };
                bool ok = _logic.AddModeToBuffer(emptyMode);
                if (!ok)
                {
                    ShowInfoDialog("モードは最大4個までです。");
                    return;
                }
                RefreshEditor();
                RefreshDirtyIndicator();
                return;
            }

            ShowModeSelectDialog("モードを追加", available, modeId =>
            {
                AIMode? selected = _modeRegistry.GetById(modeId);
                if (selected.HasValue)
                {
                    bool ok = _logic.AddModeToBuffer(selected.Value);
                    if (!ok)
                    {
                        ShowInfoDialog("モードは最大4個までです。");
                        return;
                    }
                    RefreshEditor();
                    RefreshDirtyIndicator();
                }
            });
        }

        private static string ModeTitle(AIMode mode, int index) =>
            string.IsNullOrEmpty(mode.modeName) ? $"モード {index + 1}" : mode.modeName;

        private VisualElement CreateModeSlot(AIMode mode, int index)
        {
            VisualElement card = new VisualElement();
            card.AddToClassList("mode-card");
            string title = ModeTitle(mode, index);
            Button edit = new Button(() => ShowModeDetailDialog(index))
            {
                name = $"mode-edit-{index}", text = title, tooltip = $"「{title}」の対象・行動・条件を編集します。",
            };
            edit.AddToClassList("mode-slot");
            card.Add(edit);
            int fallback = mode.EffectiveDefaultActionIndex;
            string action = mode.actions != null && (uint)fallback < mode.actions.Length
                ? ResolveActionSlotLabel(mode.actions[fallback]) : "何もしない";
            Label summary = new Label($"基本行動　{action}\n行動ルール　{mode.actionRules?.Length ?? 0}件")
                { name = $"mode-summary-{index}", pickingMode = PickingMode.Ignore };
            summary.AddToClassList("mode-summary");
            edit.Add(summary);
            Label hint = new Label("行動を編集") { pickingMode = PickingMode.Ignore };
            hint.AddToClassList("mode-edit-hint");
            edit.Add(hint);
            Button manage = new Button(() => ShowModeSlotActionDialog(index))
            {
                text = "入れ替え・管理", tooltip = "モードをプリセットに保存したり、入れ替えたり、削除したりします。",
            };
            manage.AddToClassList("mode-manage");
            card.Add(manage);
            return card;
        }

        // =========================================================================
        // Dialogs
        // =========================================================================

        /// <summary>
        /// ダイアログを表示する。ネスト対応: フレームでラップしてスタック追加するため、
        /// モード詳細ダイアログから行動ピッカーを開いた時に親が消えない。
        /// </summary>
        private void ShowDialog(VisualElement content)
        {
            if (_dialogLayer == null)
            {
                return;
            }
            ClearTooltip();
            _dialogLayer.pickingMode = PickingMode.Position;

            VisualElement frame = new VisualElement();
            frame.AddToClassList("dialog-frame");
            frame.Add(content);
            _dialogLayer.Add(frame);
            _dialogLayer.AddToClassList("dialog-layer--visible");
        }

        /// <summary>
        /// 直近のダイアログを閉じる。スタック上の前のダイアログが再びフォーカスされる。
        /// </summary>
        private void CloseDialog()
        {
            if (_dialogLayer == null)
            {
                return;
            }
            ClearTooltip();
            int count = _dialogLayer.childCount;
            if (count > 0)
            {
                _dialogLayer.RemoveAt(count - 1);
            }
            if (_dialogLayer.childCount == 0)
            {
                _dialogLayer.pickingMode = PickingMode.Ignore;
                _dialogLayer.RemoveFromClassList("dialog-layer--visible");
            }
        }

        private VisualElement BuildModalDialog(string title, string body)
        {
            VisualElement dialog = new VisualElement();
            dialog.AddToClassList("modal-dialog");

            Label titleLabel = new Label(title);
            titleLabel.AddToClassList("modal-dialog__title");
            dialog.Add(titleLabel);

            if (!string.IsNullOrEmpty(body))
            {
                Label bodyLabel = new Label(body);
                bodyLabel.AddToClassList("modal-dialog__body");
                dialog.Add(bodyLabel);
            }

            return dialog;
        }

        private VisualElement BuildButtonRow()
        {
            VisualElement row = new VisualElement();
            row.AddToClassList("modal-dialog__buttons");
            return row;
        }

        private Button BuildDialogButton(string text, string classListItem, Action onClick)
        {
            Button button = new Button(() =>
            {
                CloseDialog();
                onClick?.Invoke();
            });
            button.text = text;
            button.AddToClassList(classListItem);
            return button;
        }

        private Button BuildDialogButtonNoClose(string text, string classListItem, Action onClick)
        {
            Button button = new Button(onClick);
            button.text = text;
            button.AddToClassList(classListItem);
            return button;
        }

        // --- Dialog 1: 戦術プリセット選択 ---
        private void ShowPresetActionDialog(string configId)
        {
            CompanionAIConfig? preset = _tacticalRegistry.GetById(configId);
            if (!preset.HasValue)
            {
                return;
            }

            VisualElement dialog = BuildModalDialog(preset.Value.configName ?? "プリセット", "このプリセットに対する操作を選択してください。");

            VisualElement buttons = BuildButtonRow();
            buttons.Add(BuildDialogButton("現在の戦術に適用", "primary-button", () =>
            {
                if (!CanApplyCurrentTactic()) { return; }
                // 現在の戦術にこのプリセットの内容をコピー
                if (_logic.SwitchEditingTarget(configId, force: true) != CompanionAISettingsLogic.SwitchResult.Succeeded) { return; }
                _logic.ApplyBufferToCurrentTactic();
                ApplyCompanionTactic();
                RefreshAll();
                ShowToast($"「{preset.Value.configName}」を現在の戦術に適用しました");
            }));
            buttons.Add(BuildDialogButton("編集する", "secondary-button", () =>
            {
                if (_logic.IsDirty)
                {
                    ShowUnsavedDiscardDialog(() =>
                    {
                        _logic.SwitchEditingTarget(configId, force: true);
                        RefreshAll();
                    });
                    return;
                }
                _logic.SwitchEditingTarget(configId, force: true);
                RefreshAll();
            }));
            buttons.Add(BuildDialogButton("複製", "secondary-button", () =>
            {
                string newId = _logic.DuplicatePreset(configId);
                if (newId == null)
                {
                    ShowInfoDialog("戦術プリセットが上限（20個）に達しています。");
                    return;
                }
                RefreshAll();
                ShowToast("プリセットを複製しました");
            }));
            buttons.Add(BuildDialogButton("削除", "danger-button", () =>
            {
                string presetName = preset.Value.configName;
                ShowDeleteConfirmDialog(presetName, () =>
                {
                    bool ok = _logic.DeletePreset(configId);
                    if (!ok)
                    {
                        ShowInfoDialog("最後のプリセットは削除できません。");
                        return;
                    }
                    RefreshAll();
                    ShowToast($"「{presetName}」を削除しました", ToastKind.Info);
                });
            }));
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));

            dialog.Add(buttons);
            ShowDialog(dialog);
        }

        // --- Dialog 2: 現在の戦術アクション ---
        private void ShowCurrentTacticActionDialog()
        {
            VisualElement dialog = BuildModalDialog("現在の戦術", "現在の戦術に対する操作を選択してください。");
            VisualElement buttons = BuildButtonRow();

            buttons.Add(BuildDialogButton("編集する", "primary-button", () =>
            {
                if (_logic.IsDirty)
                {
                    ShowUnsavedDiscardDialog(() =>
                    {
                        _logic.SwitchEditingTarget(null, force: true);
                        RefreshAll();
                    });
                    return;
                }
                _logic.SwitchEditingTarget(null, force: true);
                RefreshAll();
            }));
            buttons.Add(BuildDialogButton("プリセットとして保存", "secondary-button", () =>
            {
                ShowNamingDialog(
                    title: "プリセットとして保存",
                    description: "現在の戦術を新しいプリセットとして保存します。",
                    defaultValue: "新規プリセット",
                    onConfirm: name =>
                    {
                        string id = _logic.SaveBufferAsNewPreset(name);
                        if (id == null)
                        {
                            ShowInfoDialog("戦術プリセットが上限（20個）に達しています。");
                            return;
                        }
                        RefreshAll();
                        ShowToast("プリセットとして保存しました");
                    });
            }));
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));

            dialog.Add(buttons);
            ShowDialog(dialog);
        }

        // --- Dialog 3: モードスロットアクション ---
        private void ShowModeSlotActionDialog(int slotIndex)
        {
            AIMode[] modes = _logic.EditingBuffer.modes;
            if (modes == null || slotIndex < 0 || slotIndex >= modes.Length)
            {
                return;
            }
            AIMode mode = modes[slotIndex];
            bool isLinked = !string.IsNullOrEmpty(mode.modeId);

            VisualElement dialog = BuildModalDialog(
                $"モード {slotIndex + 1}　{mode.modeName}",
                isLinked ? "プリセットと連動しています。" : "この戦術専用のモードです。");
            dialog.AddToClassList("slot-action-dialog");
            VisualElement buttons = BuildButtonRow();
            buttons.AddToClassList("slot-action-dialog__buttons");

            buttons.Add(BuildDialogButton("プリセットから選択", "primary-button", () =>
            {
                AIMode[] available = _modeRegistry.GetAll();
                if (available.Length == 0)
                {
                    ShowInfoDialog("モードプリセットが1個もありません。先に「モードプリセットとして保存」でプリセット化してください。");
                    return;
                }
                ShowModeSelectDialog("モードを選択", available, newModeId =>
                {
                    _logic.ReplaceModeFromPreset(slotIndex, newModeId);
                    RefreshEditor();
                    RefreshDirtyIndicator();
                });
            }));
            buttons.Add(BuildDialogButton("このスロットから削除", "secondary-button", () =>
            {
                _logic.RemoveModeFromBuffer(slotIndex);
                RefreshEditor();
                RefreshDirtyIndicator();
            }));
            buttons.Add(BuildDialogButton("モードプリセットとして保存", "secondary-button", () =>
            {
                ShowNamingDialog(
                    title: "モードプリセットとして保存",
                    description: "このモードを新しいモードプリセットとして保存します。",
                    defaultValue: string.IsNullOrEmpty(mode.modeName) ? "新規モード" : mode.modeName,
                    onConfirm: name =>
                    {
                        AIMode toSave = mode;
                        toSave.modeName = name;
                        string newId = _modeRegistry.Save(toSave);
                        if (newId == null)
                        {
                            ShowInfoDialog("モードプリセットが上限（40個）に達しています。");
                            return;
                        }
                        // 参照リンクを新しいプリセットに更新
                        _logic.ReplaceModeFromPreset(slotIndex, newId);
                        RefreshEditor();
                        RefreshDirtyIndicator();
                        ShowToast("モードプリセットとして保存しました");
                    });
            }));
            if (isLinked)
            {
                buttons.Add(BuildDialogButton("このモードだけ変更", "secondary-button", () =>
                {
                    _logic.ConvertModeToIndependent(slotIndex);
                    RefreshEditor();
                    RefreshDirtyIndicator();
                }));
            }
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));

            dialog.Add(buttons);
            ShowDialog(dialog);
        }

        // --- Dialog 5: 未保存変更破棄確認 ---
        private void ShowUnsavedDiscardDialog(Action onDiscard)
        {
            VisualElement dialog = BuildModalDialog(
                "未保存の変更があります",
                "現在の編集内容を破棄しますか？");
            VisualElement buttons = BuildButtonRow();

            buttons.Add(BuildDialogButton("破棄する", "danger-button", () =>
            {
                _logic.ClearDirty();
                onDiscard?.Invoke();
            }));
            Button cancel = BuildDialogButton("キャンセル", "primary-button", null);
            buttons.Add(cancel);

            dialog.Add(buttons);
            ShowDialog(dialog);

            // デフォルトフォーカスは「キャンセル」
            cancel.schedule.Execute(() => cancel.Focus()).ExecuteLater(k_DialogFocusDelayMs);
        }

        // --- Dialog 6: 削除確認 ---
        private void ShowDeleteConfirmDialog(string itemName, Action onDelete)
        {
            VisualElement dialog = BuildModalDialog(
                $"「{itemName}」を削除しますか？",
                "この操作は取り消せません。");
            VisualElement buttons = BuildButtonRow();

            buttons.Add(BuildDialogButton("削除", "danger-button", onDelete));
            Button cancel = BuildDialogButton("キャンセル", "primary-button", null);
            buttons.Add(cancel);

            dialog.Add(buttons);
            ShowDialog(dialog);

            cancel.schedule.Execute(() => cancel.Focus()).ExecuteLater(k_DialogFocusDelayMs);
        }

        // --- 汎用: 命名入力ダイアログ ---
        private void ShowNamingDialog(string title, string description, string defaultValue, Action<string> onConfirm)
        {
            VisualElement dialog = BuildModalDialog(title, description);

            TextField input = new TextField("名前") { tooltip = "一覧でこのプリセットを見分けるための名前です。" };
            input.value = defaultValue ?? "";
            input.AddToClassList("modal-dialog__input");
            dialog.Add(input);

            VisualElement buttons = BuildButtonRow();
            buttons.Add(BuildDialogButton("保存", "primary-button", () =>
            {
                string inputValue = string.IsNullOrWhiteSpace(input.value) ? defaultValue : input.value;
                onConfirm?.Invoke(inputValue);
            }));
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));

            dialog.Add(buttons);
            ShowDialog(dialog);

            input.schedule.Execute(() => input.Focus()).ExecuteLater(k_DialogFocusDelayMs);
        }

        // --- 汎用: モード選択ダイアログ ---
        private void ShowModeSelectDialog(string title, AIMode[] modes, Action<string> onSelect)
        {
            VisualElement dialog = BuildModalDialog(title, "モードプリセットから選択してください。");

            VisualElement list = new VisualElement();
            list.AddToClassList("modal-dialog__reference-list");
            for (int i = 0; i < modes.Length; i++)
            {
                AIMode mode = modes[i];
                string modeId = mode.modeId;
                Button item = new Button(() =>
                {
                    CloseDialog();
                    onSelect?.Invoke(modeId);
                })
                {
                    text = string.IsNullOrEmpty(mode.modeName) ? "(無名)" : mode.modeName,
                };
                item.AddToClassList("secondary-button");
                list.Add(item);
            }
            dialog.Add(list);

            VisualElement buttons = BuildButtonRow();
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));
            dialog.Add(buttons);

            ShowDialog(dialog);
        }

        // --- 汎用: 情報ダイアログ ---
        private void ShowInfoDialog(string message)
        {
            VisualElement dialog = BuildModalDialog("お知らせ", message);
            VisualElement buttons = BuildButtonRow();
            Button ok = BuildDialogButton("OK", "primary-button", null);
            buttons.Add(ok);
            dialog.Add(buttons);
            ShowDialog(dialog);
            ok.schedule.Execute(() => ok.Focus()).ExecuteLater(k_DialogFocusDelayMs);
        }

        // =========================================================================
        // Public API (外部からの初期化・テスト用)
        // =========================================================================

        /// <summary>指定した3Dの仲間の戦術を開く。</summary>
        public void OpenFor(CompanionController3D companion)
        {
            if (!TryReadCompanion(companion, out CharacterActor3D actor)) { return; }
            if (_uiDocument == null) { _uiDocument = GetComponent<UIDocument>(); }
            if (_uiDocument.visualTreeAsset == null) { return; }
            if (isActiveAndEnabled && _logic.IsDirty)
            {
                if (actor.Actor == _editedActor3D) { return; }
                ShowUnsavedDiscardDialog(() => OpenCompanionTactic(companion));
                return;
            }
            OpenCompanionTactic(companion);
        }

        private void OpenCompanionTactic(CompanionController3D companion)
        {
            if (!TryReadCompanion(companion, out _)) { return; }
            companion3D = companion;
            if (!gameObject.activeSelf) { gameObject.SetActive(true); }
            else if (isActiveAndEnabled)
            {
                if (_menuOwner != (companion.Knight != null ? companion.Knight.GetComponent<PlayerCharacterInput3D>() : null))
                {
                    ReleaseMenuInput();
                    BindMenuInput();
                }
                if (LoadCompanionTactic()) { RefreshAll(); }
            }
        }

        private bool LoadCompanionTactic()
        {
            _editedActor3D = default;
            if (!TryReadCompanion(companion3D, out _companionActor3D)) { return false; }
            BindPresetLibrary();
            _editedActor3D = _companionActor3D.Actor;
            companion3D.SynchronizeSavedAIConfig();
            _logic.LoadCurrentTactic(companion3D.GetAIConfig());
            return true;
        }

        private void BindPresetLibrary()
        {
            SaveManager saves = GameManager.Saves;
            if (!ReferenceEquals(_presetSaves, saves))
            {
                if (_presetSaves != null) { _presetSaves.Loaded -= OnPresetSlotLoaded; }
                _presetSaves = saves;
                if (saves != null) { saves.Loaded += OnPresetSlotLoaded; }
            }

            ExpeditionCompanionAISettings settings = GameManager.CompanionAISettings;
            if (_useSharedRegistries || settings == null || ReferenceEquals(_tacticalRegistry, settings.Tactics)) { return; }
            _modeRegistry = settings.Modes;
            _tacticalRegistry = settings.Tactics;
            _logic = new CompanionAISettingsLogic(_modeRegistry, _tacticalRegistry);
        }

        private void OnPresetSlotLoaded(int _)
        {
            if (_dialogLayer != null)
            {
                _dialogLayer.Clear();
                CloseDialog();
            }
            if (!LoadCompanionTactic()) { _logic.SwitchEditingTarget(null, force: true); }
            RefreshAll();
        }

        private static bool TryReadCompanion(CompanionController3D companion, out CharacterActor3D actor)
        {
            actor = null;
            return companion != null && companion.isActiveAndEnabled && companion.TryGetComponent(out actor) && actor.IsAlive;
        }

        private bool CanApplyCurrentTactic()
        {
            if (ReferenceEquals(companion3D, null)) { return true; }
            if (companion3D != null && companion3D.isActiveAndEnabled && _companionActor3D != null
                && _editedActor3D.IsValid && _companionActor3D.Actor == _editedActor3D && _companionActor3D.IsAlive) { return true; }
            ShowToast("設定を反映できる仲間がいません", ToastKind.Error);
            return false;
        }

        private void ApplyCompanionTactic()
        {
            if (companion3D != null) { companion3D.ConfirmAIConfig(_logic.CurrentTactic); }
        }

        /// <summary>
        /// 外部で作成したレジストリを注入する。Awake前に呼ぶ必要がある。
        /// </summary>
        public void InjectRegistries(ModePresetRegistry modeRegistry, TacticalPresetRegistry tacticalRegistry)
        {
            _modeRegistry = modeRegistry;
            _tacticalRegistry = tacticalRegistry;
            _useSharedRegistries = true;
        }

        /// <summary>
        /// ActionTypeRegistry を外部から注入する。Awake() より前（AddComponent直後）か
        /// あるいは Awake() 実行後に差し替える想定。Awake 内で自動生成されたインスタンスは破棄して置き換える。
        /// </summary>
        public void InjectActionTypeRegistry(ActionTypeRegistry actionTypeRegistry)
        {
            _actionTypeRegistry = actionTypeRegistry;
            _useActionTypeRegistry = actionTypeRegistry != null;
        }

        /// <summary>編集中のロジックインスタンス（テスト・外部参照用）。</summary>
        public CompanionAISettingsLogic Logic => _logic;

        /// <summary>ActionTypeRegistry の参照（テスト・外部参照用）。</summary>
        public ActionTypeRegistry ActionTypeRegistry => _actionTypeRegistry;
    }
}
