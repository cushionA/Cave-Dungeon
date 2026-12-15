using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class PauseClockTests
    {
        [Test]
        public void PauseClock_WhenPausedAndResumed_RestoresThePreviousScale()
        {
            PauseClock clock = new PauseClock();

            Assert.IsTrue(clock.TryPause(0.5f));
            Assert.IsTrue(clock.IsPaused);
            Assert.AreEqual(0.5f, clock.Resume(0f));
            Assert.IsFalse(clock.IsPaused);
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        public void PauseClock_WhenTimeIsAlreadyStopped_DoesNotPause(float currentScale)
        {
            PauseClock clock = new PauseClock();

            Assert.IsFalse(clock.TryPause(currentScale));
            Assert.IsFalse(clock.IsPaused);
        }

        [Test]
        public void PauseClock_WhenPausedTwice_KeepsTheFirstScale()
        {
            PauseClock clock = new PauseClock();
            Assert.IsTrue(clock.TryPause(1f));

            Assert.IsFalse(clock.TryPause(2f));
            Assert.AreEqual(1f, clock.Resume(0f));
        }

        [Test]
        public void PauseClock_WhenTimeChangedDuringPause_KeepsTheNewScale()
        {
            PauseClock clock = new PauseClock();
            Assert.IsTrue(clock.TryPause(1f));

            Assert.AreEqual(0.25f, clock.Resume(0.25f));
        }

        [Test]
        public void PauseClock_WhenNotPaused_ResumeLeavesTheScaleAndCanPauseAgain()
        {
            PauseClock clock = new PauseClock();

            Assert.AreEqual(0f, clock.Resume(0f), "ポーズしていなければ時間を動かさない");
            Assert.IsTrue(clock.TryPause(1f));
            float resumedScale = clock.Resume(0f);
            Assert.AreEqual(1f, resumedScale);
            Assert.AreEqual(resumedScale, clock.Resume(resumedScale), "二度目の再開は何もしない");
            Assert.IsTrue(clock.TryPause(1f), "再開後はもう一度ポーズできる");
        }
    }
}
