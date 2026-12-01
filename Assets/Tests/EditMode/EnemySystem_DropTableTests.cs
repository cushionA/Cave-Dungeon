using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class EnemySystem_DropTableTests
    {
        private sealed class BoundaryRandom : System.Random
        {
            private readonly bool _upper;

            internal int Draws { get; private set; }

            internal BoundaryRandom(bool upper) => _upper = upper;

            public override int Next(int minValue, int maxValue)
            {
                Assert.Less(minValue, maxValue);
                Draws++;
                return _upper ? maxValue - 1 : minValue;
            }
        }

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
        public void DropTable_MaximumCurrencyRollAtIntLimit_StaysInRange()
        {
            DropTableData table = new DropTableData { currencyMax = int.MaxValue };
            DropTableEvaluator.DropResult result = DropTableEvaluator.Evaluate(table, new float[] { 1f });
            Assert.AreEqual(int.MaxValue, result.currency);
        }

        [TestCase(0.99f, 19)]
        [TestCase(1f, 20)]
        public void DropTable_LegacyCurrency_NearUpperBoundUsesExistingScale(float roll, int expected)
        {
            Assert.AreEqual(expected, DropTableEvaluator.EvaluateCurrency(10, 20, roll));
        }

        [TestCase(10, 20, false, 10)]
        [TestCase(10, 20, true, 20)]
        [TestCase(-10, 20, false, 0)]
        [TestCase(0, int.MaxValue, false, 0)]
        [TestCase(0, int.MaxValue, true, int.MaxValue)]
        [TestCase(int.MaxValue - 1, int.MaxValue, false, int.MaxValue - 1)]
        [TestCase(int.MaxValue - 1, int.MaxValue, true, int.MaxValue)]
        public void NativeCurrency_EndpointDraw_ReturnsInclusiveAuthoredBounds(int minimum, int maximum, bool upper, int expected)
        {
            BoundaryRandom random = new BoundaryRandom(upper);
            Assert.AreEqual(expected, DropTableEvaluator.RollCurrencyInclusive(minimum, maximum, random));
            Assert.AreEqual(1, random.Draws);
        }

        [TestCase(10, 10, 10)]
        [TestCase(20, 10, 20)]
        [TestCase(-10, -1, 0)]
        public void NativeCurrency_NoPositiveRange_ReturnsClampedMinimumWithoutDrawing(int minimum, int maximum, int expected)
        {
            BoundaryRandom random = new BoundaryRandom(upper: true);
            Assert.AreEqual(expected, DropTableEvaluator.RollCurrencyInclusive(minimum, maximum, random));
            Assert.AreEqual(0, random.Draws);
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
