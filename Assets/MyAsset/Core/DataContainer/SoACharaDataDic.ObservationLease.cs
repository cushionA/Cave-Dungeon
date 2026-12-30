using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;

namespace Game.Core
{
    /// <summary>メインスレッドで確定した観測値と個体世代だけをジョブに渡す。</summary>
    internal interface IObservedActorJob : IJob
    {
        NativeArray<AIActorObservation>.ReadOnly Actors { set; }
    }

    public partial class SoACharaDataDic
    {
        private NativeList<AIActorObservation> _observationRows;
        private JobHandle _lastReader;
        private ulong _observationVersion;
        private bool _observationsBorrowed;

        /// <summary>同じ固定更新で借用・返却する。行順に依存する処理が終わるまで登録・詰め替えを禁止。</summary>
        internal ObservedActors BorrowObservedActors(AIObservationContext source, ActorRegistry actors)
        {
            EnsureCanChangeStructure();
            if (source == null) { throw new ArgumentNullException(nameof(source)); }
            if (actors == null) { throw new ArgumentNullException(nameof(actors)); }

            if (!_observationRows.IsCreated)
            {
                _observationRows = new NativeList<AIActorObservation>(Math.Max(1, Count), Allocator.Persistent);
            }
            // 返却時に長さを 0 に戻す。今回未観測の行に前回の個体を残さない。
            _observationRows.Resize(Count, NativeArrayOptions.ClearMemory);
            _observationVersion = checked(_observationVersion + 1);
            _observationsBorrowed = true;
            try
            {
                IReadOnlyList<int> hashes = source.ActorHashes;
                for (int i = 0; i < hashes.Count; i++)
                {
                    int hash = hashes[i];
                    if (source.TryGetActor(hash, out AIActorObservation row) && actors.IsCurrent(row.actor)
                        && TryGetValue(hash, out int index))
                    {
                        _observationRows[index] = row;
                    }
                }
                return new ObservedActors(this, actors, _observationVersion);
            }
            catch
            {
                ReturnObservedActors();
                throw;
            }
        }

        private void ReturnObservedActors()
        {
            if (!_observationsBorrowed) { return; }
            _lastReader.Complete();
            _lastReader = default;
            _observationRows.Clear();
            _observationsBorrowed = false;
        }

        /// <summary>解除時は登録表・コライダーなど他の対応表に触る前にも検査する。</summary>
        public void EnsureCanChangeStructure()
        {
            ThrowIfDisposed();
            if (_observationsBorrowed)
            {
                throw new InvalidOperationException("Return the borrowed actor rows before changing character registration.");
            }
        }

        /// <summary>コピーされた借用でも、返却とジョブの依存関係は所有者の側で一元管理する。</summary>
        internal readonly struct ObservedActors : IDisposable
        {
            private readonly SoACharaDataDic _data;
            private readonly ActorRegistry _actors;
            private readonly ulong _version;

            internal ObservedActors(SoACharaDataDic data, ActorRegistry actors, ulong version)
            {
                _data = data;
                _actors = actors;
                _version = version;
            }

            private bool IsCurrent => _data != null && _data._observationsBorrowed && _data._observationVersion == _version;

            internal bool TryGetByHash(int hash, out AIActorObservation row)
            {
                RequireCurrent();
                if (_data.TryGetValue(hash, out int index))
                {
                    row = _data._observationRows[index];
                    if (_actors.IsCurrent(row.actor)) { return true; }
                }
                row = default;
                return false;
            }

            internal void Schedule<T>(T job) where T : struct, IObservedActorJob
            {
                RequireCurrent();
                job.Actors = _data._observationRows.AsArray().AsReadOnly();
                _data._lastReader = job.Schedule(_data._lastReader);
            }

            private void RequireCurrent()
            {
                if (!IsCurrent) { throw new ObjectDisposedException(nameof(ObservedActors)); }
            }

            public void Dispose()
            {
                if (IsCurrent) { _data.ReturnObservedActors(); }
            }
        }
    }
}
