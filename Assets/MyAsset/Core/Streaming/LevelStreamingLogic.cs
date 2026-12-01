using System.Collections.Generic;

namespace Game.Core
{
    public enum StreamingState : byte
    {
        Idle,
        Loading,
        Loaded,
        Unloading,
    }

    /// <summary>
    /// シーンロード管理のピュアロジック。
    /// ロード状態管理、ロードキュー、アクティブシーン追跡を担当。
    /// 実際のUnityシーンロード（SceneManager.LoadSceneAsync）は別途MonoBehaviourで行う。
    /// </summary>
    public class LevelStreamingLogic
    {
        private readonly string _persistentScene;
        private string _activeScene;
        private HashSet<string> _loadedScenes;
        private Queue<string> _loadQueue;
        private StreamingState _state;

        public string ActiveScene => _activeScene;
        internal string PersistentScene => _persistentScene;
        public StreamingState State => _state;
        public int LoadedSceneCount => _loadedScenes.Count;

        public LevelStreamingLogic(string initialScene)
        {
            _persistentScene = initialScene;
            _activeScene = initialScene;
            _loadedScenes = new HashSet<string> { initialScene };
            _loadQueue = new Queue<string>();
            _state = StreamingState.Idle;
        }

        /// <summary>シーンロード要求をキューに追加。既にロード済みならfalse。</summary>
        public bool RequestLoad(string sceneName) => RequestLoad(sceneName, reloadAfterUnload: false);

        internal bool RequestLoad(string sceneName, bool reloadAfterUnload)
        {
            if (!reloadAfterUnload && _loadedScenes.Contains(sceneName))
            {
                return false;
            }

            _loadQueue.Enqueue(sceneName);
            return true;
        }

        /// <summary>キューの次のシーンを取得してLoading状態に遷移。キュー空ならnull。</summary>
        public string BeginNextLoad()
        {
            if (_loadQueue.Count == 0)
            {
                return null;
            }

            string sceneName = _loadQueue.Dequeue();
            _state = StreamingState.Loading;
            return sceneName;
        }

        /// <summary>ロード完了を通知。Loaded状態に遷移、loadedScenesに追加、アクティブシーンを更新。</summary>
        public void CompleteLoad(string sceneName) => CompleteLoad(sceneName, makeActive: true);

        internal void CompleteLoad(string sceneName, bool makeActive)
        {
            _loadedScenes.Add(sceneName);
            if (makeActive) { _activeScene = sceneName; }
            _state = StreamingState.Loaded;
        }

        internal bool TryActivateLoadedScene(string sceneName)
        {
            if (!_loadedScenes.Contains(sceneName)) { return false; }
            _activeScene = sceneName;
            return true;
        }

        internal void FailLoad()
        {
            if (_state == StreamingState.Loading)
            {
                _state = _loadedScenes.Count > 1 ? StreamingState.Loaded : StreamingState.Idle;
            }
        }

        /// <summary>シーンアンロード要求。永続シーンとアクティブシーンは維持する。</summary>
        public bool RequestUnload(string sceneName)
        {
            if (!_loadedScenes.Contains(sceneName))
            {
                return false;
            }

            if (_activeScene == sceneName || _persistentScene == sceneName)
            {
                return false;
            }

            _state = StreamingState.Unloading;
            return true;
        }

        /// <summary>シーン側が解放を引き受けなかった場合、所有区画と直前の状態を保つ。</summary>
        internal void CancelUnload(StreamingState previous) => _state = previous;

        /// <summary>アンロード完了通知。</summary>
        public void CompleteUnload(string sceneName)
        {
            _loadedScenes.Remove(sceneName);
            _state = StreamingState.Idle;
        }

        internal void ForgetUnloadedArea(string sceneName)
        {
            if (sceneName == _persistentScene || !_loadedScenes.Remove(sceneName)) { return; }
            if (_activeScene == sceneName) { _activeScene = _persistentScene; }
            if (_state == StreamingState.Loaded && _activeScene == _persistentScene) { _state = StreamingState.Idle; }
        }

        /// <summary>指定シーンがロード済みか</summary>
        public bool IsLoaded(string sceneName)
        {
            return _loadedScenes.Contains(sceneName);
        }
    }
}
