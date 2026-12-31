using System;
using System.Collections.Generic;
using R3;

namespace Game.Core
{
    public sealed class StatusEffectSystem : IDisposable, IStatusEffectWriter
    {
        private readonly SoACharaDataDic _data;
        private readonly GameEvents _events;
        private readonly ActorRegistry _actors;
        private readonly ActionExecutionSystem _actions;
        private readonly SaveManager _saves;
        private readonly HashSet<int> _pendingFactionChanges = new();
        private bool _isTicking;
        private readonly List<StatusEffectTick> _ticks = new List<StatusEffectTick>();
        private readonly IDisposable _deathSubscription;
        // 一時的に共闘中の個体だけを数える。効果の残り時間と付与元は Store が管理する。
        private readonly Dictionary<int, int> _confusionFriendlyDamage = new(PartyManager.k_MaxConfusedEnemies);

        public StatusEffectStore Store { get; } = new StatusEffectStore();

        public StatusEffectSystem(SoACharaDataDic data, GameEvents events, ActorRegistry actors = null,
            ActionExecutionSystem actions = null, SaveManager saves = null)
        {
            _data = data;
            _events = events;
            _actors = actors;
            _actions = actions;
            _saves = saves;
            if (_actors != null) { Store.CurrentTarget = CurrentTarget; }
            Store.PrepareExpiry += PrepareExpiry;
            Store.Changed += PublishChange;
            _deathSubscription = events.OnCharacterDeath.Subscribe(death => ClearAll(death.deadHash));
        }

        public void Register(int hash)
        {
            _pendingFactionChanges.Remove(hash);
            _data.GetFlags(hash).IsConfusedEnemy = false;
            _data.GetStatusEffects(hash) = Store.GetSummary(hash);
        }

        public void Unregister(int hash)
        {
            ClearAll(hash);
        }

        public bool Apply(int hash, StatusEffectInfo info, int sourceHash = 0)
        {
            if (_actors != null)
            {
                if (!_actors.TryGet(hash, out ActorRef target)) { return false; }
                _actors.TryGet(sourceHash, out ActorRef source);
                return Apply(target, info, source);
            }
            if (!CanApply(hash, info)) { return false; }
            ResolvedStatusEffectDefense defense = GetDefense(hash, info.effect);
            return Store.Apply(hash, info, defense, sourceHash);
        }

        public bool Accumulate(int hash, StatusEffectInfo info, float statusCut, int sourceHash = 0)
        {
            if (_actors != null)
            {
                if (!_actors.TryGet(hash, out ActorRef target)) { return false; }
                _actors.TryGet(sourceHash, out ActorRef source);
                return Accumulate(target, info, statusCut, source);
            }
            if (!CanApply(hash, info)) { return false; }
            ResolvedStatusEffectDefense defense = GetDefense(hash, info.effect, statusCut);
            return Store.Accumulate(hash, info, defense, sourceHash);
        }

        private bool Apply(ActorRef target, in StatusEffectInfo info, ActorRef source,
            in ProjectileReward? reward = null)
        {
            if (!_actors.IsCurrent(target) || !CanApply(target.Hash, info)) { return false; }
            ResolvedStatusEffectDefense defense = GetDefense(target.Hash, info.effect);
            return Store.Apply(target, info, defense, source, reward);
        }

        private bool Accumulate(ActorRef target, in StatusEffectInfo info, float statusCut, ActorRef source,
            in ProjectileReward? reward = null)
        {
            if (!_actors.IsCurrent(target) || !CanApply(target.Hash, info)) { return false; }
            ResolvedStatusEffectDefense defense = GetDefense(target.Hash, info.effect, statusCut);
            return Store.Accumulate(target, info, defense, source, reward);
        }

        private ResolvedStatusEffectDefense GetDefense(int targetHash, StatusEffectId effect, float statusCut = 0f)
        {
            return _data.GetStatusDefense(targetHash).Resolve(effect, statusCut);
        }

