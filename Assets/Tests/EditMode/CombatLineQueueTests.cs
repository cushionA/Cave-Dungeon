using Game.Runtime;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public class CombatLineQueueTests
    {
        private static CombatLine Line(string text, float duration) => new CombatLine("騎士", text, duration);

        [Test]
        public void CombatLineQueue_WhenTimePasses_ShowsLinesInOrderAndThenHides()
        {
            CombatLineQueue queue = new CombatLineQueue();
            queue.Enqueue(Line("一", 1f));
            queue.Enqueue(Line("二", 1f));

            Assert.AreEqual("一", queue.Current.Text);
            Assert.IsFalse(queue.Tick(0.5f), "表示時間の途中では変わらない");
            Assert.IsTrue(queue.Tick(0.6f));
            Assert.AreEqual("二", queue.Current.Text);
            Assert.AreEqual(0, queue.PendingCount);
            Assert.IsTrue(queue.Tick(1f));
            Assert.IsFalse(queue.HasCurrent);
            Assert.IsFalse(queue.Tick(1f), "空のあとは何も変わらない");
        }

        [Test]
        public void CombatLineQueue_Clear_DropsShownAndPendingLines()
        {
            CombatLineQueue queue = new CombatLineQueue();
            queue.Enqueue(Line("一", 1f));
            queue.Enqueue(Line("二", 1f));

            Assert.IsTrue(queue.Clear());
            Assert.IsFalse(queue.HasCurrent);
            Assert.AreEqual(0, queue.PendingCount);
            Assert.IsFalse(queue.Clear(), "2回目は消すものがない");

            queue.Enqueue(Line("三", 1f));
            Assert.AreEqual("三", queue.Current.Text, "消したあとも最初から出せる");
        }

        [Test]
        public void CombatLineQueue_WhenTooManyArePending_DropsOldestPending()
        {
            CombatLineQueue queue = new CombatLineQueue();
            queue.Enqueue(Line("表示中", 1f));
            for (int i = 0; i <= CombatLineQueue.k_MaxPending; i++) { queue.Enqueue(Line(i.ToString(), 1f)); }

            Assert.AreEqual(CombatLineQueue.k_MaxPending, queue.PendingCount);
            Assert.AreEqual("表示中", queue.Current.Text, "表示中の台詞は捨てない");
            queue.Tick(1f);
            Assert.AreEqual("1", queue.Current.Text, "最も古い待ちを捨てる");
        }

        [Test]
        public void CombatLineQueue_ClearOwner_RemovesOnlyThatOwnersLinesAndKeepsOrder()
        {
            object encounter = new object();
            object other = new object();
            CombatLineQueue queue = new CombatLineQueue();
            queue.Enqueue(new CombatLine("騎士", "遭遇1", 1f, encounter));
            queue.Enqueue(new CombatLine("騎士", "ほか1", 1f, other));
            queue.Enqueue(new CombatLine("騎士", "遭遇2", 1f, encounter));
            queue.Enqueue(new CombatLine("騎士", "ほか2", 1f));

            Assert.IsTrue(queue.Clear(encounter));
            Assert.AreEqual("ほか1", queue.Current.Text, "表示中が消えたら、残った次の台詞へ進む");
            Assert.AreEqual(1, queue.PendingCount);
            queue.Tick(1f);
            Assert.AreEqual("ほか2", queue.Current.Text);
            Assert.IsFalse(queue.Clear(encounter), "2回目は消すものがない");
            Assert.IsFalse(queue.Clear(null), "出した側のない台詞は owner 指定では消さない");
        }

        [TestCase(0, 1.5f)]
        [TestCase(10, 2f)]
        [TestCase(200, 6f)]
        public void CombatLineTiming_DurationFor_ClampsByCharacterCount(int length, float expected)
        {
            string text = new string('あ', length);
            Assert.AreEqual(expected, CombatLineTiming.Default.DurationFor(text), 0.0001f);
        }
    }
}
