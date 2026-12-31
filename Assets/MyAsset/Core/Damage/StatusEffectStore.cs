using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;

namespace Game.Core
{
    public struct StatusEffectTick
    {
        public ActorRef targetRef;
        public ActorRef sourceRef;
        public int instanceId;
        public int targetHash;
        public int sourceHash;
        public StatusEffectId effectId;
        public int damage;
        internal ProjectileReward? projectileReward;
        internal float firstPulseDelay;
        internal long activationOrder;
    }

    public sealed class StatusEffectStore : IStatusEffectWriter
    {
        private readonly Dictionary<int, int> _indices = new Dictionary<int, int>();
        private readonly List<(int targetHash, ActorRef target, StatusEffectId effectId)> _expired = new();
        private int _count;
        private int _nextInstanceId = 1;
        private long _nextActivationOrder;
        private long[] _activationOrders;
        [NoAutoStaticsCleanup]
        private static readonly IComparer<StatusEffectTick> s_PulseOrder = Comparer<StatusEffectTick>.Create((left, right) =>
        {
            int time = left.firstPulseDelay.CompareTo(right.firstPulseDelay);
            return time != 0 ? time : left.activationOrder.CompareTo(right.activationOrder);
        });
        private bool _isTickingAll;
        private int[] _instanceIds;
        private int[] _targetHashes;
        private int[] _sourceHashes;
        private ActorRef[] _sourceRefs;
        private ProjectileReward?[] _projectileRewards;
        private ActorRef[] _targetRefs;
        private StatusEffectId[] _effectIds;
        private const double k_FirstDecaySeconds = 5d;
        private const double k_DecayInterval = 1d;
        private const double k_DecayUnits = 10d * DamageCalculator.k_UnitsPerPoint;
        private readonly Dictionary<(int target, StatusEffectId effect), double> _decayRemaining = new();
        private double[] _accumulationUnits;
        private double[] _decayTimers;
        private double[] _elapsedTimes;
        private double[] _durations;
        private double[] _tickTimers;
        private double[] _tickIntervals;
        private float[] _modifiers;
        private double[] _tickDamageUnits;
        private double[] _damageRemainders;
        private int[] _stackCounts;
        private int[] _maxStacks;

        public event Action<int, StatusEffectId, StatusEffectChangeKind> Changed;
        internal event Action<int> PrepareExpiry;
        internal Func<int, ActorRef> CurrentTarget { get; set; }

        public int Count => _count;
        public int ActiveCount => GetActiveCount();

        public StatusEffectStore(int capacity = 32)
        {
            int length = Math.Max(1, capacity);
            _instanceIds = new int[length];
            _activationOrders = new long[length];
            _targetHashes = new int[length];
            _sourceHashes = new int[length];
            _sourceRefs = new ActorRef[length];
            _projectileRewards = new ProjectileReward?[length];
            _targetRefs = new ActorRef[length];
            _effectIds = new StatusEffectId[length];
            _accumulationUnits = new double[length];
            _decayTimers = new double[length];
            _elapsedTimes = new double[length];
            _durations = new double[length];
            _tickTimers = new double[length];
            _tickIntervals = new double[length];
            _modifiers = new float[length];
            _tickDamageUnits = new double[length];
            _damageRemainders = new double[length];
            _stackCounts = new int[length];
            _maxStacks = new int[length];
        }

        public int GetActiveCount(int targetHash)
        {
            int count = 0;
            for (int i = 0; i < _count; i++)
            {
                if (_targetHashes[i] == targetHash && _stackCounts[i] > 0)
                {
                    count++;
                }
            }
            return count;
        }

        public ActiveEffect GetActiveEffect(int index)
        {
            return GetActiveEffect(index, 0, false);
        }

        public ActiveEffect GetActiveEffect(int targetHash, int index)
        {
            return GetActiveEffect(index, targetHash, true);
        }

        public void CopyActiveEffects(List<ActiveEffect> output)
        {
            CopyActiveEffects(0, output, false);
        }

        public void CopyActiveEffects(int targetHash, List<ActiveEffect> output)
        {
            CopyActiveEffects(targetHash, output, true);
        }

        public bool TryGetEffect(int targetHash, StatusEffectId id, out ActiveEffect effect)
        {
            int selected = -1;
            for (int i = 0; i < _count; i++)
            {
                if (_targetHashes[i] == targetHash && _effectIds[i] == id && _stackCounts[i] > 0
                    && (selected < 0 || Remaining(i) > Remaining(selected)))
                {
                    selected = i;
                }
            }
            effect = selected >= 0 ? Snapshot(selected) : default;
            return selected >= 0;
        }

