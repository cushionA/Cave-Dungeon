using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public class StatusEffectStoreBoundaryTests
    {
        private static StatusEffectInfo Info()
            => new StatusEffectInfo
            {
                effect = StatusEffectId.Poison, duration = 1f, accumulateValue = 100f,
                tickDamage = 1f, tickInterval = 1f, modifier = 0.25f,
            };

        [TestCase(false, 1, 6f)]
        [TestCase(false, 300, 0.02f)]
        [TestCase(true, 1, 6f)]
        [TestCase(true, 300, 0.02f)]
        public void Buildup_DecaysOncePerTargetAndEffectAcrossSources(bool all, int steps, float step)
        {
            StatusEffectStore store = new StatusEffectStore(1);
            StatusEffectInfo info = Info();
            info.accumulateValue = 30f;
            store.Accumulate(20, info, 0f, 1);
            store.Accumulate(21, info, 0f, 1);
            store.Accumulate(20, info, 0.5f, 2);
            List<StatusEffectTick> ticks = new();
            for (int i = 0; i < steps; ++i)
            {
                if (all) { store.TickAll(step, ticks); }
                else { Assert.AreEqual(0, store.Tick(20, step)); }
            }
            Assert.IsEmpty(ticks);
            Assert.AreEqual(25f, store.GetAccumulation(20, info.effect));
            Assert.AreEqual(all ? 10f : 30f, store.GetAccumulation(21, info.effect));
            info.accumulateValue = 75f;
            Assert.IsTrue(store.Accumulate(20, info, 0f, 3));
            Assert.AreEqual(3, store.GetActiveEffect(20, 0).sourceHash);
            store.Tick(21, 10f);
            Assert.AreEqual(0f, store.GetAccumulation(21, info.effect));
            Assert.AreEqual(1, store.Count);
            Assert.AreEqual(1, store.Tick(20, 1f));
        }

        [Test]
        public void Buildup_OnlyPositiveInputRestartsGraceAndClearResetsTime()
        {
            StatusEffectStore store = new();
            StatusEffectInfo info = Info();
            info.accumulateValue = 5f;
            store.Accumulate(20, info, 0f, 1);
            store.Tick(20, 2f);
            store.Accumulate(20, info, 0f, 2);
            store.Tick(20, 4.99f);
            Assert.AreEqual(10f, store.GetAccumulation(20, info.effect));
            store.Accumulate(20, info, 1f, 1);
            store.Tick(20, 0.01f);
            Assert.AreEqual(0, store.Count);
            store.Accumulate(20, info, 0f, 1);
            store.Tick(20, 4.99f);
            store.ClearAll(20);
            store.Accumulate(20, info, 0f, 1);
            store.Tick(20, 0.02f);
            Assert.AreEqual(5f, store.GetAccumulation(20, info.effect));
        }

        [Test]
        public void Buildup_ActivePulsesAndPendingBuildupHaveIndependentLifetimes()
        {
            StatusEffectStore store = new();
            StatusEffectInfo info = Info();
            info.accumulateValue = 20f;
            store.Apply(20, info, 1);
            store.Accumulate(20, info, 0f, 1);
            Assert.AreEqual(1, store.Tick(20, 1f));
            Assert.AreEqual(0, store.ActiveCount);
            Assert.AreEqual(20f, store.GetAccumulation(20, info.effect));
            Assert.AreEqual(0, store.Tick(20, 5f));
            Assert.AreEqual(0, store.Count);
        }

        [TestCase(0.5f, 4, 8)]
        [TestCase(0.75f, 2, 6)]
        [TestCase(1.5f, 2, 12)]
        [TestCase(1f, 4, 16)]
        [TestCase(0.5f, 1, 2)]
        [TestCase(0f, 4, 0)]
        public void CombatBoundary_PoisonCarriesFractionsPerSourceAcrossPulses(
            float damage, int stacks, int expected)
        {
            StatusEffectInfo info = Info();
            info.duration = 2f;
            info.tickInterval = 0.5f;
            info.tickDamage = damage;
            info.maxStack = 4;
            StatusEffectStore coarse = new StatusEffectStore();
            StatusEffectStore fine = new StatusEffectStore();
            for (int i = 0; i < stacks; i++)
            {
                Assert.IsTrue(coarse.Apply(20, info, 1));
                Assert.IsTrue(fine.Apply(20, info, 1));
            }
            Assert.AreEqual(expected, coarse.Tick(20, 2f));
            List<StatusEffectTick> ticks = new List<StatusEffectTick>();
            int total = 0;
            for (int i = 1; i <= 100; i++)
            {
                fine.TickAll(0.02f, ticks);
                foreach (StatusEffectTick tick in ticks) { total += tick.damage; }
                Assert.AreEqual((int)(i / 25 * damage * stacks), total, $"step {i}");
            }
            Assert.AreEqual(expected, total);
            Assert.AreEqual(0, fine.Count);
        }

        [Test]
        public void CombatBoundary_PoisonDoesNotShareRemainderBetweenSourcesOrLifetimes()
        {
            StatusEffectInfo info = Info();
            info.tickDamage = 0.5f;
            info.duration = 2f;
            StatusEffectStore store = new StatusEffectStore();
            store.Apply(20, info, 1);
            store.Apply(20, info, 2);
            Assert.AreEqual(0, store.Tick(20, 1f));
            store.Apply(20, info, 1);
            Assert.AreEqual(2, store.Tick(20, 1f));
            Assert.AreEqual(0, store.Tick(20, 1f));
            store.Apply(20, info, 1);
            Assert.AreEqual(0, store.Tick(20, 1f));
        }

        [Test]
        public void CombatBoundary_DecimalPoisonResolvesInOrderOfFirstDamagingPulse()
        {
            StatusEffectStore store = new StatusEffectStore(1);
            StatusEffectInfo info = Info();
            info.tickInterval = 0.1f;
            info.tickDamage = 0.1f;
            store.Apply(20, info, 1);
            Assert.AreEqual(0.1f, store.GetActiveEffect(0).tickDamage);
            info.tickInterval = 0.75f;
            info.tickDamage = 1f;
            store.Apply(20, info, 2);
            List<StatusEffectTick> ticks = new List<StatusEffectTick>();
            store.TickAll(1f, ticks);
            Assert.AreEqual(2, ticks.Count);
            Assert.AreEqual(2, ticks[0].sourceHash);
            Assert.AreEqual(1, ticks[1].sourceHash);
            Assert.AreEqual(1, ticks[1].damage);
        }

        [TestCase(false, 1, 10f)]
        [TestCase(true, 1, 10f)]
        [TestCase(false, 500, 0.02f)]
        [TestCase(true, 500, 0.02f)]
        [TestCase(false, 100, 0.1f)]
        [TestCase(true, 100, 0.1f)]
        public void Poison_DurationAndFinalPulseAreIndependentOfPartition(bool all, int steps, float step)
        {
            StatusEffectStore store = new StatusEffectStore();
            StatusEffectInfo info = Info();
            info.duration = 10f;
            info.tickInterval = 2f;
            info.tickDamage = 5f;
            Assert.IsTrue(store.Apply(20, info));
            List<StatusEffectTick> ticks = new List<StatusEffectTick>();
            int total = 0;
            for (int i = 1; i <= steps; i++)
            {
                if (all)
                {
                    store.TickAll(step, ticks);
                    foreach (StatusEffectTick tick in ticks) { total += tick.damage; }
                }
                else { total += store.Tick(20, step); }
                Assert.AreEqual(5 * (i * 5 / steps), total, $"step {i}");
                Assert.AreEqual(i < steps, store.IsActive(20, info.effect));
            }
            Assert.AreEqual(0, store.Tick(20, 2f));
        }

        [TestCase(10f, 1)]
        [TestCase(0.02f, 500)]
        [TestCase(0.016666668f, 600)]
        public void Poison_ManyDecimalPeriodsStillIncludeTheFinalPulse(float dt, int count)
        {
            StatusEffectStore store = new StatusEffectStore();
            StatusEffectInfo info = Info();
            info.duration = 10f;
            info.tickInterval = 0.1f;
            store.Apply(20, info);
            int total = 0;
            for (int i = 0; i < count; i++) { total += store.Tick(20, dt); }
            Assert.AreEqual(100, total);
            Assert.AreEqual(0, store.Count);
        }

        [Test]
        public void TickAll_VeryFrequentDamageIsSaturatedAndAggregatedOncePerRow()
        {
            StatusEffectStore store = new StatusEffectStore();
            StatusEffectInfo info = Info();
            info.tickInterval = 1e-12f;
            store.Apply(20, info);
            List<StatusEffectTick> ticks = new List<StatusEffectTick>();
            store.TickAll(1f, ticks);
            Assert.AreEqual(1, ticks.Count);
            Assert.AreEqual(int.MaxValue, ticks[0].damage);
        }

        [TestCase(1f, 11)]
        [TestCase(0.25f, 12)]
        public void TickAll_EarliestPulseThenOnsetOrderIsStableAcrossRemoval(float secondInterval, int expectedFirst)
        {
            StatusEffectStore store = new StatusEffectStore();
            StatusEffectInfo info = Info();
            store.Apply(99, info);
            store.Apply(20, info, 11);
            info.tickInterval = secondInterval;
            store.Apply(20, info, 12);
            store.ClearAll(99);
            List<StatusEffectTick> ticks = new List<StatusEffectTick>();
            store.TickAll(1f, ticks);
            Assert.AreEqual(2, ticks.Count);
            Assert.AreEqual(expectedFirst, ticks[0].sourceHash);
            Assert.AreEqual(1 + (int)(1f / secondInterval), ticks[0].damage + ticks[1].damage);
        }

        [TestCase(0.1f, 1)]
        [TestCase(0.025f, 4)]
        [TestCase(0.02f, 5)]
        public void TickAll_SimultaneousPulsesWithDifferentOnsets_KeepOnsetOrder(float step, int count)
        {
            StatusEffectStore store = new StatusEffectStore();
            StatusEffectInfo info = Info();
            info.tickInterval = 0.2f;
            store.Apply(20, info, 11);
            List<StatusEffectTick> ticks = new List<StatusEffectTick>();
            for (int i = 0; i < count; i++) { store.TickAll(step, ticks); }
            Assert.AreEqual(0, ticks.Count);

            info.tickInterval = 0.1f;
            store.Apply(20, info, 12);
            for (int i = 0; i < count; i++) { store.TickAll(step, ticks); }
            Assert.AreEqual(2, ticks.Count);
            Assert.AreEqual(11, ticks[0].sourceHash);
            Assert.AreEqual(12, ticks[1].sourceHash);
        }

        [TestCase(false, 0.9f)]
        [TestCase(true, 0.9f)]
        [TestCase(false, 2f)]
        [TestCase(true, 2f)]
        public void Poison_DecimalMultipleIncludesThirdPulseOnlyAtBoundary(bool all, float duration)
        {
            StatusEffectInfo info = Info();
            info.duration = duration;
            info.tickInterval = 0.3f;
            info.tickDamage = 5f;
            List<StatusEffectTick> ticks = new List<StatusEffectTick>();
            int Advance(StatusEffectStore store, float dt)
            {
                if (!all) { return store.Tick(20, dt); }
                store.TickAll(dt, ticks);
                return ticks.Count == 0 ? 0 : ticks[0].damage;
            }

            foreach ((float step, int count) in new[] { (0.9f, 1), (0.3f, 3), (0.02f, 45) })
            {
                StatusEffectStore store = new StatusEffectStore();
                Assert.IsTrue(store.Apply(20, info));
                int total = 0;
                for (int i = 0; i < count; i++) { total += Advance(store, step); }
                Assert.AreEqual(15, total, $"step {step}");
                Assert.AreEqual(duration > 0.9f, store.IsActive(20, info.effect));
                total += Advance(store, 1.1f);
                Assert.AreEqual(duration > 0.9f ? 30 : 15, total);
                Assert.AreEqual(0, store.Count);
            }

            StatusEffectStore split = new StatusEffectStore();
            Assert.IsTrue(split.Apply(20, info));
            const float before = 0.8999999f; // 0.9f の直前の float
            Assert.AreEqual(10, Advance(split, before));
            Assert.IsTrue(split.IsActive(20, info.effect));
            Assert.AreEqual(5, Advance(split, 0.9f - before));
            Assert.AreEqual(duration > 0.9f, split.IsActive(20, info.effect));
        }

        [Test]
        public void Poison_RepresentableTimeImmediatelyBeforeDeadlineDoesNotExpireOrTick()
        {
            StatusEffectStore store = new StatusEffectStore();
            store.Apply(20, Info());
            const float before = 0.99999994f;
            Assert.AreEqual(0, store.Tick(20, before));
            Assert.IsTrue(store.IsActive(20, StatusEffectId.Poison));
            Assert.AreEqual(1, store.Tick(20, 1f - before));
            Assert.AreEqual(0, store.Count);
        }

        [Test]
        public void Poison_RefreshScalesPartialPeriodAndOvershootIsClippedToExpiry()
        {
            StatusEffectStore store = new StatusEffectStore();
            StatusEffectInfo info = Info();
            info.duration = 2.5f;
            info.tickInterval = 2f;
            store.Apply(20, info);
            for (int i = 0; i < 50; i++) { Assert.AreEqual(0, store.Tick(20, 0.02f)); }
            info.tickInterval = 1f;
            store.Apply(20, info);
            Assert.AreEqual(0, store.Tick(20, 0.49999f));
            Assert.AreEqual(1, store.Tick(20, 0.00001f));
            Assert.AreEqual(2, store.Tick(20, 10f));
            Assert.AreEqual(0, store.Count);
        }

        [TestCase("duration", float.NaN)]
        [TestCase("duration", float.PositiveInfinity)]
        [TestCase("duration", float.NegativeInfinity)]
        [TestCase("accumulation", float.NaN)]
        [TestCase("accumulation", float.PositiveInfinity)]
        [TestCase("accumulation", float.NegativeInfinity)]
        [TestCase("damage", float.NaN)]
        [TestCase("damage", float.PositiveInfinity)]
        [TestCase("damage", float.NegativeInfinity)]
        [TestCase("interval", float.NaN)]
        [TestCase("interval", float.PositiveInfinity)]
        [TestCase("interval", float.NegativeInfinity)]
        [TestCase("modifier", float.NaN)]
        [TestCase("modifier", float.PositiveInfinity)]
        [TestCase("modifier", float.NegativeInfinity)]
        public void StatusStore_NonFiniteInfo_RejectsBeforeRowsAndNotifications(string field, float value)
        {
            StatusEffectStore store = new StatusEffectStore();
            StatusEffectInfo info = Info();
            switch (field)
            {
                case "duration": info.duration = value; break;
                case "accumulation": info.accumulateValue = value; break;
                case "damage": info.tickDamage = value; break;
                case "interval": info.tickInterval = value; break;
                case "modifier": info.modifier = value; break;
                default: Assert.Fail("Unknown fixture field."); break;
            }
            int changes = 0;
            store.Changed += (hash, effect, kind) => changes++;

            Assert.IsFalse(store.Apply(20, info, 10));
            Assert.IsFalse(store.Accumulate(20, info, 0f, 10));
            Assert.IsFalse(store.Apply(new ActorRef(20, 2), info, default(StatusEffectDefense), new ActorRef(10, 1)));
            Assert.IsFalse(store.Accumulate(new ActorRef(20, 2), info, default(StatusEffectDefense), new ActorRef(10, 1)));

            Assert.AreEqual(0, store.Count);
            Assert.AreEqual(0, store.ActiveCount);
            Assert.AreEqual(0, changes);
            Assert.AreEqual(0f, store.GetAccumulation(20, info.effect));
        }

        [Test]
        public void StatusStore_FiniteNegativeValues_PreserveClampsAndIntervalFallback()
        {
            StatusEffectStore store = new StatusEffectStore();
            StatusEffectInfo info = Info();
            info.accumulateValue = -5f;
            info.tickDamage = -5f;
            info.tickInterval = -2f;
            info.modifier = -1f;

            Assert.IsFalse(store.Accumulate(20, info, 0f));
            Assert.AreEqual(0, store.Count);
            Assert.IsTrue(store.Apply(20, info));
            Assert.IsTrue(store.TryGetEffect(20, info.effect, out ActiveEffect effect));
            Assert.AreEqual(0, effect.tickDamage);
            Assert.AreEqual(1f, effect.tickInterval);
            Assert.AreEqual(0f, effect.modifier);
        }

        [Test]
        public void StatusStore_ZeroInterval_PreservesOneSecondFallback()
        {
            StatusEffectStore store = new StatusEffectStore();
            StatusEffectInfo info = Info();
            info.tickInterval = 0f;

            Assert.IsTrue(store.Apply(20, info));
            Assert.IsTrue(store.TryGetEffect(20, info.effect, out ActiveEffect effect));
            Assert.AreEqual(1f, effect.tickInterval);
        }

        [Test]
        public void StatusStore_TickAllReentry_RejectsBeforeClearingResultsAndKeepsOuterExpiryNotifications()
        {
            StatusEffectStore store = new StatusEffectStore();
            store.Apply(20, Info());
            store.Apply(30, Info());
            List<StatusEffectTick> outer = new List<StatusEffectTick>();
            List<StatusEffectTick> inner = new List<StatusEffectTick>
            {
                new StatusEffectTick { targetHash = 999 },
            };
            int expired = 0;
            bool rejected = false;
            store.Changed += (hash, effect, kind) =>
            {
                if (kind != StatusEffectChangeKind.Expired) { return; }
                expired++;
                if (expired != 1) { return; }
                try { store.TickAll(0.1f, inner); }
                catch (InvalidOperationException) { rejected = true; }
            };

            store.TickAll(1f, outer);

            Assert.AreEqual(2, expired);
            Assert.IsTrue(rejected);
            Assert.AreEqual(1, inner.Count);
            Assert.AreEqual(999, inner[0].targetHash);
            Assert.AreEqual(2, outer.Count);
            Assert.AreEqual(0, store.ActiveCount);
        }

        [Test]
        public void StatusStore_TickAllCallbackThrows_ReleasesReentryGuard()
        {
            StatusEffectStore store = new StatusEffectStore();
            store.Apply(20, Info());
            Action<int, StatusEffectId, StatusEffectChangeKind> fail = (hash, effect, kind) =>
            {
                if (kind == StatusEffectChangeKind.Expired) { throw new InvalidOperationException("consumer failure"); }
            };
            store.Changed += fail;
            List<StatusEffectTick> results = new List<StatusEffectTick>();

            Assert.Throws<InvalidOperationException>(() => store.TickAll(1f, results));
            store.Changed -= fail;
            Assert.IsTrue(store.Apply(30, Info()));
            Assert.DoesNotThrow(() => store.TickAll(1f, results));
            Assert.AreEqual(0, store.ActiveCount);
        }

        [Test]
        public void StatusStore_TickAllEarlyReturn_ReleasesReentryGuard()
        {
            StatusEffectStore store = new StatusEffectStore();
            List<StatusEffectTick> results = new List<StatusEffectTick>();
            store.TickAll(0f, results);
            Assert.DoesNotThrow(() => store.TickAll(0f, results));
        }
    }
}
