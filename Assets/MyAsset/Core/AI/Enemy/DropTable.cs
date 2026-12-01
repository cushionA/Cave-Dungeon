using System;

namespace Game.Core
{
    [Serializable]
    public struct DropEntry
    {
        public int itemId;
        public float dropRate;
        public int minCount;
        public int maxCount;
    }

    [Serializable]
    public struct DropTableData
    {
        public int expReward;
        public int currencyMin;
        public int currencyMax;
        public DropEntry[] entries;
    }

    public static class DropTableEvaluator
    {
        public struct DropResult
        {
            public int exp;
            public int currency;
            public int[] droppedItemIds;
            public int[] droppedItemCounts;
            public int droppedItemCount;
        }

        /// <summary>
        /// 先頭の乱数は通貨、以降は品目行の順に使う。乱数がなければ通貨は下限、品目行は抽選対象外。
        /// </summary>
        public static DropResult Evaluate(DropTableData table, float[] randomValues)
        {
            int sampleCount = randomValues?.Length ?? 0;
            DropResult result = new DropResult
            {
                exp = table.expReward,
                currency = table.currencyMax > table.currencyMin && sampleCount > 0
                    ? EvaluateCurrency(table.currencyMin, table.currencyMax, randomValues[0])
                    : table.currencyMin,
            };

            if (table.entries == null || table.entries.Length == 0)
            {
                result.droppedItemIds = Array.Empty<int>();
                result.droppedItemCounts = Array.Empty<int>();
                return result;
            }

            int[] tempIds = new int[table.entries.Length];
            int[] tempCounts = new int[table.entries.Length];
            int count = 0;

            for (int i = 0; i < table.entries.Length && i + 1 < sampleCount; i++)
            {
                float rv = randomValues[i + 1];
                if (rv < table.entries[i].dropRate)
                {
                    tempIds[count] = table.entries[i].itemId;
                    int minimum = table.entries[i].minCount;
                    long range = (long)table.entries[i].maxCount - minimum;
                    double hitFraction = Math.Max(0d, (double)rv / table.entries[i].dropRate);
                    long offset = range > 0 ? (long)(hitFraction * (range + 1)) : 0;
                    tempCounts[count] = (int)(minimum + offset);
                    count++;
                }
            }

            result.droppedItemIds = new int[count];
            result.droppedItemCounts = new int[count];
            Array.Copy(tempIds, result.droppedItemIds, count);
            Array.Copy(tempCounts, result.droppedItemCounts, count);
            result.droppedItemCount = count;

            return result;
        }

        public static int EvaluateCurrency(int minimum, int maximum, float roll)
        {
            if (maximum <= minimum || !(roll > 0f)) { return minimum; }
            if (roll >= 1f) { return maximum; }
            long range = (long)maximum - minimum;
            return (int)(minimum + Math.Min(range, (long)(range * roll)));
        }

        public static int RollCurrencyInclusive(int minimum, int maximum, Random random) =>
            RollCountInclusive(Math.Max(0, minimum), maximum, random);

        public static int RollItem(in DropEntry entry, Random random)
        {
            if (entry.itemId < 0 || entry.minCount <= 0 || entry.maxCount < entry.minCount
                || !(entry.dropRate > 0f && entry.dropRate <= 1f)
                || (entry.dropRate < 1f && random.NextDouble() >= entry.dropRate)) { return 0; }

            return RollCountInclusive(entry.minCount, entry.maxCount, random);
        }

        private static int RollCountInclusive(int minimum, int maximum, Random random)
        {
            if (maximum <= minimum) { return minimum; }

            // int.MaxValue を含む範囲は、一つ下にずらして Random.Next の排他的上限に収める。
            return maximum == int.MaxValue
                ? random.Next(minimum - 1, maximum) + 1
                : random.Next(minimum, maximum + 1);
        }
    }
}
