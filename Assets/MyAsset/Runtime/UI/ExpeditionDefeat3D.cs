using System;
using System.Collections;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>騎士が敗北したときだけ、同じスロットから再挑戦する操作を表示する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class ExpeditionDefeat3D : MonoBehaviour
    {
        [SerializeField] private ExpeditionSavePoint3D checkpoint;
        [SerializeField] private string titleScenePath;

        private IDisposable _death;
        private GameManager _world;
        private SaveManager _saves;
        private ActorRef _fallen;
        private int _slot;
        private ulong _loadRevision;
        private ulong _selectionRevision;
        private CurrencyManager.DefeatBalance _defeatedBalance;
        private ExpeditionRetry _retry;
        private bool _cancelled;
        private string _loadingTitlePath;
        private AsyncOperationHandle<SceneInstance> _catalogTitleLoad;
        private VisualElement _panel;
        private Label _status;
        private Button _button;
        private Button _returnToTitle;

        private void OnEnable() => BindWorld();

        private void Start() => BindWorld();

        private void OnDisable()
        {
            _death?.Dispose();
            _death = null;
            _cancelled = true;
            _panel?.RemoveFromHierarchy();
            _panel = null;
        }

        private void BindWorld()
        {
            if (_death == null && checkpoint != null && checkpoint.gameObject.scene == gameObject.scene
                && GameManager.Instance != null && GameManager.Instance.OriginScene == gameObject.scene)
            {
                _death = GameManager.Events.OnCharacterDeathResolved.Subscribe(ObserveDeath);
            }
            if (IsCurrentDefeat()) { ShowMenu(); }
        }

        private void ObserveDeath(ActorDeathEvent death)
        {
            if (_fallen == death.Dead || checkpoint == null || !checkpoint.IsCurrentDefeatedKnight(death.Dead)
                || GameManager.Saves == null || GameManager.Currency == null) { return; }

            _world = GameManager.Instance;
            _saves = GameManager.Saves;
            _fallen = death.Dead;
            _slot = _saves.ActiveSlotIndex;
            _loadRevision = _saves.LoadRevision;
            _selectionRevision = _saves.ActiveSlotRevision;
            _defeatedBalance = GameManager.Currency.CaptureDefeatBalance();
            ShowMenu();
        }

        private bool IsCurrentDefeat() => _fallen.IsValid && _world != null && _world == GameManager.Instance
            && _saves == GameManager.Saves && _slot == _saves.ActiveSlotIndex && _loadRevision == _saves.LoadRevision
            && _selectionRevision == _saves.ActiveSlotRevision && checkpoint != null && checkpoint.IsCurrentDefeatedKnight(_fallen);

        private void ShowMenu()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null || _panel != null) { return; }

            _panel = new VisualElement { name = "expedition-defeat-panel" };
            _panel.style.position = Position.Absolute;
            _panel.style.left = new Length(35f, LengthUnit.Percent);
            _panel.style.right = new Length(35f, LengthUnit.Percent);
            _panel.style.top = new Length(35f, LengthUnit.Percent);
            _panel.style.paddingLeft = _panel.style.paddingRight = 16f;
            _panel.style.paddingTop = _panel.style.paddingBottom = 12f;
            _panel.style.backgroundColor = new Color(0.065f, 0.09f, 0.135f, 0.97f);
            _panel.style.color = Color.white;
            _status = new Label("騎士が敗北しました。保存地点がない場合はタイトルに戻ります。") { name = "expedition-defeat-status" };
            _status.style.whiteSpace = WhiteSpace.Normal;
            _button = new Button(() => BeginRetry(chooseSlot: false)) { name = "expedition-defeat-retry", text = "再挑戦" };
            _returnToTitle = new Button(() => BeginRetry(chooseSlot: true)) { name = "expedition-defeat-title", text = "タイトルで枠を選ぶ" };
            _returnToTitle.style.display = DisplayStyle.None;
            _returnToTitle.SetEnabled(false);
            if (_loadingTitlePath != null)
            {
                _status.text = "読み込み中…";
                _button.SetEnabled(false);
            }
            _panel.Add(_status);
            _panel.Add(_button);
            _panel.Add(_returnToTitle);
            root.Add(_panel);
            _button.schedule.Execute(_button.Focus);
        }

        private void BeginRetry(bool chooseSlot)
        {
            if (!isActiveAndEnabled || !_button.enabledSelf || _loadingTitlePath != null
                || (chooseSlot && !_returnToTitle.enabledSelf)) { return; }
            string path = ExpeditionSceneLoading.CanonicalPath(titleScenePath);
            if (!IsCurrentDefeat() || !ExpeditionSceneLoading.CanLoadScene(path)
                || SceneManager.GetSceneByPath(path).isLoaded)
            {
                _status.text = "再挑戦を開始できませんでした。";
                return;
            }

            if (!chooseSlot && !_defeatedBalance.TryResolve(out _))
            {
                _button.SetEnabled(false);
                _status.text = "保存完了を待っています。";
                StartCoroutine(RetryAfterPendingSave(_button));
                return;
            }
            _retry = null;
            if (!chooseSlot && !ExpeditionRetry.TryPrepare(checkpoint.Store, _slot, _defeatedBalance,
                ExpeditionSceneLoading.CanLoadScene, out _retry, out bool returnToTitle) && !returnToTitle)
            {
                _status.text = "セーブを読み込めませんでした。再挑戦するか、別の枠を選んでください。";
                _returnToTitle.style.display = DisplayStyle.Flex;
                _returnToTitle.SetEnabled(true);
                _button.Focus();
                return;
            }

            _returnToTitle.SetEnabled(false);
            _button.SetEnabled(false);
            _status.text = "読み込み中…";
            _cancelled = false;
            _loadingTitlePath = path;
            try
            {
                if (ExpeditionSceneLoading.IsCatalogScene(path))
                {
                    _catalogTitleLoad = Addressables.LoadSceneAsync(path, new LoadSceneParameters(LoadSceneMode.Additive),
                        SceneReleaseMode.OnlyReleaseSceneOnHandleRelease);
                    _catalogTitleLoad.Completed += HandleCatalogTitleLoaded;
                    return;
                }
                SceneManager.sceneLoaded += EnterNativeRetryTitle;
                if (SceneManager.LoadSceneAsync(path, LoadSceneMode.Additive) != null) { return; }
            }
            catch (Exception exception)
            {
                Debug.LogError($"[ExpeditionDefeat3D] 再挑戦の画面を開けませんでした: {exception.Message}", this);
            }
            FinishRejectedTitle();
        }

        private IEnumerator RetryAfterPendingSave(Button button)
        {
            while (button == _button && isActiveAndEnabled && IsCurrentDefeat())
            {
                if (_defeatedBalance.TryResolve(out _))
                {
                    button.SetEnabled(true);
                    BeginRetry(chooseSlot: false);
                    yield break;
                }
                yield return null;
            }
        }

        private void HandleCatalogTitleLoaded(AsyncOperationHandle<SceneInstance> operation)
        {
            operation.Completed -= HandleCatalogTitleLoaded;
            Scene scene = operation.Status == AsyncOperationStatus.Succeeded ? operation.Result.Scene : default;
            if (!scene.isLoaded)
            {
                Addressables.Release(operation);
                FinishRejectedTitle();
                return;
            }

            if (MatchesRequestedTitle(scene) && TryEnterRetryTitle(scene))
            {
                // 受理したタイトルは敗北側のオブジェクトより長く生きる。
                ReleaseTitleOnSceneUnload(scene, operation);
                ResetTitleLoad();
                return;
            }

            // 読み込みは開始後に止められない。所有者が破棄されても完了した実体を解放する。
            AsyncOperationHandle<SceneInstance> unload = Addressables.UnloadSceneAsync(operation, autoReleaseHandle: false);
            unload.Completed += HandleCatalogTitleUnloaded;
        }

        private void HandleCatalogTitleUnloaded(AsyncOperationHandle<SceneInstance> operation)
        {
            Addressables.Release(operation);
            FinishRejectedTitle();
        }

        private static void ReleaseTitleOnSceneUnload(Scene scene, AsyncOperationHandle<SceneInstance> handle)
        {
            SceneManager.sceneUnloaded += Release;

            void Release(Scene unloaded)
            {
                if (unloaded != scene) { return; }
                SceneManager.sceneUnloaded -= Release;
                if (handle.IsValid()) { Addressables.Release(handle); }
            }
        }

        private void EnterNativeRetryTitle(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Additive || !MatchesRequestedTitle(scene)) { return; }
            if (TryEnterRetryTitle(scene)) { ResetTitleLoad(); return; }
            if (scene.isLoaded) { SceneManager.UnloadSceneAsync(scene); }
            FinishRejectedTitle();
        }

        private bool MatchesRequestedTitle(Scene scene) => string.Equals(ExpeditionSceneLoading.CanonicalPath(scene.path),
            _loadingTitlePath, StringComparison.Ordinal);

        private bool TryEnterRetryTitle(Scene scene)
        {
            if (this == null || _cancelled || !isActiveAndEnabled || !IsCurrentDefeat()) { return false; }
            ExpeditionTitle3D title = FindTitle(scene);
            return title != null && title.TryAcceptRetry(_retry, checkpoint.Store, _world, IsCurrentDefeat);
        }

        private void FinishRejectedTitle()
        {
            ResetTitleLoad();
            if (this != null) { ShowLaunchFailure(); }
        }

        private void ResetTitleLoad()
        {
            SceneManager.sceneLoaded -= EnterNativeRetryTitle;
            _loadingTitlePath = null;
            _catalogTitleLoad = default;
        }

        private static ExpeditionTitle3D FindTitle(Scene scene)
        {
            ExpeditionTitle3D title = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (ExpeditionTitle3D candidate in root.GetComponentsInChildren<ExpeditionTitle3D>(true))
                {
                    if (title != null) { return null; }
                    title = candidate;
                }
            }
            return title;
        }

        private void ShowLaunchFailure()
        {
            _retry = null;
            if (_panel == null) { return; }
            _status.text = "再挑戦を開始できませんでした。もう一度お試しください。";
            _button.SetEnabled(true);
            _returnToTitle.SetEnabled(_returnToTitle.style.display == DisplayStyle.Flex);
            _button.Focus();
        }
    }
}
