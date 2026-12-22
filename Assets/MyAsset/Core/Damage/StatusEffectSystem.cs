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
        private readonly List<StatusEffectTick> _ticks = new List<StatusEffectTick>();
        private readonly IDisposable _deathSubscription;
        // 一時的に共闘中の個体だけを数える。効果の残り時間と付与元は Store が管理する。
        private readonly Dictionary<int, int> _confusionFriendlyDamage = new(PartyManager.k_MaxConfusedEnemies);

        public StatusEffectStore Store { get; } = new StatusEffectStore();

        public StatusEffectSystem(SoACharaDataDic data, GameEvents events, ActorRegistry actors = null)
        {
            _data = data;
            _events = events;
            _actors = actors;
            Store.Changed += PublishChange;
            _deathSubscription = events.OnCharacterDeath.Subscribe(death => ClearAll(death.deadHash));
        }

        public void Register(int hash)
        {
            _data.GetFlags(hash).IsConfusedEnemy = false;
            _data.GetStatusEffects(hash) = Store.GetSummary(hash);
        }

        public static MovementInfo RestrictInput(MovementInfo input, in CharacterStatusEffects effects)
        {
            if (effects.BlocksMovement)
            {
                input.moveDirection = default;
                input.jumpPressed = false;
                input.jumpHeld = false;
                input.dodgePressed = false;
                input.sprintHeld = false;
            }
            if (effects.BlocksActions)
            {
                input.attackInput = null;
                input.guardHeld = false;
                input.cooperationPressed = false;
                input.interactPressed = false;
            }
            return input;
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
            StatusEffectDefense defense = GetDefense(hash, info.effect);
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
            StatusEffectDefense defense = GetDefense(hash, info.effect, statusCut);
            return Store.Accumulate(hash, info, defense, sourceHash);
        }

        private bool Apply(ActorRef target, in StatusEffectInfo info, ActorRef source)
        {
            if (!_actors.IsCurrent(target) || !CanApply(target.Hash, info)) { return false; }
            StatusEffectDefense defense = GetDefense(target.Hash, info.effect);
            return Store.Apply(target, info, defense, source);
        }

        private bool Accumulate(ActorRef target, in StatusEffectInfo info, float statusCut, ActorRef source)
        {
            if (!_actors.IsCurrent(target) || !CanApply(target.Hash, info)) { return false; }
            StatusEffectDefense defense = GetDefense(target.Hash, info.effect, statusCut);
            return Store.Accumulate(target, info, defense, source);
        }

        private StatusEffectDefense GetDefense(int targetHash, StatusEffectId effect, float statusCut = 0f)
        {
            return _data.GetStatusDefense(targetHash).Resolve(effect, statusCut);
        }

        private readonly struct CapturedSourceWriter : IStatusEffectWriter
        {
            private readonly StatusEffectSystem _system;
            private readonly ActorRef _source;
            private readonly ActorRef _target;
            public CapturedSourceWriter(StatusEffectSystem system, ActorRef source, ActorRef target)
            { _system = system; _source = source; _target = target; }
            private ActorRef Resolve(int hash) => hash == _target.Hash ? _target : hash == _source.Hash ? _source : default;
            public bool Apply(int hash, StatusEffectInfo info, int sourceHash = 0)
            {
                ActorRef target = Resolve(hash);
                return _system.Apply(target, info, _source);
            }
            public bool Accumulate(int hash, StatusEffectInfo info, float cut, int sourceHash = 0)
            {
                ActorRef target = Resolve(hash);
                return _system.Accumulate(target, info, cut, _source);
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

        public StatusEffectId ApplyApplications(in AttackContext context, int hitTargetHash,
            GuardResult guardResult, float statusCut)
        {
            if (_actors == null) { throw new InvalidOperationException("Captured sources require an actor registry."); }
            if (!_actors.TryGet(hitTargetHash, out ActorRef target)) { return StatusEffectId.None; }
            return context.ApplyStatusEffects(context.GetLiveSourceHash(_actors), hitTargetHash,
                guardResult, statusCut, new CapturedSourceWriter(this, context.Owner, target));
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
            Store.TickAll(deltaTime, _ticks);
            for (int i = 0; i < _ticks.Count; i++)
            {
                StatusEffectTick tick = _ticks[i];
                if (tick.targetRef.IsValid && (_actors == null || !_actors.IsCurrent(tick.targetRef))) { continue; }
                if (!_data.TryGetValue(tick.targetHash, out _))
                {
                    continue;
                }
                int hp = _data.GetResources(tick.targetHash).currentHp;
                if (hp <= 0)
                {
                    continue;
                }

                CompanionMpManager barrier = findPeriodicDamageBarrier?.Invoke(tick.targetRef);
                if (barrier != null && barrier.IsVanished) { continue; }

                int actualDamage = tick.damage;
                bool isKill = false;
                if (barrier != null)
                {
                    barrier.ApplyBarrierDamage(actualDamage);
                }
                else
                {
                    actualDamage = Math.Min(hp, actualDamage);
                    _data.GetResources(tick.targetHash).currentHp = hp - actualDamage;
                    isKill = actualDamage == hp;
                }
                if (isKill)
                {
                    _data.GetFlags(tick.targetHash).ActState = ActState.Dead;
                    ClearAll(tick.targetHash);
                }
                _events.FireDamageDealt(new DamageResult
                {
                    attackerRef = tick.sourceRef,
                    defenderRef = tick.targetRef,
                    totalDamage = actualDamage,
                    isKill = isKill,
                    appliedEffect = tick.effectId,
                }, tick.sourceHash, tick.targetHash);
                if (isKill)
                {
                    if (tick.targetRef.IsValid) { _events.FireCharacterDeath(tick.targetRef, tick.sourceRef); }
                    else { _events.FireCharacterDeath(tick.targetHash, tick.sourceHash); }
                }
            }
        }

        public void Dispose()
        {
            _deathSubscription.Dispose();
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

        private void SyncConfusion(int hash, ActorRef actor)
        {
            ref CharacterFlags flags = ref _data.GetFlags(hash);
            bool switched = CanSwitchFaction(flags) && _data.GetStatusEffects(hash).IsActive(StatusEffectId.Confusion);
            flags.IsConfusedEnemy = switched;
            bool changed = switched ? _confusionFriendlyDamage.TryAdd(hash, 0) : _confusionFriendlyDamage.Remove(hash);
            if (!changed) { return; }
            if (actor.IsValid) { _events.FireCombatFactionChanged(actor); }
            if (!switched) { _events.FireConfusionCleared(hash); }
        }

        private void PublishChange(int hash, StatusEffectId id, StatusEffectChangeKind kind)
        {
            ActorRef observedTarget = default;
            if (_actors != null) { _actors.TryGet(hash, out observedTarget); }
            if (_data.TryGetValue(hash, out _))
            {
                _data.GetStatusEffects(hash) = Store.GetSummary(hash);
                if (id == StatusEffectId.Confusion) { SyncConfusion(hash, observedTarget); }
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
