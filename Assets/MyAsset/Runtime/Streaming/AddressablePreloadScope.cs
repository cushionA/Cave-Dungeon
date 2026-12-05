using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Game.Runtime
{
    /// <summary>このスコープがキーごとに1つの取得ハンドルを所有し、全待機者に完了を通知する。</summary>
    public sealed class AddressablePreloadScope : IDisposable
    {
        private sealed class Request
        {
            public AsyncOperationHandle handle;
            public readonly UniTaskCompletionSource completion = new();
            public Action<AsyncOperationHandle> callback;
        }

        private readonly Dictionary<string, Request> _requests = new();
        public bool IsDisposed { get; private set; }

        /// <summary>同じキーの呼び出しは進行中または成功済みの取得を共有する。待機者を増やしても所有権はスコープに留まる。</summary>
        /// <returns>取得の開始・完了時の失敗を伝えるタスク。失敗したキーは再試行できる。</returns>
        public UniTask Load(string key, Func<AsyncOperationHandle> acquire)
        {
            if (IsDisposed) { return UniTask.FromCanceled(); }
            if (_requests.TryGetValue(key, out Request current)) { return current.completion.Task; }

            AsyncOperationHandle acquired;
            try { acquired = acquire(); }
            catch (Exception error) { return UniTask.FromException(error); }

            var request = new Request { handle = acquired };
            _requests.Add(key, request);
            void Complete(AsyncOperationHandle handle)
            {
                if (handle.Status == AsyncOperationStatus.Succeeded)
                {
                    request.completion.TrySetResult();
                    return;
                }
                Exception failure = handle.OperationException ?? new InvalidOperationException($"Could not preload {key}");
                _requests.Remove(key);
                handle.Release();
                request.completion.TrySetException(failure);
            }
            if (request.handle.IsDone) { Complete(request.handle); }
            else
            {
                request.callback = Complete;
                request.handle.Completed += request.callback;
            }
            return request.completion.Task;
        }

        internal bool TryGetAsset<T>(string key, out T asset) where T : UnityEngine.Object
            => TryGetResult(key, out asset) && asset != null;

        internal bool TryGetResult<T>(string key, out T result) where T : class
        {
            result = _requests.TryGetValue(key, out Request request) && request.handle.Status == AsyncOperationStatus.Succeeded
                ? request.handle.Result as T : null;
            return result != null;
        }

        /// <summary>所有者がキーの利用を終える際に1回呼ぶ。完了前の解放はそのキーの全待機者をキャンセルする。</summary>
        public void Release(string key)
        {
            if (!_requests.Remove(key, out Request request)) { return; }
            CancelAndRelease(request);
        }

        public void Dispose()
        {
            if (IsDisposed) { return; }
            IsDisposed = true;
            var outstanding = new List<Request>(_requests.Values);
            _requests.Clear();
            foreach (Request request in outstanding) { CancelAndRelease(request); }
        }

        private static void CancelAndRelease(Request request)
        {
            if (request.handle.IsValid())
            {
                if (request.callback != null) { request.handle.Completed -= request.callback; }
                request.handle.Release();
            }
            request.completion.TrySetCanceled();
        }
    }
}
