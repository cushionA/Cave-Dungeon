using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class ChildBulletConfigTests
    {
        [TestCase(ChildBulletTrigger.OnTimer, 1, 1f, 1)]
        [TestCase(ChildBulletTrigger.OnTimer, 50, 0.02f, 1)]
        [TestCase(ChildBulletTrigger.OnInterval, 1, 1f, 5)]
        [TestCase(ChildBulletTrigger.OnInterval, 50, 0.02f, 5)]
        [TestCase(ChildBulletTrigger.OnHit, 50, 0.02f, 0)]
        public void ChildBullet_TimerEmitsAtExactFlightBoundaries(ChildBulletTrigger trigger, int steps,
            float step, int expected)
        {
            ChildBulletClock clock = new(new ChildBulletConfig { trigger = trigger, seconds = 0.2f });
            int count = 0;
            for (int i = 1; i <= steps; i++)
            {
                clock.Advance(step, (i - 1) * step, 2f);
                while (clock.TryGetDue(out float remaining))
                {
                    Assert.Less(++count, 6);
                    Assert.That(remaining, Is.InRange(0f, step));
                    Assert.AreEqual(count * 0.2f, i * step - remaining, 0.00001f);
                    clock.Consume();
                }
                if (steps == 50 && i == 10) { Assert.AreEqual(expected == 0 ? 0 : 1, count); }
            }
            Assert.AreEqual(expected, count);
        }

        [TestCase(0.1f, 0.2f, 5)]
        [TestCase(0.1f, 1f, 1)]
        [TestCase(0.02f, 1.0000001f, 0)]
        public void ChildBullet_TimerIncludesLifetimeButNeverExtendsBeyondIt(float step, float interval, int expected)
        {
            const float lifetime = 1f;
            ChildBulletClock clock = new(new ChildBulletConfig { trigger = ChildBulletTrigger.OnInterval, seconds = interval });
            int count = 0;
            float elapsed = 0f;
            while (elapsed < lifetime)
            {
                float duration = System.Math.Min(step, lifetime - elapsed);
                clock.Advance(duration, elapsed, lifetime);
                while (clock.TryGetDue(out _))
                {
                    count++;
                    clock.Consume();
                }
                elapsed += duration;
            }
            Assert.AreEqual(expected, count);
        }

        [TestCase(ChildBulletTrigger.OnHit, true, false, true)]
        [TestCase(ChildBulletTrigger.OnHit, false, true, false)]
        [TestCase(ChildBulletTrigger.OnFinalHit, true, false, false)]
        [TestCase(ChildBulletTrigger.OnFinalHit, true, true, true)]
        [TestCase(ChildBulletTrigger.OnFinalHit, false, true, false)]
        [TestCase(ChildBulletTrigger.OnDestroy, false, true, true)]
        [TestCase(ChildBulletTrigger.OnDestroy, true, false, false)]
        [TestCase(ChildBulletTrigger.OnActivate, true, true, false)]
        public void ChildBullet_ContactDistinguishesHitAndRetirement(ChildBulletTrigger trigger,
            bool hit, bool stops, bool expected)
        {
            ChildBulletConfig config = new() { trigger = trigger };
            Assert.AreEqual(expected, config.EmitsOnContact(hit, stops));
        }
    }
}
