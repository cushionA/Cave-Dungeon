using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// コライダーに1〜65535の番号を振る。0は「コライダーなし」。
    /// 表の行（接地面など）は管理オブジェクトを持たず、この番号でコライダーを指す。
    /// </summary>
    public sealed class ColliderIdRegistry
    {
        private const int k_MaxIds = ushort.MaxValue;
        private const int k_InitialCapacity = 64;
        private readonly Dictionary<Collider, ushort> _ids = new Dictionary<Collider, ushort>();
        private readonly Stack<ushort> _free = new Stack<ushort>();
        private Collider[] _colliders = new Collider[k_InitialCapacity];
        private int _next = 1;

        public int Count => _ids.Count;

        public bool HasCapacityFor(int count) => count <= _free.Count + k_MaxIds - _next + 1;

        /// <summary>コライダーの番号を返す。null・破棄済み、または番号が尽きたときは0。</summary>
        public ushort GetOrAdd(Collider collider)
        {
            if (collider == null) { return 0; }
            if (_ids.TryGetValue(collider, out ushort id)) { return id; }
            if (_free.Count > 0) { id = _free.Pop(); }
            else if (_next <= k_MaxIds) { id = (ushort)_next++; }
            else { return 0; }

            if (id >= _colliders.Length)
            {
                Array.Resize(ref _colliders, Math.Min(k_MaxIds + 1, _colliders.Length * 2));
            }
            _ids.Add(collider, id);
            _colliders[id] = collider;
            return id;
        }

        /// <summary>番号のコライダーを返す。番号0、未登録、破棄済みならnull。</summary>
        public Collider Resolve(ushort id)
        {
            if (id == 0 || id >= _colliders.Length) { return null; }
            Collider collider = _colliders[id];
            return collider != null ? collider : null;
        }

        /// <summary>
        /// 必要な空きがない場合に破棄されたコライダーの番号を回収する。
        /// 回収した番号を指す行が残らないよう、全行を書き直す直前にだけ呼ぶ。
        /// </summary>
        public void ReclaimDestroyedIfNeeded(int count)
        {
            if (HasCapacityFor(count)) { return; }
            for (int id = 1; id < _colliders.Length; id++)
            {
                Collider collider = _colliders[id];
                if (collider == null && !ReferenceEquals(collider, null) && _ids.Remove(collider))
                {
                    _colliders[id] = null;
                    _free.Push((ushort)id);
                }
            }
        }

        public void Clear()
        {
            _ids.Clear();
            _free.Clear();
            Array.Clear(_colliders, 0, _colliders.Length);
            _next = 1;
        }
    }
}