        private readonly struct CapturedSourceWriter : IStatusEffectWriter
        {
            private readonly StatusEffectSystem _system;
            private readonly ActorRef _source;
            private readonly ActorRef _target;
            private readonly ProjectileReward? _reward;
            public CapturedSourceWriter(StatusEffectSystem system, ActorRef source, ActorRef target,
                in ProjectileReward? reward = null)
            { _system = system; _source = source; _target = target; _reward = reward; }
            private ActorRef Resolve(int hash) => hash == _target.Hash ? _target : hash == _source.Hash ? _source : default;
            public bool Apply(int hash, StatusEffectInfo info, int sourceHash = 0)
            {
                ActorRef target = Resolve(hash);
                return _system.Apply(target, info, _source, _reward);
            }
            public bool Accumulate(int hash, StatusEffectInfo info, float cut, int sourceHash = 0)
            {
                ActorRef target = Resolve(hash);
                return _system.Accumulate(target, info, cut, _source, _reward);
            }
        }

        public StatusEffectId ApplyApplications(IReadOnlyList<StatusEffectApplicationData> applications, ActorRef source,
            int hitTargetHash, GuardResult guardResult, float statusCut,
            IReadOnlyList<StatusEffectApplicationData> equipmentApplications = null)
        {
            if (_actors == null) { throw new InvalidOperationException("Captured sources require an actor registry."); }
            if (!_actors.TryGet(hitTargetHash, out ActorRef target)) { return StatusEffectId.None; }
            int liveSourceHash = _actors.IsCurrent(source) ? source.Hash : 0;
            return StatusEffectApplicationLogic.Apply(applications, liveSourceHash, hitTargetHash,
                guardResult, statusCut, new CapturedSourceWriter(this, source, target), equipmentApplications);
        }

        public StatusEffectId ApplyJustGuardEffects(IReadOnlyList<StatusEffectApplicationData> effects,
            ActorRef defender, ActorRef attacker)
        {
            if (_actors == null || !_actors.IsCurrent(defender)) { return StatusEffectId.None; }
            // 射手が消えた弾も弾ける。持ち主への効果だけは残し、後から同じ枠に入った相手には渡さない。
            ActorRef target = _actors.IsCurrent(attacker) ? attacker : default;
            return StatusEffectApplicationLogic.Apply(effects, defender.Hash, target.Hash, GuardResult.JustGuard, 0f,
                new CapturedSourceWriter(this, defender, target));
        }

        public StatusEffectId ApplyApplications(in AttackContext context, int hitTargetHash,
            GuardResult guardResult, float statusCut, in ProjectileReward? reward = null)
        {
            if (_actors == null) { throw new InvalidOperationException("Captured sources require an actor registry."); }
            if (!_actors.TryGet(hitTargetHash, out ActorRef target)) { return StatusEffectId.None; }
            return context.ApplyStatusEffects(context.GetLiveSourceHash(_actors), hitTargetHash,
                guardResult, statusCut, new CapturedSourceWriter(this, context.Owner, target, reward));
        }

        public StatusEffectId ApplyApplications(IReadOnlyList<StatusEffectApplicationData> applications,
            int sourceHash, int hitTargetHash, GuardResult guardResult, float statusCut,
            IReadOnlyList<StatusEffectApplicationData> equipmentApplications = null)
        {
            if (_actors != null)
            {
                _actors.TryGet(sourceHash, out ActorRef source);
                return ApplyApplications(applications, source, hitTargetHash, guardResult, statusCut,
                    equipmentApplications);
            }
            return StatusEffectApplicationLogic.Apply(applications, sourceHash, hitTargetHash,
                guardResult, statusCut, this, equipmentApplications);
        }

        public bool Remove(int hash, StatusEffectId id)
        {
            return _data.TryGetValue(hash, out _) && Store.Remove(hash, id);
        }

        public void ClearAll(int hash)
        {
            Store.ClearAll(hash);
        }

