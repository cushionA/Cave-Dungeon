using System;
using Game.Core;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Game.Tests.EditMode
{
    public sealed class NativeObservationLeaseTests
    {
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
        public void Borrow_RejectsStaleGeneration_AndCompletesJobsBeforeReleasingCopiedRows()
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
            rows.Schedule(job);
            rows.Schedule(job);
            rows.Dispose();
            Assert.AreEqual(60, result[0]);
            Assert.IsTrue(core.Data.TryGetValue(23, out _));
            using SoACharaDataDic.ObservedActors replacement = core.Data.BorrowObservedActors(source.Observation, core.Actors);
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

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(10001)]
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
