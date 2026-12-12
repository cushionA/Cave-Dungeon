using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>作戦ルールの発動確率（#313）の抽選を検証する。</summary>
    public class AIRuleChanceTests
    {
        private const int k_Rolls = 2000;

        [Test]
        public void AIRuleChance_WhenZeroPercent_ShouldNeverPass()
        {
            AIRuleChance chance = new AIRuleChance(12345);
            for (int i = 0; i < k_Rolls; i++)
            {
                Assert.IsFalse(chance.Passes(0));
            }
        }

        [TestCase((byte)100)]
        [TestCase((byte)255)]
        public void AIRuleChance_WhenHundredPercentOrMore_ShouldAlwaysPass(byte probability)
        {
            AIRuleChance chance = new AIRuleChance(12345);
            for (int i = 0; i < k_Rolls; i++)
            {
                Assert.IsTrue(chance.Passes(probability));
            }
        }

        [TestCase((byte)1)]
        [TestCase((byte)30)]
        [TestCase((byte)50)]
        [TestCase((byte)99)]
        public void AIRuleChance_WhenPartialPercent_ShouldPassNearTheConfiguredRate(byte probability)
        {
            AIRuleChance chance = AIRuleChance.ForOwner(7);
            int passed = 0;
            for (int i = 0; i < k_Rolls; i++)
            {
                if (chance.Passes(probability)) { passed++; }
            }

            float rate = 100f * passed / k_Rolls;
            Assert.AreEqual(probability, rate, 4f);
        }

        [Test]
        public void AIRuleChance_WhenSameSeed_ShouldRepeatTheSameSequence()
        {
            AIRuleChance first = new AIRuleChance(99);
            AIRuleChance second = new AIRuleChance(99);
            for (int i = 0; i < 200; i++)
            {
                Assert.AreEqual(first.Passes(50), second.Passes(50));
            }
        }

        [Test]
        public void AIRuleChance_WhenDifferentOwners_ShouldNotShareTheSequence()
        {
            AIRuleChance first = AIRuleChance.ForOwner(1);
            AIRuleChance second = AIRuleChance.ForOwner(2);
            int differences = 0;
            for (int i = 0; i < 200; i++)
            {
                if (first.Passes(50) != second.Passes(50)) { differences++; }
            }

            Assert.Greater(differences, 0);
        }
    }
}
