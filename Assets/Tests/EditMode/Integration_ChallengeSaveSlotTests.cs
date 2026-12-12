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
        public void ChallengeSave_WhenLoadingSlotWithoutEntries_ShouldAllowNewRecordAfterReset()
        {
            _saveManager.Register(new CurrencyManager(100));
            _saveManager.Save(k_SlotWithoutChallenge);
            RegisterAndRecordClear();

            Assert.IsTrue(_saveManager.Load(k_SlotWithoutChallenge));
            bool isNewRecord = _leaderboard.UpdateRecord(CreateResult(ChallengeState.Failed));

            Assert.IsTrue(isNewRecord);
            Assert.AreEqual(1, _leaderboard.GetAttemptCount(k_ChallengeId));
            Assert.IsFalse(_leaderboard.HasCleared(k_ChallengeId));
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
