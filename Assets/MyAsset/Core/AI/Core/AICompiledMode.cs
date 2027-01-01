using System;
using System.Collections.Generic;

namespace Game.Core
{
    internal struct AIRuleRange
    {
        public int conditionStart;
        public int conditionCount;
        public int actionIndex;
        public byte probability;
    }

    internal struct AIProgramRanges
    {
        public int targetRuleStart;
        public int targetRuleCount;
        public int actionRuleStart;
        public int actionRuleCount;
        public int selectStart;
        public int selectCount;
        public int actionCount;
        public int defaultActionIndex;
        public bool hasTargetRules;
        public bool hasActionRules;
    }

    internal struct AIDecisionResult
    {
        public int targetHash;
        public int targetSelectIndex;
        public int actionIndex;
        public ActorRef owner;
        public ActorRef target;
        public long observationTick;
        public int revision;
    }

    internal sealed class AICompiledMode
    {
        public readonly AIRuleRange[] rules;
        public readonly AICondition[] conditions;
        public readonly AITargetSelect[] selects;
        public readonly ActionSlot[] actions;
        public readonly AIProgramRanges ranges;
        public readonly bool requiresTargetLineOfSight;
        public readonly bool requiresNearbyHostileProjectileCount;

        public AICompiledMode(AIMode mode)
        {
            List<AIRuleRange> flatRules = new List<AIRuleRange>();
            List<AICondition> flatConditions = new List<AICondition>();
            AppendRules(mode.targetRules, flatRules, flatConditions);
            int targetCount = flatRules.Count;
            AppendRules(mode.actionRules, flatRules, flatConditions);
            rules = flatRules.ToArray();
            conditions = flatConditions.ToArray();
            requiresTargetLineOfSight = Array.Exists(conditions, IsLineOfSightCondition);
            requiresNearbyHostileProjectileCount = Array.Exists(conditions, IsNearbyHostileProjectileCountCondition);
            selects = mode.targetSelects == null ? Array.Empty<AITargetSelect>() : (AITargetSelect[])mode.targetSelects.Clone();
            actions = mode.actions == null ? Array.Empty<ActionSlot>() : (ActionSlot[])mode.actions.Clone();
            int fallback = mode.EffectiveDefaultActionIndex;
            ranges = new AIProgramRanges
            {
                targetRuleStart = 0,
                targetRuleCount = targetCount,
                actionRuleStart = targetCount,
                actionRuleCount = flatRules.Count - targetCount,
                selectCount = selects.Length,
                actionCount = actions.Length,
                defaultActionIndex = fallback,
                hasTargetRules = mode.targetRules != null && mode.targetSelects != null,
                hasActionRules = mode.actionRules != null && mode.actions != null
            };
        }

        internal static bool IsLineOfSightCondition(AICondition condition) =>
            condition.conditionType == AIConditionType.TargetLineOfSight;

        internal static bool IsFallbackGate(AICondition condition) =>
            IsLineOfSightCondition(condition) || condition.UsesResourceAmount;

        internal static bool IsNearbyHostileProjectileCountCondition(AICondition condition) =>
            condition.conditionType == AIConditionType.NearbyHostileProjectileCount;

        internal static bool IsOnlyConditionallyAvailable(AIRule[] rules, int actionIndex)
        {
            bool hasMatchingRule = false;
            foreach (AIRule rule in rules)
            {
                if (rule.actionIndex != actionIndex)
                {
                    continue;
                }
                if (rule.conditions == null || !Array.Exists(rule.conditions, IsFallbackGate))
                {
                    return false;
                }
                hasMatchingRule = true;
            }
            return hasMatchingRule;
        }

        private static void AppendRules(AIRule[] source, List<AIRuleRange> rules, List<AICondition> conditions)
        {
            if (source == null)
            {
                return;
            }
            for (int i = 0; i < source.Length; i++)
            {
                AIRule rule = source[i];
                rules.Add(new AIRuleRange
                {
                    conditionStart = conditions.Count,
                    conditionCount = rule.conditions == null ? 0 : rule.conditions.Length,
                    actionIndex = rule.actionIndex,
                    probability = rule.probability
                });
                if (rule.conditions != null)
                {
                    conditions.AddRange(rule.conditions);
                }
            }
        }
    }

