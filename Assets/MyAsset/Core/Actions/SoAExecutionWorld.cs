namespace Game.Core
{
    public sealed class SoAExecutionWorld : IExecutionWorld
    {
        private readonly SoACharaDataDic _data;

        public SoAExecutionWorld(SoACharaDataDic data) { _data = data; }

        public bool TryGetActor(int hash, out ActionActorState actor)
        {
            if (!_data.TryGetValue(hash, out int index))
            {
                actor = default;
                return false;
            }
            actor = new ActionActorState
            {
                resources = _data.GetCharacterResourcesByIndex(index),
                maxMp = _data.GetCharacterVitalLimitsByIndex(index).maxMp,
                flags = _data.GetCharacterFlagsByIndex(index),
                statusEffects = _data.GetStatusEffects(hash),
            };
            return true;
        }

        public void CommitActor(int hash, in ActionActorState actor)
        {
            if (_data.TryGetValue(hash, out int index))
            {
                _data.GetCharacterResourcesByIndex(index) = actor.resources;
                _data.GetCharacterFlagsByIndex(index) = actor.flags;
            }
        }
    }
}
