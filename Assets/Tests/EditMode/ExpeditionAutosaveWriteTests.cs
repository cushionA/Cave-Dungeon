using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Game.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.EditMode
{
    public sealed class ExpeditionAutosaveWriteTests
    {
        private sealed class Extension : ISaveable
        {
            public string SaveId => "Extension";
            public readonly List<int> Live = new List<int> { 7 };
            public object Serialize() => Live;
            public void Deserialize(object data) { }
        }

        private sealed class TypedValue
        {
            public int amount;
        }

        // JSON can describe this value, but there is no unambiguous constructor for reading it back.
        private sealed class WriteOnlyValue
        {
            public int amount;
            public WriteOnlyValue(int amount) { this.amount = amount; }
            public WriteOnlyValue(string amount) { this.amount = int.Parse(amount); }
        }

        private sealed class TypedExtension<T> : ISaveable
        {
            public string SaveId { get; }
            public object Live;
            public T Restored;

            public TypedExtension(string id, T initial) { SaveId = id; Live = initial; }
            public object Serialize() => Live;
            public void Deserialize(object data) { Restored = (T)data; }
        }

        private static readonly CharacterVitals s_Vitals = new CharacterVitals { currentHp = 18, currentMp = 5, currentStamina = 8 };
        private string _directory;
        private SaveManager _saves;
        private SaveDataStore _store;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Application.temporaryCachePath, "autosave-worker-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _saves = new SaveManager();
            _store = new SaveDataStore(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            _saves.Dispose();
            Directory.Delete(_directory, true);
        }

        private ExpeditionCheckpoint.AutosaveTicket Ticket() => new ExpeditionCheckpoint.AutosaveTicket(_saves, _store);

        [Test]
        public void Worker_CapturesSquadAndDeckCopiesWithoutJsonOnTheCallingThread()
        {
            var unlocks = new ExpeditionAidUnlocks(new FlagManager());
            Assert.IsTrue(unlocks.TryComplete("rescue", new[] { new ExpeditionAidUnlocks.Completion("rescue", "scout") }));
            var squad = new ExpeditionSquad(unlocks, new[] { new ExpeditionSquad.Species("scout", 1) }, 3, 3);
            var decks = new ExpeditionDeckPresets(squad, 2);
            _saves.Register(squad);
            _saves.Register(decks);
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 2) }));
            Assert.IsTrue(decks.TrySave(0, squad.Confirmed));

            int caller = Environment.CurrentManagedThreadId;
            int calls = 0;
            var previous = Newtonsoft.Json.JsonConvert.DefaultSettings;
            try
            {
                Newtonsoft.Json.JsonConvert.DefaultSettings = () =>
                {
                    if (Environment.CurrentManagedThreadId == caller) { calls++; }
                    return previous?.Invoke() ?? new Newtonsoft.Json.JsonSerializerSettings();
                };
                var write = Ticket().Begin("World", "Entry", s_Vitals);
                Assert.NotNull(write);
                int captureCalls = calls;
                Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
                Assert.IsTrue(decks.TrySave(0, squad.Confirmed));
                write.Finish();
                Assert.IsTrue(write.Succeeded);
                Assert.Zero(captureCalls);
            }
            finally { Newtonsoft.Json.JsonConvert.DefaultSettings = previous; }

            Assert.IsTrue(_saves.Load(0));
            Assert.AreEqual(2, squad.ConfirmedCount);
            Assert.IsTrue(decks.TryGet(0, out var restored));
            Assert.AreEqual(2, restored[0].Count);
            Assert.IsFalse(decks.TryGet(1, out _));
            _saves.SetSlotData(0, _store.ReadFromDisk(0));
            Assert.IsTrue(_saves.Load(0));
            Assert.AreEqual(2, squad.ConfirmedCount);
            Assert.IsTrue(decks.TryGet(0, out restored));
            Assert.AreEqual(2, restored[0].Count);
        }

        [Test]
        public void PublishedEntryChangeInvalidatesPendingSaveAndDetachedSlotCannotInvalidateItsSuccessor()
        {
            SaveSlotData published = _saves.Save(0);
            ExpeditionCheckpoint.PendingWrite pending = Ticket().Begin("World", "Entry", s_Vitals);
            Assert.NotNull(pending);
            ulong revision = _saves.ActiveSlotContentRevision;
            published.entries["changed"] = 5;
            Assert.Greater(_saves.ActiveSlotContentRevision, revision);
            pending.Finish();
            Assert.IsFalse(pending.Succeeded);
            Assert.IsFalse(_store.HasSlotFile(0));
            Assert.AreEqual(5, _saves.GetSlotData(0).entries["changed"]);

            SaveSlotData next = _saves.Save(0);
            revision = _saves.ActiveSlotContentRevision;
            published.entries.Remove("changed");
            Assert.AreEqual(revision, _saves.ActiveSlotContentRevision);
            next.entries["new"] = 1;
            next.entries["new"] = 2;
            next.entries.Remove("new");
            Assert.AreEqual(revision + 3UL, _saves.ActiveSlotContentRevision);
            _saves.SetSlotData(0, next);
            revision = _saves.ActiveSlotContentRevision;
            next.timestamp = "modified";
            Assert.AreEqual(revision + 1UL, _saves.ActiveSlotContentRevision);
        }

        [Test]
        public void Worker_CapturesExtensionsBeforeGameplayMutatesThemAndPublishesOnlyAfterCommit()
        {
            Extension extension = new Extension();
            _saves.Register(extension);
            var write = Ticket().Begin("World", "Entry", s_Vitals);
            Assert.NotNull(write);
            extension.Live[0] = 42;
            Assert.IsNull(_saves.GetSlotData(0));
            write.Finish();
            Assert.IsTrue(write.Succeeded);
            CollectionAssert.AreEqual(new[] { 7 }, (List<int>)_saves.GetSlotData(0).entries[extension.SaveId]);
            Assert.That(_store.ReadFromDisk(0).entries[extension.SaveId].ToString(), Does.Not.Contain("42"));
            Assert.IsEmpty(Directory.GetFiles(Path.Combine(_directory, "saves"), "*.tmp"));
        }

        [Test]
        public void Worker_TypedExtensionLoadsTheOriginalTypeAndCapturedValueFromMemory()
        {
            var extension = new TypedExtension<TypedValue>("extension.typed", new TypedValue { amount = 17 });
            var token = new JObject { ["choice"] = "initial" };
            var metadata = new TypedExtension<JObject>("extension.metadata", token);
            _saves.Register(extension);
            _saves.Register(metadata);
            var write = Ticket().Begin("World", "Entry", s_Vitals);
            Assert.NotNull(write);
            ((TypedValue)extension.Live).amount = 42;
            token["choice"] = "later";
            write.Finish();
            Assert.IsTrue(write.Succeeded);

            Assert.IsTrue(_saves.Load(0));
            Assert.AreNotSame(extension.Live, extension.Restored);
            Assert.AreEqual(17, extension.Restored.amount);
            Assert.AreNotSame(token, metadata.Restored);
            Assert.AreEqual("initial", (string)metadata.Restored["choice"]);
        }

        [Test]
        public void Worker_UnrestorableExtensionFailsBeforeReplacingDiskOrTheLoadableMemorySlot()
        {
            var extension = new TypedExtension<TypedValue>("extension.typed", new TypedValue { amount = 17 });
            _saves.Register(extension);
            var initial = Ticket().Begin("World", "Previous", s_Vitals);
            Assert.NotNull(initial);
            initial.Finish();
            Assert.IsTrue(initial.Succeeded);
            SaveSlotData previous = _saves.GetSlotData(0);
            string path = Path.Combine(_directory, "saves", "slot_0.json");
            byte[] previousFile = File.ReadAllBytes(path);

            extension.Live = new WriteOnlyValue(42);
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(extension.SaveId)));
            var failed = Ticket().Begin("World", "New", s_Vitals);
            Assert.NotNull(failed);
            Assert.IsTrue(failed.Poll());
            Assert.IsTrue(failed.WriteFailed);
            Assert.IsFalse(failed.Succeeded);
            Assert.AreSame(previous, _saves.GetSlotData(0));
            CollectionAssert.AreEqual(previousFile, File.ReadAllBytes(path));
            Assert.IsFalse(File.Exists(path + SaveDataStore.k_BackupExtension));
            Assert.IsTrue(_saves.Load(0));
            Assert.AreEqual(17, extension.Restored.amount);
        }

        [TestCase("selection")]
        [TestCase("manual")]
        [TestCase("delete")]
        [TestCase("load")]
        public void Worker_DiscardsCapturedStateIfSlotChangesBeforeCommit(string mutation)
        {
            _saves.SetSlotData(0, new SaveSlotData(0));
            var write = Ticket().Begin("World", "Entry", s_Vitals);
            Assert.NotNull(write);
            switch (mutation)
            {
                case "selection": _saves.SetActiveSlot(1); _saves.SetActiveSlot(0); break;
                case "manual":
                    Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(_saves, _store, "World", "Manual",
                        new CharacterVitals { currentHp = 1, maxHp = 20 }, out _));
                    break;
                case "delete": new SaveDataStore(_directory).DeleteSlot(0); break;
                case "load": Assert.IsTrue(_saves.Load(0)); break;
            }
            var latest = _saves.GetSlotData(0);
            write.Finish();
            Assert.IsFalse(write.Succeeded);
            Assert.AreSame(latest, _saves.GetSlotData(0));
            Assert.AreEqual(mutation == "manual", _store.HasSlotFile(0));
            Assert.IsEmpty(Directory.GetFiles(Path.Combine(_directory, "saves"), "*.tmp"));
        }

        [Test]
        public void Worker_KeepsAnImportedFileEvenWhenItsLengthAndTimestampAreUnchanged()
        {
            var original = new SaveSlotData(0);
            original.entries["Import"] = "ONE";
            _store.WriteToDisk(original);
            string path = Path.Combine(_directory, "saves", "slot_0.json");
            DateTime timestamp = File.GetLastWriteTimeUtc(path);
            string imported = File.ReadAllText(path).Replace("ONE", "TWO");
            bool importAtCommit = false;
            var write = Ticket().Begin("World", "Entry", s_Vitals, () =>
            {
                // Before final promotion, simulate an editor atomically installing an external save.
                if (importAtCommit)
                {
                    importAtCommit = false;
                    string temp = path + ".import";
                    File.WriteAllText(temp, imported);
                    File.SetLastWriteTimeUtc(temp, timestamp);
                    File.Replace(temp, path, null);
                }
                return true;
            });
            Assert.NotNull(write);
            importAtCommit = true;
            write.Finish();
            Assert.IsFalse(write.Succeeded);
            Assert.AreEqual(imported, File.ReadAllText(path));
            Assert.IsNull(_saves.GetSlotData(0));
        }

        [Test]
        public void Worker_OnlyRebasesAnOverlappingRequestAcrossItsOwnPriorCommit()
        {
            Extension extension = new Extension();
            _saves.Register(extension);
            var queued = Ticket();
            var first = Ticket().Begin("World", "First", s_Vitals);
            first.Finish();
            Assert.IsTrue(first.Succeeded);
            extension.Live[0] = 9;
            var next = queued.After(first).Begin("World", "Next", s_Vitals);
            Assert.NotNull(next);
            next.Finish();
            Assert.IsTrue(next.Succeeded);
            CollectionAssert.AreEqual(new[] { 9 }, (List<int>)_saves.GetSlotData(0).entries[extension.SaveId]);
            Assert.IsNull(queued.After(first).Begin("World", "Stale", s_Vitals));
        }

        [Test]
        public void Worker_PreparationFailureLeavesPublishedStateUntouched()
        {
            string blocked = Path.Combine(_directory, "saves");
            File.WriteAllText(blocked, "blocked");
            var previous = new SaveSlotData(0);
            _saves.SetSlotData(0, previous);
            var write = Ticket().Begin("World", "Entry", s_Vitals);
            Assert.NotNull(write);
            LogAssert.Expect(LogType.Error, new Regex("オートセーブに失敗"));
            write.Finish();
            Assert.IsFalse(write.Succeeded);
            Assert.AreSame(previous, _saves.GetSlotData(0));
            Assert.AreEqual("blocked", File.ReadAllText(blocked));
        }
    }
}
