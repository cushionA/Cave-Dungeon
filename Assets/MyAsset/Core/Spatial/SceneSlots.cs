using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Core
{
    /// <summary>所属シーンに1〜255の番号を振る。同じ物理空間を使うシーンにも別の番号を割り当てる。0は未登録。</summary>
    public sealed class SceneSlots
    {
        private const int k_MaxSlots = byte.MaxValue;
        private readonly Dictionary<SceneHandle, byte> _slots = new Dictionary<SceneHandle, byte>();
        private readonly (Scene scene, PhysicsScene world)[] _entries = new (Scene, PhysicsScene)[k_MaxSlots + 1];
        private readonly Stack<byte> _free = new Stack<byte>();
        private readonly List<SceneHandle> _invalidHandles = new List<SceneHandle>();
        private int _next = 1;

        public int Count => _slots.Count;

        public bool HasCapacityFor(int count) => count <= _free.Count + k_MaxSlots - _next + 1;

        public byte GetOrAdd(Scene scene)
        {
            if (!scene.IsValid()) { return 0; }
            if (_slots.TryGetValue(scene.handle, out byte slot)) { return slot; }
            PhysicsScene world = scene.GetPhysicsScene();
            if (!world.IsValid()) { return 0; }
            if (_free.Count > 0) { slot = _free.Pop(); }
            else if (_next <= k_MaxSlots) { slot = (byte)_next++; }
            else { return 0; }

            _slots.Add(scene.handle, slot);
            _entries[slot] = (scene, world);
            return slot;
        }

        public bool TryGetScene(byte slot, out Scene scene, out PhysicsScene world)
        {
            (scene, world) = _entries[slot];
            if (slot != 0 && scene.IsValid() && scene.isLoaded && world.IsValid()) { return true; }
            scene = default;
            world = default;
            return false;
        }

        /// <summary>必要な空きがない場合に解放済みシーンの番号を回収する。古い行が残らないよう全行同期の直前にだけ呼ぶ。</summary>
        public void ReclaimInvalidIfNeeded(int count)
        {
            if (HasCapacityFor(count)) { return; }
            foreach (KeyValuePair<SceneHandle, byte> entry in _slots)
            {
                if (!_entries[entry.Value].scene.IsValid()) { _invalidHandles.Add(entry.Key); }
            }
            foreach (SceneHandle handle in _invalidHandles)
            {
                if (!_slots.Remove(handle, out byte slot)) { continue; }
                _entries[slot] = default;
                _free.Push(slot);
            }
            _invalidHandles.Clear();
        }

        public void Clear()
        {
            _slots.Clear();
            _free.Clear();
            _invalidHandles.Clear();
            Array.Clear(_entries, 0, _entries.Length);
            _next = 1;
        }
    }
}
