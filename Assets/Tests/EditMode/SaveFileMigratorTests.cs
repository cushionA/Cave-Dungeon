using System;
using System.Collections.Generic;
using Game.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// SaveFileMigrator の単体テスト。版の連鎖、欄のない版、新しい版の拒否、移行処理の失敗を確かめる。
    /// </summary>
    public sealed class SaveFileMigratorTests
    {
        [Test]
        public void SaveFileMigrator_Default_UsesCurrentStoreVersionWithoutSteps()
        {
            Assert.AreEqual(SaveDataStore.k_CurrentVersion, SaveFileMigrator.Default.CurrentVersion);

            JObject file = new JObject { ["version"] = SaveDataStore.k_CurrentVersion, ["entries"] = new JObject() };
            Assert.IsTrue(SaveFileMigrator.Default.TryUpgrade(file, SaveDataStore.k_CurrentVersion, out string error), error);
            Assert.AreEqual(SaveDataStore.k_CurrentVersion, (int)file["version"]);
        }

        [Test]
        public void SaveFileMigrator_WhenStepsAreRegisteredOutOfOrder_AppliesThemFromOldestToNewest()
        {
            List<int> order = new List<int>();
            SaveFileMigrator migrator = new SaveFileMigrator(4, new ISaveFileMigration[]
            {
                new RecordingMigration(3, order), new RecordingMigration(1, order), new RecordingMigration(2, order),
            });
            JObject file = new JObject { ["version"] = 1 };

            Assert.IsTrue(migrator.TryUpgrade(file, 1, out string error), error);

            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, order);
            Assert.AreEqual(4, (int)file["version"]);
        }

        [Test]
        public void SaveFileMigrator_WhenFileIsMidway_AppliesOnlyTheRemainingSteps()
        {
            List<int> order = new List<int>();
            SaveFileMigrator migrator = new SaveFileMigrator(3, new ISaveFileMigration[]
            {
                new RecordingMigration(1, order), new RecordingMigration(2, order),
            });
            JObject file = new JObject { ["version"] = 2 };

            Assert.IsTrue(migrator.TryUpgrade(file, 2, out string error), error);

            CollectionAssert.AreEqual(new[] { 2 }, order);
            Assert.AreEqual(3, (int)file["version"]);
        }

        [TestCase(0)]
        [TestCase(-5)]
        public void SaveFileMigrator_WhenVersionIsMissing_TreatsTheFileAsVersionOne(int fileVersion)
        {
            List<int> order = new List<int>();
            SaveFileMigrator migrator = new SaveFileMigrator(2, new ISaveFileMigration[] { new RecordingMigration(1, order) });
            JObject file = new JObject();

            Assert.AreEqual(1, SaveFileMigrator.NormalizeVersion(fileVersion));
            Assert.IsTrue(migrator.TryUpgrade(file, fileVersion, out string error), error);

            CollectionAssert.AreEqual(new[] { 1 }, order);
            Assert.AreEqual(2, (int)file["version"]);
        }

        [Test]
        public void SaveFileMigrator_WhenFileIsNewerThanTheGame_FailsWithoutChangingTheFile()
        {
            List<int> order = new List<int>();
            SaveFileMigrator migrator = new SaveFileMigrator(2, new ISaveFileMigration[] { new RecordingMigration(1, order) });
            JObject file = new JObject { ["version"] = 3, ["entries"] = new JObject { ["a"] = 1 } };
            string before = file.ToString();

            Assert.IsFalse(migrator.TryUpgrade(file, 3, out string error));

            StringAssert.Contains("新しい版", error);
            CollectionAssert.IsEmpty(order);
            Assert.AreEqual(before, file.ToString());
        }

        [Test]
        public void SaveFileMigrator_WhenAStepThrows_FailsAndStopsTheChain()
        {
            List<int> order = new List<int>();
            SaveFileMigrator migrator = new SaveFileMigrator(4, new ISaveFileMigration[]
            {
                new RecordingMigration(1, order), new ThrowingMigration(2), new RecordingMigration(3, order),
            });
            JObject file = new JObject { ["version"] = 1 };

            Assert.IsFalse(migrator.TryUpgrade(file, 1, out string error));

            StringAssert.Contains("版 2 から 3", error);
            CollectionAssert.AreEqual(new[] { 1 }, order);
        }

        [Test]
        public void SaveFileMigrator_WhenFileIsNull_Fails()
        {
            Assert.IsFalse(SaveFileMigrator.Default.TryUpgrade(null, 1, out string error));
            Assert.IsNotNull(error);
        }

        [Test]
        public void SaveFileMigrator_WhenStepsAreMissingDuplicatedOrOutOfRange_RejectsTheConfiguration()
        {
            List<int> order = new List<int>();
            Assert.Throws<ArgumentException>(() => new SaveFileMigrator(3, new ISaveFileMigration[] { new RecordingMigration(1, order) }));
            Assert.Throws<ArgumentException>(() => new SaveFileMigrator(2, new ISaveFileMigration[]
            {
                new RecordingMigration(1, order), new RecordingMigration(1, order),
            }));
            Assert.Throws<ArgumentException>(() => new SaveFileMigrator(2, new ISaveFileMigration[]
            {
                new RecordingMigration(1, order), new RecordingMigration(2, order),
            }));
            Assert.Throws<ArgumentException>(() => new SaveFileMigrator(2, new ISaveFileMigration[]
            {
                new RecordingMigration(0, order), new RecordingMigration(1, order),
            }));
            Assert.Throws<ArgumentException>(() => new SaveFileMigrator(2, new ISaveFileMigration[] { null }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SaveFileMigrator(0, Array.Empty<ISaveFileMigration>()));
            Assert.DoesNotThrow(() => new SaveFileMigrator(1, null));
        }

        private sealed class RecordingMigration : ISaveFileMigration
        {
            private readonly List<int> _order;

            public RecordingMigration(int fromVersion, List<int> order)
            {
                FromVersion = fromVersion;
                _order = order;
            }

            public int FromVersion { get; }

            public void Migrate(JObject file)
            {
                // 移行処理が呼ばれた時点で、版が自分の変換元になっていることも確かめる。
                Assert.AreEqual(FromVersion, SaveFileMigrator.NormalizeVersion(file["version"]?.Value<int>() ?? 0));
                _order.Add(FromVersion);
            }
        }

        private sealed class ThrowingMigration : ISaveFileMigration
        {
            public ThrowingMigration(int fromVersion)
            {
                FromVersion = fromVersion;
            }

            public int FromVersion { get; }

            public void Migrate(JObject file) => throw new InvalidOperationException("変換できない");
        }
    }
}