        public bool TryGetInstance(int instanceId, out ActiveEffect effect)
        {
            if (_indices.TryGetValue(instanceId, out int index))
            {
                effect = Snapshot(index);
                return true;
            }
            effect = default;
            return false;
        }

        public bool IsActive(int targetHash, StatusEffectId id)
        {
            return TryGetEffect(targetHash, id, out _);
        }

        public float GetRemainingTime(int targetHash, StatusEffectId id)
        {
            return TryGetEffect(targetHash, id, out ActiveEffect effect) ? effect.remainTime : 0f;
        }

        public float GetAccumulation(int targetHash, StatusEffectId id)
            => (float)(GetAccumulationUnits(targetHash, id) / DamageCalculator.k_UnitsPerPoint);

        private double GetAccumulationUnits(int targetHash, StatusEffectId id, bool restartDecay = false)
        {
            double accumulation = 0d;
            for (int i = 0; i < _count; i++)
            {
                if (_targetHashes[i] == targetHash && _effectIds[i] == id)
                {
                    accumulation += _accumulationUnits[i];
                    if (restartDecay) { _decayTimers[i] = k_DecayInterval - k_FirstDecaySeconds; }
                }
            }
            return accumulation;
        }

        public CharacterStatusEffects GetSummary(int targetHash)
        {
            CharacterStatusEffects summary = default;
            for (int i = 0; i < _count; i++)
            {
                if (_targetHashes[i] == targetHash && _stackCounts[i] > 0)
                {
                    summary.Include(_effectIds[i], _modifiers[i], _stackCounts[i]);
                }
            }
            return summary;
        }

        public bool Accumulate(int targetHash, StatusEffectInfo info, float statusCut, int sourceHash = 0)
            => Accumulate(targetHash, info, new StatusEffectDefense { accumulationReduction = statusCut }, sourceHash);

        public bool Accumulate(ActorRef target, StatusEffectInfo info, float statusCut, ActorRef source)
            => Accumulate(target, info, new StatusEffectDefense { accumulationReduction = statusCut }, source);

        public bool Accumulate(int targetHash, StatusEffectInfo info, in ResolvedStatusEffectDefense defense, int sourceHash = 0)
            => AccumulateInternal(targetHash, info, defense, sourceHash, default, default);

        public bool Accumulate(ActorRef target, StatusEffectInfo info, in ResolvedStatusEffectDefense defense, ActorRef source,
            in ProjectileReward? reward = null)
            => AccumulateInternal(target.Hash, info, defense, source.Hash, target, source, reward);

        private bool AccumulateInternal(int targetHash, in StatusEffectInfo info, in ResolvedStatusEffectDefense defense,
            int sourceHash, ActorRef targetRef, ActorRef sourceRef, in ProjectileReward? reward = null)
        {
            if (!IsValidInfo(info))
            {
                return false;
            }
            ValidateDefense(defense);
            if (defense.immune) { return false; }
            float threshold = defense.threshold == 0f ? StatusEffectManager.k_DefaultThreshold : Math.Max(1f, defense.threshold);
            const double unit = DamageCalculator.k_UnitsPerPoint;
            double amount = DamageCalculator.ToUnits(info.accumulateValue)
                * (unit - Math.Clamp(defense.ReductionUnits, 0d, unit)) / unit;
            if (amount <= 0f)
            {
                return false;
            }
            int index = FindRow(targetHash, info.effect, sourceHash, targetRef, sourceRef);
            if (index < 0)
            {
                index = AddRow(targetHash, info.effect, sourceHash, targetRef, sourceRef);
            }
            _accumulationUnits[index] += amount;
            if (GetAccumulationUnits(targetHash, info.effect, restartDecay: true) < DamageCalculator.ToUnits(threshold))
            {
                return false;
            }
            for (int i = _count - 1; i >= 0; i--)
            {
                if (_targetHashes[i] == targetHash && _effectIds[i] == info.effect)
                {
                    _accumulationUnits[i] = 0f;
                    if (_stackCounts[i] <= 0)
                    {
                        RemoveRow(i);
                    }
                }
            }
            return ApplyInternal(targetHash, info, sourceHash, targetRef, sourceRef, reward);
        }

