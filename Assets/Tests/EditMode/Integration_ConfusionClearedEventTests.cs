using NUnit.Framework;
using Game.Core;
using R3;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// 混乱の解除が <see cref="GameEvents.OnConfusionCleared"/> へ対象のハッシュつきで届くことを確かめる。
    /// 受け取って判断をやり直す旧2DのAI（EnemyController / CompanionController）は #271 で撤去した。
    /// </summary>
    public class Integration_ConfusionClearedEventTests
    {
        private const int k_EnemyHash = 101;
        private const int k_CasterHash = 201;

        [Test]
        public void ConfusionEffectProcessor_ClearConfusion_FiresGameEventOnceForTarget()
        {
            using GameEvents events = new GameEvents();
            ConfusionEffectProcessor processor = new ConfusionEffectProcessor(events);
            int clearedHash = 0;
            int clearedCount = 0;
            using System.IDisposable subscription = events.OnConfusionCleared.Subscribe(hash =>
            {
                clearedHash = hash;
                clearedCount++;
            });

            processor.ApplyConfusion(k_EnemyHash, 10f, k_CasterHash);
            processor.ClearConfusion(k_EnemyHash);
            processor.ClearConfusion(k_EnemyHash);

            Assert.AreEqual(k_EnemyHash, clearedHash);
            Assert.AreEqual(1, clearedCount, "解除済みの対象を再度解除しても通知しない");
        }
    }
}
