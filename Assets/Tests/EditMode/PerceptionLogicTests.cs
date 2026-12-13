using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    /// <summary>個体ごとの視野距離・視野角・聴覚距離の判定（#332）。</summary>
    public class PerceptionLogicTests
    {
        [Test]
        public void ResolveSightDistance_WhenUnset_UsesSharedDistance()
        {
            Assert.That(PerceptionLogic.ResolveSightDistance(default, 16f), Is.EqualTo(16f));
            Assert.That(PerceptionLogic.ResolveSightDistance(new PerceptionProfile(float.NaN, 0f, 0f), 16f), Is.EqualTo(16f));
            Assert.That(PerceptionLogic.ResolveSightDistance(new PerceptionProfile(8f, 0f, 0f), 16f), Is.EqualTo(8f));
        }

        [Test]
        public void SeeksTargets_OnlyWhenSightOrHearingIsSet()
        {
            Assert.That(PerceptionLogic.SeeksTargets(default), Is.False);
            Assert.That(PerceptionLogic.SeeksTargets(new PerceptionProfile(0f, 90f, 0f)), Is.False);
            Assert.That(PerceptionLogic.SeeksTargets(new PerceptionProfile(5f, 0f, 0f)), Is.True);
            Assert.That(PerceptionLogic.SeeksTargets(new PerceptionProfile(0f, 0f, 5f)), Is.True);
        }

        [TestCase(0f, 0f, -1f, 0f, true)]    // 0 は全周
        [TestCase(360f, 0f, -1f, 0f, true)]  // 360 も全周
        [TestCase(90f, 0f, 1f, 0f, true)]    // 正面
        [TestCase(90f, 1f, 1.01f, 0f, true)] // 端（45度）のすぐ内側
        [TestCase(90f, 1f, 0.9f, 0f, false)] // 端の少し外
        [TestCase(90f, 0f, -1f, 0f, false)]  // 真後ろ
        [TestCase(90f, 0f, 1f, 50f, true)]   // 上下の差は見ない
        [TestCase(180f, 1f, 0f, 0f, true)]   // 真横は半周の境界
        [TestCase(180f, 1f, -0.1f, 0f, false)]
        public void IsWithinViewAngle_ComparesHorizontalDirection(float angle, float x, float z, float y, bool expected)
        {
            Assert.That(PerceptionLogic.IsWithinViewAngle(Vector3.forward, new Vector3(x, y, z), angle), Is.EqualTo(expected));
        }

        [Test]
        public void IsWithinViewAngle_WhenDirectionIsUndefined_TreatsAsVisible()
        {
            Assert.That(PerceptionLogic.IsWithinViewAngle(Vector3.forward, Vector3.up, 30f), Is.True);
            Assert.That(PerceptionLogic.IsWithinViewAngle(Vector3.zero, Vector3.back, 30f), Is.True);
            Assert.That(PerceptionLogic.IsWithinViewAngle(Vector3.forward, new Vector3(float.PositiveInfinity, 0f, 0f), 30f), Is.False);
        }

        [Test]
        public void IsSightCandidate_ChecksDistanceAndAngle()
        {
            PerceptionProfile profile = new PerceptionProfile(10f, 90f, 0f);
            Assert.That(PerceptionLogic.IsSightCandidate(profile, 4f, Vector3.forward, new Vector3(0f, 0f, 10f)), Is.True);
            Assert.That(PerceptionLogic.IsSightCandidate(profile, 4f, Vector3.forward, new Vector3(0f, 0f, 10.01f)), Is.False);
            Assert.That(PerceptionLogic.IsSightCandidate(profile, 4f, Vector3.forward, new Vector3(0f, 0f, -3f)), Is.False);

            PerceptionProfile angleOnly = new PerceptionProfile(0f, 90f, 0f);
            Assert.That(PerceptionLogic.IsSightCandidate(angleOnly, 4f, Vector3.forward, new Vector3(0f, 0f, 3f)), Is.True);
            Assert.That(PerceptionLogic.IsSightCandidate(angleOnly, 4f, Vector3.forward, new Vector3(0f, 0f, 5f)), Is.False);
            Assert.That(PerceptionLogic.IsSightCandidate(angleOnly, 0f, Vector3.forward, Vector3.forward), Is.False);
        }

        [Test]
        public void CanHear_OnlyNoisyTargetsWithinHearingDistance()
        {
            PerceptionProfile profile = new PerceptionProfile(0f, 30f, 6f);
            Vector3 behind = new Vector3(0f, 0f, -6f);
            Assert.That(PerceptionLogic.CanHear(profile, behind, targetIsNoisy: true), Is.True);
            Assert.That(PerceptionLogic.CanHear(profile, behind, targetIsNoisy: false), Is.False);
            Assert.That(PerceptionLogic.CanHear(profile, new Vector3(0f, 0f, -6.01f), targetIsNoisy: true), Is.False);
            Assert.That(PerceptionLogic.CanHear(default, Vector3.forward, targetIsNoisy: true), Is.False);
        }

        [TestCase(0f, 0f, ActState.Neutral, false)]
        [TestCase(0.49f, 0f, ActState.Running, false)]
        [TestCase(0.3f, 0.4f, ActState.Running, true)]
        [TestCase(0f, 0f, ActState.AttackPrep, true)]
        [TestCase(0f, 0f, ActState.Attacking, true)]
        [TestCase(0f, 0f, ActState.AttackRecovery, true)]
        [TestCase(0f, 0f, ActState.Guarding, false)]
        public void IsNoisy_WhenMovingOrAttacking(float x, float z, ActState state, bool expected)
        {
            Assert.That(PerceptionLogic.IsNoisy(new Vector3(x, 0f, z), state), Is.EqualTo(expected));
        }

        [Test]
        public void IsNoisy_IgnoresVerticalSpeed()
        {
            Assert.That(PerceptionLogic.IsNoisy(new Vector3(0f, -9f, 0f), ActState.Falling), Is.False);
        }
    }
}
