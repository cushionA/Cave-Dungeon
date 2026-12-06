using System;
using System.Collections.Generic;
using ODC.Attributes;
using Unity.Collections;

namespace Game.Core
{
    public partial class SoACharaDataDic : IDisposable
    {
        // The generator exposes mutable refs and spans for every column. Keep its instance behind
        // this class so combat stats and their summary can only be committed together.
        private readonly SoACharaDataStorage _storage;
        private readonly Dictionary<int, CharacterBaseStats> _baseStats = new Dictionary<int, CharacterBaseStats>();

        public SoACharaDataDic(int maxCapacity = SoACharaDataStorage.DefaultCapacity,
            Allocator allocator = Allocator.Persistent)
        {
            _storage = new SoACharaDataStorage(maxCapacity, allocator);
        }

        public int Count => _storage.Count;
        public int MaxCapacity => _storage.MaxCapacity;

        public void Dispose()
        {
            _storage.Dispose();
            _baseStats.Clear();
        }
    }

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
