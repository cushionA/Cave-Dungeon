using System;
using System.Collections.Generic;
using ODC.Attributes;
using Unity.Collections;

namespace Game.Core
{
    public partial class SoACharaDataDic : IDisposable
    {
        // 生成器の直接参照・ビューは解放と行の詰め替えを検査しない。公開窓口をこの型に限定する。
        private readonly SoACharaDataStorage _storage;
        private readonly Dictionary<int, CharacterBaseStats> _baseStats = new Dictionary<int, CharacterBaseStats>();

        public SoACharaDataDic(int maxCapacity = SoACharaDataStorage.DefaultCapacity,
            Allocator allocator = Allocator.Persistent)
        {
            if (maxCapacity < 1 || maxCapacity > 10000)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCapacity), "Character storage accepts 1 to 10000 rows.");
            }
            _storage = new SoACharaDataStorage(maxCapacity, allocator);
        }

        public int Count
        {
            get { ThrowIfDisposed(); return _storage.Count; }
        }

        public int MaxCapacity
        {
            get { ThrowIfDisposed(); return _storage.MaxCapacity; }
        }

        public void Dispose()
        {
            _borrowedActors?.Dispose();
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
        classType: new[] { typeof(ManagedCharacter) })]
    public sealed partial class SoACharaDataStorage
    {
        internal const int DefaultCapacity = DEFAULT_MAX_CAPACITY;

        public partial void Dispose();

        internal bool IsDisposed => _isDisposed;

        internal void AppendHashes(List<int> output)
        {
            for (int i = 0; i < _count; i++)
            {
                output.Add(_hashCodes[i]);
            }
        }
    }
}
