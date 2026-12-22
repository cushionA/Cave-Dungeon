using System;

namespace Game.Core
{
    /// <summary>一人分のモード判断から読み取れる観測と選択肢。</summary>
    public readonly struct ModeDecisionView
    {
        private readonly AIObservationContext _observation;
        private readonly ushort[] _modeIds;
        private readonly RuleModeDecider.Transition[] _transitions;

        public ActorDecisionState State { get; }
        public int OwnerHash { get; }
        public int TargetHash { get; }
        public int Tick { get; }
        public long ObservationTick => _observation?.Tick ?? 0;
        public long Attempt { get; }
        public uint Configuration { get; }
        public ReadOnlySpan<ushort> ModeIds => _modeIds;
        internal ReadOnlySpan<RuleModeDecider.Transition> Transitions => _transitions;

        internal ModeDecisionView(AIObservationContext observation, ushort[] modeIds, in ActorDecisionState state,
            int ownerHash, int targetHash, int tick, long attempt = 0, uint configuration = 0,
            RuleModeDecider.Transition[] transitions = null)
        {
            _observation = observation;
            _modeIds = modeIds;
            State = state;
            OwnerHash = ownerHash;
            TargetHash = targetHash;
            Tick = tick;
            Attempt = attempt;
            Configuration = configuration;
            _transitions = transitions;
        }

        internal ActorRef ObservedActor(int hash) => hash != 0 && _observation != null
            && _observation.TryGetActorReference(hash, out ActorRef actor) ? actor : default;

        public bool TryGetConditionValue(in AICondition condition, out float value)
        {
            value = default;
            return _observation != null && _observation.TryGetConditionValue(condition, OwnerHash, TargetHash, out value);
        }

        internal bool AreConditionsMet(AICondition[] conditions)
            => ConditionEvaluator.EvaluateAll(conditions, OwnerHash, TargetHash, _observation);
    }
}