        public bool Apply(int targetHash, StatusEffectInfo info, int sourceHash = 0)
            => ApplyInternal(targetHash, info, sourceHash, default, default);

        public bool Apply(ActorRef target, StatusEffectInfo info, ActorRef source)
            => ApplyInternal(target.Hash, info, source.Hash, target, source);

        public bool Apply(int targetHash, StatusEffectInfo info, in ResolvedStatusEffectDefense defense, int sourceHash = 0)
        {
            if (!IsValidInfo(info)) { return false; }
            ValidateDefense(defense);
            return !defense.immune && ApplyInternal(targetHash, info, sourceHash, default, default);
        }

        public bool Apply(ActorRef target, StatusEffectInfo info, in ResolvedStatusEffectDefense defense, ActorRef source,
            in ProjectileReward? reward = null)
        {
            if (!IsValidInfo(info)) { return false; }
            ValidateDefense(defense);
            return !defense.immune && ApplyInternal(target.Hash, info, source.Hash, target, source, reward);
        }

        private static void ValidateDefense(in ResolvedStatusEffectDefense defense)
        {
            if (!double.IsFinite(defense.ReductionUnits) || !IsFinite(defense.threshold))
            {
                throw new ArgumentOutOfRangeException(nameof(defense), "Status defense must contain finite values.");
            }
        }