        internal void ClearConfusionOnLoad()
        {
            if (Store.Count == 0) { return; }
            // 未発症の蓄積もスロット間で持ち越さない。解除通知が登録を変え得るので先に列挙する。
            List<int> characters = new List<int>(_data.Count);
            _data.GetAllHashes(characters);
            foreach (int hash in characters) { Remove(hash, StatusEffectId.Confusion); }
        }

        public void Tick(float deltaTime) => Tick(deltaTime, null);

        public void Tick(float deltaTime, Func<ActorRef, CompanionMpManager> findPeriodicDamageBarrier)
        {
            // Damage 購読からの再入で処理中の結果を消さない。
            if (_isTicking) { return; }
            _isTicking = true;
            try { TickInternal(deltaTime, findPeriodicDamageBarrier); }
            finally
            {
                _pendingFactionChanges.Clear();
                _isTicking = false;
            }
        }

        private bool TryGetLivingTarget(in StatusEffectTick tick, out int hp)
        {
            hp = 0;
            if (tick.targetRef.IsValid && _actors?.IsCurrent(tick.targetRef) != true) { return false; }
            if (!_data.TryGetValue(tick.targetHash, out int index)) { return false; }
            hp = _data.GetCharacterResourcesByIndex(index).currentHp;
            return hp > 0;
        }

        private void TickInternal(float deltaTime, Func<ActorRef, CompanionMpManager> findPeriodicDamageBarrier)
        {
            Store.TickAll(deltaTime, _ticks);
            for (int i = 0; i < _ticks.Count; i++)
            {
                StatusEffectTick tick = _ticks[i];
                if (!TryGetLivingTarget(tick, out int hp)) { continue; }
                CompanionMpManager barrier = null;
                if (findPeriodicDamageBarrier != null)
                {
                    barrier = findPeriodicDamageBarrier(tick.targetRef);
                    if (barrier?.IsVanished == true || !TryGetLivingTarget(tick, out hp)) { continue; }
                }

                int maxHp = _data.GetVitalLimits(tick.targetHash).maxHp;
                float spentMp = 0f;
                int actualDamage = tick.damage;
                bool isKill = false;
                if (barrier != null)
                {
                    spentMp = barrier.ApplyBarrierDamage(actualDamage);
                }
                else
                {
                    actualDamage = Math.Min(hp, actualDamage);
                    _data.GetResources(tick.targetHash).currentHp = hp - actualDamage;
                    isKill = actualDamage == hp;
                }
                GameEvents.ResolvedDeath death = default;
                if (isKill)
                {
                    _data.GetFlags(tick.targetHash).ActState = ActState.Dead;
                    if (tick.targetRef.IsValid)
                    {
                        death = _events.ResolveDefeat(tick.targetRef, tick.sourceRef, tick.projectileReward?.RecipientFor(_saves));
                    }
                    if (!tick.targetRef.IsValid || _actors.IsCurrent(tick.targetRef)) { ClearAll(tick.targetHash); }
                }
                _events.FireDamageDealt(new DamageResult
                {
                    attackerRef = tick.sourceRef,
                    defenderRef = tick.targetRef,
                    totalDamage = actualDamage,
                    defenderMaxHp = maxHp,
                    hpLost = barrier == null ? actualDamage : 0,
                    mpLost = spentMp,
                    isKill = isKill,
                    appliedEffect = tick.effectId,
                }, tick.sourceHash, tick.targetHash);
                if (isKill)
                {
                    if (tick.targetRef.IsValid) { _events.FireResolvedDeath(death); }
                    else { _events.FireCharacterDeath(tick.targetHash, tick.sourceHash); }
                }
            }
        }

        public void Dispose()
        {
            _deathSubscription.Dispose();
            Store.CurrentTarget = null;
            Store.PrepareExpiry -= PrepareExpiry;
            Store.Changed -= PublishChange;
            _ticks.Clear();
        }

        private static bool CanSwitchFaction(in CharacterFlags flags)
        {
            const CharacterFeature excluded = CharacterFeature.Boss | CharacterFeature.MiniBoss
                | CharacterFeature.Player | CharacterFeature.Companion | CharacterFeature.Summon | CharacterFeature.NPC;
            return flags.OriginalBelong == CharacterBelong.Enemy
                && (flags.Feature & (CharacterFeature.Minion | excluded)) == CharacterFeature.Minion;
        }

