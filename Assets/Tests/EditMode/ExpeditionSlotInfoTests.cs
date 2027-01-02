using System;
using System.IO;
using Game.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    /// <summary>スロット一覧に出すプレイ時間と最終位置（#338）。</summary>
    public sealed class ExpeditionSlotInfoTests
    {
        private const string k_CampScene = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private const string k_SavePoint = "expedition.entry-camp";

        private string _directory;
        private SaveDataStore _store;

        [SetUp]
        public void CreateStore()
        {
            _directory = Path.Combine(Path.GetTempPath(), "ExpeditionSlotInfo-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_directory, "saves"));
            _store = new SaveDataStore(_directory);
        }

        [TearDown]
        public void RemoveStore() => Directory.Delete(_directory, recursive: true);

        [Test]
        public void PlayTime_Add_AccumulatesOnlyFinitePositiveTime()
        {
            ExpeditionPlayTime playTime = new ExpeditionPlayTime();

            playTime.Add(1.5f);
            playTime.Add(-3f);
            playTime.Add(float.NaN);
            playTime.Add(float.PositiveInfinity);
            playTime.Add(0f);
            playTime.Add(2.25f);

            Assert.AreEqual(3.75d, playTime.TotalSeconds, 1e-6);
            Assert.AreEqual(3L, ((ISaveable)playTime).Serialize());
        }

        [Test]
        public void PlayTime_Deserialize_AcceptsWholeNonNegativeSeconds()
        {
            ExpeditionPlayTime playTime = new ExpeditionPlayTime();
            ISaveable saveable = playTime;

            saveable.Deserialize(90L);
            Assert.AreEqual(90d, playTime.TotalSeconds);
            saveable.Deserialize(12);
            Assert.AreEqual(12d, playTime.TotalSeconds);
            saveable.Deserialize(new JValue(3600L));
            Assert.AreEqual(3600d, playTime.TotalSeconds);
        }

        [Test]
        public void PlayTime_WhenLoadedAtLongMaxAndAdded_SerializesWithinLongRange()
        {
            ExpeditionPlayTime playTime = new ExpeditionPlayTime();
            ISaveable saveable = playTime;

            saveable.Deserialize(long.MaxValue);
            playTime.Add(10f);
            long saved = (long)saveable.Serialize();

            Assert.That(saved, Is.GreaterThan(0L));
            Assert.That(playTime.TotalSeconds, Is.LessThan((double)long.MaxValue));
        }

        [TestCase(-1L)]
        [TestCase(1.5d)]
        [TestCase("10")]
        public void PlayTime_ValidateLoad_RejectsInvalidValuesWithoutChangingTime(object invalid)
        {
            ExpeditionPlayTime playTime = new ExpeditionPlayTime();
            playTime.Add(5f);

            Assert.Throws<FormatException>(() => ((ISaveableLoadPreflight)playTime).ValidateLoad(invalid));
            Assert.AreEqual(5d, playTime.TotalSeconds, 1e-6);
        }

        [Test]
        public void PlayTime_MissingEntryAndRollback_RestoreExpectedTime()
        {
            ExpeditionPlayTime playTime = new ExpeditionPlayTime();
            playTime.Add(40f);
            object snapshot = ((ISaveableWithLoadRollback)playTime).CaptureLoadRollback();

            ((ISaveableWithMissingEntry)playTime).RestoreMissingEntry();
            Assert.AreEqual(0d, playTime.TotalSeconds);

            ((ISaveableWithLoadRollback)playTime).RestoreLoadRollback(snapshot);
            Assert.AreEqual(40d, playTime.TotalSeconds, 1e-6);
        }

        [Test]
        public void SlotInfo_CheckpointSave_ListsPlayTimeAndRestoresItOnResume()
        {
            using (GameManagerCore world = new GameManagerCore())
            {
                world.PlayTime.Add(125.7f);
                SaveCheckpoint(world.Saves);
            }

            ExpeditionSlotSummary summary = ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => true);
            Assert.AreEqual(ExpeditionSlotStatus.Ready, summary.Status);
            Assert.AreEqual(125L, summary.PlayTimeSeconds);
            // 一覧の非同期読み込み（保存時の見出しを使う経路）も同じ値になる。
            Assert.AreEqual(125L, ListFirstSlot().PlayTimeSeconds);

            using GameManagerCore resumed = new GameManagerCore();
            resumed.PlayTime.Add(999f);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, _store, k_CampScene, k_SavePoint,
                out _, _ => true));
            Assert.AreEqual(125d, resumed.PlayTime.TotalSeconds);
        }

        [Test]
        public void SlotInfo_SaveWithoutPlayTimeEntry_ListsUnknownAndResumesFromZero()
        {
            // この機能より前のセーブと同じく、プレイ時間の項目を持たない保存にする。
            using (GameManagerCore world = new GameManagerCore())
            {
                SaveCheckpoint(world.Saves);
            }
            SaveSlotData saved = _store.ReadFromDisk(0);
            Assert.IsTrue(saved.entries.Remove(ExpeditionPlayTime.k_SaveId));
            Assert.IsTrue(_store.TryWriteToDisk(saved));

            Assert.AreEqual(-1L, ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => true).PlayTimeSeconds);
            Assert.AreEqual(-1L, ListFirstSlot().PlayTimeSeconds);

            using GameManagerCore resumed = new GameManagerCore();
            resumed.PlayTime.Add(30f);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, _store, k_CampScene, k_SavePoint,
                out _, _ => true));
            Assert.AreEqual(0d, resumed.PlayTime.TotalSeconds);
        }

        [Test]
        public void SlotInfo_LegacyHeaderWithoutPlayTime_ReadsAsUnknown()
        {
            ExpeditionSlotSummary legacy = Newtonsoft.Json.JsonConvert.DeserializeObject<ExpeditionSlotSummary>(
                "{\"Status\":1,\"SlotIndex\":0,\"ScenePath\":\"" + k_CampScene + "\",\"SavePointId\":\"" + k_SavePoint
                + "\",\"CycleNumber\":1,\"Timestamp\":\"2026-12-13 10:00\"}");

            Assert.AreEqual(-1L, legacy.PlayTimeSeconds);
        }

        [TestCase(0L, "0:00")]
        [TestCase(59L, "0:00")]
        [TestCase(60L, "0:01")]
        [TestCase(3599L, "0:59")]
        [TestCase(3600L, "1:00")]
        [TestCase(363_540L, "100:59")]
        public void SlotText_FormatPlayTime_ShowsHoursAndMinutes(long seconds, string expected)
        {
            Assert.AreEqual(expected, ExpeditionSlotText.FormatPlayTime(seconds));
        }

        [Test]
        public void SlotText_FormatPlayTime_UnknownIsNull()
        {
            Assert.IsNull(ExpeditionSlotText.FormatPlayTime(-1L));
        }

        [Test]
        public void SlotText_Format_AddsPlayTimeAndKnownLocationOnlyWhenAvailable()
        {
            ExpeditionSlotSummary withTime = new ExpeditionSlotSummary(ExpeditionSlotStatus.Ready, 0, k_CampScene,
                k_SavePoint, 2, "2026-12-13 10:00", 3660L);
            ExpeditionSlotSummary legacy = new ExpeditionSlotSummary(ExpeditionSlotStatus.Ready, 1, k_CampScene,
                "unknown.point", 1, "2026-12-12 09:00");
            Func<string, string> locations = id => id == k_SavePoint ? "坑道の入口" : null;

            Assert.AreEqual("1　 第2周　2026-12-13 10:00　1:01　坑道の入口", ExpeditionSlotText.Format(0, withTime, locations));
            Assert.AreEqual("2　 第1周　2026-12-12 09:00", ExpeditionSlotText.Format(1, legacy, locations));
            Assert.AreEqual("1　 第2周　2026-12-13 10:00　1:01", ExpeditionSlotText.Format(0, withTime, null));
            Assert.AreEqual("3　 空きスロット",
                ExpeditionSlotText.Format(2, new ExpeditionSlotSummary(ExpeditionSlotStatus.Empty), locations));
            Assert.AreEqual("4　 再開できないセーブ",
                ExpeditionSlotText.Format(3, new ExpeditionSlotSummary(ExpeditionSlotStatus.Unavailable), locations));
        }

        [TestCase(k_CampScene, k_CampScene, "坑道の入口", "坑道（探索中）")]
        [TestCase("Assets/Scenes/LongExpedition3D.unity", "Assets/Scenes/LongExpedition/Reach03.unity",
            "暁鐘遠征の野営地", "第3区画　無人の渡し")]
        [TestCase("Assets/Scenes/LongExpedition3D.unity", "Assets/Scenes/LongExpedition/Reach72.unity",
            "暁鐘遠征の野営地", "第72区画　星渡りの投影台")]
        public void FieldSave_SlotLabelUsesSavedAreaUntilCheckpointReplacesIt(
            string worldPath, string fieldScene, string campLabel, string expected)
        {
            using GameManagerCore world = new();
            CharacterVitals vitals = new() { currentHp = 30, maxHp = 100 };
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveAtCurrentPosition(world.Saves, _store, worldPath,
                k_SavePoint, vitals.Resources, fieldScene, new Pose(Vector3.zero, Quaternion.identity)));
            ExpeditionSlotSummary summary = ListFirstSlot();
            Assert.AreEqual(k_SavePoint, summary.SavePointId);
            Assert.AreEqual(worldPath, summary.ScenePath);
            Assert.That(ExpeditionSlotText.Format(0, summary, _ => campLabel), Does.EndWith(expected));

            Assert.IsTrue(ExpeditionCheckpoint.TryAutosaveCurrentSlot(world.Saves, _store, worldPath, k_SavePoint, vitals.Resources));
            Assert.That(ExpeditionSlotText.Format(0, ListFirstSlot(), _ => campLabel), Does.EndWith(campLabel));
        }

        private void SaveCheckpoint(SaveManager saves)
        {
            CharacterVitals vitals = new CharacterVitals { currentHp = 30, maxHp = 100, maxMp = 50, maxStamina = 60f };
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(saves, _store, k_CampScene, k_SavePoint, vitals, out _));
        }

        private ExpeditionSlotSummary ListFirstSlot()
        {
            // 別の保存先インスタンスで、キャッシュを使わずにファイルの見出しから読む。
            SaveDataStore fresh = new SaveDataStore(_directory);
            ExpeditionSlotSummary[] summaries = ExpeditionLaunch.ReadSlotSummariesAsync(fresh, 0, 1, default)
                .GetAwaiter().GetResult();
            return summaries[0];
        }
    }
}
