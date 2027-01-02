using System;
using Cysharp.Threading.Tasks;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>
    /// Esc／Start の時計と操作表を所有する。遠征では戦闘準備と同じページを載せる。
    /// </summary>
    public sealed partial class ConsumableBeltPanel3D
    {
        [Header("ポーズ画面の設定")]
        [Tooltip("設定画面のテンプレート。未設定なら Addressables の起動時素材から読む。")]
        [SerializeField] private VisualTreeAsset configTemplate;
        [SerializeField] private StyleSheet configStyles;
        [Tooltip("ポーズ画面から時間を止めたまま開く全体マップ。未設定ならボタンを出さない。")]
        [SerializeField] private ExpeditionWorldMap3D worldMap;

        private readonly ExpeditionConfigPanel _config = new();
        private VisualElement _pauseView;
        private Button _pauseResume;
        private Button _pauseBelt;
        private Button _pauseMap;
        private bool _isPauseMapOpen;
        private Button _pauseSettings;
        private VisualTreeAsset _loadedConfig;
        private bool _configLoading;
        private PauseClock _clock;
        private ExpeditionLoadoutPanel3D _preparation;
        internal ExpeditionWorldMap3D WorldMap => worldMap;
        internal bool BelongsTo(PlayerCombatLoadout3D gear) => itemUse != null && itemUse.gameObject == gear.gameObject;
        internal void BindPreparation(ExpeditionLoadoutPanel3D preparation) => _preparation = preparation;


        /// <summary>ポーズ画面（ベルト編集・設定を含む）を開いているか。</summary>
        internal bool IsPaused => _clock.IsPaused;

        private VisualTreeAsset ConfigTemplate => configTemplate != null ? configTemplate : _loadedConfig;

        private void OpenPause()
        {
            // 時間を止めるのはポーズ画面だけ。ほかの処理で時間が止まっているときと、会話中は開かない。
            if (IsPaused || _editing || !(Time.timeScale > 0f) || ConversationState.IsActive || !CanOpenMenu()) { return; }
            if (!BindDocument() || !TryEnterMenuMap() || !_clock.TryPause(Time.timeScale)) { return; }

            Time.timeScale = 0f;
            if (_preparation != null && _preparation.isActiveAndEnabled)
            {
                _pauseView = new VisualElement { name = "pause-menu" };
                _pauseView.StretchToParentSize();
                _root.Add(_pauseView);
                if (!_preparation.OpenPaused(_pauseView, Resume)) { EndPause(); }
                return;
            }

            // 単体のベルト表示だけを持つテストシーンでも操作可能にする。
            BuildPauseView();
            LoadConfigTemplateAsync().Forget();
            Refresh();
            ShowPause(_pauseResume);
        }

        private void ShowPause(Button focus)
        {
            if (!IsPaused || _pauseView == null) { return; }
            _pauseView.style.display = DisplayStyle.Flex;
            _pauseSettings.SetEnabled(ConfigTemplate != null);
            focus.schedule.Execute(() =>
            {
                if (IsPaused && focus.panel != null && !_config.IsOpen && !_editing && !_isPauseMapOpen) { focus.Focus(); }
            });
        }

        private void OpenBeltFromPause()
        {
            if (!IsPaused || _editing || _config.IsOpen || _isPauseMapOpen) { return; }
            _pauseView.style.display = DisplayStyle.None;
            BeginEditing();
        }

        private void OpenMapFromPause()
        {
            if (!IsPaused || _editing || _config.IsOpen || _isPauseMapOpen || worldMap == null) { return; }
            _isPauseMapOpen = true;
            _pauseView.style.display = DisplayStyle.None;
            if (worldMap.TryOpenFromPause(ReturnFromMap)) { return; }
            _isPauseMapOpen = false;
            ShowPause(_pauseMap);
        }

        private void ReturnFromMap()
        {
            if (!_isPauseMapOpen) { return; }
            _isPauseMapOpen = false;
            ShowPause(_pauseMap);
        }

        private void OpenSettingsFromPause()
        {
            VisualTreeAsset template = ConfigTemplate;
            if (!IsPaused || _editing || _config.IsOpen || _isPauseMapOpen || template == null || _playerInput == null) { return; }
            // 設定を閉じると、設定画面がポーズ画面の表示と「設定」へのフォーカスを戻す。
            _config.Open(_root, _pauseView, _pauseSettings, _playerInput.actions, template, configStyles);
        }

        private void Resume()
        {
            if (!IsPaused || _config.IsOpen || _isPauseMapOpen) { return; }
            EndPause();
            Refresh();
        }

        /// <summary>ポーズを終える。時間を戻し、入力を Player の操作表へ戻す。何度呼んでもよい。</summary>
        private void EndPause()
        {
            if (!IsPaused) { return; }
            // 全体マップを先に閉じる。閉じた通知でポーズ画面を出し直さないよう、印を先に外す。
            _isPauseMapOpen = false;
            if (_preparation != null) { _preparation.ClosePaused(); }
            if (worldMap != null) { worldMap.CloseOpenedFromPause(); }
            Time.timeScale = _clock.Resume(Time.timeScale);
            _config.Close(restoreFocus: false);
            _pauseView?.RemoveFromHierarchy();
            _pauseView = null;
            _pauseResume = _pauseBelt = _pauseMap = _pauseSettings = null;
            if (!_editing) { RestoreInputMap(); }
        }

        private void BuildPauseView()
        {
            _pauseView = new VisualElement { name = "pause-menu" };
            _pauseView.AddToClassList("expedition-menu-backdrop");
            _pauseView.style.position = Position.Absolute;
            _pauseView.style.left = _pauseView.style.right = _pauseView.style.top = _pauseView.style.bottom = 0f;
            _pauseView.style.alignItems = Align.Center;
            _pauseView.style.justifyContent = Justify.Center;
            _pauseView.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
            // 背景をクリックしてフォーカスが外れても、Esc／B で再開できるように「再開」へ戻す。
            _pauseView.RegisterCallback<PointerUpEvent>(_ =>
            {
                if (IsPaused && !_editing && !_config.IsOpen && !_isPauseMapOpen && _pauseResume != null
                    && !(_pauseView.panel?.focusController.focusedElement is VisualElement focused && _pauseView.Contains(focused)))
                {
                    _pauseResume.Focus();
                }
            });
            _pauseView.RegisterCallback<NavigationCancelEvent>(evt =>
            {
                if (!IsPaused || _editing || _config.IsOpen || _isPauseMapOpen) { return; }
                evt.StopPropagation();
                Resume();
            });

            VisualElement column = new VisualElement();
            column.AddToClassList("expedition-menu-panel");
            column.style.minWidth = 220f;
            column.style.paddingLeft = column.style.paddingRight = 16f;
            column.style.paddingTop = column.style.paddingBottom = 12f;
            column.style.backgroundColor = new Color(0.10f, 0.14f, 0.20f, 0.95f);
            Label title = new Label("ポーズ") { name = "pause-title", pickingMode = PickingMode.Ignore };
            title.style.color = Color.white;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.unityTextAlign = TextAnchor.MiddleCenter;
            column.Add(title);
            _pauseResume = ButtonFor("pause-resume", "再開", Resume);
            _pauseBelt = ButtonFor("pause-belt", "消耗品ベルト", OpenBeltFromPause);
            _pauseSettings = ButtonFor("pause-settings", "設定", OpenSettingsFromPause);
            column.Add(_pauseResume);
            column.Add(_pauseBelt);
            if (worldMap != null)
            {
                _pauseMap = ButtonFor("pause-map", "全体マップ", OpenMapFromPause);
                column.Add(_pauseMap);
            }
            column.Add(_pauseSettings);
            _pauseView.Add(column);
            _root.Add(_pauseView);
        }

        private async UniTaskVoid LoadConfigTemplateAsync()
        {
            if (ConfigTemplate != null || _configLoading) { return; }
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (streaming == null || !streaming.TryGetComponent(out AddressableInitializer owner)) { return; }
            if (owner.TryGetStartupAsset(ExpeditionConfigPanel.TemplateAddress, out VisualTreeAsset loaded))
            {
                _loadedConfig = loaded;
                return;
            }

            _configLoading = true;
            try
            {
                VisualTreeAsset template = await owner.LoadStartupAssetAsync<VisualTreeAsset>(ExpeditionConfigPanel.TemplateAddress);
                if (this == null) { return; }
                _loadedConfig = template;
                if (IsPaused && _pauseSettings != null) { _pauseSettings.SetEnabled(true); }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (this != null) { Debug.LogException(error, this); }
            }
            finally
            {
                _configLoading = false;
            }
        }
    }
}
