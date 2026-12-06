using System;

namespace Game.Core
{
    public sealed class SoAEquipmentWorld : IEquipmentWorld
    {
        private readonly SoACharaDataDic _data;

        public SoAEquipmentWorld(SoACharaDataDic data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
        }

        public bool TryGetActor(int ownerHash, out EquipmentActorState actor)
        {
            if (!_data.TryGetValue(ownerHash, out _))
            {
                actor = default;
                return false;
            }
            CharacterBaseStats basis = _data.GetBaseStats(ownerHash);
            actor = new EquipmentActorState
            {
                basis = basis,
                growth = _data.GetGrowth(ownerHash),
                vitals = _data.GetVitals(ownerHash),
                combat = _data.GetCombatStats(ownerHash),
                intrinsicFlags = basis.abilityFlags,
                publishedFlags = _data.GetFlags(ownerHash).AbilityFlags,
                equipment = _data.GetEquipmentStatus(ownerHash),
            };
            return true;
        }

        public void CommitActor(int ownerHash, in EquipmentActorState actor)
        {
            if (_data.TryGetValue(ownerHash, out _))
            {
                _data.SetBaseAbilityFlags(ownerHash, actor.intrinsicFlags);
                _data.GetGrowth(ownerHash) = actor.growth;
                _data.SetVitals(ownerHash, actor.vitals);
                _data.SetCombatStats(ownerHash, actor.combat);
                _data.GetFlags(ownerHash).AbilityFlags = actor.publishedFlags;
                _data.GetEquipmentStatus(ownerHash) = actor.equipment;
            }
        }
    }
}