        private static bool IsValidInfo(in StatusEffectInfo info)
        {
            return CharacterStatusEffects.IsValidId(info.effect) && info.duration > 0f
                && IsFinite(info.duration) && IsFinite(info.accumulateValue)
                && IsFinite(info.tickDamage) && IsFinite(info.tickInterval) && IsFinite(info.modifier);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private bool ApplyInternal(int targetHash, in StatusEffectInfo info, int sourceHash,
            ActorRef targetRef, ActorRef sourceRef, in ProjectileReward? reward = null)
        {
            if (!IsValidInfo(info))
            {
                return false;
            }
            int index = FindRow(targetHash, info.effect, sourceHash, targetRef, sourceRef);
            if (index < 0)
            {
                index = AddRow(targetHash, info.effect, sourceHash, targetRef, sourceRef);
            }
            bool wasActive = _stackCounts[index] > 0;
            int maxStack = Math.Max(1, (int)info.maxStack);
            double interval = info.tickInterval > 0f ? SimulationTime.EffectSeconds(info.tickInterval) : 1d;
            if (!wasActive) { _activationOrders[index] = ++_nextActivationOrder; }
            _tickTimers[index] = wasActive ? Math.Max(0d, _tickTimers[index]) / _tickIntervals[index] * interval : 0d;
            _tickIntervals[index] = interval;
            _elapsedTimes[index] = 0d;
            _durations[index] = SimulationTime.EffectSeconds(info.duration);
            // 同じ付与元による再発症では、周期ダメージとその帰属を一緒に更新する。
            _projectileRewards[index] = reward;
            _tickDamageUnits[index] = DamageCalculator.ToUnits(Math.Max(0f, info.tickDamage));
            _modifiers[index] = Math.Min(1f, Math.Max(0f, info.modifier));
            _stackCounts[index] = wasActive ? Math.Min(_stackCounts[index] + 1, maxStack) : 1;
            _maxStacks[index] = maxStack;
            _accumulationUnits[index] = 0f;
            Changed?.Invoke(targetHash, info.effect, wasActive ? StatusEffectChangeKind.Refreshed : StatusEffectChangeKind.Applied);
            return true;
        }

        private double Remaining(int index) => _durations[index] - _elapsedTimes[index];

        private int AdvanceRow(int index, double deltaTime)
        {
            double previous = _elapsedTimes[index];
            double elapsed = previous + deltaTime;
            if (SimulationTime.ReachedEffectTime(elapsed, _durations[index])) { elapsed = _durations[index]; }
            _elapsedTimes[index] = elapsed;
            _tickTimers[index] += elapsed - previous;
            double periods = SimulationTime.ConsumePeriods(ref _tickTimers[index], _tickIntervals[index], elapsed);
            if (periods == 0d || _tickDamageUnits[index] == 0d) { return 0; }
            // 端数は同じ対象・効果・付与元の発症中だけ保持する。再付与で過去の周期は再計算しない。
            double total = _damageRemainders[index] + periods * _tickDamageUnits[index] * _stackCounts[index];
            _damageRemainders[index] = total % DamageCalculator.k_UnitsPerPoint;
            return (int)Math.Min(int.MaxValue, total / DamageCalculator.k_UnitsPerPoint);
        }

        private void DecayBuildup(int index, double step)
        {
            if (_accumulationUnits[index] <= 0d) { return; }
            // 同じ対象・効果の時計は付与元にかかわらず同時に再開し、減らす量だけを全行で分ける。
            ref double timer = ref _decayTimers[index];
            timer += step;
            if (!SimulationTime.ReachedEffectTime(timer, k_DecayInterval)) { return; }
            double periods = SimulationTime.ConsumePeriods(ref timer, k_DecayInterval,
                timer + k_FirstDecaySeconds - k_DecayInterval);
            (int, StatusEffectId) key = (_targetHashes[index], _effectIds[index]);
            if (!_decayRemaining.TryGetValue(key, out double remaining)) { remaining = periods * k_DecayUnits; }
            double loss = Math.Min(remaining, _accumulationUnits[index]);
            _decayRemaining[key] = remaining - loss;
            _accumulationUnits[index] -= loss;
        }

        private void ExpireRow(int index)
        {
            // 同じ付与元から次の発症に向けて蓄積している場合、終了した効果のIDや周期の端数は引き継がない。
            double pending = _accumulationUnits[index];
            if (pending <= 0d) { RemoveRow(index); return; }
            double timer = _decayTimers[index];
            int target = _targetHashes[index], source = _sourceHashes[index];
            ActorRef targetRef = _targetRefs[index], sourceRef = _sourceRefs[index];
            StatusEffectId effect = _effectIds[index];
            RemoveRow(index);
            int row = AddRow(target, effect, source, targetRef, sourceRef);
            _accumulationUnits[row] = pending;
            _decayTimers[row] = timer;
        }

        public int Tick(int targetHash, float deltaTime)
        {
            if (deltaTime <= 0f || !IsFinite(deltaTime))
            {
                return 0;
            }
            double step = SimulationTime.EffectSeconds(deltaTime);
            _decayRemaining.Clear();
            int totalDamage = 0;
            ulong expired = 0;
            for (int i = _count - 1; i >= 0; i--)
            {
                if (_targetHashes[i] != targetHash) { continue; }
                DecayBuildup(i, step);
                if (_stackCounts[i] <= 0)
                {
                    if (_accumulationUnits[i] == 0d) { RemoveRow(i); }
                    continue;
                }
                totalDamage = (int)Math.Min(int.MaxValue, (long)totalDamage + AdvanceRow(i, step));
                if (Remaining(i) <= 0d)
                {
                    expired |= 1UL << (int)_effectIds[i];
                    ExpireRow(i);
                }
            }
            PublishChanges(targetHash, expired, StatusEffectChangeKind.Expired);
            return totalDamage;
        }

        public void TickAll(float deltaTime, List<StatusEffectTick> results)
        {
            // Results and expiry observations belong to this invocation until all callbacks finish.
            if (_isTickingAll) { throw new InvalidOperationException("Status effect ticking cannot be reentered."); }
            _isTickingAll = true;
            try { TickAllInternal(deltaTime, results); }
            finally { _isTickingAll = false; }
        }

        private void TickAllInternal(float deltaTime, List<StatusEffectTick> results)
        {
            results.Clear();
            if (deltaTime <= 0f || !IsFinite(deltaTime))
            {
                return;
            }
            double step = SimulationTime.EffectSeconds(deltaTime);
            _decayRemaining.Clear();
            _expired.Clear();
            for (int i = _count - 1; i >= 0; i--)
            {
                DecayBuildup(i, step);
                if (_stackCounts[i] <= 0)
                {
                    if (_accumulationUnits[i] == 0d) { RemoveRow(i); }
                    continue;
                }
                double timer = _tickTimers[i];
                double remainder = _damageRemainders[i];
                int damage = AdvanceRow(i, step);
                if (damage > 0)
                {
                    // 端数だけの周期を飛ばし、実際に HP が減る最初の時刻で並べる。
                    double first = Math.Ceiling((DamageCalculator.k_UnitsPerPoint - remainder)
                        / (_tickDamageUnits[i] * _stackCounts[i]));
                    results.Add(new StatusEffectTick
                    {
                        instanceId = _instanceIds[i],
                        targetHash = _targetHashes[i],
                        sourceHash = _sourceHashes[i],
                        targetRef = _targetRefs[i],
                        sourceRef = _sourceRefs[i],
                        projectileReward = _projectileRewards[i],
                        effectId = _effectIds[i],
                        damage = damage,
                        firstPulseDelay = (float)(first * _tickIntervals[i] - timer),
                        activationOrder = _activationOrders[i],
                    });
                }
                if (Remaining(i) <= 0d)
                {
                    _expired.Add((_targetHashes[i], _targetRefs[i], _effectIds[i]));
                    ExpireRow(i);
                }
            }
            // 行ごとの一括ダメージは維持し、詰め替え順には依存させない。
            if (results.Count > 1) { results.Sort(s_PulseOrder); }
            // 全員の明細を削除した後、最初の通知の前に全員の要約・陣営も確定する。
            for (int i = 0; i < _expired.Count; i++)
            {
                if (CanPublish(_expired[i].target)) { PrepareExpiry?.Invoke(_expired[i].targetHash); }
            }
            for (int i = 0; i < _expired.Count; i++)
            {
                (int hash, ActorRef target, StatusEffectId effect) = _expired[i];
                if (CanPublish(target)) { Changed?.Invoke(hash, effect, StatusEffectChangeKind.Expired); }
            }
        }

        private bool CanPublish(ActorRef target)
            => !target.IsValid || CurrentTarget == null || CurrentTarget(target.Hash) == target;

        public bool Remove(int targetHash, StatusEffectId id)
        {
            bool removed = false;
            bool wasActive = false;
            for (int i = _count - 1; i >= 0; i--)
            {
                if (_targetHashes[i] == targetHash && _effectIds[i] == id)
                {
                    removed = true;
                    wasActive |= _stackCounts[i] > 0;
                    RemoveRow(i);
                }
            }
            if (wasActive)
            {
                Changed?.Invoke(targetHash, id, StatusEffectChangeKind.Removed);
            }
            return removed;
        }

        public bool RemoveInstance(int instanceId)
        {
            if (!_indices.TryGetValue(instanceId, out int index))
            {
                return false;
            }
            int targetHash = _targetHashes[index];
            StatusEffectId id = _effectIds[index];
            bool wasActive = _stackCounts[index] > 0;
            RemoveRow(index);
            if (wasActive)
            {
                Changed?.Invoke(targetHash, id, StatusEffectChangeKind.Removed);
            }
            return true;
        }

        public void ClearAll(int targetHash)
        {
            ulong active = 0;
            for (int i = _count - 1; i >= 0; i--)
            {
                if (_targetHashes[i] == targetHash)
                {
                    if (_stackCounts[i] > 0)
                    {
                        active |= 1UL << (int)_effectIds[i];
                    }
                    RemoveRow(i);
                }
            }
            PublishChanges(targetHash, active, StatusEffectChangeKind.Cleared);
        }

        private int GetActiveCount()
        {
            int count = 0;
            for (int i = 0; i < _count; i++)
            {
                if (_stackCounts[i] > 0)
                {
                    count++;
                }
            }
            return count;
        }

        private void CopyActiveEffects(int targetHash, List<ActiveEffect> output, bool filterTarget)
        {
            output.Clear();
            for (int i = 0; i < _count; i++)
            {
                if (_stackCounts[i] > 0 && (!filterTarget || _targetHashes[i] == targetHash))
                {
                    output.Add(Snapshot(i));
                }
            }
        }

        private ActiveEffect GetActiveEffect(int index, int targetHash, bool filterTarget)
        {
            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            for (int i = 0; i < _count; i++)
            {
                if (_stackCounts[i] <= 0 || (filterTarget && _targetHashes[i] != targetHash))
                {
                    continue;
                }
                if (index == 0)
                {
                    return Snapshot(i);
                }
                index--;
            }
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        private ActiveEffect Snapshot(int index)
        {
            return new ActiveEffect
            {
                instanceId = _instanceIds[index],
                targetHash = _targetHashes[index],
                sourceHash = _sourceHashes[index],
                targetRef = _targetRefs[index],
                sourceRef = _sourceRefs[index],
                id = _effectIds[index],
                accumulation = (float)(_accumulationUnits[index] / DamageCalculator.k_UnitsPerPoint),
                remainTime = (float)Remaining(index),
                duration = (float)_durations[index],
                tickTimer = (float)Math.Max(0d, _tickTimers[index]),
                tickInterval = (float)_tickIntervals[index],
                tickDamage = (float)(_tickDamageUnits[index] / DamageCalculator.k_UnitsPerPoint),
                modifier = _modifiers[index],
                stackCount = _stackCounts[index],
                maxStack = _maxStacks[index],
            };
        }

        private int FindRow(int targetHash, StatusEffectId id, int sourceHash, ActorRef targetRef, ActorRef sourceRef)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_targetHashes[i] == targetHash && _effectIds[i] == id && _sourceHashes[i] == sourceHash
                    && _targetRefs[i] == targetRef && _sourceRefs[i] == sourceRef)
                {
                    return i;
                }
            }
            return -1;
        }

