using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using UnityEngine;

namespace Game.Runtime
{
    [Serializable]
    internal struct EnemyTactics3D
    {
        public AIMode[] modes;
        public ModeTransitionRule[] transitions;
        public TacticalAttack3D[] attacks;
    }

    [Serializable]
    internal struct TacticalAttack3D
    {
        public AttackInfo attack;
        [Min(0.1f)] public float range;
    }

    /// <summary>ワールドに属する判断の状態。移動、攻撃枠、号令は各実行系で裁定する。</summary>
    internal sealed class AIManager3D : IDisposable
    {
        private sealed class Threat : IDisposable
        {
            private const int k_MaxScoredAttackers = 8;
            private readonly DamageScoreTracker _damageScores = new(k_MaxScoredAttackers);
            private readonly List<ActorRef> _scoredAttackers = new(k_MaxScoredAttackers);
            private ActorRef _lastAttacker;
            internal ActorRef LastAttacker => _lastAttacker;

            internal void Copy(ActorRef owner, AIObservationContext observation)
            {
                if (_lastAttacker.IsValid)
                {
                    observation.RecordLastAttacker(owner, _lastAttacker);
                    foreach (ActorRef attacker in _scoredAttackers)
                    {
                        observation.RecordDamageScore(owner, attacker, _damageScores.GetScore(attacker.Hash, observation.Time));
                    }
                }
            }

            internal void Record(DamageResult hit)
            {
                _lastAttacker = hit.attackerRef;
                float now = Time.fixedTime;
                if (!_scoredAttackers.Contains(_lastAttacker))
                {
                    // スコアは番号で集計するため、再登録された攻撃者の旧世代を加算前に除く。
                    for (int i = _scoredAttackers.Count - 1; i >= 0; i--)
                    {
                        if (!GameManager.Actors.IsCurrent(_scoredAttackers[i])) { ForgetAttacker(i); }
                    }
                    if (_scoredAttackers.Count == k_MaxScoredAttackers)
                    {
                        int weakest = 0;
                        for (int i = 1; i < _scoredAttackers.Count; i++)
                        {
                            if (_damageScores.GetScore(_scoredAttackers[i].Hash, now)
                                < _damageScores.GetScore(_scoredAttackers[weakest].Hash, now)) { weakest = i; }
                        }
                        ForgetAttacker(weakest);
                    }
                    _scoredAttackers.Add(_lastAttacker);
                }
                _damageScores.AddDamage(_lastAttacker.Hash, hit.totalDamage, now);
            }

            private void ForgetAttacker(int index)
            {
                _damageScores.RemoveAttacker(_scoredAttackers[index].Hash);
                _scoredAttackers.RemoveAt(index);
            }

            public void Dispose() => _damageScores.Dispose();
        }

        private sealed class Brain
        {
            internal ActorRef owner;
            internal Threat threat;
            internal ActorRef target;
            internal float next;
            internal AIObservedActionPolicy policy;
            internal AIRuleChance chance;
            internal TacticalAttack3D[] attacks;
            internal TacticalAttack3D selected;
            internal Vector2 interval;
            internal AIMode[] modes;
            internal ulong revision;
            internal Func<ActionSlot, int, bool> canSelect;
            internal float maxRange;
            internal AIEventLog events;

            internal void Observe(AIMode[] definitions, ModeTransitionRule[] transitions = null)
            {
                uint interest = AIEventKinds.InterestOf(definitions, transitions);
                if (interest == 0) { events = null; return; }
                events ??= new AIEventLog();
                events.Reset(owner);
                events.SetInterest(interest);
            }

            internal void SetDefault()
            {
                selected = default;
                if (modes == null) { return; }
                AIMode mode = modes[policy.CurrentModeIndex];
                interval = mode.judgeInterval;
                int index = mode.EffectiveDefaultActionIndex;
                if (index >= 0) { selected = Resolve(mode.actions[index]); }
            }

