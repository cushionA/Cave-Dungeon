using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 登録済みキャラクターの空間情報の表。同じキャラクターの行は全列で同じスロット番号に置き、
    /// 解除時は末尾の行で穴を埋める。列は <see cref="NativeArray{T}"/> なのでJobから直接読める。
    /// </summary>
    /// <remarks>
    /// 書き手は空間の同期処理だけ。読み取り用の列（<see cref="Poses"/> など）は登録・解除で無効になるため、
    /// フレームをまたいで保持しない。
    /// </remarks>
    public sealed class CharacterSpatialTable : IDisposable
    {
        private const int k_MinimumCapacity = 16;
        private readonly Dictionary<int, int> _slotByHash = new Dictionary<int, int>();
        private NativeArray<ActorRef> _actors;
        private NativeArray<ActorPose3D> _poses;
        private NativeArray<ActorMotion3D> _motions;
        private NativeArray<ActorBody3D> _bodies;
        private readonly int _initialCapacity;

        /// <summary>列は最初の <see cref="Add"/> で確保する。登録のないまま破棄されても確保しない。</summary>
        public CharacterSpatialTable(int initialCapacity)
        {
            _initialCapacity = Math.Max(k_MinimumCapacity, initialCapacity);
        }

        public int Count { get; private set; }
        public int Capacity => _actors.IsCreated ? _actors.Length : 0;
        /// <summary>全行をまとめて書き直した回数。行の値がどの書き直しのものかを読み手が区別するのに使う。</summary>
        public long Version { get; private set; }
        public bool IsDisposed { get; private set; }
        public SceneSlots Scenes { get; } = new SceneSlots();
        public ColliderIdRegistry Surfaces { get; } = new ColliderIdRegistry();

        public NativeArray<ActorRef>.ReadOnly Actors => Rows(_actors);
        public NativeArray<ActorPose3D>.ReadOnly Poses => Rows(_poses);
        public NativeArray<ActorMotion3D>.ReadOnly Motions => Rows(_motions);
        public NativeArray<ActorBody3D>.ReadOnly Bodies => Rows(_bodies);

        /// <summary>行を追加する。値は未書き込み（<see cref="ActorMotion3D.IsSampled"/> が偽）で始まる。</summary>
        public bool Add(ActorRef actor)
        {
            ThrowIfDisposed();
            if (!actor.IsValid || _slotByHash.ContainsKey(actor.Hash)) { return false; }
            if (Count == Capacity) { Allocate(Capacity == 0 ? _initialCapacity : Capacity * 2); }

            int slot = Count++;
            _actors[slot] = actor;
            _poses[slot] = default;
            _motions[slot] = default;
            _bodies[slot] = default;
            _slotByHash.Add(actor.Hash, slot);
            return true;
        }

        /// <summary>行を外し、末尾の行をその位置へ移す。</summary>
        public bool Remove(int hash)
        {
            ThrowIfDisposed();
            if (!_slotByHash.TryGetValue(hash, out int slot)) { return false; }

            int last = --Count;
            _slotByHash.Remove(hash);
            if (slot != last)
            {
                ActorRef moved = _actors[last];
                _actors[slot] = moved;
                _poses[slot] = _poses[last];
                _motions[slot] = _motions[last];
                _bodies[slot] = _bodies[last];
                _slotByHash[moved.Hash] = slot;
            }
            _actors[last] = default;
            _poses[last] = default;
            _motions[last] = default;
            _bodies[last] = default;
            return true;
        }

        /// <summary>世代まで一致する現在の行を探す。</summary>
        public bool TryGetSlot(ActorRef actor, out int slot)
        {
            if (!IsDisposed && actor.IsValid && _slotByHash.TryGetValue(actor.Hash, out slot) && _actors[slot] == actor)
            {
                return true;
            }
            slot = -1;
            return false;
        }

        /// <summary>値が書かれた行だけを読む。未登録・世代違い・未書き込みなら偽。</summary>
        public bool TryGetSampled(ActorRef actor, out ActorPose3D pose, out ActorMotion3D motion, out ActorBody3D body)
        {
            if (TryGetSlot(actor, out int slot) && _motions[slot].IsSampled)
            {
                pose = _poses[slot];
                motion = _motions[slot];
                body = _bodies[slot];
                return true;
            }
            pose = default;
            motion = default;
            body = default;
            return false;
        }

        /// <summary>3DはワールドXZ、旧2Dは足元列のXZへ転記したワールドXYを返す。</summary>
        public bool TryGetPlanarPosition(int hash, out Vector2 position)
        {
            if (!IsDisposed && _slotByHash.TryGetValue(hash, out int slot) && _motions[slot].IsSampled)
            {
                Vector3 feet = _poses[slot].feet;
                position = new Vector2(feet.x, feet.z);
                return true;
            }
            position = default;
            return false;
        }

        public ActorRef ActorAt(int slot)
        {
            CheckSlot(slot);
            return _actors[slot];
        }

        public void Write(int slot, in ActorPose3D pose, in ActorMotion3D motion, in ActorBody3D body)
        {
            CheckSlot(slot);
            _poses[slot] = pose;
            _motions[slot] = motion;
            _bodies[slot] = body;
        }

        /// <summary>参照切れなどで空間情報を取得できない行を未書き込みに戻す。</summary>
        public void ClearRow(int slot)
        {
            CheckSlot(slot);
            _poses[slot] = default;
            _motions[slot] = default;
            _bodies[slot] = default;
        }

        /// <summary>全行の書き直しが終わったことを記録する。</summary>
        public void CompleteSample() => Version++;

        public void Clear()
        {
            ThrowIfDisposed();
            for (int slot = 0; slot < Count; slot++)
            {
                _actors[slot] = default;
                ClearRow(slot);
            }
            Count = 0;
            _slotByHash.Clear();
            Scenes.Clear();
            Surfaces.Clear();
        }

        public void Dispose()
        {
            if (IsDisposed) { return; }
            IsDisposed = true;
            DisposeColumns();
            _slotByHash.Clear();
            Scenes.Clear();
            Surfaces.Clear();
            Count = 0;
        }

        private void Allocate(int capacity)
        {
            NativeArray<ActorRef> actors = new NativeArray<ActorRef>(capacity, Allocator.Persistent);
            NativeArray<ActorPose3D> poses = new NativeArray<ActorPose3D>(capacity, Allocator.Persistent);
            NativeArray<ActorMotion3D> motions = new NativeArray<ActorMotion3D>(capacity, Allocator.Persistent);
            NativeArray<ActorBody3D> bodies = new NativeArray<ActorBody3D>(capacity, Allocator.Persistent);
            if (Count > 0)
            {
                NativeArray<ActorRef>.Copy(_actors, actors, Count);
                NativeArray<ActorPose3D>.Copy(_poses, poses, Count);
                NativeArray<ActorMotion3D>.Copy(_motions, motions, Count);
                NativeArray<ActorBody3D>.Copy(_bodies, bodies, Count);
            }
            DisposeColumns();
            _actors = actors;
            _poses = poses;
            _motions = motions;
            _bodies = bodies;
        }

        private NativeArray<T>.ReadOnly Rows<T>(NativeArray<T> column) where T : struct
        {
            ThrowIfDisposed();
            return column.IsCreated ? column.GetSubArray(0, Count).AsReadOnly() : default;
        }

        private void DisposeColumns()
        {
            if (_actors.IsCreated) { _actors.Dispose(); }
            if (_poses.IsCreated) { _poses.Dispose(); }
            if (_motions.IsCreated) { _motions.Dispose(); }
            if (_bodies.IsCreated) { _bodies.Dispose(); }
        }

        private void CheckSlot(int slot)
        {
            ThrowIfDisposed();
            if ((uint)slot >= (uint)Count) { throw new ArgumentOutOfRangeException(nameof(slot)); }
        }

        private void ThrowIfDisposed()
        {
            if (IsDisposed) { throw new ObjectDisposedException(nameof(CharacterSpatialTable)); }
        }
    }
}
