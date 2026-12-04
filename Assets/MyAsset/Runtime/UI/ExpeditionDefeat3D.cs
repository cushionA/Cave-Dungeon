using System;
using Game.Core;
using R3;
using UnityEngine;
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
        private int _defeatedBalance;
        private ExpeditionRetry _retry;
        private bool _cancelled;
        private VisualElement _panel;
        private Label _status;
        private Button _button;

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
            _defeatedBalance = GameManager.Currency.Balance;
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
            _button = new Button(BeginRetry) { name = "expedition-defeat-retry", text = "再挑戦" };
            _panel.Add(_status);
            _panel.Add(_button);
            root.Add(_panel);
            _button.schedule.Execute(_button.Focus);
        }

        private void BeginRetry()
        {
            if (!_button.enabledSelf) { return; }
            if (!IsCurrentDefeat() || !TryGetSceneIndex(titleScenePath, out int titleIndex)
                || SceneManager.GetSceneByPath(titleScenePath).isLoaded)
            {
                _status.text = "再挑戦を開始できませんでした。";
                return;
            }

            if (!ExpeditionRetry.TryPrepare(checkpoint.Store, _slot, _defeatedBalance,
                path => TryGetSceneIndex(path, out _), out _retry, out bool hasNoCheckpoint) && !hasNoCheckpoint)
            {
                _status.text = "再開できるセーブポイントがありません。";
                return;
            }

            _button.SetEnabled(false);
            _status.text = "読み込み中…";
            _cancelled = false;
            SceneManager.sceneLoaded += EnterRetryTitle;
            try
            {
                if (SceneManager.LoadSceneAsync(titleIndex, LoadSceneMode.Additive) != null) { return; }
            }
            catch (Exception exception)
            {
                Debug.LogError($"[ExpeditionDefeat3D] 再挑戦の画面を開けませんでした: {exception.Message}", this);
            }
            SceneManager.sceneLoaded -= EnterRetryTitle;
            ShowLaunchFailure();
        }

        private void EnterRetryTitle(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Additive || !string.Equals(scene.path, titleScenePath, StringComparison.Ordinal)) { return; }
            SceneManager.sceneLoaded -= EnterRetryTitle;
            ExpeditionTitle3D title = FindTitle(scene);
            if (this != null && !_cancelled && isActiveAndEnabled && IsCurrentDefeat() && title != null
                && title.TryAcceptRetry(_retry, checkpoint.Store, _world, IsCurrentDefeat)) { return; }

            if (scene.isLoaded) { SceneManager.UnloadSceneAsync(scene); }
            if (this != null) { ShowLaunchFailure(); }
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
        }

        private static bool TryGetSceneIndex(string path, out int index)
        {
            index = string.IsNullOrWhiteSpace(path) ? -1 : SceneUtility.GetBuildIndexByScenePath(path);
            return index >= 0 && Application.CanStreamedLevelBeLoaded(index);
        }
    }
}
