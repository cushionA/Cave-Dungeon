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
    public sealed class ExpeditionLaunchTests
    {
        private const string k_CampScene = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private const string k_NextScene = "Assets/Scenes/NextExpeditionStart.unity";
        private const string k_SavePoint = "expedition.entry-camp";
        private const string k_CycleEntry = "ExpeditionPlaythrough";

        private string _directory;
        private SaveDataStore _store;

        [SetUp]
        public void CreateStore()
        {
            _directory = Path.Combine(Path.GetTempPath(), "ExpeditionLaunch-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_directory, "saves"));
            _store = new SaveDataStore(_directory);
        }

        [TearDown]
        public void RemoveStore() => Directory.Delete(_directory, recursive: true);

        [Test]
        public void ReadSlot_OnlyAbsentPrimaryAndBackupIsEmpty()
        {
            Assert.AreEqual(ExpeditionSlotStatus.Empty, Read(0).Status);
            File.WriteAllText(SlotFile(0) + SaveDataStore.k_TempExtension, "Interrupted write");
            Assert.AreEqual(ExpeditionSlotStatus.Empty, Read(0).Status);

            Assert.IsTrue(_store.TryWriteToDisk(new SaveSlotData(0)));
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Read(0).Status);
            Assert.AreEqual(ExpeditionSlotStatus.Empty, Read(1).Status);
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Read(-1).Status);
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Read(SaveManager.k_MaxSlots).Status);
        }

        [Test]
        public void ReadSlot_UsesRecordedCheckpointAheadOfEarlierCycleStart()
        {
            using var world = new GameManagerCore();
            world.Saves.SetActiveSlot(1);
            StartNextCycle(world);
            SaveCheckpoint(world);
            string timestamp = _store.ReadFromDisk(1).timestamp;
            string contents = File.ReadAllText(SlotFile(1));

            ExpeditionSlot slot = Read(1);

            Assert.AreEqual(ExpeditionSlotStatus.Ready, slot.Status);
            Assert.AreEqual(k_CampScene, slot.ScenePath);
            Assert.AreEqual(k_SavePoint, slot.SavePointId);
            Assert.AreEqual(2, slot.CycleNumber);
            Assert.AreEqual(timestamp, slot.Timestamp);
            Assert.AreEqual(contents, File.ReadAllText(SlotFile(1)));
        }

        [Test]
        public void ReadSlot_RequiresAnExactEnabledSceneForNextCycle()
        {
            using var world = new GameManagerCore();
            StartNextCycle(world);

            ExpeditionSlot slot = Read(0);
            Assert.AreEqual(ExpeditionSlotStatus.Ready, slot.Status);
            Assert.AreEqual(k_NextScene, slot.ScenePath);
            Assert.IsTrue(string.IsNullOrEmpty(slot.SavePointId));
            Assert.AreEqual(2, slot.CycleNumber);
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable,
                ExpeditionLaunch.ReadSlot(_store, 0, path => path == "Assets/Scenes/Other/NextExpeditionStart.unity").Status);
        }

        [Test]
        public void ReadSlot_NextCycleRouteRequiresAValidCycleOfAtLeastTwo()
        {
            using var world = new GameManagerCore();
            StartNextCycle(world);
            SaveSlotData saved = _store.ReadFromDisk(0);

            foreach (object invalid in new object[] { 1, "2" })
            {
                saved.entries[k_CycleEntry] = invalid;
                Assert.IsTrue(_store.TryWriteToDisk(saved));
                Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Read(0).Status);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReadSlot_PresentInvalidCheckpointPreventsFallbackToNextCycle(bool nullEntry)
        {
            using var world = new GameManagerCore();
            StartNextCycle(world);
            SaveSlotData saved = _store.ReadFromDisk(0);
            saved.entries[ExpeditionCheckpoint.k_SaveId] = nullEntry ? null : new JObject
            {
                ["scenePath"] = k_CampScene,
                ["savePointId"] = k_SavePoint,
                ["hp"] = 0,
                ["mp"] = 20,
                ["stamina"] = 30,
                ["armor"] = 0,
            };
            Assert.IsTrue(_store.TryWriteToDisk(saved));

            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Read(0).Status);
        }

        [Test]
        public void ReadSlot_LegacyCheckpointUsesCycleOneButMalformedCycleIsUnavailable()
        {
            using var world = new GameManagerCore();
            SaveCheckpoint(world);
            SaveSlotData saved = _store.ReadFromDisk(0);
            Assert.IsTrue(saved.entries.Remove(k_CycleEntry));
            Assert.IsTrue(_store.TryWriteToDisk(saved));
            ExpeditionSlot legacy = Read(0);
            Assert.AreEqual(ExpeditionSlotStatus.Ready, legacy.Status);
            Assert.AreEqual(1, legacy.CycleNumber);

            saved.entries[k_CycleEntry] = "2";
            Assert.IsTrue(_store.TryWriteToDisk(saved));
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Read(0).Status);
        }

        [Test]
        public void ReadSlot_BackupOnlyCanContinueAndCorruptionNeverMarksItEmpty()
        {
            using var world = new GameManagerCore();
            SaveCheckpoint(world);
            File.Copy(SlotFile(0), SlotFile(1));
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Read(1).Status, "The embedded slot must match.");

            string backup = SlotFile(0) + SaveDataStore.k_BackupExtension;
            File.Move(SlotFile(0), backup);
            Assert.AreEqual(ExpeditionSlotStatus.Ready, Read(0).Status);
            File.WriteAllText(backup, "{");
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Read(0).Status);
            Assert.AreEqual("{", File.ReadAllText(backup));
        }

        [Test]
        public void ReadSlot_OuterNullEntryRequiresAnIntactBackupForTheWholeCheckpoint()
        {
            using GameManagerCore writer = new GameManagerCore();
            ItemEntry key = new ItemEntry { itemId = 9130, category = ItemCategory.KeyItem, count = 1, maxStack = 1 };
            Assert.AreEqual(1, writer.WorldItems.Collect("vault", key));
            writer.Inventory.Add(4201, ItemCategory.Weapon, 1, 1);
            writer.Inventory.Add(4101, ItemCategory.Consumable, 3, 10);
            Assert.IsTrue(writer.CombatLoadout.TryEquipWeapon(4201));
            Assert.IsTrue(writer.ConsumableBelt.TryAssign(0, 4101));
            SaveCheckpoint(writer);
            writer.Flags.SetGlobalFlag("vault.opened", true);
            SaveCheckpoint(writer);
            string path = SlotFile(0);
            JObject file = JObject.Parse(File.ReadAllText(path));
            file["entries"][writer.Inventory.SaveId] = JValue.CreateNull();
            string corrupted = file.ToString();
            File.WriteAllText(path, corrupted);

            using GameManagerCore reader = new GameManagerCore();
            Assert.AreEqual(ExpeditionSlotStatus.Ready, ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => true).Status);
            Assert.IsTrue(ExpeditionLaunch.TryRestoreCheckpoint(reader.Saves, Read(0), k_CampScene, k_SavePoint, out _, null));
            Assert.AreEqual(1, reader.Inventory.GetCount(9130, ItemCategory.KeyItem));
            Assert.AreEqual(0, reader.WorldItems.GetRemaining("vault", key));
            Assert.AreEqual(4201, reader.CombatLoadout.WeaponId);
            Assert.AreEqual(4101, reader.ConsumableBelt.GetItemId(0));
            Assert.IsFalse(reader.Flags.GetGlobalFlag("vault.opened"));

            File.Delete(path + SaveDataStore.k_BackupExtension);
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => true).Status);
            Assert.IsFalse(ExpeditionLaunch.TryRestoreCheckpoint(reader.Saves, Read(0), k_CampScene, k_SavePoint, out _, null));
            Assert.AreEqual(0, reader.Saves.ActiveSlotIndex);
            Assert.AreEqual(1UL, reader.Saves.LoadRevision);
            Assert.AreEqual(1, reader.Inventory.GetCount(9130, ItemCategory.KeyItem));
            Assert.AreEqual(corrupted, File.ReadAllText(path));
        }

        [Test]
        public void ReadSlot_NullPayloadAndMissingKeyRemainDifferentValidEntries()
        {
            using GameManagerCore world = new GameManagerCore();
            SaveCheckpoint(world);
            SaveSlotData data = _store.ReadFromDisk(0);
            data.entries["optional"] = null;
            data.entries.Remove(world.Inventory.SaveId);
            Assert.IsTrue(_store.TryWriteToDisk(data));
            ExpeditionSlot slot = Read(0);
            Assert.AreEqual(ExpeditionSlotStatus.Ready, slot.Status);
            Assert.IsNull(slot.Data.entries["optional"]);
            Assert.IsFalse(slot.Data.entries.ContainsKey(world.Inventory.SaveId));
        }

        [Test]
        public void ReadSlot_TypedGrowthDataRejectsImplicitJsonNumberConversions()
        {
            using GameManagerCore world = new GameManagerCore();
            SaveTypeRegistry.RegisterType<LevelUpSaveData>();
            SaveCheckpoint(world);
            string path = SlotFile(0);
            JObject file = JObject.Parse(File.ReadAllText(path));
            file["entries"][world.PlayerLevel.SaveId]["json"] = "{\"level\":2,\"allocatedStats\":{\"vit\":1.5}}";
            string broken = file.ToString();
            File.WriteAllText(path, broken);
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Read(0).Status);
            Assert.AreEqual(broken, File.ReadAllText(path));
        }

        [Test]
        public void Retry_CorruptPrimaryCannotPutItsSaleProceedsIntoThePreviousInventory()
        {
            using GameManagerCore world = new GameManagerCore();
            world.Inventory.Add(4101, ItemCategory.Consumable, 3, 10);
            SaveCheckpoint(world);
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(ShopLogic.TrySell(world.Currency, world.Inventory, 4101, ItemCategory.Consumable, 20));
            }
            SaveCheckpoint(world);
            Assert.AreEqual(24, world.Currency.RetryBalance);
            string path = SlotFile(0);
            string backup = File.ReadAllText(path + SaveDataStore.k_BackupExtension);
            JObject damaged = JObject.Parse(File.ReadAllText(path));
            damaged["entries"][world.Inventory.SaveId] = JValue.CreateNull();
            string primary = damaged.ToString();
            File.WriteAllText(path, primary);

            Assert.IsFalse(ExpeditionRetry.TryPrepare(_store, 0, world.Currency.CaptureDefeatBalance(),
                _ => true, out ExpeditionRetry rejected, out bool returnToTitle));
            Assert.IsTrue(returnToTitle);
            Assert.IsNull(rejected);
            Assert.AreEqual(0UL, world.Saves.LoadRevision);
            Assert.AreEqual(primary, File.ReadAllText(path));
            Assert.AreEqual(backup, File.ReadAllText(path + SaveDataStore.k_BackupExtension));

            // タイトルからバックアップを明示的に選び直せば、以降はこの保存内容から再挑戦できる。
            using GameManagerCore resumed = new GameManagerCore();
            Assert.IsTrue(ExpeditionLaunch.TryRestoreCheckpoint(resumed.Saves, Read(0), k_CampScene, k_SavePoint, out _, null));
            Assert.AreEqual(0, resumed.Currency.Balance);
            Assert.AreEqual(3, resumed.Inventory.GetConsumableCount(4101));
            resumed.Currency.Add(10);
            Assert.IsTrue(ExpeditionRetry.TryPrepare(_store, 0, resumed.Currency.CaptureDefeatBalance(),
                _ => true, out ExpeditionRetry retry, out _));
            Assert.IsTrue(retry.TryRestoreCheckpoint(resumed.Saves, k_CampScene, k_SavePoint, out _, _ => true));
            Assert.AreEqual(8, resumed.Currency.Balance);
            Assert.AreEqual(3, resumed.Inventory.GetConsumableCount(4101));
            Assert.IsTrue(ExpeditionRetry.TryPrepare(_store, 0, resumed.Currency.CaptureDefeatBalance(),
                _ => true, out _, out _), "再挑戦で書き戻した本文を次の基準にする");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Retry_ImportWithTheSameTimestampAndBalanceCannotInheritTheDefeatedFunds(bool pendingSave)
        {
            using GameManagerCore world = new GameManagerCore();
            world.Currency.Add(20);
            SaveCheckpoint(world);
            ExpeditionCheckpoint.AutosaveTicket ticket = new ExpeditionCheckpoint.AutosaveTicket(world.Saves, _store);
            world.Currency.Add(7);
            string path = SlotFile(0);
            string original = File.ReadAllText(path);
            string imported = original.Replace(k_SavePoint, "expedition.other-camp");
            Assert.AreNotEqual(original, imported);
            File.WriteAllText(path, imported);
            if (pendingSave)
            {
                ExpeditionCheckpoint.PendingWrite write = ticket.Begin(k_CampScene, k_SavePoint,
                    new CharacterVitals { currentHp = 50 });
                Assert.IsNotNull(write);
                write.Finish();
                Assert.IsFalse(write.Succeeded);
            }
            Assert.IsFalse(ExpeditionRetry.TryPrepare(_store, 0, world.Currency.CaptureDefeatBalance(),
                _ => true, out ExpeditionRetry retry, out bool returnToTitle));
            Assert.IsTrue(returnToTitle);
            Assert.IsNull(retry);
            Assert.AreEqual(imported, File.ReadAllText(path));
            Assert.AreEqual(27, world.Currency.Balance);
        }

        [Test]
        public void Retry_FailedManualSaveKeepsThePreviousTradeBoundaryAndVisitFlags()
        {
            using GameManagerCore world = new GameManagerCore();
            world.Inventory.Add(4101, ItemCategory.Consumable, 1, 10);
            SaveCheckpoint(world);
            string original = File.ReadAllText(SlotFile(0));
            Assert.IsTrue(ShopLogic.TrySell(world.Currency, world.Inventory, 4101, ItemCategory.Consumable, 20));
            Directory.CreateDirectory(SlotFile(0) + SaveDataStore.k_TempExtension);
            CharacterVitals wounded = new CharacterVitals { currentHp = 10, maxHp = 100 };
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\] 一時ファイル書き込みに失敗しました"));
            Assert.IsFalse(ExpeditionCheckpoint.TrySaveCurrentSlot(world.Saves, _store, k_CampScene,
                "new-camp", wounded, out _, world.Flags, "new-visit"));
            Assert.IsFalse(world.Flags.GetGlobalFlag("new-visit"));
            Assert.AreEqual(original, File.ReadAllText(SlotFile(0)));
            Assert.AreEqual(8, world.Currency.Balance);
            Assert.IsTrue(world.Currency.CaptureDefeatBalance().TryResolve(out int balance));
            Assert.AreEqual(0, balance);
        }

        [Test]
        public void Retry_UnsavedSalesAndBuybacksAreCancelledIncludingNewlyCollectedItems()
        {
            using GameManagerCore world = new GameManagerCore();
            world.Inventory.Add(4101, ItemCategory.Consumable, 3, 10);
            SaveCheckpoint(world);
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(ShopLogic.TrySell(world.Currency, world.Inventory, world.InventoryFavorites,
                    world.ShopBuyback, "entry", 4101, ItemCategory.Consumable, 20));
            }
            Assert.AreEqual(24, world.Currency.Balance);
            Assert.AreEqual(0, world.Currency.RetryBalance);
            Assert.AreEqual(BuybackResult.Bought,
                ShopLogic.BuyBack(world.Currency, world.Inventory, world.ShopBuyback, "entry", 0, 10));
            ItemEntry drop = new ItemEntry { itemId = 9100, category = ItemCategory.Material, count = 1, maxStack = 10 };
            Assert.AreEqual(1, world.WorldItems.Collect("drop", drop));
            Assert.IsTrue(ShopLogic.TrySell(world.Currency, world.Inventory, 9100, ItemCategory.Material, 20));
            Assert.AreEqual(24, world.Currency.Balance);
            Assert.AreEqual(0, world.Currency.RetryBalance);

            Assert.IsTrue(ExpeditionRetry.TryPrepare(_store, 0, world.Currency.RetryBalance,
                path => path == k_CampScene, out ExpeditionRetry retry));
            Assert.IsTrue(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => true));
            Assert.AreEqual(0, world.Currency.Balance);
            Assert.AreEqual(3, world.Inventory.GetConsumableCount(4101));
            Assert.AreEqual(0, world.Inventory.GetCount(9100, ItemCategory.Material));
            Assert.AreEqual(1, world.WorldItems.GetRemaining("drop", drop));
            world.ShopBuyback.Synchronize(world.Saves.ActiveSlotRevision, world.Saves.LoadRevision);
            Assert.AreEqual(0, world.ShopBuyback.Count("entry"));
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void Retry_PurchaseIsRevertedWithItsStockAndOnePenaltyEvenAfterWriteFailure(int limit)
        {
            using GameManagerCore world = new GameManagerCore();
            world.Currency.Add(20);
            SaveCheckpoint(world);
            Assert.IsTrue(ShopLogic.TryBuy(world.Currency, world.Inventory, world.ShopStock, "entry.4244",
                limit, 4244, ItemCategory.CompanionMagic, 20, 1));
            Assert.AreEqual(0, world.Currency.Balance);
            Assert.AreEqual(20, world.Currency.RetryBalance);
            Assert.IsTrue(ExpeditionRetry.TryPrepare(_store, 0, world.Currency.RetryBalance,
                path => path == k_CampScene, out ExpeditionRetry retry));
            string temp = SlotFile(0) + SaveDataStore.k_TempExtension;
            Directory.CreateDirectory(temp);
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\] 一時ファイル書き込みに失敗しました"));
            Assert.IsFalse(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => true));
            Assert.AreEqual(0, world.Currency.Balance);
            Assert.AreEqual(20, world.Currency.RetryBalance);
            Assert.AreEqual(1, world.Inventory.GetCount(4244, ItemCategory.CompanionMagic));
            Assert.AreEqual(limit == 1 ? 0 : -1, world.ShopStock.Remaining("entry.4244", limit));
            Directory.Delete(temp);

            Assert.IsTrue(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => true));
            Assert.AreEqual(16, world.Currency.Balance);
            Assert.AreEqual(16, world.Currency.RetryBalance);
            using GameManagerCore restarted = new GameManagerCore();
            Assert.IsTrue(ExpeditionLaunch.TryRestoreCheckpoint(restarted.Saves, Read(0), k_CampScene, k_SavePoint, out _, null));
            Assert.AreEqual(16, restarted.Currency.Balance);
            Assert.AreEqual(0, restarted.Inventory.GetCount(4244, ItemCategory.CompanionMagic));
            Assert.AreEqual(limit, restarted.ShopStock.Remaining("entry.4244", limit));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Retry_AutosaveConfirmsOnlyTradesUpToCaptureAndOnlyOnSuccess(bool succeed)
        {
            using GameManagerCore world = new GameManagerCore();
            world.Inventory.Add(4101, ItemCategory.Consumable, 2, 10);
            SaveCheckpoint(world);
            Assert.IsTrue(ShopLogic.TrySell(world.Currency, world.Inventory, 4101, ItemCategory.Consumable, 20));
            ExpeditionCheckpoint.AutosaveTicket ticket = new ExpeditionCheckpoint.AutosaveTicket(world.Saves, _store);
            bool accept = true;
            ExpeditionCheckpoint.PendingWrite pending = ticket.Begin(k_CampScene, k_SavePoint, new CharacterVitals { currentHp = 80 }, () => accept);
            Assert.NotNull(pending);
            accept = succeed;
            Assert.IsTrue(ShopLogic.TrySell(world.Currency, world.Inventory, 4101, ItemCategory.Consumable, 20));
            world.Currency.Add(5);
            CurrencyManager.DefeatBalance atDeath = world.Currency.CaptureDefeatBalance();
            Assert.IsFalse(atDeath.TryResolve(out _));
            world.Currency.Add(3);
            pending.Finish();
            Assert.AreEqual(succeed, pending.Succeeded);
            Assert.AreEqual(24, world.Currency.Balance);
            Assert.AreEqual(succeed ? 16 : 8, world.Currency.RetryBalance);
            Assert.IsTrue(atDeath.TryResolve(out int baseBalance));
            Assert.AreEqual(succeed ? 13 : 5, baseBalance);
            Assert.IsTrue(ExpeditionRetry.TryPrepare(_store, 0, atDeath,
                path => path == k_CampScene, out ExpeditionRetry retry, out _));
            Assert.IsTrue(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => true));
            Assert.AreEqual(succeed ? 11 : 4, world.Currency.Balance);
            Assert.AreEqual(succeed ? 1 : 2, world.Inventory.GetConsumableCount(4101));
        }

        [Test]
        public void Retry_ReplaysOnlyAffordableNonTradeDebitsAndSaturatesIncomeWithoutShopProceeds()
        {
            using GameManagerCore world = new GameManagerCore();
            world.Inventory.Add(4101, ItemCategory.Consumable, 2, 10);
            SaveCheckpoint(world);
            Assert.IsTrue(ShopLogic.TrySell(world.Currency, world.Inventory, 4101, ItemCategory.Consumable, 20));
            Assert.IsTrue(world.Currency.TrySpend(7));
            Assert.AreEqual(0, world.Currency.RetryBalance);
            world.Currency.Add(int.MaxValue - 4);
            Assert.IsTrue(ShopLogic.TrySell(world.Currency, world.Inventory, 4101, ItemCategory.Consumable, 20));
            world.Currency.Add(2);
            Assert.AreEqual(int.MaxValue, world.Currency.Balance);
            Assert.AreEqual(int.MaxValue - 2, world.Currency.RetryBalance);
            Assert.IsTrue(world.Currency.TrySpend(5));
            Assert.AreEqual(int.MaxValue - 7, world.Currency.RetryBalance);
            SaveCheckpoint(world);
            Assert.AreEqual(world.Currency.Balance, world.Currency.RetryBalance);
        }

        [Test]
        public void Retry_AfterPlacement_DurablyRestoresTheSameSlotWithOnePenalty()
        {
            using var world = new GameManagerCore();
            world.Currency.Add(120);
            SaveCheckpoint(world);
            string otherSlot = File.ReadAllText(SlotFile(0));
            world.Saves.SetActiveSlot(1);
            SaveCheckpoint(world);
            Assert.IsTrue(ExpeditionRetry.TryPrepare(_store, 1, 67, path => path == k_CampScene, out ExpeditionRetry retry));
            int loaded = 0;
            world.Saves.Loaded += slot =>
            {
                loaded++;
                Assert.AreEqual(1, slot);
                Assert.AreEqual(54, world.Currency.Balance);
                Assert.AreEqual(54, _store.ReadFromDisk(1).entries[world.Currency.SaveId]);
            };

            bool placed = false;
            Assert.IsTrue(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, resources =>
            {
                placed = true;
                Assert.AreEqual(100, resources.Hp);
                Assert.AreEqual(120, _store.ReadFromDisk(1).entries[world.Currency.SaveId]);
                return true;
            }));
            Assert.IsTrue(placed);
            Assert.AreEqual(1, loaded);
            Assert.AreEqual(54, world.Currency.Balance);
            Assert.AreEqual(54, _store.ReadFromDisk(1).entries[world.Currency.SaveId]);
            Assert.AreEqual(otherSlot, File.ReadAllText(SlotFile(0)));
            Assert.IsFalse(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => true));
            Assert.AreEqual(1, loaded);
        }

        [Test]
        public void Retry_WhenDiskWriteFails_RollsBackAndAllowsTheSameAttemptAgain()
        {
            using var world = new GameManagerCore();
            world.Currency.Add(120);
            SaveCheckpoint(world);
            world.Flags.SetGlobalFlag("unsaved", true);
            string original = File.ReadAllText(SlotFile(0));
            Assert.IsTrue(ExpeditionRetry.TryPrepare(_store, 0, 67, path => path == k_CampScene, out ExpeditionRetry retry));
            string temp = SlotFile(0) + SaveDataStore.k_TempExtension;
            Directory.CreateDirectory(temp);

            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\] 一時ファイル書き込みに失敗しました"));
            Assert.IsFalse(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => true));
            Assert.AreEqual(original, File.ReadAllText(SlotFile(0)));
            Assert.AreEqual(120, world.Currency.Balance);
            Assert.IsTrue(world.Flags.GetGlobalFlag("unsaved"));
            Assert.AreEqual(0UL, world.Saves.LoadRevision);

            Directory.Delete(temp);
            Assert.IsTrue(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => true));
            Assert.AreEqual(54, world.Currency.Balance);
            Assert.IsFalse(world.Flags.GetGlobalFlag("unsaved"));
            Assert.AreEqual(1UL, world.Saves.LoadRevision);
        }

        [Test]
        public void Retry_FileChangedDuringSerializationDoesNotGetReplacedByThePenalty()
        {
            using GameManagerCore world = new GameManagerCore();
            world.Currency.Add(120);
            SaveCheckpoint(world);
            SaveTypeRegistry.RegisterType<ListingThreadProbe>();
            SaveSlotData saved = _store.ReadFromDisk(0);
            saved.entries["probe"] = new ListingThreadProbe();
            Assert.IsTrue(_store.TryWriteToDisk(saved));
            Assert.IsTrue(ExpeditionRetry.TryPrepare(_store, 0, 67, _ => true, out ExpeditionRetry retry));
            string path = SlotFile(0);
            JObject imported = JObject.Parse(File.ReadAllText(path));
            imported["timestamp"] = "external";
            string replacement = imported.ToString();
            ListingThreadProbe.WhenWritten = () => File.WriteAllText(path, replacement);
            try
            {
                Assert.IsFalse(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => true));
                Assert.AreEqual(replacement, File.ReadAllText(path));
                Assert.AreEqual(120, world.Currency.Balance);
                Assert.AreEqual(0UL, world.Saves.LoadRevision);
            }
            finally { ListingThreadProbe.WhenWritten = null; }
        }

        [Test]
        public void Retry_RejectsDifferentSlotsUnplacedKnightsAndAReplacedCheckpoint()
        {
            using var world = new GameManagerCore();
            world.Currency.Add(120);
            SaveCheckpoint(world);
            string original = File.ReadAllText(SlotFile(0));
            Assert.IsTrue(ExpeditionRetry.TryPrepare(_store, 0, 67, path => path == k_CampScene, out ExpeditionRetry retry));
            Assert.IsTrue(retry.IsCheckpointCurrent());
            world.Saves.SetActiveSlot(1);
            Assert.IsFalse(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => true));
            world.Saves.SetActiveSlot(0);
            Assert.IsFalse(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => false));
            Assert.AreEqual(120, world.Currency.Balance);
            Assert.AreEqual(original, File.ReadAllText(SlotFile(0)));

            SaveSlotData newer = _store.ReadFromDisk(0);
            newer.entries[world.Currency.SaveId] = 130;
            Assert.IsTrue(_store.TryWriteToDisk(newer));
            Assert.IsFalse(retry.IsCheckpointCurrent());
            bool attempted = false;
            Assert.IsFalse(retry.TryRestoreCheckpoint(world.Saves, k_CampScene, k_SavePoint, out _, _ => attempted = true));
            Assert.IsFalse(attempted);
            Assert.AreEqual(130, _store.ReadFromDisk(0).entries[world.Currency.SaveId]);
        }

        [Test]
        public void ListSummary_UsesTheSameRouteAsLaunchForNewLegacyAndBackupOnlyFiles()
        {
            var nextCycle = new SaveSlotData(0);
            nextCycle.entries[k_CycleEntry] = 2;
            nextCycle.entries[ExpeditionNextPlaythrough.k_SaveId] = new JObject { ["startScenePath"] = k_NextScene };
            Assert.IsTrue(_store.TryWriteToDisk(nextCycle));
            CheckSummary();
            SaveListingCheckpoint();
            CheckSummary();
            string path = SlotFile(0);
            JObject legacy = JObject.Parse(File.ReadAllText(path));
            legacy.Remove("expeditionSummary");
            legacy.Remove("summaryHash");
            File.WriteAllText(path, legacy.ToString());
            CheckSummary();
            File.Copy(path, path + SaveDataStore.k_BackupExtension, true);
            File.Delete(path);
            CheckSummary();
            File.WriteAllText(path, "not json");
            CheckSummary();
            File.WriteAllText(path + SaveDataStore.k_BackupExtension, "bad backup");
            CheckSummary();
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Summary().Status);
            _store.DeleteSlot(0);
            Assert.AreEqual(ExpeditionSlotStatus.Empty, Summary().Status);

            ExpeditionSlotSummary Summary() => ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => true);
            void CheckSummary()
            {
                ExpeditionSlot full = Read(0);
                ExpeditionSlotSummary summary = Summary();
                Assert.AreEqual((full.Status, full.Timestamp, full.ScenePath, full.SavePointId, full.CycleNumber),
                    (summary.Status, summary.Timestamp, summary.ScenePath, summary.SavePointId, summary.CycleNumber));
            }
        }

        [Test]
        public void ListSummary_RechecksExternalSameLengthEditsIncludingCorruptUnrelatedEntriesAndBackup()
        {
            SaveListingCheckpoint();
            SaveSlotData saved = _store.ReadFromDisk(0);
            saved.entries["extra"] = 88888;
            _store.WriteToDisk(saved);
            string path = SlotFile(0);
            string original = File.ReadAllText(path);
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            Assert.AreEqual(k_SavePoint, Summary().SavePointId);
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => false).Status);

            // 同じ長さ・更新日時の外部編集でも、表示と選択時の本文を食い違わせない。
            string differentPoint = k_SavePoint.Replace("camp", "mine");
            File.WriteAllText(path, original.Replace(k_SavePoint, differentPoint));
            File.SetLastWriteTimeUtc(path, stamp);
            Assert.AreEqual(differentPoint, Summary().SavePointId);
            string corrupt = File.ReadAllText(path).Replace("88888", "xxxxx");
            File.WriteAllText(path, corrupt);
            File.SetLastWriteTimeUtc(path, stamp);
            Assert.AreEqual(k_SavePoint, Summary().SavePointId, "Broken nested payload must fall back to the older backup.");
            File.Delete(path + SaveDataStore.k_BackupExtension);
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Summary().Status);

            ExpeditionSlotSummary Summary() => ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => true);
        }

        // 拡張ヘッダを持たない旧ビルドの SaveFileData / SaveEntryData と同じJSON契約。
        private sealed class LegacyFile
        {
            public int version { get; set; }
            public int slotIndex { get; set; }
            public string timestamp { get; set; }
            public System.Collections.Generic.Dictionary<string, LegacyEntry> entries { get; set; }
        }

        private sealed class LegacyEntry
        {
            public string typeName { get; set; }
            public string json { get; set; }
        }

        [Test]
        public void SaveWithSummary_LegacyDtoReadsTheOriginalCheckpointAndOtherEntries()
        {
            SaveListingCheckpoint();
            SaveSlotData saved = _store.ReadFromDisk(0);
            saved.entries["story"] = "line 1\n物語";
            Assert.IsTrue(_store.TryWriteToDisk(saved));

            string file = File.ReadAllText(SlotFile(0));
            Assert.That(file, Does.Contain("\"summaryHash\"").And.Contain("\"expeditionSummary\""));
            LegacyFile legacy = Newtonsoft.Json.JsonConvert.DeserializeObject<LegacyFile>(file);
            Assert.AreEqual((SaveDataStore.k_CurrentVersion, saved.slotIndex, saved.timestamp),
                (legacy.version, legacy.slotIndex, legacy.timestamp));
            CollectionAssert.AreEquivalent(saved.entries.Keys, legacy.entries.Keys);
            Assert.AreEqual(typeof(string).FullName, legacy.entries["story"].typeName);
            Assert.AreEqual(saved.entries["story"], Newtonsoft.Json.JsonConvert.DeserializeObject<string>(legacy.entries["story"].json));
            JObject checkpoint = JObject.Parse(legacy.entries[ExpeditionCheckpoint.k_SaveId].json);
            Assert.AreEqual((k_CampScene, k_SavePoint, 100), ((string)checkpoint["scenePath"],
                (string)checkpoint["savePointId"], (int)checkpoint["hp"]));
        }

        [Serializable]
        private sealed class ListingThreadProbe
        {
            internal static int DeserializedOn;
            internal static Action WhenRead;
            internal static Action WhenWritten;
            [System.Runtime.Serialization.OnSerializing]
            private void Serializing(System.Runtime.Serialization.StreamingContext context) => WhenWritten?.Invoke();

            [System.Runtime.Serialization.OnDeserialized]
            private void Deserialized(System.Runtime.Serialization.StreamingContext context)
            {
                DeserializedOn = Environment.CurrentManagedThreadId;
                WhenRead?.Invoke();
            }
        }

        [Test]
        public void ListSummaries_ValidatesLegacyPayloadOffTheCallingThreadAndSupportsCancellation()
        {
            SaveListingCheckpoint();
            SaveTypeRegistry.RegisterType<ListingThreadProbe>();
            SaveSlotData saved = _store.ReadFromDisk(0);
            saved.entries["ListingThreadProbe"] = new ListingThreadProbe();
            _store.WriteToDisk(saved);
            string path = SlotFile(0);
            JObject legacy = JObject.Parse(File.ReadAllText(path));
            legacy.Remove("expeditionSummary");
            legacy.Remove("summaryHash");
            File.WriteAllText(path, legacy.ToString());

            ListingThreadProbe.DeserializedOn = 0;
            var listing = ExpeditionLaunch.ReadSlotSummariesAsync(_store, 0, 3, default);
            Assert.IsTrue(((IAsyncResult)listing).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(8)));
            ExpeditionSlotSummary[] slots = listing.GetAwaiter().GetResult();
            Assert.AreEqual(ExpeditionSlotStatus.Ready, slots[0].Status);
            Assert.AreEqual(ExpeditionSlotStatus.Empty, slots[2].Status);
            Assert.That(ListingThreadProbe.DeserializedOn, Is.Not.Zero.And.Not.EqualTo(Environment.CurrentManagedThreadId));

            using var stop = new System.Threading.CancellationTokenSource();
            stop.Cancel();
            Assert.Catch<OperationCanceledException>(() =>
                ExpeditionLaunch.ReadSlotSummariesAsync(_store, 0, 3, stop.Token).GetAwaiter().GetResult());
        }

        [Test]
        public void ListSummary_ARejectedPrimaryUsesItsValidatedBackupAndANewFileCanBecomeReady()
        {
            SaveListingCheckpoint();
            SaveTypeRegistry.RegisterType<ListingThreadProbe>();
            SaveSlotData saved = _store.ReadFromDisk(0);
            string backupTimestamp = saved.timestamp;
            saved.timestamp = "new primary";
            saved.entries["brokenOnRestore"] = new ListingThreadProbe();
            Assert.IsTrue(_store.TryWriteToDisk(saved));
            ListingThreadProbe.WhenRead = () => throw new FormatException("Invalid saved payload");
            try
            {
                Assert.AreEqual("new primary", Summary().Timestamp);
                Assert.AreEqual(backupTimestamp, Read(0).Timestamp);
                Assert.AreEqual(backupTimestamp, Summary().Timestamp);
                File.Delete(SlotFile(0) + SaveDataStore.k_BackupExtension);
                Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Summary().Status);

                saved.entries.Remove("brokenOnRestore");
                saved.timestamp = "replacement";
                Assert.IsTrue(_store.TryWriteToDisk(saved));
                Assert.AreEqual("replacement", Summary().Timestamp);
            }
            finally { ListingThreadProbe.WhenRead = null; }

            ExpeditionSlotSummary Summary() => ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => true);
        }

        [Test]
        public void ListSummaries_UnrelatedSynchronousReadCanFinishWhileLegacyValidationIsPaused()
        {
            SaveListingCheckpoint();
            SaveTypeRegistry.RegisterType<ListingThreadProbe>();
            SaveSlotData saved = _store.ReadFromDisk(0);
            saved.entries["ListingThreadProbe"] = new ListingThreadProbe();
            _store.WriteToDisk(saved);
            JObject legacy = JObject.Parse(File.ReadAllText(SlotFile(0)));
            legacy.Remove("expeditionSummary");
            legacy.Remove("summaryHash");
            File.WriteAllText(SlotFile(0), legacy.ToString());
            File.Copy(SlotFile(0) + SaveDataStore.k_BackupExtension, SlotFile(1));
            var entered = new System.Threading.Tasks.TaskCompletionSource<bool>();
            var release = new System.Threading.Tasks.TaskCompletionSource<bool>();
            ListingThreadProbe.WhenRead = () =>
            {
                entered.TrySetResult(true);
                release.Task.Wait(TimeSpan.FromSeconds(8));
            };
            var worker = ExpeditionLaunch.ReadSlotSummariesAsync(_store, 0, 1, default);
            try
            {
                Assert.IsTrue(entered.Task.Wait(TimeSpan.FromSeconds(5)));
                var other = System.Threading.Tasks.Task.Run(() => ExpeditionLaunch.ReadSlotSummary(_store, 1, _ => true));
                Assert.IsTrue(other.Wait(TimeSpan.FromSeconds(3)), "A different slot must not wait for the blocked worker.");
                Assert.AreEqual(ExpeditionSlotStatus.Unavailable, other.Result.Status, "The copy still has embedded slot 0.");
            }
            finally
            {
                release.TrySetResult(true);
                worker.GetAwaiter().GetResult();
                ListingThreadProbe.WhenRead = null;
            }
        }

        private void SaveListingCheckpoint()
        {
            var vitals = new CharacterVitals { currentHp = 30, maxHp = 100, maxMp = 50, maxStamina = 60 };
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(new SaveManager(), _store, k_CampScene, k_SavePoint, vitals, out _));
        }

        private ExpeditionSlot Read(int slot) => ExpeditionLaunch.ReadSlot(_store, slot,
            scene => scene == k_CampScene || scene == k_NextScene);

        private string SlotFile(int slot) => Path.Combine(_directory, "saves", $"slot_{slot}.json");

        private void StartNextCycle(GameManagerCore world)
        {
            world.NextPlaythrough.MarkCleared();
            Assert.IsTrue(world.NextPlaythrough.TryBeginNextPlaythrough(world.Saves.ActiveSlotIndex,
                world.Saves.LoadRevision, 1, k_NextScene, _store));
        }

        private void SaveCheckpoint(GameManagerCore world)
        {
            CharacterVitals vitals = new CharacterVitals
            {
                currentHp = 30, maxHp = 100, maxMp = 50, maxStamina = 60f,
            };
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(world.Saves, _store, k_CampScene, k_SavePoint,
                vitals, out _));
        }
    }
}
