using System;

namespace Game.Core
{
    /// <summary>一人分のモード判断から読み取れる観測と選択肢。</summary>
    public readonly struct ModeDecisionView
    {
        private readonly AIObservationContext _observation;
        private readonly ushort[] _modeIds;

        public ActorDecisionState State { get; }
        public int OwnerHash { get; }
        public int TargetHash { get; }
        public int Tick { get; }
        public ReadOnlySpan<ushort> ModeIds => _modeIds;

        internal ModeDecisionView(AIObservationContext observation, ushort[] modeIds, in ActorDecisionState state,
            int ownerHash, int targetHash, int tick)
        {
            _observation = observation;
            _modeIds = modeIds;
            State = state;
            OwnerHash = ownerHash;
            TargetHash = targetHash;
            Tick = tick;
        }

        public bool TryGetConditionValue(in AICondition condition, out float value)
        {
            value = default;
            return _observation != null && _observation.TryGetConditionValue(condition, OwnerHash, TargetHash, out value);
        }

        internal bool AreConditionsMet(AICondition[] conditions)
            => ConditionEvaluator.EvaluateAll(conditions, OwnerHash, TargetHash, _observation);
    }
}
