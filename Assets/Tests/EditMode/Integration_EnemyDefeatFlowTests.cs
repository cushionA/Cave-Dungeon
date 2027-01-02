using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    [TestFixture]
    public class Integration_EnemyDefeatFlowTests
    {
        private SoACharaDataDic _data;

        private const int k_EnemyHash = 5000;

        [SetUp]
        public void SetUp()
        {
            _data = new SoACharaDataDic(4);

            // 敵: HP=1（撃破直前）
            CharacterVitals enemyVitals = new CharacterVitals
            {
                currentHp = 1,
                maxHp = 100,

                level = 3,
            };
            CharacterFlags enemyFlags = CharacterFlags.Pack(
                CharacterBelong.Enemy, CharacterFeature.Minion, AbilityFlag.None);
            _data.Add(k_EnemyHash, enemyVitals, default, enemyFlags, default);
        }

        [TearDown]
        public void TearDown()
        {
            _data.Dispose();
        }

        [Test]
        public void EnemyDefeatFlow_HpZero_ClampsHpAndDropsLoot()
        {
            // Arrange
            DropTableData dropTable = new DropTableData
            {
                expReward = 50,
                currencyMin = 10,
                currencyMax = 20,
                entries = new DropEntry[]
                {
                    new DropEntry { itemId = 101, dropRate = 1.0f, minCount = 1, maxCount = 1 }
                }
            };

            // Act: HPを0にする
            ref CharacterResources enemyVitals = ref _data.GetResources(k_EnemyHash);
            float actionArmor = 0f;
            HpArmorLogic.ApplyDamage(ref enemyVitals.currentHp, ref enemyVitals.currentArmor, 10, 0f, ref actionArmor);
            Assert.AreEqual(0, _data.GetVitals(k_EnemyHash).currentHp);

            // ドロップ評価（確定ドロップ: randomValue=0.5）
            float[] randomValues = { 0.5f, 0.5f };
            DropTableEvaluator.DropResult dropResult = DropTableEvaluator.Evaluate(dropTable, randomValues);

            // Assert
            Assert.AreEqual(50, dropResult.exp);
            Assert.AreEqual(15, dropResult.currency);
            Assert.AreEqual(1, dropResult.droppedItemCounts[0]);
            Assert.AreEqual(1, dropResult.droppedItemCount);
            Assert.AreEqual(101, dropResult.droppedItemIds[0]);
        }

        [Test]
        public void EnemyDefeatFlow_DropTableEvaluation_DeterministicResults()
        {
            // Arrange: 2エントリ（dropRate=0.5 と dropRate=0.3）
            DropTableData dropTable = new DropTableData
            {
                expReward = 30,
                currencyMin = 5,
                currencyMax = 15,
                entries = new DropEntry[]
                {
                    new DropEntry { itemId = 201, dropRate = 0.5f, minCount = 1, maxCount = 1 },
                    new DropEntry { itemId = 202, dropRate = 0.3f, minCount = 1, maxCount = 1 }
                }
            };

            // randomValues[0]=通貨用, randomValues[1]=entry[0]判定, randomValues[2]=entry[1]判定
            // entry[0]: rv=0.1 < 0.5 → ドロップ, entry[1]: rv=0.9 >= 0.3 → 非ドロップ
            float[] randomValues = { 0.5f, 0.1f, 0.9f };
            DropTableEvaluator.DropResult result = DropTableEvaluator.Evaluate(dropTable, randomValues);

            // Assert: entry[0]のみドロップ
            Assert.AreEqual(1, result.droppedItemCount);
            Assert.AreEqual(201, result.droppedItemIds[0]);
            Assert.AreEqual(30, result.exp);
        }
    }
}
