using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// LevelStreamingLogicとGameEventsを橋渡しするオーケストレーター。
    /// 実際のシーンロード/アンロードはコールバック経由で外部に委譲する。
    /// MonoBehaviour非依存のため、Edit Modeテストで検証可能。
    /// </summary>
    public class LevelStreamingOrchestrator
    {
        public sealed class AreaPreload
        {
            internal AreaPreload(string sceneName) => SceneName = sceneName;

            internal string SceneName { get; }
            internal bool Discarded { get; private set; }
            internal bool Unloading { get; set; }

            /// <summary>この要求が未使用のままなら、区画を解放する。</summary>
            public void Discard() => Discarded = true;
        }

        private readonly LevelStreamingLogic _logic;
        private readonly GameEvents _events;
        private readonly Func<string, string> _sceneKey;
        // 所有中の同一区画は同じ要求に合流する。通知・フラグには最初の要求で使った名前を返す。
        private readonly Dictionary<string, string> _namesByKey = new();
        private readonly Action<string> _loadSceneCallback;
        private readonly Func<string, bool> _beginUnload;
        private readonly Func<string, bool> _canStartLoad;
        private readonly HashSet<string> _pendingLoads;
        private readonly Dictionary<string, AreaPreload> _preloads = new();
        private readonly Dictionary<string, AreaPreload> _preloadedAreas = new();
        private FlagManager _flagManager;
        private Func<string, string> _mapIdForScene;
        private string _previousActiveScene;
        private string _unloadingScene;

        /// <summary>先読みを含む新しい区画ロードを受理したとき、最初の要求名で一度だけ通知する。</summary>
        public event Action<string> OnAreaLoadQueued;

        /// <summary>
        /// ロードした区画が初めて活動中のマップになったときに呼ばれる。引数は区画のシーンキー。
        /// 先読みだけでは通知せず、通常移動または転移で到着が成立したときに通知する。
        /// </summary>
        public event Action<string> OnAreaLoadCompleted;

        /// <summary>
        /// 通常のエリアアンロード完了時に呼ばれる。Enemy/Projectile プール解放等のフック。
        /// </summary>
        public event Action<string> OnAreaUnloadCompleted;

        public string ActiveScene => _logic.ActiveScene;
        public string PersistentScene => _logic.PersistentScene;
        public StreamingState State => _logic.State;
        /// <summary>完了時に活動中のマップを切り替えるロードが待機中または実行中。</summary>
        public bool HasPendingAreaActivation => _pendingLoads.Count > _preloads.Count;

        public LevelStreamingOrchestrator(
            string persistentScene,
            GameEvents events,
            Action<string> loadSceneCallback,
            Action<string> unloadSceneCallback,
            Func<string, string> sceneKey = null)
            : this(persistentScene, events, loadSceneCallback, sceneKey, null,
                name => { unloadSceneCallback(name); return true; }) { }

        public LevelStreamingOrchestrator(string persistentScene, GameEvents events,
            Action<string> loadSceneCallback, Func<string, string> sceneKey,
            Func<string, bool> canStartLoad, Func<string, bool> beginUnload)
        {
            _sceneKey = sceneKey ?? (name => name);
            string persistentKey = _sceneKey(persistentScene);
            if (!string.IsNullOrEmpty(persistentKey)) { _namesByKey.Add(persistentKey, persistentScene); }
            _logic = new LevelStreamingLogic(persistentScene);
            _events = events;
            _loadSceneCallback = loadSceneCallback;
            _beginUnload = beginUnload;
            _canStartLoad = canStartLoad;
            _pendingLoads = new HashSet<string>();
            _previousActiveScene = persistentScene;
        }

        private string GetRegisteredName(string sceneName)
        {
            if (string.IsNullOrWhiteSpace(sceneName)) { return null; }
            string key = _sceneKey(sceneName);
            if (string.IsNullOrEmpty(key)) { return null; }
            return _namesByKey.TryGetValue(key, out string firstName) ? firstName : sceneName;
        }

        private void ForgetNameIfReleased(string sceneName)
        {
            if (!_logic.IsLoaded(sceneName) && !_pendingLoads.Contains(sceneName))
            {
                _namesByKey.Remove(_sceneKey(sceneName));
            }
        }

        /// <summary>
        /// 現在と後続の活動区画をFlagManagerへ接続する。mapIdForSceneでシーンの別名を解決できる。
        /// </summary>
        public void AttachFlagManager(FlagManager flagManager, Func<string, string> mapIdForScene = null)
        {
            _flagManager = flagManager;
            _mapIdForScene = mapIdForScene;
            RestoreActiveMapFlags();
        }

        /// <summary>セーブを復元した後も、ローカルフラグの選択を活動区画に合わせる。</summary>
        public void RestoreActiveMapFlags()
        {
            string scene = _logic.ActiveScene;
            _flagManager?.SwitchMap(_mapIdForScene == null ? scene : _mapIdForScene(scene));
        }

        /// <summary>エリアシーンをロードし、ロード済みまたは先読み中ならその区画を遷移に使う。</summary>
        public bool RequestAreaLoad(string sceneName)
        {
            sceneName = GetRegisteredName(sceneName);
            if (string.IsNullOrWhiteSpace(sceneName)) { return false; }
            if (_preloads.Remove(sceneName)) { return true; }
            if (!string.Equals(_logic.ActiveScene, sceneName, StringComparison.Ordinal) && TryActivateLoadedArea(sceneName))
            {
                return true;
            }
            return QueueLoad(sceneName, reloadAfterUnload: _unloadingScene == sceneName);
        }

        private bool QueueLoad(string sceneName, bool reloadAfterUnload = false)
        {
            if (_pendingLoads.Contains(sceneName)
                || (!reloadAfterUnload && _canStartLoad != null && !_canStartLoad(sceneName)))
            {
                return false;
            }

            if (!_logic.RequestLoad(sceneName, reloadAfterUnload))
            {
                return false;
            }

            _namesByKey[_sceneKey(sceneName)] = sceneName;
            _pendingLoads.Add(sceneName);
            OnAreaLoadQueued?.Invoke(sceneName);
            return true;
        }

        /// <summary>到着先を確認するため、マップの切替や到達報酬を発生させずに加算ロードする。</summary>
        public AreaPreload RequestAreaPreload(string sceneName, bool allowNewLoad = true)
        {
            sceneName = GetRegisteredName(sceneName);
            if (string.IsNullOrWhiteSpace(sceneName)) { return null; }
            if (_preloadedAreas.TryGetValue(sceneName, out AreaPreload resident) && resident.Discarded && !resident.Unloading)
            {
                return _preloadedAreas[sceneName] = new AreaPreload(sceneName);
            }
            if ((_preloads.TryGetValue(sceneName, out AreaPreload pending) && pending.Discarded)
                || (allowNewLoad && QueueLoad(sceneName)))
            {
                return _preloads[sceneName] = new AreaPreload(sceneName);
            }
            return null;
        }

        /// <summary>往路のロード中に引き返したとき、復路の区画を維持し往路を解放する。</summary>
        public void RetreatFromPendingArea(string incoming, string retained)
        {
            incoming = GetRegisteredName(incoming);
            retained = GetRegisteredName(retained);
            if (incoming == null || incoming == retained || !IsAvailableArea(retained)) { return; }
            // 最後の OnTriggerStay と OnTriggerExit の間に往路のロードが完了することがある。
            if (incoming == _logic.ActiveScene)
            {
                if (TryActivateLoadedArea(retained)) { RequestAreaUnload(incoming); }
                return;
            }
            if (retained != _logic.ActiveScene || !_pendingLoads.Contains(incoming) || _preloads.ContainsKey(incoming)) { return; }
            var abandoned = new AreaPreload(incoming);
            abandoned.Discard();
            _preloads.Add(incoming, abandoned);
        }

        public bool IsAreaLoadPending(string sceneName) => _pendingLoads.Contains(GetRegisteredName(sceneName));

        /// <summary>常駐済みの到着先を、別区画の解放完了後に活動化できる。</summary>
        public bool IsActivationWaitingForUnload(string sceneName)
        {
            if (_unloadingScene == null) { return false; }
            string area = GetRegisteredName(sceneName);
            return area != _unloadingScene && area != _logic.ActiveScene && _logic.IsLoaded(area);
        }

        /// <summary>進行中の読込・解放や活動区画の切替後に、離脱先を解放できる。</summary>
        public bool IsUnloadWaitingForAreaChange(string sceneName)
        {
            string area = GetRegisteredName(sceneName);
            if (area == null || area == _logic.PersistentScene || area == _unloadingScene) { return false; }
            return _pendingLoads.Contains(area) || (_logic.IsLoaded(area) && (_unloadingScene != null || area == _logic.ActiveScene));
        }

        /// <summary>ロード済みの区画へ移動できた時点で、前回のロードを再実行せずに活動中のマップを切り替える。</summary>
        public bool TryActivateLoadedArea(string sceneName)
        {
            sceneName = GetRegisteredName(sceneName);
            if (string.IsNullOrEmpty(sceneName) || _unloadingScene != null) { return false; }
            string previous = _logic.ActiveScene;
            if (_logic.State == StreamingState.Unloading || !_logic.TryActivateLoadedScene(sceneName)) { return false; }
            bool firstArrival = _preloadedAreas.Remove(sceneName);
            if (!string.Equals(previous, sceneName, StringComparison.Ordinal))
            {
                RestoreActiveMapFlags();
                _events.FireAreaTransition(previous, sceneName);
            }
            if (firstArrival) { OnAreaLoadCompleted?.Invoke(sceneName); }
            return true;
        }

        /// <summary>エリアシーンのアンロードを要求する。永続シーンとアクティブシーンは維持する。</summary>
        public bool RequestAreaUnload(string sceneName)
        {
            sceneName = GetRegisteredName(sceneName);
            StreamingState previous = _logic.State;
            if (_unloadingScene != null || !_logic.RequestUnload(sceneName))
            {
                return false;
            }

            _unloadingScene = sceneName;
            if (_beginUnload(sceneName)) { return true; }

            _unloadingScene = null;
            _logic.CancelUnload(previous);
            return false;
        }

        /// <summary>
        /// ロードキューを処理する。毎フレーム呼ぶ。
        /// Loading中はキューを進めない（1シーンずつ順次ロード）。
        /// </summary>
        public void ProcessQueue()
        {
            if (_unloadingScene != null || _logic.State == StreamingState.Loading || _logic.State == StreamingState.Unloading)
            {
                return;
            }

            foreach (AreaPreload preload in _preloadedAreas.Values)
            {
                if (!preload.Discarded) { continue; }
                preload.Unloading = true;
                if (RequestAreaUnload(preload.SceneName)) { return; }
                preload.Unloading = false;
            }

            while (_logic.BeginNextLoad() is string nextScene)
            {
                if ((_preloads.TryGetValue(nextScene, out AreaPreload preload) && preload.Discarded)
                    || (_canStartLoad != null && !_canStartLoad(nextScene)))
                {
                    NotifyLoadFailed(nextScene);
                    continue;
                }
                _events.FireSceneLoadStarted(nextScene);
                _loadSceneCallback(nextScene);
                return;
            }
        }

        /// <summary>シーンロード完了を通知する。UnityのAsyncOperation完了時に呼ぶ。</summary>
        public void NotifyLoadComplete(string sceneName)
        {
            sceneName = GetRegisteredName(sceneName);
            if (string.IsNullOrEmpty(sceneName)) { return; }
            _pendingLoads.Remove(sceneName);
            bool preload = _preloads.Remove(sceneName, out AreaPreload request);
            if (preload) { _preloadedAreas.Add(sceneName, request); }
            _previousActiveScene = _logic.ActiveScene;
            _logic.CompleteLoad(sceneName, makeActive: !preload);
            if (!preload) { RestoreActiveMapFlags(); }
            _events.FireSceneLoadCompleted(sceneName);
            if (preload) { return; }
            _events.FireAreaTransition(_previousActiveScene, sceneName);
            OnAreaLoadCompleted?.Invoke(sceneName);
        }

        /// <summary>失敗したシーンの再要求と、後続のロードを許可する。</summary>
        public void NotifyLoadFailed(string sceneName)
        {
            sceneName = GetRegisteredName(sceneName);
            if (string.IsNullOrEmpty(sceneName)) { return; }
            _preloads.Remove(sceneName);
            if (_pendingLoads.Remove(sceneName)) { _logic.FailLoad(); }
            ForgetNameIfReleased(sceneName);
        }

        /// <summary>シーンアンロード完了を通知する。</summary>
        public void NotifyUnloadComplete(string sceneName)
        {
            sceneName = GetRegisteredName(sceneName);
            if (string.IsNullOrEmpty(sceneName)) { return; }
            if (_unloadingScene == sceneName) { _unloadingScene = null; }
            _preloadedAreas.Remove(sceneName, out AreaPreload preload);
            _logic.CompleteUnload(sceneName);
            ForgetNameIfReleased(sceneName);
            if (preload?.Unloading != true) { OnAreaUnloadCompleted?.Invoke(sceneName); }
        }

        /// <summary>別のシーン遷移がアンロードしたエリアをストリーミング状態から取り除く。</summary>
        public void ForgetUnloadedArea(string sceneName)
        {
            sceneName = GetRegisteredName(sceneName);
            if (string.IsNullOrEmpty(sceneName)) { return; }
            _preloadedAreas.Remove(sceneName);
            string previous = _logic.ActiveScene;
            _logic.ForgetUnloadedArea(sceneName);
            ForgetNameIfReleased(sceneName);
            if (previous != _logic.ActiveScene) { RestoreActiveMapFlags(); }
        }

        /// <summary>指定シーンがロード済みか。</summary>
        public bool IsLoaded(string sceneName)
        {
            return _logic.IsLoaded(GetRegisteredName(sceneName));
        }

        /// <summary>通常移動や転移ですでに利用を開始した区画か。</summary>
        public bool IsAvailableArea(string sceneName)
        {
            sceneName = GetRegisteredName(sceneName);
            return !string.IsNullOrEmpty(sceneName) && sceneName != _unloadingScene
                && _logic.IsLoaded(sceneName) && !_preloadedAreas.ContainsKey(sceneName);
        }
    }
}