            internal bool CanSelect(ActionSlot slot, int targetHash)
            {
                if (slot.execType != ActionExecType.Attack) { return false; }
                if (string.IsNullOrEmpty(slot.actionDefinitionId)) { return true; }
                AttackInfo attack = Resolve(slot).attack;
                if (attack == null) { return false; }
                ref readonly CharacterResources resources = ref GameManager.Data.GetResources(owner.Hash);
                return resources.currentMp >= attack.mpCost && resources.currentStamina >= attack.staminaCost;
            }

            internal void Schedule(Vector2 seconds)
            {
                float min = Mathf.Max(0f, seconds.x);
                float max = Mathf.Max(min, seconds.y);
                float offset = (uint)owner.GetHashCode() % 97 / 96f;
                next = Time.fixedTime + Mathf.Lerp(min, max, offset);
            }

            internal TacticalAttack3D Resolve(ActionSlot slot)
            {
                if (attacks != null && slot.execType == ActionExecType.Attack && !string.IsNullOrEmpty(slot.actionDefinitionId))
                {
                    foreach (var choice in attacks)
                    {
                        if (choice.attack != null && choice.range > 0f && float.IsFinite(choice.range)
                            && choice.attack.PersistentId == slot.actionDefinitionId) { return choice; }
                    }
                }
                return default;
            }
        }

        private readonly Dictionary<int, Brain> _brains = new();
        private readonly GameEvents _events;
        private readonly SaveManager _saves;
        private readonly IDisposable _removed;
        private readonly IDisposable _status;
        private readonly AIObservationContext _snapshot = new();
        private readonly List<ActorRef> _targets = new();
        private long _sentryTick;

        internal AIManager3D(GameEvents events, SaveManager saves)
        {
            _events = events;
            _saves = saves;
            _removed = events.OnCharacterRemoved.Subscribe(Remove);
            events.OnDamageDealtEvent += OnDamage;
            events.OnCharacterDeathResolvedEvent += OnDeath;
            _status = events.OnStatusEffectApplied.Subscribe(OnStatus);
        }

        private Brain Get(ActorRef owner)
        {
            if (!_brains.TryGetValue(owner.Hash, out Brain brain) || brain.owner != owner)
            {
                brain?.threat?.Dispose();
                _brains[owner.Hash] = brain = new Brain { owner = owner, revision = _saves.LoadRevision };
            }
            if (brain.revision != _saves.LoadRevision)
            {
                brain.revision = _saves.LoadRevision;
                brain.events?.Reset(owner);
                brain.policy?.ResetMode();
                brain.SetDefault();
                brain.target = default;
                brain.next = 0f;
                brain.threat?.Dispose();
                brain.threat = null;
            }
            return brain;
        }

        internal void Register(ActorRef owner, in EnemyTactics3D tactics = default)
        {
            if (tactics.modes is { Length: > 0 }) { SetPhase(owner, tactics.modes, tactics.attacks, tactics.transitions); }
            else { Get(owner); }
        }

        private void Remove(int hash)
        {
            if (_brains.TryGetValue(hash, out Brain brain) && !GameManager.Actors.IsCurrent(brain.owner))
            {
                _brains.Remove(hash);
                brain.threat?.Dispose();
            }
        }

        private void OnDamage(DamageResult hit, int _, int __)
        {
            if (_saves.IsApplyingLoad) { return; }
            if (TryGetLog(hit.defenderRef, out AIEventLog defender))
            {
                var subjects = default(CompanionTactics3D.EventSubjects);
                AIEventProjection.ProjectHit(defender, hit, Time.fixedTime, ref subjects);
            }
            if (hit.attackerRef != hit.defenderRef && TryGetLog(hit.attackerRef, out AIEventLog attacker))
            {
                var subjects = default(CompanionTactics3D.EventSubjects);
                AIEventProjection.ProjectHit(attacker, hit, Time.fixedTime, ref subjects);
            }
            if (hit.totalDamage <= 0
                || !_brains.TryGetValue(hit.defenderRef.Hash, out Brain brain) || brain.owner != hit.defenderRef
                || !GameManager.Actors.IsCurrent(hit.defenderRef) || !GameManager.Actors.IsCurrent(hit.attackerRef)) { return; }
            brain = Get(hit.defenderRef);
            brain.next = 0f;
            (brain.threat ??= new Threat()).Record(hit);
        }

