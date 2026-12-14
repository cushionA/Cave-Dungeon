using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    internal interface IAIReadWorld
    {
        bool TryGetActor(int hash, out AIActorCandidate actor);
        bool TryGetCandidate(int hash, out AIActorCandidate actor);
        bool ConfirmSight(in AIActorCandidate actor);
        AIActorVitals ReadVitals(in AIActorCandidate actor);
        AIActorCombat ReadCombat(in AIActorCandidate actor);
        ActorRef ProtectedPlayer { get; }
        bool TryGetTargetOf(ActorRef actor, out ActorRef target);
        bool TryGetStunRemaining(ActorRef actor, out float seconds);
        bool TryGetNearbyHostileProjectileCount(ActorRef observer, out int count);
        bool TryGetTargetLineOfSight(ActorRef owner, ActorRef target, out bool visible);
        int ActorCount { get; }
        int HashAt(int index);
        bool TryGetDamageScore(int owner, int source, out float value);
        bool TryGetTargetingCount(int target, out int count);
        bool TryGetLastAttacker(int owner, out ActorRef attacker);
        bool TryCountEvents(int owner, in AIEventQuery query, out int count);
    }

    internal interface IAICandidates
    {
        int Count { get; }
        bool TryGetHash(int index, out int hash);
        bool TrySelectBySight(in AITargetSelect select, int ownerHash, out int target);
    }

    internal interface IAIProgram
    {
        AIProgramRanges Ranges { get; }
        AIRuleRange GetRule(int index);
        AICondition GetCondition(int index);
        AITargetSelect GetTargetSelect(int index);
        bool CanSelectAction(int index, int targetHash);
        bool PassesChance(byte probability);
    }

    internal struct AIManagedWorld : IAIReadWorld
    {
        public AIObservationContext observation;
        public bool rankingCandidates;
        public ActorRef ProtectedPlayer => observation.CandidateProtectedPlayer;
        public bool TryGetTargetOf(ActorRef actor, out ActorRef target) => observation.TryGetCandidateTargetOf(actor, out target);
        public bool TryGetStunRemaining(ActorRef actor, out float seconds) => observation.TryGetCandidateStunRemaining(actor, out seconds);
        public bool TryGetNearbyHostileProjectileCount(ActorRef observer, out int count) =>
            observation.TryGetNearbyHostileProjectileCount(observer, out count);
        public bool TryGetTargetLineOfSight(ActorRef owner, ActorRef target, out bool visible) =>
            observation.TryGetTargetLineOfSight(owner, target, out visible);
        public int ActorCount => observation.CandidateHashes.Count;
        public int HashAt(int index) => observation.CandidateHashes[index];
        public bool TryGetCandidate(int hash, out AIActorCandidate actor) => observation.TryGetCandidateView(hash, out actor);
        public bool ConfirmSight(in AIActorCandidate actor) => observation.ConfirmSight(actor);
        public AIActorVitals ReadVitals(in AIActorCandidate actor) => observation.ReadVitals(actor);
        public AIActorCombat ReadCombat(in AIActorCandidate actor) => observation.ReadCombat(actor);
        public bool TryGetActor(int hash, out AIActorCandidate actor) => observation.TryGetObservedCandidate(hash, out actor);
        public bool TryGetDamageScore(int owner, int source, out float value) => rankingCandidates
            ? observation.TryGetCandidateDamageScore(owner, source, out value) : observation.TryGetDamageScore(owner, source, out value);
        public bool TryGetTargetingCount(int target, out int count)
        {
            count = 0;
            return TryGetCandidate(target, out AIActorCandidate actor) && observation.TryGetCandidateTargetingCount(actor.actor, out count);
        }
        public bool TryGetLastAttacker(int owner, out ActorRef attacker) => observation.TryGetLastAttacker(owner, out attacker);
        public bool TryCountEvents(int owner, in AIEventQuery query, out int count) =>
            observation.TryCountEvents(owner, query, out count);
    }

    internal struct AIManagedCandidates : IAICandidates
    {
        public IReadOnlyList<int> hashes;
        public AIObservationContext observation;
        public bool TrySelectBySight(in AITargetSelect select, int ownerHash, out int target) =>
            observation.TrySelectBySight(select, ownerHash, hashes, out target);
        public int Count => hashes.Count;
        public bool TryGetHash(int index, out int hash)
        {
            hash = hashes[index];
            return true;
        }
    }

    internal static class AIQueryKernel
    {
        public static bool TryConditionValue<TWorld>(in AICondition condition, int ownerHash,
            int targetHash, ref TWorld world, out float value) where TWorld : struct, IAIReadWorld
        {
            value = 0f;
            int hash = condition.filter.includeSelf ? ownerHash : targetHash;
            switch (condition.conditionType)
            {
                case AIConditionType.HpRatio:
                case AIConditionType.MpRatio:
                case AIConditionType.StaminaRatio:
                case AIConditionType.ArmorRatio:
                    if (!world.TryGetActor(hash, out AIActorCandidate actor)) { return false; }
                    AIActorVitals vitals = world.ReadVitals(actor);
                    if (condition.conditionType == AIConditionType.HpRatio) { value = vitals.hpPercent; }
                    if (condition.conditionType == AIConditionType.MpRatio) { value = vitals.mpPercent; }
                    if (condition.conditionType == AIConditionType.StaminaRatio) { value = vitals.staminaPercent; }
                    if (condition.conditionType == AIConditionType.ArmorRatio) { value = vitals.armorPercent; }
                    return true;
                case AIConditionType.MpAmount:
                case AIConditionType.StaminaAmount:
                    if (!world.TryGetActor(hash, out AIActorCandidate resourceOwner)) { return false; }
                    AIActorVitals resources = world.ReadVitals(resourceOwner);
                    value = condition.conditionType == AIConditionType.MpAmount ? resources.currentMp : resources.currentStamina;
                    return float.IsFinite(value);
                case AIConditionType.Distance:
                    if (!world.TryGetActor(ownerHash, out AIActorCandidate owner)
                        || !world.TryGetActor(targetHash, out AIActorCandidate target)) { return false; }
                    value = Vector2.Distance(owner.position, target.position);
                    return true;
                case AIConditionType.TargetLineOfSight:
                    if (!world.TryGetActor(ownerHash, out AIActorCandidate observerOfTarget)
                        || !world.TryGetActor(targetHash, out AIActorCandidate observedTarget)
                        || !world.TryGetTargetLineOfSight(observerOfTarget.actor, observedTarget.actor, out bool visible))
                    {
                        return false;
                    }
                    value = visible ? 1f : 0f;
                    return true;
                case AIConditionType.DamageScore:
                    return world.TryGetDamageScore(ownerHash, hash, out value);
                case AIConditionType.Count:
                    if (!world.TryGetActor(ownerHash, out AIActorCandidate countingOwner)) { return false; }
                    return TryCount(condition.filter, countingOwner, false, ref world, out value);
                case AIConditionType.NearbyFaction:
                    if (!world.TryGetActor(ownerHash, out AIActorCandidate nearbyOwner)) { return false; }
                    TargetFilter filter = condition.filter;
                    if (filter.belong == 0) { filter.belong = nearbyOwner.flags.Belong; }
                    if (filter.distanceRange.y <= 0f) { filter.distanceRange.y = 10f; }
                    return TryCount(filter, nearbyOwner, true, ref world, out value);
                case AIConditionType.ProjectileNear:
                case AIConditionType.ObjectNearby:
                    // 判断側では観測していない。条件は常に不成立として扱う。
                    return false;
                case AIConditionType.NearbyHostileProjectileCount:
                    if (!world.TryGetActor(ownerHash, out AIActorCandidate projectileObserver)
                        || !world.TryGetNearbyHostileProjectileCount(projectileObserver.actor, out int nearbyProjectiles)) { return false; }
                    value = nearbyProjectiles;
                    return true;
                case AIConditionType.EventFired:
                    if (!world.TryCountEvents(ownerHash, condition.eventQuery, out int events)) { return false; }
                    value = events;
                    return true;
                case AIConditionType.SelfActState:
                    if (!world.TryGetActor(ownerHash, out AIActorCandidate self)) { return false; }
                    value = (int)self.flags.ActState;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryCount<TWorld>(in TargetFilter filter, in AIActorCandidate owner,
            bool excludeOwner, ref TWorld world, out float value) where TWorld : struct, IAIReadWorld
        {
            value = 0f;
            int count = 0;
            for (int i = 0; i < world.ActorCount; i++)
            {
                int hash = world.HashAt(i);
                if (excludeOwner && hash == owner.actor.Hash) { continue; }
                if (!world.TryGetCandidate(hash, out AIActorCandidate candidate)) { continue; }
                bool matches = MatchesFilter(filter, owner, candidate, ref world, out bool known);
                if (known && !matches || !world.ConfirmSight(candidate)) { continue; }
                if (!known) { return false; }
                count++;
            }
            value = count;
            return true;
        }

        public static bool MatchesFilter<TWorld>(in TargetFilter filter, int ownerHash, int hash,
            ref TWorld world) where TWorld : struct, IAIReadWorld
        {
            return world.TryGetActor(ownerHash, out AIActorCandidate owner)
                && world.TryGetActor(hash, out AIActorCandidate candidate)
                && MatchesFilter(filter, owner, candidate, ref world, out _);
        }

        internal static bool MatchesFilter<TWorld>(in TargetFilter filter, in AIActorCandidate owner,
            in AIActorCandidate candidate, ref TWorld world, out bool known) where TWorld : struct, IAIReadWorld
        {
            known = true;
            if (candidate.currentHp <= 0 || candidate.flags.ActState == ActState.Dead || candidate.flags.IsVanished
                || candidate.actor.Hash == owner.actor.Hash && !filter.includeSelf) { return false; }
            if (filter.belong != 0 && ((filter.filterFlags & FilterBitFlag.BelongAnd) != 0
                ? (candidate.flags.Belong & filter.belong) != filter.belong : (candidate.flags.Belong & filter.belong) == 0)) { return false; }
            if (filter.feature != 0 && ((filter.filterFlags & FilterBitFlag.FeatureAnd) != 0
                ? (candidate.flags.Feature & filter.feature) != filter.feature : (candidate.flags.Feature & filter.feature) == 0)) { return false; }
            if (filter.lockedByPlayer && !IsPlayerLockedEnemy(owner, candidate)) { return false; }
            if (filter.weakPoint != 0 && !filter.MatchesWeaknesses(world.ReadCombat(candidate).weakPoints)) { return false; }
            if (filter.distanceRange.x > 0f || filter.distanceRange.y > 0f)
            {
                float distance = Vector2.Distance(owner.position, candidate.position);
                if (filter.distanceRange.x > 0f && distance < filter.distanceRange.x
                    || filter.distanceRange.y > 0f && distance > filter.distanceRange.y) { return false; }
            }
            if (filter.targetsProtectedPlayer && !TargetsProtectedPlayer(owner, candidate, ref world, out known) && known)
            {
                return false;
            }
            if (filter.stunMustLastBeyondSeconds != 0f)
            {
                if (!(filter.stunMustLastBeyondSeconds > 0f))
                {
                    known = true;
                    return false;
                }
                if (!world.TryGetStunRemaining(candidate.actor, out float remaining)) { known = false; }
                else if (!(remaining > filter.stunMustLastBeyondSeconds))
                {
                    known = true;
                    return false;
                }
            }
            return known;
        }

        internal static bool IsPlayerLockedEnemy(in AIActorCandidate owner, in AIActorCandidate candidate) =>
            candidate.lockedByPlayer && IsLiving(candidate) && AttackTargetRules.CanAffect(
                owner.actor, owner.flags.Belong, candidate.actor, candidate.flags.Belong, AttackTargetRelation.Hostile);

        private static bool TargetsProtectedPlayer<TWorld>(in AIActorCandidate owner, in AIActorCandidate candidate,
            ref TWorld world, out bool known) where TWorld : struct, IAIReadWorld
        {
            known = true;
            if (owner.actor == candidate.actor || !IsLiving(owner)) { return false; }
            if (!world.TryGetTargetOf(candidate.actor, out ActorRef recipient)) { known = false; return false; }
            if (!recipient.IsValid) { return false; }
            ActorRef ward = world.ProtectedPlayer;
            if (!ward.IsValid) { known = false; return false; }
            if (recipient != ward || owner.actor == ward) { return false; }
            if (!world.TryGetActor(ward.Hash, out AIActorCandidate player) || player.actor != ward)
            {
                known = false;
                return false;
            }
            return IsLiving(player)
                && AttackTargetRules.CanAffect(owner.actor, owner.flags.Belong, ward, player.flags.Belong, AttackTargetRelation.Friendly)
                && AttackTargetRules.CanAffect(candidate.actor, candidate.flags.Belong, ward, player.flags.Belong, AttackTargetRelation.Hostile);
        }

        public static bool TrySortValue<TWorld>(TargetSortKey key, int ownerHash, int hash,
            ref TWorld world, out float value) where TWorld : struct, IAIReadWorld
        {
            value = 0f;
            if (!world.TryGetActor(hash, out AIActorCandidate target)) { return false; }
            world.TryGetActor(ownerHash, out AIActorCandidate owner);
            return TrySortValue(key, ownerHash, owner, target, ref world, out value);
        }

        internal static bool TrySortValue<TWorld>(TargetSortKey key, int ownerHash, in AIActorCandidate owner,
            in AIActorCandidate target, ref TWorld world, out float value) where TWorld : struct, IAIReadWorld
        {
            value = 0f;
            switch (key)
            {
                case TargetSortKey.Distance:
                    if (!owner.actor.IsValid) { return false; }
                    value = Vector2.Distance(owner.position, target.position); return true;
                case TargetSortKey.HpRatio: value = world.ReadVitals(target).hpFraction; return true;
                case TargetSortKey.HpValue: value = target.currentHp; return true;
                case TargetSortKey.AttackPower: value = world.ReadCombat(target).attackPower; return true;
                case TargetSortKey.DefensePower: value = world.ReadCombat(target).defensePower; return true;
                case TargetSortKey.TargetingCount:
                    if (!world.TryGetTargetingCount(target.actor.Hash, out int count)) { return false; }
                    value = count; return true;
                case TargetSortKey.DamageScore:
                    return world.TryGetDamageScore(ownerHash, target.actor.Hash, out value);
                case TargetSortKey.LastAttacker:
                    if (!world.TryGetLastAttacker(ownerHash, out ActorRef attacker)) { return false; }
                    value = attacker == target.actor ? 1f : 0f; return true;
                case TargetSortKey.Self: value = target.actor == owner.actor ? 1f : 0f; return true;
                case TargetSortKey.Player: value = (target.flags.Feature & CharacterFeature.Player) != 0 ? 1f : 0f; return true;
                case TargetSortKey.Sister: value = (target.flags.Feature & CharacterFeature.Companion) != 0 ? 1f : 0f; return true;
                default: return false;
            }
        }

        public static int SelectTarget<TWorld, TCandidates>(in AITargetSelect select, int ownerHash,
            ref TWorld world, ref TCandidates candidates)
            where TWorld : struct, IAIReadWorld where TCandidates : struct, IAICandidates
        {
            if (candidates.TrySelectBySight(select, ownerHash, out int sightedTarget)) { return sightedTarget; }
            if (!world.TryGetActor(ownerHash, out AIActorCandidate owner)) { return 0; }
            TargetFilter filter = select.EffectiveFilter;
            int bestHash = 0;
            float bestValue = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!candidates.TryGetHash(i, out int hash)
                    || !world.TryGetActor(hash, out AIActorCandidate candidate)
                    || !MatchesFilter(filter, owner, candidate, ref world, out _)
                    || !TrySortValue(select.sortKey, ownerHash, owner, candidate, ref world, out float value)) { continue; }
                if (bestHash == 0 || (select.isDescending ? value > bestValue : value < bestValue))
                {
                    bestHash = hash;
                    bestValue = value;
                }
            }
            return bestHash;
        }

        public static AIDecisionResult Decide<TWorld, TProgram, TCandidates>(int ownerHash,
            int targetHash, bool selectTarget, bool selectAction,
            ref TWorld world, ref TProgram program, ref TCandidates candidates)
            where TWorld : struct, IAIReadWorld where TProgram : struct, IAIProgram
            where TCandidates : struct, IAICandidates
        {
            AIProgramRanges ranges = program.Ranges;
            int targetSelectIndex = -1;
            if (selectTarget && ranges.hasTargetRules)
            {
                int previousTarget = targetHash;
                for (int i = 0; i < ranges.targetRuleCount; i++)
                {
                    AIRuleRange rule = program.GetRule(ranges.targetRuleStart + i);
                    // 条件が成立したルールだけを抽選し、外れたら次のルールへ進む。
                    if (!MatchesRule(rule, ownerHash, previousTarget, ref world, ref program)
                        || !program.PassesChance(rule.probability)) { continue; }
                    if (rule.actionIndex >= 0 && rule.actionIndex < ranges.selectCount)
                    {
                        targetSelectIndex = rule.actionIndex;
                        AITargetSelect select = program.GetTargetSelect(ranges.selectStart + targetSelectIndex);
                        targetHash = SelectTarget(select, ownerHash, ref world, ref candidates);
                        if (targetHash == 0 && select.continueIfEmpty) { continue; }
                    }
                    break;
                }
            }
            int actionIndex = -1;
            if (selectAction && ranges.hasActionRules)
            {
                bool matched = false;
                for (int i = 0; i < ranges.actionRuleCount; i++)
                {
                    AIRuleRange rule = program.GetRule(ranges.actionRuleStart + i);
                    if (!MatchesRule(rule, ownerHash, targetHash, ref world, ref program)
                        || !program.CanSelectAction(rule.actionIndex, targetHash)
                        || !program.PassesChance(rule.probability)) { continue; }
                    actionIndex = rule.actionIndex;
                    matched = true;
                    break;
                }
                if (!matched && program.CanSelectAction(ranges.defaultActionIndex, targetHash))
                {
                    actionIndex = ranges.defaultActionIndex;
                }
                if (actionIndex < 0 || actionIndex >= ranges.actionCount) { actionIndex = -1; }
            }
            return new AIDecisionResult { targetHash = targetHash, targetSelectIndex = targetSelectIndex, actionIndex = actionIndex };
        }

        private static bool IsLiving(in AIActorCandidate actor) =>
            actor.currentHp > 0 && actor.flags.ActState != ActState.Dead && !actor.flags.IsVanished;

        private static bool MatchesRule<TWorld, TProgram>(AIRuleRange rule, int ownerHash,
            int targetHash, ref TWorld world, ref TProgram program)
            where TWorld : struct, IAIReadWorld where TProgram : struct, IAIProgram
        {
            for (int i = 0; i < rule.conditionCount; i++)
            {
                AICondition condition = program.GetCondition(rule.conditionStart + i);
                if (!TryConditionValue(condition, ownerHash, targetHash, ref world, out float value)
                    || !ConditionEvaluator.Compare(value, condition)) { return false; }
            }
            return true;
        }
    }
}
