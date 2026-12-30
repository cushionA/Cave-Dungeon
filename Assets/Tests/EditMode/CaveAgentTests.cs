using System;
using System.Linq;
using Game.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class CaveAgentTests
    {
        [Test]
        public void Inspect_Motion_MatchesSpecificSubAssetByLongId()
        {
            const string path = "Assets/MyAsset/Data/PLACEHOLDER_HealingDraughtMotion3D.asset";
            var rows = CaveAgent.Inspect(path);
            var active = rows.Single(row => (string)row["name"] == "Active");
            string id = (string)active["localId"];
            Assert.That(Math.Abs(long.Parse(id)), Is.GreaterThan(int.MaxValue));
            var clip = CaveAgent.Resolve(path, id) as AnimationClip;
            Assert.IsNotNull(clip);
            Assert.AreEqual("Active", clip.name);
            Assert.Throws<InvalidOperationException>(() => CaveAgent.Resolve(path, ""));
            Assert.Throws<InvalidOperationException>(() => CaveAgent.Resolve(path, "0"));
            Assert.Throws<InvalidOperationException>(() => CaveAgent.Resolve("Assets/../designs/asset-manifest.json", id));
        }

        [Test]
        public void Decisions_ScansCompanionsAndRallies()
        {
            int count = DecisionAuthoring.CheckProject((path, owner, message) =>
            {
                Assert.That(path, Does.StartWith("Assets/"));
                Assert.That(message, Is.Not.Empty);
            });
            Assert.Greater(count, 0);
        }

        [Test]
        public void Apply_WithoutMatchingPreview_StopsBeforeWriting()
        {
            Assert.Throws<InvalidOperationException>(() => CaveAgent.Consume(""));
            Assert.Throws<InvalidOperationException>(() => CaveAgent.Consume("old-preview"));
        }
    }
}
