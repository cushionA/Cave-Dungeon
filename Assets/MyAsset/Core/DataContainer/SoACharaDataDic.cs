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

        public SoACharaDataDic(int maxCapacity = SoACharaDataStorage.DefaultCapacity,
            Allocator allocator = Allocator.Persistent)
        {
            _storage = new SoACharaDataStorage(maxCapacity, allocator);
        }

        public int Count => _storage.Count;
        public int MaxCapacity => _storage.MaxCapacity;

        public void Dispose() => _storage.Dispose();
    }

    [ContainerSetting(
        structType: new[]
        {
            typeof(CharacterVitals),
            typeof(CombatStats),
            typeof(ActorCombatSummary),
            typeof(CharacterFlags),
            typeof(MoveParams),
            typeof(EquipmentStatus),
            typeof(CharacterStatusEffects),
            typeof(AnimationStateData),
            typeof(CharacterDefenseState),
            typeof(CharacterBaseStats),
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