        private bool CanApply(int hash, in StatusEffectInfo info)
        {
            if (!CharacterStatusEffects.IsValidId(info.effect) || !_data.TryGetValue(hash, out int index)
                || _data.GetCharacterResourcesByIndex(index).currentHp <= 0) { return false; }
            if (info.effect != StatusEffectId.Confusion) { return true; }
            CharacterFlags flags = _data.GetFlags(hash);
            if ((flags.Feature & (CharacterFeature.Boss | CharacterFeature.MiniBoss)) != 0) { return false; }
            return !CanSwitchFaction(flags) || _confusionFriendlyDamage.Count < PartyManager.k_MaxConfusedEnemies
                || _confusionFriendlyDamage.ContainsKey(hash);
        }

        public void RecordConfusionFriendlyDamage(ActorRef target, int damage, int threshold)
        {
            if (threshold <= 0 || damage <= 0 || _actors == null || !_actors.IsCurrent(target)
                || !_confusionFriendlyDamage.TryGetValue(target.Hash, out int taken)) { return; }
            if (damage >= threshold - taken) { Remove(target.Hash, StatusEffectId.Confusion); }
            else { _confusionFriendlyDamage[target.Hash] = taken + damage; }
        }

        private ActorRef CurrentTarget(int hash)
            => _actors != null && _actors.TryGet(hash, out ActorRef actor) ? actor : default;

        private void PrepareExpiry(int hash)
        {
            if (_data.TryGetValue(hash, out _) && SyncSummary(hash)) { _pendingFactionChanges.Add(hash); }
        }

        private bool SyncSummary(int hash)
        {
            ref CharacterStatusEffects effects = ref _data.GetStatusEffects(hash);
            bool wasStunned = effects.IsActive(StatusEffectId.Stun);
            effects = Store.GetSummary(hash);
            ref CharacterFlags flags = ref _data.GetFlags(hash);
            bool stunned = effects.IsActive(StatusEffectId.Stun);
            if (wasStunned != stunned)
            {
                HitResolver.SyncArmorStun(ref _data.GetResources(hash), _data.GetVitalLimits(hash).maxArmor,
                    flags.ActState, ref _data.GetDefenseState(hash), stunned);
            }

            bool switched = CanSwitchFaction(flags) && effects.IsActive(StatusEffectId.Confusion);
            flags.IsConfusedEnemy = switched;
            return switched ? _confusionFriendlyDamage.TryAdd(hash, 0) : _confusionFriendlyDamage.Remove(hash);
        }

        private void PublishChange(int hash, StatusEffectId id, StatusEffectChangeKind kind)
        {
            ActorRef observedTarget = CurrentTarget(hash);
            if (_data.TryGetValue(hash, out _))
            {
                bool factionChanged = SyncSummary(hash);
                if (_pendingFactionChanges.Remove(hash) || factionChanged)
                {
                    if (observedTarget.IsValid) { _events.FireCombatFactionChanged(observedTarget); }
                    if (observedTarget.IsValid && !_actors.IsCurrent(observedTarget)) { return; }
                    if (!_data.GetFlags(hash).IsConfusedEnemy) { _events.FireConfusionCleared(hash); }
                    if (CurrentTarget(hash) != observedTarget) { return; }
                }
                if (observedTarget.IsValid && (kind == StatusEffectChangeKind.Applied || kind == StatusEffectChangeKind.Refreshed))
                {
                    _actions?.InterruptBlocked(observedTarget, _data.GetStatusEffects(hash));
                    if (!_actors.IsCurrent(observedTarget)) { return; }
                }
            }
            _events.FireStatusEffectChanged(hash, id, kind);
            if (kind == StatusEffectChangeKind.Applied
                && (_actors == null || _actors.IsCurrent(observedTarget)))
            {
                _events.FireStatusEffectApplied(hash, id);
            }
        }
    }
}
