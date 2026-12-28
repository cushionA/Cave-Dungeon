using System;
using System.IO;
using System.Threading;
using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class Integration_ExpeditionScreenshotTests
    {
        private const string k_World = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private string _folder;
        private string _file;
        private SaveDataStore _store;
        private GameManagerCore _world;
        private CharacterVitals _vitals;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "SlotPreview-" + Guid.NewGuid().ToString("N"));
            _file = Path.Combine(_folder, "saves", "slot_0.json");
            Directory.CreateDirectory(Path.GetDirectoryName(_file));
            _store = new SaveDataStore(_folder);
            _world = new GameManagerCore();
            _vitals = new CharacterVitals { currentHp = 12, maxHp = 20, maxMp = 5, maxStamina = 12f };
        }

        [TearDown]
        public void TearDown()
        {
            _world.Dispose();
            Directory.Delete(_folder, true);
        }

        private static byte[] Pixels(byte red)
        {
            byte[] pixels = new byte[160 * 90 * 3];
            pixels[0] = red;
            return pixels;
        }

        private void Save(string point, byte[] pixels)
        {
            Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(_world.Saves, _store, k_World, point,
                _vitals, out _, null, null, pixels));
        }

        private ExpeditionSlotSummary List() =>
            ExpeditionLaunch.ReadSlotSummariesAsync(_store, 0, 1, CancellationToken.None).GetAwaiter().GetResult()[0];

        [Test]
        public void Screenshot_OnSave_RoundTripsForThatSlotWithoutChangingJson()
        {
            byte[] pixels = Pixels(57);
            Save("camp", pixels);
            _store = new SaveDataStore(_folder);
            Assert.That(List().Screenshot, Is.EqualTo(pixels));
            Assert.That(File.ReadAllText(_file), Does.Not.Contain("Screenshot"));
            Assert.That(ExpeditionLaunch.ReadSlotSummary(_store, 1, _ => true).Screenshot, Is.Null);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(_world.Saves, _store, k_World, "camp", out _, _ => true));
        }

        [Test]
        public void Screenshot_AutosaveAndFallback_FollowsTheAcceptedFile()
        {
            Save("camp", Pixels(1));
            ExpeditionCheckpoint.AutosaveTicket ticket = new ExpeditionCheckpoint.AutosaveTicket(_world.Saves, _store);
            ExpeditionCheckpoint.PendingWrite save = ticket.Begin(k_World, "vault", _vitals, null, Pixels(2));
            save.Finish();
            Assert.IsTrue(save.Succeeded);
            Assert.That(List().Screenshot, Is.EqualTo(Pixels(2)));
            File.WriteAllText(_file, "{");
            ExpeditionSlotSummary recovered = List();
            Assert.That(recovered.SavePointId, Is.EqualTo("camp"));
            Assert.That(recovered.Screenshot, Is.EqualTo(Pixels(1)));
            _store.DeleteSlot(0);
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(_file)), Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Screenshot_SavingAfterRecoveryKeepsBackupPreviewWithItsContents(bool autosave)
        {
            Save("camp", Pixels(1));
            Save("bridge", Pixels(2));
            File.WriteAllText(_file, "{");
            ExpeditionSlot recovered = ExpeditionLaunch.ReadSlot(_store, 0, scene => scene == k_World);
            Assert.IsTrue(ExpeditionLaunch.TryRestoreCheckpoint(_world.Saves, recovered, k_World, "camp", out _, _ => true));
            if (autosave)
            {
                ExpeditionCheckpoint.AutosaveTicket ticket = new ExpeditionCheckpoint.AutosaveTicket(_world.Saves, _store);
                ExpeditionCheckpoint.PendingWrite save = ticket.Begin(k_World, "vault", _vitals, null, Pixels(3));
                save.Finish();
                Assert.IsTrue(save.Succeeded);
            }
            else { Save("vault", Pixels(3)); }
            Assert.That(List().Screenshot, Is.EqualTo(Pixels(3)));
            File.Delete(_file);
            ExpeditionSlotSummary fallback = List();
            Assert.That(fallback.SavePointId, Is.EqualTo("camp"));
            Assert.That(fallback.Screenshot, Is.EqualTo(Pixels(1)));
        }

        [TestCase("corrupt")]
        [TestCase("oversized")]
        [TestCase("missing")]
        [TestCase("stale")]
        [TestCase("headless")]
        public void Screenshot_InvalidOrUnavailable_StillOffersTheCorrectSave(string fault)
        {
            Save("camp", Pixels(10));
            Assert.That(List().Screenshot, Is.Not.Null);
            string preview = _file + ".preview";
            byte[] bytes = File.ReadAllBytes(preview);
            switch (fault)
            {
                case "corrupt":
                    bytes[bytes.Length - 1] ^= 1;
                    File.WriteAllBytes(preview, bytes);
                    break;
                case "oversized": File.AppendAllText(preview, "extra"); break;
                case "missing": File.Delete(preview); break;
                case "stale":
                    Save("bridge", Pixels(11));
                    File.WriteAllBytes(preview, bytes);
                    break;
                case "headless": Save("bridge", null); break;
            }
            ExpeditionSlotSummary summary = List();
            Assert.That(summary.Status, Is.EqualTo(ExpeditionSlotStatus.Ready));
            Assert.That(summary.SavePointId, Is.EqualTo(fault == "stale" || fault == "headless" ? "bridge" : "camp"));
            Assert.That(summary.Screenshot, Is.Null);
        }

        [Test]
        public void Screenshot_RejectedAutosave_DoesNotReplaceThePriorImage()
        {
            Save("camp", Pixels(1));
            ExpeditionCheckpoint.AutosaveTicket ticket = new ExpeditionCheckpoint.AutosaveTicket(_world.Saves, _store);
            ExpeditionCheckpoint.PendingWrite save = ticket.Begin(k_World, "vault", _vitals, null, Pixels(2));
            _world.Saves.SetActiveSlot(1);
            save.Finish();
            Assert.IsFalse(save.Succeeded);
            Assert.That(List().Screenshot, Is.EqualTo(Pixels(1)));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(_file), "*.tmp"), Is.Empty);
        }
    }
}