        // 当事者の記録だけに配る。ほかの部屋の出来事や未観測の第三者を流さない。
        private bool TryGetLog(ActorRef owner, out AIEventLog log)
        {
            log = null;
            if (!_brains.TryGetValue(owner.Hash, out Brain brain) || brain.owner != owner || brain.events == null
                || !GameManager.Actors.IsCurrent(owner)) { return false; }
            log = Get(owner).events;
            return true;
        }

        private void OnDeath(ActorDeathEvent death)
        {
            if (_saves.IsApplyingLoad || !TryGetLog(death.Killer, out AIEventLog log)) { return; }
            var subjects = default(CompanionTactics3D.EventSubjects);
            AIEventProjection.ProjectDeath(log, death.Dead, death.Killer, Time.fixedTime, ref subjects);
        }

        private void OnStatus((int targetHash, StatusEffectId effectId) applied)
        {
            if (_saves.IsApplyingLoad || !GameManager.Actors.TryGet(applied.targetHash, out ActorRef owner)
                || !TryGetLog(owner, out AIEventLog log)) { return; }
            var subjects = default(CompanionTactics3D.EventSubjects);
            AIEventProjection.ProjectStatus(log, owner, Time.fixedTime, ref subjects);
            Get(owner).next = 0f;
        }

        internal void CopyThreat(ActorRef owner, AIObservationContext snapshot)
        {
            snapshot.SetDamageScoresAvailable();
            Get(owner).threat?.Copy(owner, snapshot);
        }

        internal void SetPhase(ActorRef owner, AIMode[] modes, TacticalAttack3D[] attacks,
            ModeTransitionRule[] transitions = null)
        {
            Brain brain = Get(owner);
            brain.target = default;
            brain.next = 0f;
            brain.Observe(modes, transitions);
            brain.modes = modes is { Length: > 0 } ? modes : null;
            brain.attacks = attacks;
            brain.maxRange = 0f;
            if (attacks != null)
            {
                foreach (var choice in attacks)
                {
                    if (choice.attack != null && float.IsFinite(choice.range))
                    {
                        brain.maxRange = Mathf.Max(brain.maxRange, choice.range);
                    }
                }
            }
            brain.policy = brain.modes == null ? null : new AIObservedActionPolicy(modes, transitions);
            brain.chance ??= AIRuleChance.ForOwner(owner.Hash);
            brain.canSelect ??= brain.CanSelect;
            brain.SetDefault();
        }

        internal void EndPhase(ActorRef owner)
        {
            if (!_brains.TryGetValue(owner.Hash, out Brain brain) || brain.owner != owner) { return; }
            _brains.Remove(owner.Hash);
            brain.threat?.Dispose();
        }

        internal TacticalAttack3D AttackOf(ActorRef owner) =>
            _brains.TryGetValue(owner.Hash, out Brain brain) && brain.owner == owner ? brain.selected : default;

        internal bool ShouldObserve(ActorRef owner, Vector2 interval)
        {
            Brain brain = Get(owner);
            if (Time.fixedTime < brain.next) { return false; }
            brain.Schedule(brain.modes != null ? brain.interval : interval);
            return true;
        }

        internal ActorRef LastAttacker(ActorRef owner) => Get(owner).threat?.LastAttacker ?? default;

