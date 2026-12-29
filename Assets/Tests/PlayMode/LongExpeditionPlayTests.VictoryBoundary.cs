#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        private const string k_FinalBoss = "long-expedition.boss.defeated";
        private const string k_FinalCache = "long-expedition.24.cache";
        private static readonly ItemEntry s_FinalDraught = new()
        {
            itemId = 4101, category = ItemCategory.Consumable, count = 3, maxStack = 99
        };

        [UnityTest]
        public IEnumerator FinalReachVictory_DeathAfterDefeat_RetriesFromVictoryWithCurrencyPenalty()
            => VerifyFinalReachRecovery(retry: true);

        [UnityTest]
        public IEnumerator FinalReachVictory_InterruptBeforeAndAfterBell_KeepsVictoryAndUnlocksCycleOnlyAtBell()
            => VerifyFinalReachRecovery(retry: false);

        [UnityTest]
        public IEnumerator FinalReachVictory_SlowPriorWriteAndLethalHit_StillRetainsVictory()
            => VerifyFinalReachRecovery(retry: true, hasOverlap: true);

        [UnityTest]
        public IEnumerator FinalReachVictory_RingBellThenLethalHit_StillUnlocksNextCycle()
            => VerifyFinalReachRecovery(retry: true, shouldRing: true);

        [UnityTest]
        public IEnumerator FinalReachVictory_SlowArrivalThenBell_PreservesCompletion()
            => VerifyFinalReachRecovery(retry: true, hasOverlap: true, shouldRing: true);

        [UnityTest]
        public IEnumerator FinalReachVictory_SlowArrivalThenBellWhileAlive_CommitsAllThreeInOrder()
            => VerifyFinalReachRecovery(retry: false, hasOverlap: true, shouldRing: true);

        [UnityTest]
        public IEnumerator FinalReachVictory_SlowArrivalThenBrokenBellCapture_PreservesVictory()
            => VerifyFinalReachRecovery(retry: true, hasOverlap: true, shouldRing: true, failure: BellFailure.Capture);

        [UnityTest]
        public IEnumerator FinalReachVictory_SlowArrivalThenBrokenBellWrite_PreservesVictory()
            => VerifyFinalReachRecovery(retry: true, hasOverlap: true, shouldRing: true, failure: BellFailure.Write);

        [UnityTest]
        public IEnumerator FinalReachVictory_SavedVictoryThenBrokenBellCapture_PreservesVictory()
            => VerifyFinalReachRecovery(retry: true, shouldRing: true, failure: BellFailure.Capture);

        [UnityTest]
        public IEnumerator FinalReachVictory_SlotRoundTripInvalidatesAllThreeRequests()
            => VerifyFinalReachRecovery(retry: true, hasOverlap: true, shouldRing: true, failure: BellFailure.ChangeSlot);

        private enum BellFailure : byte { None, Capture, Write, ChangeSlot }

        private IEnumerator VerifyFinalReachRecovery(bool retry, bool hasOverlap = false, bool shouldRing = false,
            BellFailure failure = BellFailure.None)
        {
            using System.Threading.ManualResetEventSlim release = new();
            using System.Threading.ManualResetEventSlim entered = new();
            void DelayWrite()
            {
                CompletionPoint.Store.AutosavePreparedForTest = () =>
                {
                    entered.Set();
                    if (!release.Wait(System.TimeSpan.FromSeconds(30))) { throw new System.TimeoutException(); }
                };
            }

            IEnumerator WaitUntilWriting()
            {
                yield return new WaitUntil(() => entered.IsSet, System.TimeSpan.FromSeconds(8),
                    () => Assert.Fail("先行保存が準備されませんでした。"));
                CompletionPoint.Store.AutosavePreparedForTest = null;
            }

            if (hasOverlap && shouldRing)
            {
                yield return LoadReach(k_Count - 1);
                yield return ArrivalSave.WaitForPendingSave();
                Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag(k_Visited + "reach-23"));
                DelayWrite();
            }
            yield return LoadReach(k_Count);
            if (hasOverlap && shouldRing) { yield return WaitUntilWriting(); }
            else { yield return ArrivalSave.WaitForPendingSave(); }
            int slot = GameManager.Saves.ActiveSlotIndex;
            string camp = CompletionPoint.SavePointId;
            var arrival = Rewards(GameManager.PlayerLevel, GameManager.Inventory, GameManager.Currency);
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag(k_Visited + "reach-24"));

            Scene last = SceneManager.GetSceneByPath(Reach(k_Count));
            Lever3D[] levers = All<Lever3D>(last).OrderBy(lever => lever.transform.position.z).ToArray();
            Assert.AreEqual(3, levers.Length);
            Pull(levers[0]);
            WorldItemPickup3D chest = All<WorldItemPickup3D>(last).Single();
            PlaceAt(chest.transform.position.z - 1f, chest.transform.position.x);
            Assert.IsTrue(chest.GetComponent<NpcInteraction3D>().TryInteract(_knight));
            Assert.IsFalse(chest.HasItems);
            Pull(levers[1]);
            yield return null;
            Assert.IsFalse(IsClosed(last, "Relay gate"));

            BossEncounter3D encounter = All<BossEncounter3D>(last).Single();
            PlaceAt((k_Count - 1) * k_Length + 390f);
            for (int i = 0; i < 120 && !encounter.IsRunning; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(encounter.IsRunning);
            CharacterActor3D boss = encounter.ActiveBoss;
            Vector3 origin = boss.transform.position;
            DamageData shot = retry ? CaptureLastShot(boss) : default;
            var before = Rewards(GameManager.PlayerLevel, GameManager.Inventory, GameManager.Currency);
            if (hasOverlap && !shouldRing)
            {
                DelayWrite();
                GameManager.Flags.SetLocalFlag(Reach(8), k_FinalBoss, true);
                yield return WaitUntilWriting();
            }
            Defeat(boss);
            yield return null;
            Assert.AreEqual(ChallengeState.Completed, encounter.Result.state);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(Reach(k_Count), k_FinalBoss));
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(k_CompletionFlag));
            Assert.IsFalse(GameManager.NextPlaythrough.CanBeginNext);
            Assert.AreEqual(DisplayStyle.None, CyclePanel.Q<Button>("next-cycle-open").style.display.value);
            var victory = Rewards(GameManager.PlayerLevel, GameManager.Inventory, GameManager.Currency);
            Assert.AreNotEqual((before.level, before.exp), (victory.level, victory.exp));
            Assert.Greater(victory.balance, before.balance);
            Assert.AreEqual(arrival.draughts + s_FinalDraught.count, victory.draughts);

            if (retry)
            {
                if (failure == BellFailure.Capture && !hasOverlap) { yield return ArrivalSave.WaitForPendingSave(); }
                if (shouldRing) { RingWithFailure(levers[2], failure); }
                if (failure == BellFailure.ChangeSlot)
                {
                    GameManager.Saves.SetActiveSlot(1);
                    GameManager.Saves.SetActiveSlot(slot);
                    release.Set();
                    yield return ArrivalSave.WaitForPendingSave();
                    Assert.IsFalse(CompletionPoint.Store.HasSlotFile(1));
                    Assert.IsFalse(ReadArrivalFlags().GetGlobalFlag(k_Visited + "reach-24"));
                    yield break;
                }
                // 撃破前に発射した弾を、番人の死亡後に命中させる。
                Assert.IsTrue(_knight.GetComponent<DamageReceiver>()
                    .ReceiveProjectileDamage3D(shot, origin, last.GetPhysicsScene()).isKill);
                CurrencyManager.DefeatBalance funds = GameManager.Currency.CaptureDefeatBalance();
                release.Set();
                yield return ArrivalSave.WaitForPendingSave();
                Assert.IsTrue(ExpeditionRetry.TryPrepare(CompletionPoint.Store, slot, funds,
                    path => path == k_Entrance, out ExpeditionRetry request, out _));
                using var resumed = new GameManagerCore();
                resumed.Saves.SetActiveSlot(slot);
                Assert.IsTrue(request.TryRestoreCheckpoint(resumed.Saves, k_Entrance, camp, out _, _ => true));
                victory.balance -= victory.balance / 5;
                bool isCompleted = shouldRing && failure == BellFailure.None;
                AssertFinalRecord(resumed, victory, isCompleted);
                CheckResume(isCompleted);
                yield break;
            }

            if (hasOverlap)
            {
                ulong revision = GameManager.Saves.ActiveSlotContentRevision;
                Pull(levers[2]);
                release.Set();
                yield return ArrivalSave.WaitForPendingSave();
                Assert.AreEqual(revision + 3, GameManager.Saves.ActiveSlotContentRevision);
                CheckResume(completed: true);
                yield break;
            }

            Vector3 bellPosition = levers[2].transform.position;
            PlaceAt(bellPosition.z - .75f, bellPosition.x);
            yield return ArrivalSave.WaitForPendingSave();
            CheckResume(completed: false);
            Pull(levers[2]);
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag(k_CompletionFlag));
            yield return ArrivalSave.WaitForPendingSave();
            CheckResume(completed: true);
            yield return null;
            Assert.IsTrue(GameManager.NextPlaythrough.CanBeginNext);
            Assert.AreEqual(DisplayStyle.Flex, CyclePanel.Q<Button>("next-cycle-open").style.display.value);

            void CheckResume(bool completed)
            {
                using var resumed = new GameManagerCore();
                resumed.Saves.SetActiveSlot(slot);
                Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves,
                    new SaveDataStore(_saveDirectory), k_Entrance, camp, out _));
                AssertFinalRecord(resumed, victory, completed);
            }
        }

        private void RingWithFailure(Lever3D bell, BellFailure failure)
        {
            if (failure == BellFailure.Capture)
            {
                BrokenCompletionEntry broken = new();
                GameManager.Saves.Register(broken);
                LogAssert.Expect(LogType.Error, "[ExpeditionCheckpoint] オートセーブの取得に失敗しました: 保存項目 'BrokenCompletionEntry' を取得できませんでした: 取得失敗");
                try { Pull(bell); }
                finally { GameManager.Saves.Unregister(broken); }
                return;
            }
            if (failure == BellFailure.Write)
            {
                SaveDataStore store = CompletionPoint.Store;
                store.AutosavePreparedForTest = () =>
                {
                    if (!Directory.EnumerateFiles(_saveDirectory, "*.tmp", SearchOption.AllDirectories)
                        .Any(path => File.ReadAllText(path).Contains(k_CompletionFlag))) { return; }
                    store.AutosavePreparedForTest = null;
                    throw new IOException("鐘の保存失敗");
                };
                LogAssert.Expect(LogType.Error, "[ExpeditionCheckpoint] オートセーブに失敗しました (slot=0): 鐘の保存失敗");
            }
            Pull(bell);
        }

        private DamageData CaptureLastShot(CharacterActor3D boss)
        {
            AttackMotionData motion = new() { motionValue = 1000f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(boss.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext attack));
            DamageData shot = CombatDataHelper.BuildDamageData(boss.ObjectHash, _knight.ObjectHash, motion, attack.AttackStats);
            attack.ApplyTo(ref shot, _knight.Actor);
            shot.isProjectile = true;
            return shot;
        }

        private static (int level, int exp, int draughts, int balance) Rewards(LevelUpLogic player,
            InventoryManager inventory, CurrencyManager currency)
            => (player.Level, player.CurrentExp, inventory.GetConsumableCount(s_FinalDraught.itemId), currency.Balance);

        private static void AssertFinalRecord(GameManagerCore resumed,
            (int level, int exp, int draughts, int balance) expected, bool completed)
        {
            FlagManager flags = resumed.Flags;
            var restored = Rewards(resumed.PlayerLevel, resumed.Inventory, resumed.Currency);
            int remaining = resumed.WorldItems.GetRemaining(k_FinalCache, s_FinalDraught);
            Assert.IsTrue(flags.GetGlobalFlag(k_Visited + "expedition.mock.trailhead"));
            Assert.IsTrue(flags.GetGlobalFlag(k_Visited + "reach-24"));
            Assert.IsTrue(flags.GetGlobalFlag("long-expedition.24.first"));
            Assert.IsTrue(flags.GetGlobalFlag("long-expedition.24.second"));
            Assert.IsTrue(flags.GetLocalFlag(Reach(k_Count), k_FinalBoss));
            Assert.AreEqual(completed, flags.GetGlobalFlag(k_CompletionFlag));
            Assert.AreEqual(completed, resumed.NextPlaythrough.CanBeginNext);
            Assert.AreEqual(0, remaining);
            Assert.AreEqual(expected, restored);
        }
    }
}
#endif
