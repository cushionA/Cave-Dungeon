using System;
using System.Diagnostics;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using NUnit.Framework;
using Unity.PerformanceTesting;
using R3;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// パフォーマンスベースラインベンチマーク。
    /// SoAアクセス、GameEventsのR3 Subject発火、基本操作の性能を計測。
    /// </summary>
    public class Performance_BaselineBenchmarks
    {
        [Test, Performance]
        public void SoADataAccess_100Characters_ZeroAlloc()
        {
            SoACharaDataDic dic = new SoACharaDataDic(128);
            int[] hashes = new int[100];

            // 100キャラ登録
            for (int i = 0; i < 100; i++)
            {
                hashes[i] = i + 1;
                CharacterVitals vitals = new CharacterVitals { currentHp = 100, maxHp = 100 };
                CombatStats combat = new CombatStats();
                CharacterFlags flags = new CharacterFlags();
                MoveParams move = new MoveParams();
                dic.Add(hashes[i], vitals, combat, flags, move);
            }

            Measure.Method(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    dic.GetVitals(hashes[i]);
                }
            })
            .WarmupCount(5)
            .MeasurementCount(20)
            .IterationsPerMeasurement(100)
            .GC()
            .Run();

            dic.Dispose();
        }

        // 旧2DのBurst一括判断（AIDecisionSystem）との比較は #271 で撤去した。
        [Test, Performance]
        public void AIJudgment_100Characters_SynchronousManagedTick()
        {
            using (GameManagerCore core = new GameManagerCore())
            {
                core.Initialize(128);
                SoACharaDataDic data = core.Data;
                System.Collections.Generic.List<int> candidates = new System.Collections.Generic.List<int>(100);
                JudgmentLoop[] loops = new JudgmentLoop[100];
                long tick = 0;
                AIMode mode = new AIMode
                {
                    targetRules = new[] { new AIRule { probability = 100, actionIndex = 0 } },
                    targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.Distance } },
                    actionRules = Array.Empty<AIRule>(),
                    actions = Array.Empty<ActionSlot>(),
                    defaultActionIndex = -1,
                    judgeInterval = UnityEngine.Vector2.zero
                };
                for (int i = 0; i < loops.Length; i++)
                {
                    int hash = i + 1;
                    core.RegisterCharacter(hash, new CharacterVitals
                    {
                        currentHp = 100, maxHp = 100
                    }, default, default, default);
                    candidates.Add(hash);
                    loops[i] = new JudgmentLoop(new ActionExecutor(), data, hash);
                    loops[i].SetMode(mode);
                }
                AIObservationTestCapture observations = new AIObservationTestCapture(data, core.Actors);

                Measure.Method(() =>
                {
                    PrepareObservation();
                    for (int i = 0; i < loops.Length; i++)
                    {
                        loops[i].Tick(0.02f, candidates, 0f);
                    }
                })
                .SampleGroup("Synchronous")
                .WarmupCount(5)
                .MeasurementCount(20)
                .IterationsPerMeasurement(10)
                .GC()
                .Run();

                int expectedTarget = loops[0].CurrentTargetHash;
                Assert.AreEqual(2, expectedTarget);
                for (int i = 0; i < loops.Length; i++) { loops[i].Dispose(); }

                void PrepareObservation()
                {
                    observations.Capture(++tick, 0f);
                    for (int i = 0; i < loops.Length; i++)
                    {
                        loops[i].UseObservation(observations.Observation, observations.Targets);
                    }
                }
            }
        }

        private struct DistanceWorld : IAIReadWorld, IAICandidates, IAIProgram
        {
            [ReadOnly] public NativeArray<AIActorObservation> actors;
            [ReadOnly] public NativeArray<int> hashes;
            [ReadOnly] public NativeArray<AIRuleRange> rules;
            [ReadOnly] public NativeArray<AICondition> conditions;
            public AITargetSelect select;
            public AIProgramRanges ranges;

            public AIProgramRanges Ranges => ranges;
            public AIRuleRange GetRule(int index) => rules[index];
            public AICondition GetCondition(int index) => conditions[index];
            public AITargetSelect GetTargetSelect(int index)
            {
                var value = select;
                value.isDescending = index == 1;
                return value;
            }
            public bool CanSelectAction(int index, int targetHash) => false;
            public bool PassesChance(byte probability) => probability == 100;
            public int Count => hashes.Length;
            public int ActorCount => actors.Length;
            public int HashAt(int index) => index + 1;
            public bool TryGetHash(int index, out int hash) { hash = hashes[index]; return true; }
            public bool TrySelectBySight(in AITargetSelect rule, int owner, out int target) { target = 0; return false; }
            public bool TryGetActor(int hash, out AIActorCandidate actor)
            {
                actor = default;
                if ((uint)(hash - 1) >= (uint)actors.Length) { return false; }
                AIActorObservation value = actors[hash - 1];
                actor = new AIActorCandidate(new AIActorIdentity(value), value.lockedByPlayer);
                return true;
            }

            public bool TryGetCandidate(int hash, out AIActorCandidate actor) => TryGetActor(hash, out actor);
            public bool ConfirmSight(in AIActorCandidate actor) => true;
            public AIActorVitals ReadVitals(in AIActorCandidate actor) => new(actors[actor.actor.Hash - 1]);
            public AIActorCombat ReadCombat(in AIActorCandidate actor) => new(actors[actor.actor.Hash - 1]);

            // 距離と自分のHPだけを使う。記録していない事実は不明のまま返す。
            public ActorRef ProtectedPlayer => default;
            public bool TryGetTargetOf(ActorRef actor, out ActorRef target) { target = default; return false; }
            public bool TryGetStunRemaining(ActorRef actor, out float value) { value = 0; return false; }
            public bool TryGetNearbyHostileProjectileCount(ActorRef owner, out int count) { count = 0; return false; }
            public bool TryGetTargetLineOfSight(ActorRef owner, ActorRef target, out bool value) { value = false; return false; }
            public bool TryGetDamageScore(int owner, int source, out float value) { value = 0; return false; }
            public bool TryGetTargetingCount(int target, out int count) { count = 0; return false; }
            public bool TryGetLastAttacker(int owner, out ActorRef actor) { actor = default; return false; }
            public bool TryCountEvents(int owner, in AIEventQuery query, out int count) { count = 0; return false; }
        }

        [BurstCompile(CompileSynchronously = true)]
        private struct DistanceJob : IJobParallelFor
        {
            public DistanceWorld world;
            [WriteOnly] public NativeArray<AIDecisionResult> results;
            [WriteOnly] public NativeArray<int> compiled;

            [BurstDiscard]
            private static void Managed(ref int value) => value = 0;

            public void Execute(int index)
            {
                if (index == 0)
                {
                    int burst = 1;
                    Managed(ref burst);
                    compiled[index] = burst;
                }
                results[index] = AIQueryKernel.Decide(index + 1, 0, true, false, ref world, ref world, ref world);
            }
        }

        [TestCase(4, 4, 1), TestCase(40, 12, 1), TestCase(40, 40, 1), TestCase(40, 40, 8)]
        [TestCase(100, 20, 8), TestCase(100, 100, 1), TestCase(100, 100, 8), Performance]
        public void AIJudgment_DistanceBatch(int actors, int candidates, int ruleCount)
        {
            using var core = new GameManagerCore();
            core.Initialize(128);
            int[] hashes = new int[candidates];
            ActorRef[] refs = new ActorRef[actors];
            for (int i = 0; i < actors; i++)
            {
                int hash = i + 1;
                core.RegisterCharacter(hash, new CharacterVitals { currentHp = 80, maxHp = 100 }, default, default, default);
                TestCharacterSpatial.Place(core, hash, new UnityEngine.Vector2(i % 10, i / 10));
                Assert.IsTrue(core.Actors.TryGet(hash, out refs[i]));
                if (i < candidates) { hashes[i] = hash; }
            }
            var rules = new AIRule[ruleCount];
            for (int i = 0; i < rules.Length; i++)
            {
                var condition = new AICondition
                {
                    filter = new TargetFilter { includeSelf = true }, conditionType = AIConditionType.HpRatio,
                    compareOp = CompareOp.Less, operandA = i == rules.Length - 1 ? 90 : 10,
                };
                rules[i] = new AIRule { probability = 100, actionIndex = i == rules.Length - 1 ? 0 : 1,
                    conditions = new[] { condition } };
            }
            var mode = new AICompiledMode(new AIMode
            {
                targetRules = rules, targetSelects = new[]
                {
                    new AITargetSelect { sortKey = TargetSortKey.Distance },
                    new AITargetSelect { sortKey = TargetSortKey.Distance, isDescending = true },
                },
                actionRules = Array.Empty<AIRule>(), actions = Array.Empty<ActionSlot>(), defaultActionIndex = -1,
            });
            var source = new AIObservationTestCapture(core.Data, core.Actors);
            var world = new AIManagedWorld { observation = source.Observation };
            var pool = new AIManagedCandidates { hashes = hashes, observation = source.Observation };
            var program = new AIManagedProgram { mode = mode, chance = new AIRuleChance(1) };
            var managed = new AIDecisionResult[actors];
            using var rows = new NativeArray<AIActorObservation>(actors, Allocator.Persistent);
            using var ids = new NativeArray<int>(candidates, Allocator.Persistent);
            using var ranges = new NativeArray<AIRuleRange>(mode.rules, Allocator.Persistent);
            using var conditions = new NativeArray<AICondition>(mode.conditions, Allocator.Persistent);
            using var results = new NativeArray<AIDecisionResult>(actors, Allocator.Persistent);
            using var compiled = new NativeArray<int>(1, Allocator.Persistent);
            var job = new DistanceJob
            {
                world = new DistanceWorld { actors = rows, hashes = ids, rules = ranges, conditions = conditions,
                    select = mode.selects[0], ranges = mode.ranges },
                results = results, compiled = compiled,
            };
            long tick = 0;
            Capture();
            Copy();
            Sync();
            Batch();
            Check();
            string prefix = compiled[0] != 0 ? "Burst" : "ManagedJob";
            Probe("Observe", Capture);
            Probe("Copy", Copy);
            Probe("SyncDecision", Sync);
            Probe("Job.Run", () => job.Run(actors));
            Probe(prefix + ".ScheduleComplete", Batch);
            for (int sample = 0; sample < 20; sample++)
            {
                long schedule = 0, complete = 0;
                for (int i = 0; i < 10; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    JobHandle handle = job.Schedule(actors, 8);
                    long submitted = Stopwatch.GetTimestamp();
                    handle.Complete();
                    schedule += submitted - start;
                    complete += Stopwatch.GetTimestamp() - submitted;
                }
                Measure.Custom(new SampleGroup(prefix + ".Schedule"), schedule * 1000.0 / Stopwatch.Frequency);
                Measure.Custom(new SampleGroup(prefix + ".Complete"), complete * 1000.0 / Stopwatch.Frequency);
            }
            Probe("ApplySync", ApplySync);
            Probe("ApplyJob", ApplyJob);
            Probe("Managed.Total", () => { Capture(); Sync(); ApplySync(); });
            Probe(prefix + ".Total", () => { Capture(); Copy(); Batch(); ApplyJob(); });
            Sync();
            Check();

            void Probe(string name, Action run) => Measure.Method(run).SampleGroup(name)
                .WarmupCount(4).MeasurementCount(20).IterationsPerMeasurement(10).GC().Run();

            void Capture() => source.Capture(++tick, 0f);
            void Copy()
            {
                job.world.hashes.CopyFrom(hashes);
                for (int i = 0; i < actors; i++)
                {
                    source.Observation.TryGetActor(i + 1, out var row);
                    job.world.actors[i] = row;
                }
            }

            void Sync()
            {
                for (int i = 0; i < actors; i++)
                    managed[i] = AIQueryKernel.Decide(i + 1, 0, true, false, ref world, ref program, ref pool);
            }
            void Batch() => job.Schedule(actors, 8).Complete();
            void ApplySync()
            {
                for (int i = 0; i < actors; i++) source.Targets.SetTarget(refs[i], refs[managed[i].targetHash - 1]);
            }
            void ApplyJob()
            {
                for (int i = 0; i < actors; i++) source.Targets.SetTarget(refs[i], refs[results[i].targetHash - 1]);
            }
            void Check()
            {
                for (int i = 0; i < actors; i++)
                {
                    int nearest = 0;
                    int distance = int.MaxValue;
                    for (int j = 0; j < candidates; j++)
                    {
                        int dx = i % 10 - j % 10, dz = i / 10 - j / 10;
                        int squared = dx * dx + dz * dz;
                        if (i == j || squared >= distance) { continue; }
                        distance = squared;
                        nearest = j + 1;
                    }
                    Assert.AreEqual(nearest, managed[i].targetHash);
                    Assert.AreEqual(0, managed[i].targetSelectIndex);
                    Assert.AreEqual(managed[i].targetHash, results[i].targetHash);
                    Assert.AreEqual(managed[i].targetSelectIndex, results[i].targetSelectIndex);
                    Assert.AreEqual(managed[i].actionIndex, results[i].actionIndex);
                }
            }
        }

        [Test, Performance]
        public void R3Subject_Fire_10Subscribers()
        {
            Subject<int> subject = new Subject<int>();
            int count = 0;

            // 10個の購読者を登録
            IDisposable[] subs = new System.IDisposable[10];
            for (int i = 0; i < 10; i++)
            {
                subs[i] = subject.Subscribe(v => count += v);
            }

            Measure.Method(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    subject.OnNext(1);
                }
            })
            .WarmupCount(5)
            .MeasurementCount(20)
            .IterationsPerMeasurement(100)
            .GC()
            .Run();

            foreach (System.IDisposable sub in subs)
            {
                sub.Dispose();
            }
            subject.Dispose();
        }

        [Test, Performance]
        public void GameEvents_FireDamageDealt_WithSubscriber()
        {
            GameEvents events = new GameEvents();
            int hitCount = 0;

            IDisposable sub = events.OnDamageDealt.Subscribe(e => hitCount++);

            DamageResult result = new DamageResult { totalDamage = 10 };

            Measure.Method(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    events.FireDamageDealt(result, 1, 2);
                }
            })
            .WarmupCount(5)
            .MeasurementCount(20)
            .IterationsPerMeasurement(100)
            .GC()
            .Run();

            sub.Dispose();
            events.Dispose();
        }

        [Test, Performance]
        public void GameManagerCore_RegisterUnregister_100Characters()
        {
            GameManagerCore core = new GameManagerCore();
            core.Initialize(128);

            Measure.Method(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    int hash = 10000 + i;
                    CharacterVitals vitals = new CharacterVitals { currentHp = 100, maxHp = 100 };
                    CombatStats combat = new CombatStats();
                    CharacterFlags flags = new CharacterFlags();
                    MoveParams move = new MoveParams();
                    core.RegisterCharacter(hash, vitals, combat, flags, move);
                }

                for (int i = 0; i < 100; i++)
                {
                    core.UnregisterCharacter(10000 + i);
                }
            })
            .WarmupCount(3)
            .MeasurementCount(10)
            .IterationsPerMeasurement(10)
            .GC()
            .Run();

            core.Dispose();
        }
    }
}