        private int AddRow(int targetHash, StatusEffectId id, int sourceHash, ActorRef targetRef, ActorRef sourceRef)
        {
            if (_count == _instanceIds.Length)
            {
                Resize(_count * 2);
            }
            int index = _count++;
            _instanceIds[index] = _nextInstanceId++;
            _targetHashes[index] = targetHash;
            _sourceHashes[index] = sourceHash;
            _targetRefs[index] = targetRef;
            _sourceRefs[index] = sourceRef;
            _effectIds[index] = id;
            _accumulationUnits[index] = 0f;
            _elapsedTimes[index] = 0f;
            _durations[index] = 0f;
            _tickTimers[index] = 0f;
            _tickIntervals[index] = 0f;
            _modifiers[index] = 0f;
            _tickDamageUnits[index] = 0d;
            _damageRemainders[index] = 0d;
            _stackCounts[index] = 0;
            _maxStacks[index] = 0;
            _indices.Add(_instanceIds[index], index);
            return index;
        }

        private void RemoveRow(int index)
        {
            _indices.Remove(_instanceIds[index]);
            int last = --_count;
            if (index == last)
            {
                return;
            }
            _instanceIds[index] = _instanceIds[last];
            _activationOrders[index] = _activationOrders[last];
            _targetHashes[index] = _targetHashes[last];
            _sourceHashes[index] = _sourceHashes[last];
            _targetRefs[index] = _targetRefs[last];
            _sourceRefs[index] = _sourceRefs[last];
            _projectileRewards[index] = _projectileRewards[last];
            _effectIds[index] = _effectIds[last];
            _accumulationUnits[index] = _accumulationUnits[last];
            _decayTimers[index] = _decayTimers[last];
            _elapsedTimes[index] = _elapsedTimes[last];
            _durations[index] = _durations[last];
            _tickTimers[index] = _tickTimers[last];
            _tickIntervals[index] = _tickIntervals[last];
            _modifiers[index] = _modifiers[last];
            _tickDamageUnits[index] = _tickDamageUnits[last];
            _damageRemainders[index] = _damageRemainders[last];
            _stackCounts[index] = _stackCounts[last];
            _maxStacks[index] = _maxStacks[last];
            _indices[_instanceIds[index]] = index;
        }

