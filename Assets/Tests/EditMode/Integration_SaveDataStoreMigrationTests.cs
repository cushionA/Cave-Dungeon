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
    /// <summary>
    /// SaveDataStore と SaveFileMigrator の結合テスト（#338）。
    ///
    /// 結合テスト 3 観点:
    /// 1. 既存ロジック呼び出し: 旧版のファイルを移行してから、既存の型復元（SaveTypeRegistry 経由）と .bak への切り替えに乗せる
    /// 2. 状態シーケンス: 旧版の読み込み → 保存で現在の版に書き戻る。読み込みだけではファイルを書き換えない
    /// 3. 境界・不変条件: 新しい版のファイルは読み込まず、古い版の .bak にも切り替えない。タイトルでは空きにも再開可能にもならない
    /// </summary>
    public sealed class Integration_SaveDataStoreMigrationTests
    {
        private const string k_CampScene = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private const string k_SavePoint = "expedition.entry-camp";

        private string _directory;
        private SaveDataStore _v1Store;
        private SaveDataStore _v3Store;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "SaveMigration-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_directory, "saves"));
            _v1Store = new SaveDataStore(_directory);
            _v3Store = new SaveDataStore(_directory, new SaveFileMigrator(3, new ISaveFileMigration[]
            {
                new AddEntryMigration(), new RenameEntryMigration(),
            }));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, true);
            }
        }

        [Test]
        public void SaveDataStoreMigration_WhenFileIsOlder_ChainsStepsBeforeRestoringTypes()
        {
            SaveSlotData original = new SaveSlotData(0);
            original.entries["old-name"] = "hero";
            original.entries["hp"] = 30;
            Assert.IsTrue(_v1Store.TryWriteToDisk(original));
            string contents = File.ReadAllText(SlotFile(0));

            SaveSlotData restored = _v3Store.ReadFromDisk(0);

            Assert.IsNotNull(restored);
            Assert.AreEqual(original.timestamp, restored.timestamp);
            Assert.IsFalse(restored.entries.ContainsKey("old-name"), "版 2 → 3 の改名が適用される");
            Assert.AreEqual("hero", restored.entries["new-name"]);
            Assert.AreEqual(30, Convert.ToInt32(restored.entries["hp"]));
            // 版 1 → 2 で足した項目が、版 2 → 3 の前に存在している（順に適用された）ことを確かめる。
            Assert.AreEqual(7, Convert.ToInt32(restored.entries["added-in-v2"]));
            Assert.AreEqual(contents, File.ReadAllText(SlotFile(0)), "読み込みだけではファイルを書き換えない");
        }

        [Test]
        public void SaveDataStoreMigration_WhenMigratedSlotIsSaved_WritesTheCurrentVersion()
        {
            SaveSlotData original = new SaveSlotData(0);
            original.entries["old-name"] = "hero";
            Assert.IsTrue(_v1Store.TryWriteToDisk(original));

            SaveSlotData migrated = _v3Store.ReadFromDisk(0);
            Assert.IsTrue(_v3Store.TryWriteToDisk(migrated));

            Assert.AreEqual(3, (int)JObject.Parse(File.ReadAllText(SlotFile(0)))["version"]);
            SaveSlotData reread = _v3Store.ReadFromDisk(0);
            Assert.AreEqual("hero", reread.entries["new-name"]);
            Assert.AreEqual(7, Convert.ToInt32(reread.entries["added-in-v2"]));
        }

        [Test]
        public void SaveDataStoreMigration_WhenFileHasNoVersion_ReadsItAsVersionOne()
        {
            File.WriteAllText(SlotFile(0), @"{
  ""slotIndex"": 0,
  ""timestamp"": ""2026-01-02 03:04:05"",
  ""entries"": { ""old-name"": { ""typeName"": ""System.String"", ""json"": ""\""hero\"""" } }
}");

            SaveSlotData restored = _v3Store.ReadFromDisk(0);

            Assert.IsNotNull(restored);
            Assert.AreEqual("2026-01-02 03:04:05", restored.timestamp, "日付らしい文字列を書き換えない");
            Assert.AreEqual("hero", restored.entries["new-name"]);
        }

        [Test]
        public void SaveDataStoreMigration_WhenFileIsNewerThanTheGame_DoesNotFallBackToOlderBackup()
        {
            SaveSlotData older = new SaveSlotData(0);
            older.entries["hp"] = 10;
            Assert.IsTrue(_v1Store.TryWriteToDisk(older));
            SaveSlotData newer = new SaveSlotData(0);
            newer.entries["hp"] = 99;
            Assert.IsTrue(_v3Store.TryWriteToDisk(newer));
            string newerContents = File.ReadAllText(SlotFile(0));
            string backupContents = File.ReadAllText(SlotFile(0) + SaveDataStore.k_BackupExtension);

            // 古い版の .bak で再開させると、その後の保存で新しい版の内容が .bak からも消えるため、切り替えない。
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\].+読み込みに失敗しました.+新しい版"));
            Assert.IsNull(_v1Store.ReadFromDisk(0));

            Assert.AreEqual(newerContents, File.ReadAllText(SlotFile(0)), "読み込みでは新しい版のファイルを書き換えない");
            Assert.AreEqual(backupContents, File.ReadAllText(SlotFile(0) + SaveDataStore.k_BackupExtension));
            Assert.AreEqual(99, Convert.ToInt32(_v3Store.ReadFromDisk(0).entries["hp"]), "新しいゲームでは引き続き読める");
        }

        [Test]
        public void SaveDataStoreMigration_NewVersionWithDifferentEntriesShapeBlocksTheOlderBackup()
        {
            CharacterVitals vitals = new CharacterVitals { currentHp = 30, maxHp = 100 };
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(new SaveManager(), _v1Store,
                k_CampScene, k_SavePoint, vitals, out _));
            string path = SlotFile(0);
            string backup = File.ReadAllText(path);
            File.Move(path, path + SaveDataStore.k_BackupExtension);
            const string future = "{\"slotIndex\":0,\"entries\":[],\"version\":999}";
            File.WriteAllText(path, future);
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\].+読み込みに失敗しました.+新しい版"));
            Assert.IsNull(_v1Store.ReadFromDisk(0));
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Summary(_v1Store).Status);
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Slot(_v1Store).Status);
            Assert.AreEqual(future, File.ReadAllText(path));
            Assert.AreEqual(backup, File.ReadAllText(path + SaveDataStore.k_BackupExtension));
        }

        [Test]
        public void SaveDataStoreMigration_WhenOnlyANewerFileExists_ReturnsNull()
        {
            Assert.IsTrue(_v3Store.TryWriteToDisk(new SaveSlotData(0)));

            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\].+読み込みに失敗しました.+新しい版"));
            Assert.IsNull(_v1Store.ReadFromDisk(0));
        }

        [Test]
        public void SaveDataStoreMigration_WhenAStepThrows_FallsBackToCurrentBackup()
        {
            SaveDataStore brokenStore = new SaveDataStore(_directory, new SaveFileMigrator(2, new ISaveFileMigration[]
            {
                new ThrowingMigration(),
            }));
            SaveSlotData first = new SaveSlotData(0);
            first.entries["hp"] = 1;
            Assert.IsTrue(_v1Store.TryWriteToDisk(first));
            Assert.IsTrue(brokenStore.TryWriteToDisk(new SaveSlotData(0) { entries = { ["hp"] = 2 } }));
            // メインを版 1 に戻し、移行で例外が出る状態にする。直前の版 2 のファイルは .bak に移る。
            Assert.IsTrue(_v1Store.TryWriteToDisk(new SaveSlotData(0) { entries = { ["hp"] = 3 } }));

            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\].+読み込みに失敗しました.+版 1 から 2 への移行に失敗"));
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\].+\.bak からフォールバック復元しました"));
            SaveSlotData restored = brokenStore.ReadFromDisk(0);

            Assert.IsNotNull(restored);
            Assert.AreEqual(2, Convert.ToInt32(restored.entries["hp"]), "移行に失敗したら、壊れたファイルと同じく .bak を使う");
        }

        [Test]
        public void SaveDataStoreMigration_TitleSummary_FollowsTheSameVersionRules()
        {
            CharacterVitals vitals = new CharacterVitals { currentHp = 30, maxHp = 100, maxMp = 50, maxStamina = 60 };
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(new SaveManager(), _v1Store, k_CampScene, k_SavePoint, vitals, out _));

            // 旧版のファイルは、新しいゲームの要約でも移行して読める。
            Assert.AreEqual(ExpeditionSlotStatus.Ready, Summary(_v3Store).Status);
            Assert.AreEqual(ExpeditionSlotStatus.Ready, Slot(_v3Store).Status);

            // 新しいゲームで保存すると要約付きで版 3 になる。古いゲームでは要約も本体も使えない。
            Assert.IsTrue(_v3Store.TryWriteToDisk(_v3Store.ReadFromDisk(0)));
            StringAssert.Contains("\"summaryHash\"", File.ReadAllText(SlotFile(0)));
            Assert.IsTrue(File.Exists(SlotFile(0) + SaveDataStore.k_BackupExtension), "版 1 の .bak が残っている");
            Assert.AreEqual(ExpeditionSlotStatus.Ready, Summary(_v3Store).Status);
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Summary(_v1Store).Status,
                "新しい版の要約を表示せず、版 1 の .bak にも切り替えない");
            // 空き（Empty）ではないため、タイトルの新規開始でも再開でも選べず、古いゲームが上書きすることはない。
            Assert.AreEqual(ExpeditionSlotStatus.Unavailable, Slot(_v1Store).Status);
        }

        private static ExpeditionSlotSummary Summary(SaveDataStore store) => ExpeditionLaunch.ReadSlotSummary(store, 0, _ => true);

        private static ExpeditionSlot Slot(SaveDataStore store) => ExpeditionLaunch.ReadSlot(store, 0, _ => true);

        private string SlotFile(int slot) => Path.Combine(_directory, "saves", $"slot_{slot}.json");

        // 版 1 → 2: 新しい項目を足す。
        private sealed class AddEntryMigration : ISaveFileMigration
        {
            public int FromVersion => 1;

            public void Migrate(JObject file)
            {
                file["entries"]["added-in-v2"] = new JObject { ["typeName"] = typeof(int).FullName, ["json"] = "7" };
            }
        }

        // 版 2 → 3: 項目を改名する。版 1 → 2 で足した項目が先にあることも要求する。
        private sealed class RenameEntryMigration : ISaveFileMigration
        {
            public int FromVersion => 2;

            public void Migrate(JObject file)
            {
                JObject entries = (JObject)file["entries"];
                if (entries["added-in-v2"] == null)
                {
                    throw new InvalidOperationException("版 1 → 2 の移行が先に適用されていない");
                }

                JToken value = entries["old-name"];
                if (value != null)
                {
                    entries.Remove("old-name");
                    entries["new-name"] = value;
                }
            }
        }

        private sealed class ThrowingMigration : ISaveFileMigration
        {
            public int FromVersion => 1;

            public void Migrate(JObject file) => throw new InvalidOperationException("変換できない");
        }
    }
}
