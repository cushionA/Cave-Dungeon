using System;
using System.IO;
using Game.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class ExpeditionNextPlaythroughPanel : MonoBehaviour
    {
        private readonly struct SaveContext
        {
            public readonly SaveManager Saves;
            public readonly int Slot;
            public readonly ulong LoadRevision;
            public readonly ulong SlotRevision;
            public readonly int Cycle;

            public SaveContext(SaveManager saves, ExpeditionPlaythrough playthrough)
            {
                Saves = saves;
                Slot = saves.ActiveSlotIndex;
                LoadRevision = saves.LoadRevision;
                SlotRevision = saves.ActiveSlotRevision;
                Cycle = playthrough.CycleNumber;
            }

            public bool IsCurrent => Saves != null && GameManager.Saves == Saves && Saves.ActiveSlotIndex == Slot
                && Saves.LoadRevision == LoadRevision && Saves.ActiveSlotRevision == SlotRevision
                && GameManager.Playthrough?.CycleNumber == Cycle;
        }

        [SerializeField] private EncounterSession3D clearEncounter;
        [SerializeField] private PlayerCharacterInput3D playerInput;
        [SerializeField] private string startScenePath;
        [SerializeField] private string saveFolder;
        [SerializeField] private bool restoreOnStart;
        [SerializeField] private string[] carryGlobalFlags = Array.Empty<string>();

        private CharacterActor3D _knight;
        private GameEvents _events;
        private UIDocument _document;
        private VisualElement _root;
        private VisualElement _panel;
        private Label _number;
        private Label _status;
        private Button _open;
        private Button _confirm;
        private Button _cancel;
        private Button _retrySave;
        private ExpeditionAutosave3D _failedSave;
        private SaveDataStore _store;
        private SaveContext _confirmation;
        private SaveContext _resumeContext;
        private Scene _loadOrigin;
        private string _loadingScenePath;
        private AsyncOperation _sceneLoad;
        private AsyncOperationHandle<SceneInstance> _catalogLoad;
#if UNITY_INCLUDE_TESTS
        internal Func<string, AsyncOperationHandle<SceneInstance>> LoadCatalogForTest { private get; set; }
#endif
        private string _statusText = string.Empty;
        private int _shownCycle;
        private bool _confirming;
        private bool _busy;
        private bool _resumePending;

        private SaveDataStore Store => _store ??= new SaveDataStore(string.IsNullOrWhiteSpace(saveFolder)
            ? Application.persistentDataPath : Path.Combine(Application.persistentDataPath, saveFolder));

        internal void UseSaveStore(SaveDataStore store) => _store = store;
        internal void SetStoreForTest(SaveDataStore store) => UseSaveStore(store);

        private bool CanStartCycle => _knight != null && _knight.IsAlive
            && GameManager.Data.GetFlags(_knight.Actor.Hash).ActState != ActState.Dead;

        private void Awake()
        {
            _document = GetComponent<UIDocument>();
            if (playerInput != null) { _knight = playerInput.GetComponent<CharacterActor3D>(); }
        }

        private void OnEnable()
        {
            _events = GameManager.Events;
            if (_events != null) { _events.OnCharacterDeathResolvedEvent += HandleDeath; }
            if (playerInput != null) { playerInput.RegisterGameplayClickBlocker(BlocksGameplayClick); }
            if (clearEncounter != null) { clearEncounter.Ended += HandleEncounterEnded; }
            ExpeditionAutosave3D.CompletionSaveFailed += OnCompletionSaveFailed;
            Refresh();
        }

        private void Start()
        {
            SaveManager saves = GameManager.Saves;
            if (!restoreOnStart || gameObject.scene != SceneManager.GetActiveScene()
                || saves == null || saves.LastLoadedSlot != null || GameManager.NextPlaythrough == null) { return; }

            try
            {
                GameManager.NextPlaythrough.TryRestoreStartSlot(saves.ActiveSlotIndex,
                    ExpeditionSceneLoading.CanonicalPath(gameObject.scene.path), Store);
            }
            catch (Exception)
            {
                _statusText = "周回データを復元できませんでした。";
            }
            Refresh();
        }

        private void OnDisable()
        {
            if (_events != null) { _events.OnCharacterDeathResolvedEvent -= HandleDeath; }
            _events = null;
            if (playerInput != null) { playerInput.UnregisterGameplayClickBlocker(BlocksGameplayClick); }
            if (clearEncounter != null) { clearEncounter.Ended -= HandleEncounterEnded; }
            ExpeditionAutosave3D.CompletionSaveFailed -= OnCompletionSaveFailed;
            if (_confirming) { _statusText = string.Empty; }
            _confirming = false;
            UnbindDocument();
        }

        private bool BlocksGameplayClick(Vector2 position)
            => ExpeditionPointerInput.BlocksGameplayClick(position, _open)
                || ExpeditionPointerInput.BlocksGameplayClick(position, _confirm)
                || ExpeditionPointerInput.BlocksGameplayClick(position, _cancel)
                || ExpeditionPointerInput.BlocksGameplayClick(position, _retrySave);

        private void OnCompletionSaveFailed(ExpeditionAutosave3D source)
        {
            if (source.gameObject.scene == gameObject.scene) { _failedSave = source; }
        }

        private void RetrySave()
        {
            if (_busy || _confirming || _failedSave == null) { return; }
            _failedSave.RetryCompletion();
            Refresh();
        }

        private void LateUpdate()
        {
            if (_sceneLoad != null && _sceneLoad.isDone)
            {
                _sceneLoad = null;
                FinishStartSceneLoad(SceneManager.GetActiveScene());
            }
            Refresh();
        }

        private void HandleDeath(ActorDeathEvent death)
        {
            if (_knight != null && death.Dead == _knight.Actor) { Refresh(); }
        }

        private void HandleEncounterEnded(ChallengeState state)
        {
            if (state == ChallengeState.Completed) { MarkCampaignCleared(); }
        }

        public void MarkCampaignCleared()
        {
            GameManager.NextPlaythrough?.MarkCleared();
            Refresh();
        }

        private void Open()
        {
            if (_busy || !TryCapture(out SaveContext context) || GameManager.NextPlaythrough == null) { return; }
            // 保存済みの次周を開き直すときには、前の騎士はすでに無効になっている。
            if (_resumePending && _resumeContext.IsCurrent)
            {
                LoadStartScene(GameManager.NextPlaythrough.StartScenePath);
                Refresh();
                return;
            }
            if (!CanStartCycle || !GameManager.NextPlaythrough.CanBeginNext) { return; }

            _confirmation = context;
            _confirming = true;
            _statusText = "次の周回を開始しますか？";
            Refresh();
        }

        private void Cancel()
        {
            if (_busy || !_confirming) { return; }
            _confirming = false;
            _statusText = string.Empty;
            Refresh();
        }

        private void Confirm()
        {
            if (_busy || !_confirming) { return; }
            _confirming = false;
            if (!_confirmation.IsCurrent || GameManager.NextPlaythrough == null || !GameManager.NextPlaythrough.CanBeginNext
                || !CanStartCycle)
            {
                _statusText = "保存状態が変わりました。もう一度選び直してください。";
                Refresh();
                return;
            }
            if (!ExpeditionSceneLoading.CanLoadScene(startScenePath))
            {
                _statusText = "開始シーンを開けません。設定を確認してください。";
                Refresh();
                return;
            }

            _busy = true;
            bool committed;
            try
            {
                committed = GameManager.NextPlaythrough.TryBeginNextPlaythrough(_confirmation.Slot,
                    _confirmation.LoadRevision, _confirmation.Cycle, startScenePath, Store, carryGlobalFlags);
            }
            catch (Exception)
            {
                committed = false;
            }
            _busy = false;

            string destination = GameManager.NextPlaythrough?.StartScenePath;
            if (!TryCapture(out SaveContext next) || next.Saves != _confirmation.Saves
                || next.Slot != _confirmation.Slot || next.Cycle != (long)_confirmation.Cycle + 1
                || destination != startScenePath)
            {
                _statusText = "次の周回を保存できませんでした。もう一度お試しください。";
                Refresh();
                return;
            }

            // 保存失敗時は元の騎士で続行する。確定後は再読込の待機中も旧シーンで操作・接触させない。
            if (playerInput != null && playerInput.gameObject.scene == gameObject.scene)
            {
                playerInput.gameObject.SetActive(false);
            }
            _resumeContext = next;
            _resumePending = true;
            if (committed) { LoadStartScene(destination); }
            else { _statusText = "保存しました。開始シーンを開き直せます。"; }
            Refresh();
        }

        private void LoadStartScene(string path)
        {
            if (ExpeditionSceneLoading.CanLoadScene(path))
            {
                _loadOrigin = SceneManager.GetActiveScene();
                _loadingScenePath = ExpeditionSceneLoading.CanonicalPath(path);
                try
                {
                    if (ExpeditionSceneLoading.IsCatalogScene(path))
                    {
#if UNITY_INCLUDE_TESTS
                        if (LoadCatalogForTest != null) { _catalogLoad = LoadCatalogForTest(_loadingScenePath); }
                        else
#endif
                        { _catalogLoad = Addressables.LoadSceneAsync(_loadingScenePath, LoadSceneMode.Single); }
                        _catalogLoad.Completed += CompleteCatalogLoad;
                    }
                    else
                    {
                        _sceneLoad = SceneManager.LoadSceneAsync(path, LoadSceneMode.Single);
                    }
                }
                catch (Exception)
                {
                    _sceneLoad = null;
                }
            }

            _busy = _sceneLoad != null || _catalogLoad.IsValid();
            _statusText = _busy ? "開始シーンを読み込んでいます。" : "保存しました。開始シーンを開き直せます。";
        }

        private void CompleteCatalogLoad(AsyncOperationHandle<SceneInstance> load)
        {
            Scene arrived = load.Status == AsyncOperationStatus.Succeeded ? load.Result.Scene : default;
            if (!arrived.IsValid()) { Addressables.Release(load); }
            if (this == null || !_catalogLoad.Equals(load)) { return; }
            _catalogLoad = default;
            FinishStartSceneLoad(arrived);
            Refresh();
        }

        private void FinishStartSceneLoad(Scene arrived)
        {
            _busy = false;
            if (arrived != _loadOrigin && arrived.isLoaded
                && ExpeditionSceneLoading.CanonicalPath(arrived.path) == _loadingScenePath)
            {
                _resumePending = false;
                _statusText = string.Empty;
                return;
            }
            _statusText = "保存しました。開始シーンを開き直せます。";
        }

        private static bool TryCapture(out SaveContext context)
        {
            SaveManager saves = GameManager.Saves;
            ExpeditionPlaythrough playthrough = GameManager.Playthrough;
            context = default;
            if (saves == null || playthrough == null) { return false; }
            context = new SaveContext(saves, playthrough);
            return true;
        }

        private void Refresh()
        {
            if (!isActiveAndEnabled || !BindDocument()) { return; }
            bool alive = CanStartCycle;
            if (_confirming && (!alive || !_confirmation.IsCurrent))
            {
                _confirming = false;
                _statusText = alive ? "保存状態が変わりました。もう一度選び直してください。" : string.Empty;
            }
            if (_resumePending && !_resumeContext.IsCurrent) { _resumePending = false; }

            int cycle = GameManager.Playthrough?.CycleNumber ?? 0;
            _panel.style.display = cycle > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (cycle != _shownCycle)
            {
                _shownCycle = cycle;
                _number.text = $"第{cycle}周";
            }
            bool showOpen = !_confirming && (_resumePending || (alive && GameManager.NextPlaythrough?.CanBeginNext == true));
            _open.text = _resumePending ? "開始シーンを開く" : "次の周回へ";
            _open.style.display = showOpen ? DisplayStyle.Flex : DisplayStyle.None;
            _open.SetEnabled(showOpen && !_busy);
            _confirm.style.display = _confirming ? DisplayStyle.Flex : DisplayStyle.None;
            _cancel.style.display = _confirming ? DisplayStyle.Flex : DisplayStyle.None;
            _confirm.SetEnabled(_confirming && !_busy);
            _cancel.SetEnabled(_confirming && !_busy);
            bool retry = !_busy && !_confirming && _failedSave != null && _failedSave.CanRetryCompletion;
            _retrySave.style.display = retry ? DisplayStyle.Flex : DisplayStyle.None;
            _retrySave.SetEnabled(retry);
            _status.text = retry ? "踏破記録が未保存です。空き容量を確認し、再保存してください。" : _statusText;
            _status.style.display = string.IsNullOrEmpty(_status.text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private bool BindDocument()
        {
            VisualElement root = _document != null && _document.isActiveAndEnabled ? _document.rootVisualElement : null;
            if (ReferenceEquals(root, _root)) { return _panel != null; }
            UnbindDocument();
            if (root == null) { return false; }

            _root = root;
            _panel = new VisualElement { name = "next-cycle-panel" };
            _panel.style.position = Position.Absolute;
            _panel.style.top = 16f;
            _panel.style.right = ExpeditionWorldMap3D.MinimapInset;
            _panel.style.minWidth = 64f;
            _panel.style.paddingTop = _panel.style.paddingBottom = 8f;
            _panel.style.paddingLeft = _panel.style.paddingRight = 10f;
            _panel.style.backgroundColor = new Color(0.10f, 0.14f, 0.20f, 0.95f);
            _panel.style.color = Color.white;
            _number = new Label { name = "next-cycle-number" };
            _number.style.fontSize = 16f;
            _number.style.unityFontStyleAndWeight = FontStyle.Bold;
            _status = new Label { name = "next-cycle-status" };
            _status.style.whiteSpace = WhiteSpace.Normal;
            _status.style.maxWidth = 248f;
            _open = new Button(Open) { name = "next-cycle-open" };
            _confirm = new Button(Confirm) { name = "next-cycle-confirm", text = "開始" };
            _cancel = new Button(Cancel) { name = "next-cycle-cancel", text = "戻る" };
            _retrySave = new Button(RetrySave) { name = "completion-save-retry", text = "踏破記録を再保存" };
            _panel.Add(_number);
            _panel.Add(_status);
            _panel.Add(_retrySave);
            _panel.Add(_open);
            _panel.Add(_confirm);
            _panel.Add(_cancel);
            _root.Add(_panel);
            return true;
        }

        private void UnbindDocument()
        {
            if (_open != null) { _open.clicked -= Open; }
            if (_confirm != null) { _confirm.clicked -= Confirm; }
            if (_cancel != null) { _cancel.clicked -= Cancel; }
            if (_retrySave != null) { _retrySave.clicked -= RetrySave; }
            _panel?.RemoveFromHierarchy();
            _root = _panel = null;
            _number = _status = null;
            _open = _confirm = _cancel = _retrySave = null;
            _shownCycle = 0;
        }
    }
}