        private void Resize(int capacity)
        {
            Array.Resize(ref _instanceIds, capacity);
            Array.Resize(ref _activationOrders, capacity);
            Array.Resize(ref _targetHashes, capacity);
            Array.Resize(ref _sourceHashes, capacity);
            Array.Resize(ref _targetRefs, capacity);
            Array.Resize(ref _sourceRefs, capacity);
            Array.Resize(ref _projectileRewards, capacity);
            Array.Resize(ref _effectIds, capacity);
            Array.Resize(ref _accumulationUnits, capacity);
            Array.Resize(ref _decayTimers, capacity);
            Array.Resize(ref _elapsedTimes, capacity);
            Array.Resize(ref _durations, capacity);
            Array.Resize(ref _tickTimers, capacity);
            Array.Resize(ref _tickIntervals, capacity);
            Array.Resize(ref _modifiers, capacity);
            Array.Resize(ref _tickDamageUnits, capacity);
            Array.Resize(ref _damageRemainders, capacity);
            Array.Resize(ref _stackCounts, capacity);
            Array.Resize(ref _maxStacks, capacity);
        }

        private void PublishChanges(int targetHash, ulong changed, StatusEffectChangeKind kind)
        {
            if (changed == 0) { return; }
            ActorRef target = CurrentTarget?.Invoke(targetHash) ?? default;
            for (int i = 1; i < (int)StatusEffectId.Count; i++)
            {
                if ((changed & (1UL << i)) != 0)
                {
                    if (CurrentTarget != null && CurrentTarget(targetHash) != target) { break; }
                    Changed?.Invoke(targetHash, (StatusEffectId)i, kind);
                }
            }
        }
    }
}
