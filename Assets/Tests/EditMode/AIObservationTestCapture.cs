using System.Collections.Generic;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// 判断ルールのテスト用に、SoAの全キャラを判断用の観測へ写す。
    /// 2Dの観測調停（物理シーン・被弾履歴の購読）を通さず、生存・消滅の扱いだけを再現する。
    /// </summary>
    internal sealed class AIObservationTestCapture
    {
        private readonly SoACharaDataDic _data;
        private readonly ActorRegistry _actors;
        private readonly List<int> _hashes = new List<int>();

        public AIObservationContext Observation { get; } = new AIObservationContext();
        public AITargetRelations Targets { get; } = new AITargetRelations();

        public AIObservationTestCapture(SoACharaDataDic data, ActorRegistry actors)
        {
            _data = data;
            _actors = actors;
            _hashes.Clear();
            _data.GetAllHashes(_hashes);
            for (int i = 0; i < _hashes.Count; i++)
            {
                if (_actors.TryGet(_hashes[i], out ActorRef actor))
                {
                    Targets.Register(actor);
                }
            }
        }

        public void Capture(long tick, float currentTime)
        {
            Observation.BeginSnapshot(tick, currentTime);
            _hashes.Clear();
            _data.GetAllHashes(_hashes);
            for (int i = 0; i < _hashes.Count; i++)
            {
                int hash = _hashes[i];
                if (!_actors.TryGet(hash, out ActorRef actor))
                {
                    Targets.RemoveHash(hash);
                    continue;
                }
                ref readonly CharacterVitals vitals = ref _data.GetVitals(hash);
                ref readonly CharacterFlags flags = ref _data.GetFlags(hash);
                if (vitals.currentHp <= 0 || flags.ActState == ActState.Dead || flags.IsVanished)
                {
                    Targets.RemoveHash(hash);
                    continue;
                }
                Targets.Register(actor);
                Observation.AddActor(AIActorObservation.Capture(actor, vitals, _data.GetCombatStats(hash), flags));
            }
            Observation.SetDamageScoresAvailable();
            Targets.CopyTo(Observation);
        }
    }
}
