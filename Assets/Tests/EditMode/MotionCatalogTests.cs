using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class MotionCatalogTests
    {
        private readonly List<ScriptableObject> _created = new List<ScriptableObject>();
        private readonly List<string> _problems = new List<string>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
            _problems.Clear();
        }

        [Test]
        public void MotionCatalog_WhenNameIsOwned_ReturnsOwnMotionBeforeShared()
        {
            MotionDefinition ownBow = CreateMotion();
            MotionDefinition sharedBow = CreateMotion();
            MotionCatalog shared = CreateCatalog(null, Entry("bow", sharedBow));
            MotionCatalog knight = CreateCatalog(shared, Entry("bow", ownBow));

            Assert.IsTrue(knight.TryResolve("bow", out MotionDefinition resolved));
            Assert.AreSame(ownBow, resolved);
        }

        [Test]
        public void MotionCatalog_WhenNameIsOnlyShared_ResolvesThroughSharedChain()
        {
            MotionDefinition pray = CreateMotion();
            MotionCatalog humanoid = CreateCatalog(null, Entry("pray", pray));
            MotionCatalog skeleton = CreateCatalog(humanoid, Entry("nod", CreateMotion()));
            MotionCatalog knight = CreateCatalog(skeleton, Entry("bow", CreateMotion()));

            Assert.IsTrue(knight.TryResolve("pray", out MotionDefinition resolved));
            Assert.AreSame(pray, resolved);
            Assert.IsFalse(knight.TryResolve("wave", out MotionDefinition missing));
            Assert.IsNull(missing);
            Assert.IsFalse(knight.TryResolve(null, out _));
            Assert.IsFalse(knight.TryResolve(string.Empty, out _));
        }

        [Test]
        public void MotionCatalog_WhenSharedChainLoops_StopsWithoutResolving()
        {
            MotionCatalog first = CreateCatalog(null, Entry("bow", CreateMotion()));
            MotionCatalog second = CreateCatalog(first, Entry("nod", CreateMotion()));
            first.Configure(new[] { Entry("bow", CreateMotion()) }, second);

            Assert.IsTrue(first.TryResolve("nod", out _));
            Assert.IsFalse(first.TryResolve("wave", out _));
            second.CollectProblems(_problems);
            Assert.That(_problems, Has.Some.Contains("循環"));
        }

        [Test]
        public void MotionCatalog_CollectProblems_ReportsDuplicateEmptyAndUnsetEntries()
        {
            MotionCatalog catalog = CreateCatalog(null,
                Entry("bow", CreateMotion()), Entry("bow", CreateMotion()), Entry(" ", CreateMotion()), Entry("nod", null));

            catalog.CollectProblems(_problems);

            Assert.That(_problems, Has.Some.Contains("bow"));
            Assert.That(_problems, Has.Some.Contains("名前が空"));
            Assert.That(_problems, Has.Some.Contains("nod"));
            Assert.AreEqual(3, _problems.Count);
        }

        [Test]
        public void MotionCatalog_CollectProblems_WhenEntriesAreValid_ReportsNothing()
        {
            MotionCatalog shared = CreateCatalog(null, Entry("bow", CreateMotion()));
            MotionCatalog knight = CreateCatalog(shared, Entry("bow", CreateMotion()), Entry("nod", CreateMotion()));

            knight.CollectProblems(_problems);

            Assert.IsEmpty(_problems);
        }

        private MotionDefinition CreateMotion()
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { activeMotionDuration = 0.5f };
            _created.Add(motion);
            return motion;
        }

        private MotionCatalog CreateCatalog(MotionCatalog shared, params MotionCatalog.Entry[] entries)
        {
            MotionCatalog catalog = ScriptableObject.CreateInstance<MotionCatalog>();
            catalog.Configure(entries, shared);
            _created.Add(catalog);
            return catalog;
        }

        private static MotionCatalog.Entry Entry(string name, MotionDefinition motion)
        {
            return new MotionCatalog.Entry { name = name, motion = motion };
        }
    }
}
