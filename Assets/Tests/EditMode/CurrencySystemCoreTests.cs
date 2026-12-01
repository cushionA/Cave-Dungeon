using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class CurrencySystemCoreTests
    {
        [Test]
        public void CurrencyManager_Add_IncreasesBalance()
        {
            CurrencyManager manager = new CurrencyManager();

            manager.Add(100);

            Assert.AreEqual(100, manager.Balance);
        }

        [Test]
        public void CurrencyManager_TrySpend_WhenInsufficient_ReturnsFalse()
        {
            CurrencyManager manager = new CurrencyManager(50);

            bool result = manager.TrySpend(100);

            Assert.IsFalse(result);
            Assert.AreEqual(50, manager.Balance);
        }

        [Test]
        public void CurrencyManager_ApplyDeathPenalty_Loses20Percent()
        {
            CurrencyManager manager = new CurrencyManager(100);

            int lost = manager.ApplyDeathPenalty();

            Assert.AreEqual(80, manager.Balance);
            Assert.AreEqual(20, lost);
        }

        [Test]
        public void CurrencyManager_ApplyDeathPenalty_FloorsOneFifthAtMaximumBalance()
        {
            CurrencyManager manager = new CurrencyManager(int.MaxValue);

            Assert.AreEqual(429496729, manager.ApplyDeathPenalty());
            Assert.AreEqual(1717986918, manager.Balance);
        }

        [Test]
        public void CurrencyManager_SerializeDeserialize_RestoresBalance()
        {
            CurrencyManager manager = new CurrencyManager(500);
            int serialized = manager.SerializeBalance();

            CurrencyManager restored = new CurrencyManager();
            restored.DeserializeBalance(serialized);

            Assert.AreEqual(500, restored.Balance);
        }

        [Test]
        public void CurrencyManager_LoadSlotMissingBalance_RestoresInitialBalance()
        {
            CurrencyManager manager = new CurrencyManager(5);
            SaveManager saves = new SaveManager();
            saves.Register(manager);
            saves.SetSlotData(0, new SaveSlotData(0));
            manager.Add(100);
            saves.Save(1);

            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual(5, manager.Balance);
            Assert.IsTrue(saves.Load(1));
            Assert.AreEqual(105, manager.Balance);
        }

        [Test]
        public void CurrencyManager_Add_WhenOverflowWouldOccur_ClampsToIntMax()
        {
            CurrencyManager manager = new CurrencyManager(int.MaxValue - 10);

            manager.Add(100);

            Assert.AreEqual(int.MaxValue, manager.Balance,
                "オーバーフローは int.MaxValue で飽和する");
        }

        [Test]
        public void CurrencyManager_Add_WhenNearLimitWithSafeAmount_AddsNormally()
        {
            CurrencyManager manager = new CurrencyManager(int.MaxValue - 100);

            manager.Add(50);

            Assert.AreEqual(int.MaxValue - 50, manager.Balance,
                "オーバーフロー域に入らない追加は通常通り加算");
        }
    }
}
