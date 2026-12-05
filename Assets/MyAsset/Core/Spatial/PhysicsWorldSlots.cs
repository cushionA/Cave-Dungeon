using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 物理空間（<see cref="PhysicsScene"/>）に1〜255の番号を振る。0は「物理空間なし」。
    /// 表の行は管理オブジェクトを持たず、この番号で物理空間を指す。
    /// </summary>
    public sealed class PhysicsWorldSlots
    {
        private const int k_MaxSlots = byte.MaxValue;
        private readonly Dictionary<PhysicsScene, byte> _slots = new Dictionary<PhysicsScene, byte>();
        private readonly PhysicsScene[] _scenes = new PhysicsScene[k_MaxSlots + 1];
        private readonly Stack<byte> _free = new Stack<byte>();
        private int _next = 1;

        public int Count => _slots.Count;

        /// <summary>有効な物理空間の番号を返す。無効な空間、または番号が尽きたときは0。</summary>
        public byte GetOrAdd(PhysicsScene scene)
        {
            if (!scene.IsValid()) { return 0; }
            if (_slots.TryGetValue(scene, out byte slot)) { return slot; }
            if (_free.Count > 0) { slot = _free.Pop(); }
            else if (_next <= k_MaxSlots) { slot = (byte)_next++; }
            else { return 0; }

            _slots.Add(scene, slot);
            _scenes[slot] = scene;
            return slot;
        }

        public bool TryGetScene(byte slot, out PhysicsScene scene)
        {
            scene = _scenes[slot];
            return slot != 0 && _slots.TryGetValue(scene, out byte current) && current == slot && scene.IsValid();
        }

        /// <summary>
        /// 番号が尽きかけたとき、無効になった物理空間の番号を回収する。
        /// 回収した番号を指す行が残らないよう、全行を書き直す直前にだけ呼ぶ。
        /// </summary>
        public void ReclaimInvalidIfFull()
        {
            if (_next <= k_MaxSlots || _free.Count > 0) { return; }
            foreach (KeyValuePair<PhysicsScene, byte> entry in _slots)
            {
                if (!entry.Key.IsValid()) { _free.Push(entry.Value); }
            }
            foreach (byte slot in _free)
            {
                _slots.Remove(_scenes[slot]);
                _scenes[slot] = default;
            }
        }

        public void Clear()
        {
            _slots.Clear();
            _free.Clear();
            Array.Clear(_scenes, 0, _scenes.Length);
            _next = 1;
        }
    }
}
