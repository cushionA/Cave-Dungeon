using System;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>配置した敵一体の世代ごとに、撃破報酬を一度だけ確定する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed class DefeatExperience3D : MonoBehaviour
    {
        private static readonly System.Random s_LootRandom = new();

        [SerializeField, Min(0)] private int experience;
        [SerializeField, Min(0)] private int currencyMin;
        [SerializeField, Min(0)] private int currencyMax;

        private CharacterActor3D _actor;
        private ActorRef _claimed;

        private void Awake() => _actor = GetComponent<CharacterActor3D>();

        internal bool TryClaim(ActorRef defeated, out int amount)
        {
            amount = 0;
            if (!isActiveAndEnabled || !defeated.IsValid
                || _actor.Actor != defeated || _claimed == defeated) { return false; }
            _claimed = defeated;
            amount = Math.Max(0, experience);
            return true;
        }

        internal int RollCurrency()
        {
            int minimum = Math.Max(0, currencyMin);
            return currencyMax > minimum
                ? DropTableEvaluator.EvaluateCurrency(minimum, currencyMax, (float)s_LootRandom.NextDouble())
                : minimum;
        }
    }
}
