using System;
using Game.Core;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine.TestTools.Constraints;
using Is = NUnit.Framework.Is;

namespace Game.Tests.EditMode
{
    public sealed class NativeObservationLeaseTests
    {
        [BurstCompile(CompileSynchronously = true)]
        private struct ReadObservedHp : IObservedActorJob
        {
            public NativeArray<AIActorObservation>.ReadOnly Actors { get; set; }
            public NativeArray<int> totals;

            public void Execute()
            {
                for (int i = 0; i < Actors.Length; i++)
                {
                    AIActorObservation value = Actors[i];
                    if (value.actor.IsValid) { totals[0] += value.currentHp; }
                }
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        private struct ReadResourceHp : ICharacterResourceJob
        {
            public NativeArray<CharacterResources>.ReadOnly Resources { get; set; }
            public NativeArray<int> hp;

            public void Execute(int index) => hp[index] = Resources[index].currentHp;
        }

        [Test]
        public void ResourceJob_ReadsOnlyLiveRowsAndCompletesBeforeCompaction()
        {
            using GameManagerCore core = CreateWorld();
            SoACharaDataDic data = core.Data;
            using NativeArray<int> hp = new NativeArray<int>(2, Allocator.TempJob);
            ReadResourceHp job = new ReadResourceHp { hp = hp };
            data.RunResourceJob(job);
            Assert.AreEqual(20, hp[0]);
            Assert.AreEqual(30, hp[1]);
            core.UnregisterCharacter(12);
            data.GetResources(23).currentHp = 7;
            data.RunResourceJob(job);
            Assert.AreEqual(7, hp[0]);
            Assert.AreEqual(30, hp[1]);
            core.UnregisterCharacter(23);
            data.RunResourceJob(job);
            Assert.AreEqual(7, hp[0]);
            core.Dispose();
            Assert.Throws<ObjectDisposedException>(() => data.RunResourceJob(job));
        }

        [Test]
        public void Borrow_BlocksStructuralChangesBeforeRegistryOrSpatialMutation_AndRejectsExpiredReads()
        {
            using GameManagerCore core = CreateWorld();
            SoACharaDataDic data = core.Data;
            AIObservationTestCapture source = new AIObservationTestCapture(data, core.Actors);
            source.Capture(1, 0f);
            Assert.IsTrue(core.Actors.TryGet(12, out ActorRef removed));
            using SoACharaDataDic.ObservedActors rows = data.BorrowObservedActors(source.Observation, core.Actors);
            Assert.IsTrue(rows.TryGetByHash(12, out AIActorObservation first));
            Assert.AreEqual(removed, first.actor);
            Assert.Throws<InvalidOperationException>(() => data.Add(14, default, default, default, default));
            Assert.Throws<InvalidOperationException>(() => data.Add(12, default, default, default, default));
            Assert.Throws<InvalidOperationException>(() => data.Remove(12));
            Assert.Throws<InvalidOperationException>(() => core.UnregisterCharacter(12));
            Assert.IsTrue(core.Actors.IsCurrent(removed));
            Assert.IsTrue(core.Spatial.TryGetSlot(removed, out _));
            Assert.IsTrue(rows.TryGetByHash(12, out _));
            rows.Dispose();
            core.UnregisterCharacter(12);
            Assert.IsTrue(data.TryGetValue(23, out int moved));
            Assert.AreEqual(0, moved);
            Assert.Throws<ObjectDisposedException>(() => rows.TryGetByHash(12, out _));
            Assert.Throws<ObjectDisposedException>(() => rows.Schedule(default(ReadObservedHp)));
        }

        [Test]
        public void Borrow_RejectsStaleGeneration_AndCompletesJobsBeforeReusingCopiedRows()
        {
            using GameManagerCore core = CreateWorld();
            AIObservationTestCapture source = new AIObservationTestCapture(core.Data, core.Actors);
            source.Capture(1, 0f);
            core.UnregisterCharacter(12);
            Register(core, 12, 100);
            using NativeArray<int> result = new NativeArray<int>(1, Allocator.TempJob);
            using SoACharaDataDic.ObservedActors rows = core.Data.BorrowObservedActors(source.Observation, core.Actors);
            Assert.IsTrue(UnsafeUtility.IsUnmanaged<AIActorObservation>());
            Assert.IsFalse(rows.TryGetByHash(12, out _));
            Assert.IsTrue(rows.TryGetByHash(23, out AIActorObservation survivor));
            Assert.AreEqual(30, survivor.currentHp);
            core.Data.GetResources(23).currentHp = 1;
            source.Capture(2, 0.02f);
            ReadObservedHp job = new ReadObservedHp { totals = result };
            SoACharaDataDic.ObservedActors copy = rows;
            rows.Schedule(job);
            copy.Schedule(job);
            rows.Dispose();
            Assert.AreEqual(60, result[0]);
            Assert.IsTrue(core.Data.TryGetValue(23, out _));
            using SoACharaDataDic.ObservedActors replacement = core.Data.BorrowObservedActors(source.Observation, core.Actors);
            copy.Dispose();
            Assert.IsTrue(replacement.TryGetByHash(12, out AIActorObservation latest));
            Assert.AreEqual(100, latest.currentHp);
            Assert.Throws<ObjectDisposedException>(() => rows.TryGetByHash(12, out _));
        }

        [Test]
        public void Dispose_CompletesOutstandingJobBeforeDisposingNativeData()
        {
            using GameManagerCore core = CreateWorld();
            SoACharaDataDic data = core.Data;
            AIObservationTestCapture source = new AIObservationTestCapture(data, core.Actors);
            source.Capture(1, 0f);
            using NativeArray<int> result = new NativeArray<int>(1, Allocator.TempJob);
            using SoACharaDataDic.ObservedActors rows = data.BorrowObservedActors(source.Observation, core.Actors);
            rows.Schedule(new ReadObservedHp { totals = result });
            core.Dispose();
            Assert.AreEqual(50, result[0]);
            Assert.Throws<ObjectDisposedException>(() => rows.TryGetByHash(12, out _));
            Assert.Throws<ObjectDisposedException>(() => data.BorrowObservedActors(source.Observation, core.Actors));
            Assert.Throws<ObjectDisposedException>(() => data.GetResources(12));
            Assert.Throws<ObjectDisposedException>(() => data.GetCharacterResourcesByIndex(0));
            Assert.Throws<ObjectDisposedException>(() => data.TryGetValue(12, out _));
            Assert.Throws<ObjectDisposedException>(() => data.GetPlanarPosition(12));
            Assert.Throws<ObjectDisposedException>(() => _ = data.Count);
            Assert.Throws<ObjectDisposedException>(() => _ = data.MaxCapacity);
        }

        [Test]
        public void Borrow_ReusesStorageWithoutAllocating_AndStaleDisposeCannotReleaseNextLease()
        {
            using GameManagerCore core = CreateWorld();
            SoACharaDataDic data = core.Data;
            AIObservationTestCapture source = new AIObservationTestCapture(data, core.Actors);
            source.Capture(1, 0f);
            SoACharaDataDic.ObservedActors first = data.BorrowObservedActors(source.Observation, core.Actors);
            first.Dispose();

            Assert.That(() =>
            {
                for (int i = 0; i < 64; i++)
                {
                    using SoACharaDataDic.ObservedActors rows = data.BorrowObservedActors(source.Observation, core.Actors);
                }
            }, Is.Not.AllocatingGCMemory());

            core.UnregisterCharacter(12);
            Register(core, 12, 100);
            using SoACharaDataDic.ObservedActors next = data.BorrowObservedActors(source.Observation, core.Actors);
            first.Dispose();
            Assert.Throws<InvalidOperationException>(() => data.EnsureCanChangeStructure());
            Assert.IsFalse(next.TryGetByHash(12, out _));
            Assert.IsTrue(next.TryGetByHash(23, out _));
        }

        [Test]
        public void Borrow_GrowsFromEmptyAndClearsUnobservedRowsWhenReusingStorage()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(3);
            AIObservationTestCapture source = new AIObservationTestCapture(core.Data, core.Actors);
            source.Capture(1, 0f);
            using NativeArray<int> result = new NativeArray<int>(1, Allocator.TempJob);
            ReadObservedHp job = new ReadObservedHp { totals = result };
            using (SoACharaDataDic.ObservedActors empty = core.Data.BorrowObservedActors(source.Observation, core.Actors))
            {
                empty.Schedule(job);
            }
            Assert.AreEqual(0, result[0]);

            Register(core, 12, 20);
            Register(core, 23, 30);
            AIObservationTestCapture visible = new AIObservationTestCapture(core.Data, core.Actors);
            visible.Capture(2, 0.02f);
            using (SoACharaDataDic.ObservedActors full = core.Data.BorrowObservedActors(visible.Observation, core.Actors))
            {
                full.Schedule(job);
            }
            Assert.AreEqual(50, result[0]);
            using (SoACharaDataDic.ObservedActors hidden = core.Data.BorrowObservedActors(source.Observation, core.Actors))
            {
                Assert.IsFalse(hidden.TryGetByHash(12, out _));
                hidden.Schedule(job);
            }
            Assert.AreEqual(50, result[0]);
        }

