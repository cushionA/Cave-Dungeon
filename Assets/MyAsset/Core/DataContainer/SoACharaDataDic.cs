using System;
using System.Collections.Generic;
using ODC.Attributes;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Game.Core
{
    /// <summary>全登録行の現在値を読む。観測者ごとの視界制限が必要な処理には使わない。</summary>
    internal interface ICharacterResourceJob : IJobParallelFor
    {
        NativeArray<CharacterResources>.ReadOnly Resources { set; }
    }

    public partial class SoACharaDataDic : IDisposable
    {
        // 生成器の直接参照・ビューは解放と行の詰め替えを検査しない。公開窓口をこの型に限定する。
        private readonly SoACharaDataStorage _storage;
        private readonly Dictionary<int, CharacterBaseStats> _baseStats = new Dictionary<int, CharacterBaseStats>();

        public static long DefaultMaxAllocationBytes => SoACharaDataStorage.DefaultMaxAllocationBytes;

        /// <summary>列と索引の初期確保量。参照先の実体と、登録時に増える素体辞書は含まない。</summary>
        public static long GetRequiredBytes(int maxCapacity) => SoACharaDataStorage.GetRequiredBytes(maxCapacity);

        public SoACharaDataDic(int maxCapacity = SoACharaDataStorage.DefaultCapacity,
            Allocator allocator = Allocator.Persistent)
            : this(maxCapacity, allocator, DefaultMaxAllocationBytes) { }

        public SoACharaDataDic(int maxCapacity, Allocator allocator, long maxAllocationBytes)
        {
            _storage = new SoACharaDataStorage(maxCapacity, allocator, maxAllocationBytes);
        }

        public int Count
        {
            get { ThrowIfDisposed(); return _storage.Count; }
        }

        public int MaxCapacity
        {
            get { ThrowIfDisposed(); return _storage.MaxCapacity; }
        }

        /// <summary>実行中だけ現在値の列を貸す。呼び出し元が値や行を変更できる時点で読み取りは完了している。</summary>
        internal void RunResourceJob<T>(T job) where T : unmanaged, ICharacterResourceJob
        {
            ThrowIfDisposed();
            if (_storage.Count != 0) { _storage.RunResourceJob(job); }
        }

        public void Dispose()
        {
            ReturnObservedActors();
            if (_observationRows.IsCreated) { _observationRows.Dispose(); }
            _storage.Dispose();
            _baseStats.Clear();
        }
    }

    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [ContainerSetting(
        structType: new[]
        {
            typeof(CharacterResources),
            typeof(CharacterVitalLimits),
            typeof(CharacterStaminaRecovery),
            typeof(CombatValues),
            typeof(StatusEffectDefenseProfile),
            typeof(ActorCombatSummary),
            typeof(CharacterFlags),
            typeof(MoveParams),
            typeof(EquipmentStatus),
            typeof(CharacterStatusEffects),
            typeof(AnimationStateData),
            typeof(CharacterDefenseState),
            typeof(CharacterInnateCombatInputs),
            typeof(CharacterGrowth)
        },
        classType: new[] { typeof(ManagedCharacter) },
        GenerateGameObjectAccessors = false)]
    public sealed partial class SoACharaDataStorage
    {
        internal const int DefaultCapacity = DEFAULT_MAX_CAPACITY;

        public partial void Dispose();

        internal bool IsDisposed => _isDisposed;

        internal unsafe void RunResourceJob<T>(T job) where T : unmanaged, ICharacterResourceJob
        {
            // 生成ストレージが所有する列をそのまま読む。別名の配列に解放させない。
            NativeArray<CharacterResources> borrowed = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<CharacterResources>(
                _characterResources.Ptr, _count, Allocator.None);
#if ENABLE_UNITY_COLLECTIONS_CHECKS
            AtomicSafetyHandle safety = AtomicSafetyHandle.Create();
            NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref borrowed, safety);
            try
            {
#endif
                job.Resources = borrowed.AsReadOnly();
                job.Schedule(_count, 64).Complete();
#if ENABLE_UNITY_COLLECTIONS_CHECKS
            }
            finally
            {
                AtomicSafetyHandle.Release(safety);
            }
#endif
        }

        internal void AppendHashes(List<int> output)
        {
            for (int i = 0; i < _count; i++)
            {
                output.Add(_hashCodes[i]);
            }
        }
    }
}
