using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Game.Core;
using Game.Runtime;
using Unity.Collections;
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

        [Test]
        public void Screenshot_Readback_CopiesOnlyRgbInPixelOrder()
        {
            int count = SaveDataStore.k_ScreenshotWidth * SaveDataStore.k_ScreenshotHeight;
            using NativeArray<byte> input = new NativeArray<byte>(count * 4, Allocator.Temp);
            NativeArray<byte> source = input;
            byte[] expected = new byte[count * 3];
            for (int i = 0; i < count; i++)
            {
                source[4 * i] = expected[3 * i] = (byte)(i % 251);
                source[4 * i + 1] = expected[3 * i + 1] = (byte)(i / 251);
                source[4 * i + 2] = expected[3 * i + 2] = 177;
                source[4 * i + 3] = 254;
            }
            Assert.IsNull(ExpeditionScreenshot3D.ToRgb(source.GetSubArray(0, source.Length - 1)));
            Assert.That(ExpeditionScreenshot3D.ToRgb(source), Is.EqualTo(expected));
            // Mono ではスレッドごとの確保量が常に 0 の場合がある。実際の確保回数は PlayMode でも測る。
            long before = GC.GetAllocatedBytesForCurrentThread();
            byte[] known = new byte[expected.Length];
            bool canMeasure = GC.GetAllocatedBytesForCurrentThread() - before >= expected.Length;
            GC.KeepAlive(known);
            before = GC.GetAllocatedBytesForCurrentThread();
            byte[] rgb = ExpeditionScreenshot3D.ToRgb(source);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (canMeasure) { Assert.That(bytes, Is.InRange((long)expected.Length, expected.Length + 1024L)); }
            source[0] = 255;
            Assert.That(rgb, Is.EqualTo(expected));
        }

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

        private ExpeditionCheckpoint.AutosaveTicket Ticket() => new(_world.Saves, _store);

        [Test]
        public void Screenshot_VictoryDuringPreviousPromotion_KeepsBothAcceptedSnapshots()
        {
            using var replaced = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            _store.AutosaveReplacedForTest = () =>
            {
                replaced.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) { throw new TimeoutException(); }
            };
            var first = Ticket().Begin(k_World, "arrival", _vitals, null, Pixels(1));
            var next = Ticket();
            ExpeditionCheckpoint.PendingWrite victory;
            try
            {
                // 撃破の取得中に到着時のファイルだけが確定し、メインスレッドへの反映は後になる。
                victory = next.BeginWithPreview(k_World, "victory", _vitals.Resources, () =>
                {
                    return SpinWait.SpinUntil(() =>
                    {
                        first.Poll();
                        return replaced.IsSet;
                    }, TimeSpan.FromSeconds(5));
                }, Task.FromResult(Pixels(2)), first);
            }
            finally
            {
                _store.AutosaveReplacedForTest = null;
                release.Set();
                first.Finish();
            }
            Assert.IsTrue(first.Succeeded);
            Assert.NotNull(victory);
            victory.Finish();
            Assert.IsTrue(victory.Succeeded);
            Assert.AreEqual("victory", List().SavePointId);
            Assert.That(List().Screenshot, Is.EqualTo(Pixels(2)));
            File.Delete(_file);
            Assert.AreEqual("arrival", List().SavePointId);
            Assert.That(List().Screenshot, Is.EqualTo(Pixels(1)));
        }

        [Test]
        public void Screenshot_LateReadback_PreservesAcceptedStateAndOwnImage()
        {
            var image = new TaskCompletionSource<byte[]>();
            _world.Flags.SetGlobalFlag("arrival", true);
            var pending = Ticket().BeginWithPreview(k_World, "arrival", _vitals.Resources, null, image.Task);
            Assert.IsFalse(pending.Poll());
            Assert.IsFalse(File.Exists(_file));
            _world.Flags.SetGlobalFlag("later", true);
            var queued = Ticket();
            image.SetResult(Pixels(17));
            pending.Finish();
            Assert.IsTrue(pending.Succeeded);
            Assert.That(List().Screenshot, Is.EqualTo(Pixels(17)));
            using var restored = new GameManagerCore();
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(restored.Saves, _store, k_World, "arrival", out _));
            Assert.IsTrue(restored.Flags.GetGlobalFlag("arrival"));
            Assert.IsFalse(restored.Flags.GetGlobalFlag("later"));

            var next = queued.After(pending).Begin(k_World, "bell", _vitals, null, Pixels(21));
            next.Finish();
            Assert.IsTrue(next.Succeeded);
            Assert.AreEqual("bell", List().SavePointId);
            Assert.That(List().Screenshot, Is.EqualTo(Pixels(21)));
        }

        [TestCase("abandon")]
        [TestCase("manual")]
        [TestCase("selection")]
        public void Screenshot_StaleReadback_NeverReplacesTheAcceptedImage(string reason)
        {
            Save("camp", Pixels(4));
            var image = new TaskCompletionSource<byte[]>();
            var pending = Ticket().BeginWithPreview(k_World, "old", _vitals.Resources, null, image.Task);
            Assert.IsFalse(pending.Poll());
            if (reason == "abandon") { pending.Abandon(); }
            if (reason == "manual") { Save("manual", Pixels(8)); }
            if (reason == "selection")
            {
                _world.Saves.SetActiveSlot(1);
                _world.Saves.SetActiveSlot(0);
            }
            image.SetResult(Pixels(12));
            pending.Finish();
            Assert.IsFalse(pending.Succeeded);
            Assert.IsFalse(pending.WriteFailed);
            Assert.AreEqual(reason == "manual" ? "manual" : "camp", List().SavePointId);
            Assert.That(List().Screenshot, Is.EqualTo(Pixels(reason == "manual" ? (byte)8 : (byte)4)));
        }

        [TestCase("flush")]
        [TestCase("failed")]
        [TestCase("timeout")]
        [TestCase("cancelled")]
        public void Screenshot_UnavailableReadback_KeepsTheSaveWithoutWaitingForGraphics(string reason)
        {
            Save("camp", Pixels(1));
            var image = new TaskCompletionSource<byte[]>();
            var pending = Ticket().BeginWithPreview(k_World, "arrival", _vitals.Resources, null, image.Task);
            Assert.IsFalse(pending.Poll());
            if (reason == "failed") { image.SetException(new InvalidOperationException("readback")); }
            if (reason == "cancelled") { image.SetCanceled(); }
            if (reason == "timeout")
            {
                for (int i = 0; i < 120 && !pending.HasStartedWriting; i++) { pending.Poll(); }
                Assert.IsTrue(pending.HasStartedWriting);
            }
            pending.Finish();
            Assert.IsTrue(pending.Succeeded);
            image.TrySetResult(Pixels(8));
            Assert.IsTrue(pending.Poll());
            Assert.AreEqual("arrival", List().SavePointId);
            Assert.IsNull(List().Screenshot);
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
