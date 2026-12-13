using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    /// <summary>レバーの操作距離・使用間隔・AIが引く条件（#327）。</summary>
    public class LeverUseLogicTests
    {
        [TestCase(0f, 0f, 0f, true)]
        [TestCase(0.79f, 0f, 0f, true)]
        [TestCase(0.81f, 0f, 0f, false)]
        [TestCase(0.5f, 0.5f, 0f, true)]   // 斜め（約0.71m）
        [TestCase(0f, 0f, 0.6f, true)]     // 上下差の上限
        [TestCase(0f, 0f, 0.61f, false)]   // 段差の上下からは引けない
        [TestCase(0f, 0f, -0.61f, false)]
        public void IsWithinReach_ChecksHorizontalDistanceAndHeight(float x, float z, float y, bool expected)
        {
            Vector3 point = new Vector3(2f, 1f, -3f);
            Vector3 feet = point - new Vector3(x, y, z);
            Assert.That(LeverUseLogic.IsWithinReach(feet, point, 0.8f), Is.EqualTo(expected));
        }

        [Test]
        public void IsWithinReach_WhenReachIsInvalid_IsFalse()
        {
            Assert.That(LeverUseLogic.IsWithinReach(Vector3.zero, Vector3.zero, 0f), Is.False);
            Assert.That(LeverUseLogic.IsWithinReach(Vector3.zero, Vector3.zero, float.NaN), Is.False);
            Assert.That(LeverUseLogic.IsWithinReach(new Vector3(float.NaN, 0f, 0f), Vector3.zero, 1f), Is.False);
        }

        [Test]
        public void Readiness_SequenceOfPulls_RespectsCooldownAndSingleUse()
        {
            double next = 0d;
            Assert.That(LeverUseLogic.IsReady(false, false, 0d, next), Is.True);
            next = LeverUseLogic.NextPullTime(0d, 1f);
            Assert.That(next, Is.EqualTo(1d));
            Assert.That(LeverUseLogic.IsReady(false, true, 0.5d, next), Is.False);
            Assert.That(LeverUseLogic.IsReady(false, true, 1d, next), Is.True, "間隔を過ぎれば何度でも引ける");

            Assert.That(LeverUseLogic.IsReady(true, false, 0d, 0d), Is.True);
            Assert.That(LeverUseLogic.IsReady(true, true, 100d, 0d), Is.False, "使い切りは二度と引けない");
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void NextPullTime_WhenCooldownIsNotPositive_AllowsImmediately(float cooldown)
        {
            Assert.That(LeverUseLogic.NextPullTime(5d, cooldown), Is.EqualTo(5d));
        }

        [TestCase(1, 0, true)]
        [TestCase(3, 0, true)]
        [TestCase(0, 0, false)]
        [TestCase(1, 1, false)]
        [TestCase(0, 2, false)]
        public void ShouldAIPull_OnlyWhenOpponentsAndNoAllies(int opponents, int allies, bool expected)
        {
            Assert.That(LeverUseLogic.ShouldAIPull(opponents, allies), Is.EqualTo(expected));
        }

        [Test]
        public void IsInsideAny_ChecksEverySphere()
        {
            List<(Vector3 center, float radiusSquared)> areas = new()
            {
                (Vector3.zero, 4f),
                (new Vector3(10f, 0f, 0f), 1f),
            };
            Assert.That(LeverUseLogic.IsInsideAny(new Vector3(0f, 2f, 0f), areas), Is.True);
            Assert.That(LeverUseLogic.IsInsideAny(new Vector3(0f, 2.01f, 0f), areas), Is.False);
            Assert.That(LeverUseLogic.IsInsideAny(new Vector3(10.5f, 0f, 0.5f), areas), Is.True);
            Assert.That(LeverUseLogic.IsInsideAny(new Vector3(5f, 0f, 0f), areas), Is.False);
            Assert.That(LeverUseLogic.IsInsideAny(Vector3.zero, null), Is.False);
            Assert.That(LeverUseLogic.IsInsideAny(Vector3.zero, new List<(Vector3, float)>()), Is.False);
        }
    }
}