        [Test]
        public void Capacity_SmallEnoughStorageAcceptsMoreThanTenThousandRows()
        {
            using SoACharaDataDic data = new SoACharaDataDic(16384);
            Assert.AreEqual(16384, data.MaxCapacity);
            TestContext.WriteLine($"16384 rows require {SoACharaDataDic.GetRequiredBytes(16384)} bytes.");
            data.Add(71, default, default, default, default);
            Assert.IsTrue(data.TryGetValue(71, out _));
        }

        [Test]
        public void Capacity_AcceptsExactBytesAndReportsRequiredAndLimitBeforeAllocating()
        {
            const int count = 17;
            long required = SoACharaDataDic.GetRequiredBytes(count);
            using SoACharaDataDic data = new SoACharaDataDic(count, Allocator.Persistent, required);
            Assert.AreEqual(count, data.MaxCapacity);
            ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                using SoACharaDataDic rejected = new SoACharaDataDic(count, Allocator.Persistent, required - 1);
            });
            Assert.That(error.Message, Does.Contain($"{required} bytes").And.Contain($"{required - 1} bytes"));
            Assert.That(SoACharaDataDic.GetRequiredBytes(int.MaxValue), Is.GreaterThan((long)int.MaxValue));
        }

        [Test]
        public void Capacity_DefaultBudgetAcceptsLastFittingRowAndRejectsNext()
        {
            int lower = 1;
            int upper = int.MaxValue;
            while (upper - lower > 1)
            {
                int candidate = lower + (upper - lower) / 2;
                if (SoACharaDataDic.GetRequiredBytes(candidate) <= SoACharaDataDic.DefaultMaxAllocationBytes)
                {
                    lower = candidate;
                }
                else { upper = candidate; }
            }
            TestContext.WriteLine($"Limit {SoACharaDataDic.DefaultMaxAllocationBytes} bytes, {lower} rows fit, {upper} exceed.");
            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                using SoACharaDataDic rejected = new SoACharaDataDic(upper);
            });
            using SoACharaDataDic accepted = new SoACharaDataDic(lower);
            Assert.AreEqual(lower, accepted.MaxCapacity);
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(int.MaxValue)]
        public void Capacity_RejectsOutOfRangeBeforeNativeAllocation(int invalid)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                using SoACharaDataDic data = new SoACharaDataDic(invalid);
            });
        }

        private static GameManagerCore CreateWorld()
        {
            GameManagerCore core = new GameManagerCore();
            core.Initialize(3);
            Register(core, 12, 20);
            Register(core, 23, 30);
            return core;
        }

        private static void Register(GameManagerCore core, int hash, int hp)
            => core.RegisterCharacter(hash, new CharacterVitals { currentHp = hp, maxHp = hp },
                default, default, default);
    }
}