    /// <summary>現在の観測から作者ルールで標的と行動を選ぶ。</summary>
    public sealed class AIObservedActionPolicy
    {
        private readonly AICompiledMode _mode;
        private readonly ModeController _controller;
        private int _decisionTick;

        public int CurrentModeIndex => _controller?.CurrentModeIndex ?? 0;

        public AIObservedActionPolicy(AIMode[] modes, ModeTransitionRule[] transitions)
        {
            if (modes == null || modes.Length == 0) { throw new ArgumentException(nameof(modes)); }
            if (modes.Length == 1 || !(transitions is { Length: > 0 }))
            {
                _mode = new AICompiledMode(modes[0]);
                return;
            }
            _controller = new ModeController(null);
            _controller.SetModes(modes, transitions);
        }

        public void ResetMode()
        {
            _decisionTick = 0;
            _controller?.ResetObservedMode();
        }

        public AIObservedActionPolicy(in AIMode mode) => _mode = new AICompiledMode(mode);

        /// <summary>
        /// 発動確率は <paramref name="chance"/> で抽選する。判断の主体ごとに1つ渡し、主体が続く間は使い回す。
        /// </summary>
        public bool TryChoose(AIObservationContext observation, ActorRef owner, out ActionSlot action,
            AIRuleChance chance)
            => TryDecide(observation, owner, default, false, chance, out _, out action);

        public bool TryDecide(AIObservationContext observation, ActorRef owner, ActorRef current,
            bool selectTarget, AIRuleChance chance, out ActorRef target, out ActionSlot action,
            Func<ActionSlot, int, bool> canSelectAction = null)
        {
            if (chance == null) { throw new ArgumentNullException(nameof(chance)); }
            target = default;
            action = default;
            if (!observation.Contains(owner)) { return false; }

            int currentHash = observation.Contains(current) ? current.Hash : 0;
            if (_controller != null && _controller.TryProposeAutonomous(owner.Hash, currentHash,
                    observation, ++_decisionTick, out ModeProposal proposal))
            {
                _controller.Submit(proposal, _decisionTick);
                _controller.Resolve(_decisionTick, canCancel: true, minDwellTicks: 0);
            }
            var world = new AIManagedWorld { observation = observation };
            var program = new AIManagedProgram
            {
                mode = _controller?.CurrentProgram ?? _mode, chance = chance, canSelectAction = canSelectAction,
            };
            var input = new AIManagedCandidates { observation = observation, hashes = observation.CandidateHashes };
            AIDecisionResult result = AIQueryKernel.Decide(owner.Hash, currentHash,
                selectTarget, selectAction: true, ref world, ref program, ref input);
            observation.TryGetActorReference(result.targetHash, out target);
            if (result.actionIndex < 0) { return false; }
            action = program.mode.actions[result.actionIndex];
            return true;
        }
    }

    internal struct AIManagedProgram : IAIProgram
    {
        public AICompiledMode mode;
        public Func<ActionSlot, int, bool> canSelectAction;
        public AIRuleChance chance;
        public AIProgramRanges Ranges => mode.ranges;
        public AIRuleRange GetRule(int index) => mode.rules[index];
        public AICondition GetCondition(int index) => mode.conditions[index];
        public AITargetSelect GetTargetSelect(int index) => mode.selects[index];
        public bool CanSelectAction(int index, int targetHash) => canSelectAction == null
            || (uint)index >= (uint)mode.actions.Length || canSelectAction(mode.actions[index], targetHash);

        /// <summary>抽選器は必須。作る側（JudgmentLoop、AIObservedActionPolicy）が主体ごとの抽選器を渡す。</summary>
        public bool PassesChance(byte probability)
            => (chance ?? throw new InvalidOperationException("発動確率の抽選器がありません。")).Passes(probability);
    }
}
