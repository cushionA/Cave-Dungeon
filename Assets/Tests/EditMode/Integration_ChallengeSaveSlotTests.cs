using System;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// チャレンジの解放状態と自己ベスト記録が、SaveManager のスロット切り替えで前のスロットから漏れないことを検証する。
    /// </summary>
    public class Integration_ChallengeSaveSlotTests
    {
        private const int k_SlotWithoutChallenge = 0;
        private const int k_SlotWithChallenge = 1;
        private const string k_ChallengeId = "boss_rush_01";

        private SaveManager _saveManager;
        private ChallengeManager _challenges;
        private LeaderboardManager _leaderboard;

        [SetUp]
        public void SetUp()
        {
            _saveManager = new SaveManager();
            _challenges = new ChallengeManager();
            _leaderboard = new LeaderboardManager();
        }

        [Test]
        public void ChallengeSave_WhenLoadingSlotWithoutEntries_ShouldResetUnlocksAndRecords()
        {
            _saveManager.Register(new CurrencyManager(100));
            _saveManager.Save(k_SlotWithoutChallenge);

            RegisterAndRecordClear();
            _saveManager.Save(k_SlotWithChallenge);

            Assert.IsTrue(_saveManager.Load(k_SlotWithoutChallenge));

            Assert.IsFalse(_challenges.IsUnlocked(k_ChallengeId));
            Assert.AreEqual(0, _challenges.GetUnlockedChallengeIds().Length);
            Assert.AreEqual(0, _leaderboard.GetAllRecords().Length);
            Assert.AreEqual(0, _leaderboard.GetAttemptCount(k_ChallengeId));
            Assert.IsFalse(_leaderboard.HasCleared(k_ChallengeId));
            Assert.AreEqual(float.MaxValue, _leaderboard.GetBestRecord(k_ChallengeId).bestTime);
        }

        [Test]
        public void ChallengeSave_WhenSwitchingSlotsBackAndForth_ShouldRestoreEachSlotState()
        {
            _saveManager.Register(new CurrencyManager(100));
            _saveManager.Save(k_SlotWithoutChallenge);

            RegisterAndRecordClear();
            _saveManager.Save(k_SlotWithChallenge);

            Assert.IsTrue(_saveManager.Load(k_SlotWithoutChallenge));
            Assert.IsTrue(_saveManager.Load(k_SlotWithChallenge));

            Assert.IsTrue(_challenges.IsUnlocked(k_ChallengeId));
            Assert.AreEqual(1, _leaderboard.GetAttemptCount(k_ChallengeId));
            Assert.IsTrue(_leaderboard.HasCleared(k_ChallengeId));

            Assert.IsTrue(_saveManager.Load(k_SlotWithoutChallenge));
            Assert.IsFalse(_challenges.IsUnlocked(k_ChallengeId));
            Assert.AreEqual(0, _leaderboard.GetAllRecords().Length);
        }

        [Test]
        public void ChallengeSave_WhenLoadingSlotWithoutEntries_ShouldCountFailureWithoutBest()
        {
            _saveManager.Register(new CurrencyManager(100));
            _saveManager.Save(k_SlotWithoutChallenge);
            RegisterAndRecordClear();

            Assert.IsTrue(_saveManager.Load(k_SlotWithoutChallenge));
            bool isNewRecord = _leaderboard.UpdateRecord(CreateResult(ChallengeState.Failed));

            Assert.IsFalse(isNewRecord);
            Assert.AreEqual(1, _leaderboard.GetAttemptCount(k_ChallengeId));
            Assert.IsFalse(_leaderboard.HasCleared(k_ChallengeId));
            Assert.AreEqual(float.MaxValue, _leaderboard.GetBestRecord(k_ChallengeId).bestTime);
            Assert.AreEqual(ChallengeRank.None, _leaderboard.GetBestRecord(k_ChallengeId).rank);
            Assert.AreEqual(0, _leaderboard.GetBestRecord(k_ChallengeId).bestScore);
            Assert.IsTrue(_leaderboard.UpdateRecord(CreateResult(ChallengeState.Completed)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ChallengeSave_UnknownPayloadType_RestoresJsonArrays(bool records)
        {
            RegisterAndRecordClear();
            SaveSlotData saved = _saveManager.Save(k_SlotWithChallenge);
            string key = records ? _leaderboard.SaveId : _challenges.SaveId;
            // SaveDataStore は型登録前や別ランタイムで型名が一致しない項目を JSON のまま返す。
            saved.entries[key] = JArray.FromObject(saved.entries[key]);
            _challenges.Deserialize(null);
            _leaderboard.Deserialize(null);
            Assert.IsTrue(_saveManager.Load(k_SlotWithChallenge));
            Assert.IsTrue(_challenges.IsUnlocked(k_ChallengeId));
            Assert.AreEqual(8000, _leaderboard.GetBestRecord(k_ChallengeId).bestScore);
            Assert.AreEqual(1, _leaderboard.GetAttemptCount(k_ChallengeId));
        }

        [Test]
        public void ChallengeSave_ExpeditionCore_RestoresUnlocksAndPerEventBests()
        {
            using GameManagerCore world = new GameManagerCore();
            world.Initialize();
            SaveSlotData empty = world.Saves.Save(k_SlotWithoutChallenge);
            Assert.That(empty.entries, Contains.Key(_challenges.SaveId));
            Assert.That(empty.entries, Contains.Key(_leaderboard.SaveId));
            world.Challenges.UnlockChallenge(k_ChallengeId);
            world.Leaderboard.UpdateRecord(CreateResult(ChallengeState.Completed));
            world.Leaderboard.UpdateRecord(new ChallengeResult { challengeId = "second", state = ChallengeState.Failed });
            string folder = Path.Combine(Path.GetTempPath(), "ChallengeSlot_" + Guid.NewGuid().ToString("N"));
            try
            {
                SaveDataStore store = new SaveDataStore(folder);
                Assert.IsTrue(store.TryWriteToDisk(world.Saves.Save(k_SlotWithChallenge)));
                Assert.IsTrue(world.Saves.Load(k_SlotWithoutChallenge));
                Assert.AreEqual(0, world.Leaderboard.GetAllRecords().Length);
                Assert.IsFalse(world.Challenges.IsUnlocked(k_ChallengeId));

                world.Saves.SetSlotData(k_SlotWithChallenge, store.ReadFromDisk(k_SlotWithChallenge));
                Assert.IsTrue(world.Saves.Load(k_SlotWithChallenge));
                Assert.IsTrue(world.Challenges.IsUnlocked(k_ChallengeId));
                Assert.AreEqual(8000, world.Leaderboard.GetBestRecord(k_ChallengeId).bestScore);
                Assert.AreEqual(1, world.Leaderboard.GetBestRecord(k_ChallengeId).clearCount);
                Assert.AreEqual(1, world.Leaderboard.GetAttemptCount("second"));
                Assert.IsFalse(world.Leaderboard.HasCleared("second"));
            }
            finally
            {
                if (Directory.Exists(folder)) { Directory.Delete(folder, true); }
            }
        }

        private void RegisterAndRecordClear()
        {
            _saveManager.Register(_challenges);
            _saveManager.Register(_leaderboard);
            _challenges.UnlockChallenge(k_ChallengeId);
            _leaderboard.UpdateRecord(CreateResult(ChallengeState.Completed));
        }

        private static ChallengeResult CreateResult(ChallengeState state)
        {
            return new ChallengeResult
            {
                challengeId = k_ChallengeId,
                rank = ChallengeRank.Gold,
                state = state,
                clearTime = 95.5f,
                score = 8000,
            };
        }
    }
}
