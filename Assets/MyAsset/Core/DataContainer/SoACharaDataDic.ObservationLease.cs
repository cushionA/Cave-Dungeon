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
        private ObservedActors _borrowedActors;

        /// <summary>同じ固定更新で借用・返却する。行順に依存する処理が終わるまで登録・詰め替えを禁止。</summary>
        internal ObservedActors BorrowObservedActors(AIObservationContext source, ActorRegistry actors)
            => new ObservedActors(this, source, actors);

        /// <summary>解除時は登録表・コライダーなど他の対応表に触る前にも検査する。</summary>
        public void EnsureCanChangeStructure()
        {
            ThrowIfDisposed();
            if (_borrowedActors != null)
            {
                throw new InvalidOperationException("Return the borrowed actor rows before changing character registration.");
            }
        }

        /// <summary>観測外と失効した世代の行は既定値のままにし、現在の個体を見せない。</summary>
        internal sealed class ObservedActors : IDisposable
        {
            private readonly SoACharaDataDic _data;
            private readonly ActorRegistry _actors;
            private NativeArray<AIActorObservation> _rows;
            private JobHandle _lastReader;

            internal ObservedActors(SoACharaDataDic data, AIObservationContext source, ActorRegistry actors)
            {
                data.EnsureCanChangeStructure();
                if (source == null) { throw new ArgumentNullException(nameof(source)); }
                if (actors == null) { throw new ArgumentNullException(nameof(actors)); }
                _data = data;
                _actors = actors;
                _rows = new NativeArray<AIActorObservation>(data.Count, Allocator.TempJob);
                data._borrowedActors = this;
                try
                {
                    IReadOnlyList<int> hashes = source.ActorHashes;
                    for (int i = 0; i < hashes.Count; i++)
                    {
                        int hash = hashes[i];
                        if (source.TryGetActor(hash, out AIActorObservation row) && actors.IsCurrent(row.actor)
                            && data.TryGetValue(hash, out int index))
                        {
                            _rows[index] = row;
                        }
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal bool TryGetByHash(int hash, out AIActorObservation row)
            {
                RequireCurrent();
                if (_data.TryGetValue(hash, out int index) && _actors.IsCurrent(_rows[index].actor))
                {
                    row = _rows[index];
                    return true;
                }
                row = default;
                return false;
            }

            internal void Schedule<T>(T job) where T : struct, IObservedActorJob
            {
                RequireCurrent();
                job.Actors = _rows.AsReadOnly();
                _lastReader = job.Schedule(_lastReader);
            }

            private void RequireCurrent()
            {
                // 同じ行番号やハッシュが再利用されても過去の借用は再有効化しない。
                if (!ReferenceEquals(_data._borrowedActors, this))
                {
                    throw new ObjectDisposedException(nameof(ObservedActors));
                }
            }

            public void Dispose()
            {
                if (!ReferenceEquals(_data._borrowedActors, this)) { return; }
                _lastReader.Complete();
                _rows.Dispose();
                _data._borrowedActors = null;
            }
        }
    }
}
