using System;
using System.IO;
using System.Text.RegularExpressions;
using Game.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.EditMode
{
    public sealed class SisterProgressionTests
    {
        [TestCase(1, 2, 30, 105, 1.1f, 0.40f, 5)]
        [TestCase(4, 2, 30, 105, 1.1f, 0.40f, 5)]
        [TestCase(5, 3, 70, 245, 1.2f, 0.50f, 12)]
        [TestCase(11, 3, 70, 245, 1.2f, 0.50f, 12)]
        [TestCase(12, 4, 110, 385, 1.3f, 0.60f, 20)]
        [TestCase(19, 4, 110, 385, 1.3f, 0.60f, 20)]
        [TestCase(20, 5, 150, 525, 1.4f, 0.70f, 0)]
        [TestCase(21, 5, 150, 525, 1.4f, 0.70f, 0)]
        public void Altar_OnlyDistinctDefeatsCount_AdvancesAllEarnedLevelsOnce(
            int count, int level, int mp, int reserveMp, float magic, float guard, int next)
        {
            SisterProgression progress = new();
            Assert.IsFalse(progress.RecordDefeat(null));
            Assert.IsFalse(progress.RecordDefeat("  "));
            for (int i = 0; i < count; i++)
            {
                Assert.IsTrue(progress.RecordDefeat("captain-" + i));
                Assert.IsFalse(progress.RecordDefeat("captain-" + i));
            }
            Assert.AreEqual(count, progress.DefeatCount);
            Assert.AreEqual(1, progress.Level);
            Assert.AreEqual(0, progress.MaxMpBonus);
            Assert.AreEqual(0, progress.ReserveMpBonus);
            Assert.AreEqual(1f, progress.MagicMultiplier);
            Assert.AreEqual(0.3f, progress.GuardStrength);
            Assert.AreEqual(level, progress.PendingLevel);
            Assert.IsFalse(progress.CanPray);

            progress.AdvanceAtAltar();
            Assert.IsTrue(progress.CanPray);
            progress.AdvanceAtAltar();
            Assert.AreEqual(level, progress.Level);
            Assert.AreEqual(mp, progress.MaxMpBonus);
            Assert.AreEqual(reserveMp, progress.ReserveMpBonus);
            Assert.AreEqual(magic, progress.MagicMultiplier);
            Assert.AreEqual(guard, progress.GuardStrength);
            Assert.AreEqual(next, progress.NextRequiredDefeats);
        }

        [Test]
        public void Altar_OnlyForgivenessPromotes_AndSavingPreservesTheCurrentLevel()
        {
            using GameManagerCore core = new();
            SisterProgression progress = core.SisterProgression;
            progress.RecordDefeat("boss");
            core.Saves.Save(0);
            Assert.AreEqual(1, progress.Level);
            Assert.IsFalse(progress.CanPray);

            progress.AdvanceAtAltar();
            Assert.AreEqual(2, progress.Level);
            Assert.IsTrue(progress.CanPray);
            core.Saves.Save(1);
            progress.RecordDefeat("new");
            Assert.IsTrue(core.Saves.Load(1));
            Assert.AreEqual(2, progress.Level);
            Assert.IsTrue(progress.CanPray);
            Assert.AreEqual(1, progress.DefeatCount);
            Assert.IsFalse(progress.RecordDefeat("boss"));
            Assert.IsTrue(core.Saves.Load(0));
            Assert.AreEqual(1, progress.Level);
            Assert.AreEqual(2, progress.PendingLevel);
            core.Saves.SetSlotData(2, new SaveSlotData(2));
            Assert.IsTrue(core.Saves.Load(2));
            Assert.AreEqual(1, progress.Level);
            Assert.AreEqual(0, progress.DefeatCount);
            Assert.AreEqual(1, progress.NextRequiredDefeats);
            Assert.IsFalse(progress.CanPray);
        }

        [Test]
        public void Altar_AdvancedFiresOnceAfterPromotion_AndNeverDuringLoad()
        {
            using GameManagerCore core = new();
            SisterProgression progress = core.SisterProgression;
            int advanced = 0;
            int observedLevel = 0;
            progress.Advanced += () =>
            {
                advanced++;
                observedLevel = progress.Level;
            };

            core.Saves.Save(0);
            progress.AdvanceAtAltar();
            progress.RecordDefeat("first");
            progress.RecordDefeat("second");
            progress.RecordDefeat("third");
            progress.RecordDefeat("fourth");
            progress.RecordDefeat("fifth");
            Assert.AreEqual(0, advanced);
            progress.AdvanceAtAltar();
            Assert.AreEqual(1, advanced);
            Assert.AreEqual(3, observedLevel);
            progress.AdvanceAtAltar();
            core.Saves.Save(1);
            Assert.AreEqual(1, advanced);
            Assert.IsTrue(core.Saves.Load(0));
            Assert.AreEqual(1, progress.Level);
            Assert.IsTrue(core.Saves.Load(1));
            Assert.AreEqual(3, progress.Level);
            Assert.AreEqual(1, advanced);
        }

        [Test]
        public void Save_ColdStartAndNextPlaythrough_KeepTheLevelAndPendingDefeats()
        {
            string folder = Path.Combine(Path.GetTempPath(), "SisterProgression-" + Guid.NewGuid().ToString("N"));
            try
            {
                SaveDataStore store = new(folder);
                using GameManagerCore original = new();
                original.SisterProgression.RecordDefeat("first");
                original.SisterProgression.AdvanceAtAltar();
                original.SisterProgression.RecordDefeat("second");
                original.SisterProgression.RecordDefeat("third");
                original.SisterProgression.RecordDefeat("fourth");
                original.SisterProgression.RecordDefeat("fifth");
                Assert.IsTrue(store.TryWriteToDisk(original.Saves.Save(0)));

                using GameManagerCore resumed = new();
                resumed.Saves.SetSlotData(0, store.ReadFromDisk(0));
                Assert.IsTrue(resumed.Saves.Load(0));
                Assert.AreEqual(2, resumed.SisterProgression.Level);
                Assert.AreEqual(3, resumed.SisterProgression.PendingLevel);
                Assert.IsFalse(resumed.SisterProgression.RecordDefeat("third"));
                resumed.NextPlaythrough.MarkCleared();
                Assert.IsTrue(resumed.NextPlaythrough.TryBeginNextPlaythrough(
                    0, resumed.Saves.LoadRevision, 1, "Assets/Scenes/ExpeditionEntrance.unity", store));
                Assert.AreEqual(2, resumed.SisterProgression.Level);
                Assert.AreEqual(5, resumed.SisterProgression.DefeatCount);
                Assert.AreEqual(3, resumed.SisterProgression.PendingLevel);

                using GameManagerCore next = new();
                Assert.IsTrue(next.NextPlaythrough.TryRestoreStartSlot(
                    0, "Assets/Scenes/ExpeditionEntrance.unity", store));
                Assert.AreEqual(2, next.SisterProgression.Level);
                Assert.AreEqual(5, next.SisterProgression.DefeatCount);
                Assert.AreEqual(3, next.SisterProgression.PendingLevel);
                Assert.IsFalse(next.SisterProgression.RecordDefeat("first"));
                next.SisterProgression.AdvanceAtAltar();
                Assert.AreEqual(3, next.SisterProgression.Level);
            }
            finally
            {
                if (Directory.Exists(folder)) { Directory.Delete(folder, true); }
            }
        }

        [Test]
        public void BlessingShards_LegacySlotRestoresOnlyPlacementsAndConfirmedLevel()
        {
            using GameManagerCore core = new();
            SisterProgression progress = core.SisterProgression;
            core.Saves.Save(1);
            SaveSlotData legacy = core.Saves.Save(0);
            legacy.entries[progress.SaveId] = new JObject
            {
                ["level"] = 2,
                ["defeatedIds"] = new JArray("captain/3", "boss/a", "captain/5", "boss/b", "boss/c"),
            };
            Assert.IsTrue(core.Saves.Load(0));
            Assert.AreEqual(5, progress.ShardCount);
            Assert.AreEqual(2, progress.Level);
            Assert.AreEqual(3, progress.PendingLevel);
            Assert.IsFalse(progress.RecordDefeat("boss/a"));
            Assert.IsTrue(core.Saves.Load(1));
            Assert.Zero(progress.ShardCount);
            Assert.AreEqual(1, progress.Level);
            Assert.IsTrue(core.Saves.Load(0));
            progress.AdvanceAtAltar();
            Assert.IsNotNull(core.Saves.Save(0));
            Assert.IsTrue(core.Saves.Load(1));
            Assert.IsTrue(core.Saves.Load(0));
            Assert.AreEqual(5, progress.ShardCount);
            Assert.AreEqual(3, progress.Level);
            Assert.IsFalse(progress.RecordDefeat("captain/3"));
        }

        [TestCase(3, "unique")]
        [TestCase(2, "boss")]
        [TestCase(2, " ")]
        public void Load_InvalidProgressLeavesTheCurrentSlotIntact(int level, string secondId)
        {
            using GameManagerCore core = new();
            SisterProgression progress = core.SisterProgression;
            progress.RecordDefeat("current");
            SaveSlotData invalid = core.Saves.Save(1);
            invalid.entries[progress.SaveId] = new JObject
            {
                ["level"] = level,
                ["defeatedIds"] = new JArray("boss", secondId),
            };
            LogAssert.Expect(LogType.Error, new Regex("スロットの事前検証に失敗しました"));
            Assert.IsFalse(core.Saves.Load(1));
            Assert.AreEqual(1, progress.DefeatCount);
            Assert.IsFalse(progress.RecordDefeat("current"));
            Assert.AreEqual(2, progress.PendingLevel);
        }
    }
}