        internal void Choose(CharacterActor3D actor, CharacterBelong faction, EncounterObservation3D reports,
            float range, LayerMask layers, in AIMode mode, ref EncounterSighting3D sighting)
        {
            ActorRef owner = actor.Actor;
            Brain brain = Get(owner);
            if (brain.policy == null)
            {
                if (!(mode.targetRules is { Length: > 0 })) { return; }
                brain.Observe(new[] { mode });
                brain.policy = new AIObservedActionPolicy(mode);
                brain.chance = AIRuleChance.ForOwner(owner.Hash);
                brain.interval = mode.judgeInterval;
            }
            if (Time.fixedTime < brain.next && brain.target.IsValid
                && reports.TryChooseSighting(owner, brain.target, out var cached))
            {
                sighting = cached;
                return;
            }

            if (brain.modes != null && GameManager.Actions.IsPrimaryExecuting(owner.Hash))
            {
                // 行動の終了までモードと使用技を固定する。次の境界で改めて観測する。
                return;
            }
            _snapshot.BeginSnapshot(reports.Tick, Time.fixedTime);
            Capture(owner);
            foreach (var report in reports.KnownTargetsFor(faction))
            {
                if (!reports.CanUseReport(owner, report)
                    || !reports.HasDirectSight(owner, report.Target, range, layers)) { continue; }
                Capture(report.Target);
                _snapshot.SetTargetLineOfSight(owner, report.Target, true);
                _snapshot.SetStunRemaining(report.Target, reports.StunRemaining(report.Target));
            }
            ActorRef target = Decide(brain, sighting.Target, selectTarget: true);
            if (target.IsValid && reports.TryChooseSighting(owner, target, out var selected)) { sighting = selected; }
            brain.target = sighting.Target;
        }

        internal float SentryRange(ActorRef owner, float range) => Mathf.Max(Get(owner).maxRange, range);

        internal TacticalAttack3D ChooseSentry(CharacterActor3D actor, ActorRef primary, float range, LayerMask layers)
        {
            Brain brain = Get(actor.Actor);
            if (brain.modes == null) { return default; }
            if (!MultiLockTargeting3D.TryGetActor(primary, out var enemy)
                || !CompanionTactics3D.CanSee(actor, enemy, range, layers))
            {
                brain.selected = default;
                return default;
            }
            _snapshot.BeginSnapshot(++_sentryTick, Time.fixedTime);
            Capture(brain.owner);
            Capture(primary);
            _snapshot.SetTargetLineOfSight(brain.owner, primary, true);
            Decide(brain, primary, selectTarget: false);
            return brain.selected;
        }

        private ActorRef Decide(Brain brain, ActorRef primary, bool selectTarget)
        {
            ActorRef owner = brain.owner;
            _snapshot.CompleteActorCapture();
            CopyThreat(owner, _snapshot);
            if (brain.events != null) { _snapshot.SetEventLog(brain.events); }
            _snapshot.SetTargetRelationsAvailable();
            var hashes = _snapshot.ActorHashes;
            for (int i = 0; i < hashes.Count; i++)
            {
                int hash = hashes[i];
                if (!_snapshot.TryGetActorReference(hash, out ActorRef source)) { continue; }
                GameManager.Actions.Execution.CopyActiveAttackTargets(source, _targets);
                _snapshot.RecordTarget(source, _targets.Count > 0 ? _targets[0] : default);
            }
            bool action = brain.policy.TryDecide(_snapshot, owner, primary, selectTarget, brain.chance,
                out ActorRef target, out ActionSlot slot, brain.canSelect);
            if (brain.modes != null)
            {
                brain.selected = action ? brain.Resolve(slot) : default;
                brain.interval = brain.modes[brain.policy.CurrentModeIndex].judgeInterval;
            }
            brain.Schedule(brain.interval);
            return target;
        }

        private void Capture(ActorRef actor)
        {
            if (!GameManager.TryGetTargetSpatial(actor, out ActorPose3D pose, out _, out _)) { return; }
            var data = GameManager.Data;
            _snapshot.AddActor(AIActorObservation.CaptureFromSummary(actor, pose, data.GetResources(actor.Hash),
                data.GetVitalLimits(actor.Hash), data.GetActorCombatSummary(actor.Hash), data.GetFlags(actor.Hash)));
        }

        public void Dispose()
        {
            _events.OnDamageDealtEvent -= OnDamage;
            _events.OnCharacterDeathResolvedEvent -= OnDeath;
            _status.Dispose();
            _removed.Dispose();
            foreach (Brain brain in _brains.Values) { brain.threat?.Dispose(); }
            _brains.Clear();
        }
    }
}
