using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Game.Runtime
{
    /// <summary>同じラベルの待機者が完了を共有し、所有者ごとに取得を解放する。</summary>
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

        public UniTask Load(string key, Func<AsyncOperationHandle> acquire)
        {
            if (IsDisposed) { return UniTask.FromCanceled(); }
            if (_requests.TryGetValue(key, out Request current)) { return current.completion.Task; }

            var request = new Request { handle = acquire() };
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
            if (request.callback != null) { request.handle.Completed -= request.callback; }
            request.handle.Release();
            request.completion.TrySetCanceled();
        }
    }
}
