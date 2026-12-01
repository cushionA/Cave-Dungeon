using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class EnemySystem_DropTableTests
    {
        [Test]
        public void DropTable_Evaluate_ReturnsExp()
        {
            DropTableData table = new DropTableData { expReward = 50, currencyMin = 10, currencyMax = 20 };
            DropTableEvaluator.DropResult result = DropTableEvaluator.Evaluate(table, new float[] { 0.5f });
            Assert.AreEqual(50, result.exp);
            Assert.GreaterOrEqual(result.currency, 10);
            Assert.LessOrEqual(result.currency, 20);
        }

        [Test]
        public void DropTable_GuaranteedDrop_AlwaysDrops()
        {
            DropTableData table = new DropTableData
            {
                entries = new DropEntry[] { new DropEntry { itemId = 1, dropRate = 1.0f, minCount = 1, maxCount = 1 } }
            };
            DropTableEvaluator.DropResult result = DropTableEvaluator.Evaluate(table, new float[] { 0.5f, 0.5f });
            Assert.AreEqual(1, result.droppedItemCount);
            Assert.AreEqual(1, result.droppedItemIds[0]);
        }

        [Test]
        public void DropTable_EmptyTable_NoDrops()
        {
            DropTableData table = new DropTableData { expReward = 10 };
            DropTableEvaluator.DropResult result = DropTableEvaluator.Evaluate(table, new float[] { 0.5f });
            Assert.AreEqual(0, result.droppedItemCount);
        }

        [Test]
        public void DropTable_LowRate_MayNotDrop()
        {
            DropTableData table = new DropTableData
            {
                entries = new DropEntry[] { new DropEntry { itemId = 1, dropRate = 0.1f, minCount = 1, maxCount = 1 } }
            };
            DropTableEvaluator.DropResult result = DropTableEvaluator.Evaluate(table, new float[] { 0.5f, 0.9f });
            Assert.AreEqual(0, result.droppedItemCount);
        }

        [TestCase(0f, 1)]
        [TestCase(0.125f, 2)]
        [TestCase(0.25f, 3)]
        [TestCase(0.375f, 4)]
        public void DropTable_ItemRollWithinHitRange_UsesAllInclusiveCountBuckets(float roll, int expected)
        {
            DropTableData table = new DropTableData
            {
                entries = new[] { new DropEntry { itemId = 1, dropRate = 0.5f, minCount = 1, maxCount = 4 } },
            };

            DropTableEvaluator.DropResult result = DropTableEvaluator.Evaluate(table, new[] { 0.5f, roll });

            Assert.AreEqual(1, result.droppedItemCount);
            Assert.AreEqual(expected, result.droppedItemCounts[0]);
        }

        [Test]
        public void DropTable_MissingItemSample_OnlyEvaluatesRowsWithSamples()
        {
            DropTableData table = new DropTableData
            {
                entries = new[]
                {
                    new DropEntry { itemId = 1, dropRate = 1f, minCount = 1, maxCount = 1 },
                    new DropEntry { itemId = 2, dropRate = 1f, minCount = 1, maxCount = 1 },
                    new DropEntry { itemId = 3, dropRate = 1f, minCount = 1, maxCount = 1 },
                },
            };

            DropTableEvaluator.DropResult result = DropTableEvaluator.Evaluate(table, new[] { 0.5f, 0.5f, 0.5f });

            Assert.AreEqual(2, result.droppedItemCount);
            CollectionAssert.AreEqual(new[] { 1, 2 }, result.droppedItemIds);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DropTable_MissingCurrencySample_UsesAuthoredMinimum(bool nullSamples)
        {
            DropTableData table = new DropTableData
            {
                currencyMin = 10,
                currencyMax = 20,
                entries = new[] { new DropEntry { itemId = 1, dropRate = 1f, minCount = 1, maxCount = 1 } },
            };

            DropTableEvaluator.DropResult result = DropTableEvaluator.Evaluate(
                table, nullSamples ? null : System.Array.Empty<float>());

            Assert.AreEqual(10, result.currency);
            Assert.AreEqual(0, result.droppedItemCount);
        }
    }
}
