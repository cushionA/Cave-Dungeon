#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Rendering;
using Unity.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        [UnityTest]
        public IEnumerator Title_Screenshot_AsyncReadback_CopiesTheColorsWithoutAnRgbaArray()
        {
            if (!SystemInfo.supportsAsyncGPUReadback) { Assert.Ignore("非同期読み出し対応デバイスで確認します。"); }
            Texture2D texture = new Texture2D(SaveDataStore.k_ScreenshotWidth, SaveDataStore.k_ScreenshotHeight,
                TextureFormat.RGBA32, false, true);
            try
            {
                Color32[] source = new Color32[texture.width * texture.height];
                for (int i = 0; i < source.Length; i++)
                {
                    source[i] = new Color32((byte)(i % texture.width), (byte)(i / texture.width), 189, 231);
                }
                texture.SetPixels32(source);
                texture.Apply(false, true);
                bool done = false;
                using ProfilerRecorder allocations = new ProfilerRecorder(ProfilerCategory.Memory, "GC.Alloc", 1,
                    ProfilerRecorderOptions.WrapAroundWhenCapacityReached | ProfilerRecorderOptions.SumAllSamplesInFrame
                    | ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
                // 既知の配列を1個作り、この実行環境で計測できるかを確かめる。
                if (allocations.Valid) { allocations.Start(); }
                byte[] known = new byte[SaveDataStore.k_ScreenshotBytes];
                if (allocations.Valid) { allocations.Stop(); }
                System.GC.KeepAlive(known);
                yield return null;
                bool canMeasure = allocations.Valid && allocations.Count > 0 && allocations.GetSample(0).Count == 1;
                long heapDelta = 0;
                byte[] pixels = null;
                AsyncGPUReadback.Request(texture, 0, request =>
                {
                    if (!request.hasError)
                    {
                        Unity.Collections.NativeArray<byte> rgba = request.GetData<byte>();
                        long before = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                        if (canMeasure) { allocations.Reset(); allocations.Start(); }
                        pixels = ExpeditionScreenshot3D.ToRgb(rgba);
                        if (canMeasure) { allocations.Stop(); }
                        heapDelta = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - before;
                    }
                    done = true;
                });
                yield return WaitFor(() => done, "非同期読み出しが完了しませんでした。");
                Assert.That(pixels, Has.Length.EqualTo(SaveDataStore.k_ScreenshotBytes));
                for (int i = 0; i < source.Length; i++)
                {
                    if (pixels[3 * i] != source[i].r || pixels[3 * i + 1] != source[i].g || pixels[3 * i + 2] != source[i].b)
                    {
                        Assert.Fail($"画素 {i} の RGB が一致しません。");
                    }
                }
                yield return null;
                long count = canMeasure && allocations.Count > 0 ? allocations.GetSample(0).Count : -1;
                Debug.Log($"[Screenshot] {SystemInfo.graphicsDeviceName}, RGB bytes={pixels.Length}, "
                    + $"GC.Alloc events={count}, managed heap delta={heapDelta}");
                if (canMeasure) { Assert.AreEqual(1L, count, "保存用 RGB 以外の配列を作らない。"); }
            }
            finally { Object.Destroy(texture); }
        }

        [UnityTest]
        public IEnumerator Title_Screenshot_RendersTheExpeditionWhenUsingTheSavePoint()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("描画デバイスを使用できる PlayMode で確認してください。");
            yield return LoadTitle();
            Submit(Slot(0));
            yield return WaitFor(WorldStarted, "The expedition should start.");
            yield return null;

            Scene world = SceneManager.GetActiveScene();
            CharacterActor3D knight = Find<CharacterActor3D>(world, "[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>(world, "[PLACEHOLDER] Expedition save point");
            knight.transform.position = point.transform.Find("Resume anchor").position;
            Physics.SyncTransforms();
            Assert.IsTrue(point.TrySaveCurrentSlot());
            byte[] pixels = ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => true).Screenshot;
            Assert.That(pixels, Has.Length.EqualTo(160 * 90 * 3));
            Assert.That(System.Array.Exists(pixels, value => value != pixels[0]), Is.True, "Expected a view of the expedition.");
            Assert.IsTrue(point.TryAutosaveCurrentSlot(knight.Actor));

            const string flag = "test.preview.snapshot";
            GameManager.Flags.SetGlobalFlag(flag, true);
            var ticket = new ExpeditionCheckpoint.AutosaveTicket(GameManager.Saves, point.Store);
            var pending = point.BeginAutosave(knight.Actor, ticket, () => true);
            Assert.IsNotNull(pending);
            GameManager.Flags.SetGlobalFlag(flag, false);
            try { yield return WaitFor(pending.Poll, "保存画像の読み出しと確定が終わりませんでした。"); }
            finally { pending.Finish(); }
            Assert.IsTrue(pending.Succeeded);
            using (var resumed = new GameManagerCore())
            {
                Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, _store, k_Mock, point.SavePointId, out _));
                Assert.IsTrue(resumed.Flags.GetGlobalFlag(flag));
            }
            pixels = ExpeditionLaunch.ReadSlotSummary(_store, 0, _ => true).Screenshot;
            Assert.That(pixels, Has.Length.EqualTo(SaveDataStore.k_ScreenshotBytes));
            Assert.IsTrue(System.Array.Exists(pixels, value => value != pixels[0]));
            yield return UnloadWorld();
            yield return LoadTitle();
            Assert.That(Slot(0).parent.Q<Image>("expedition-preview-0"), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator Title_Screenshot_ListsOnlyTheSavedImageAndReleasesItWhenHidden()
        {
            using (GameManagerCore source = new GameManagerCore())
            {
                source.Saves.SetActiveSlot(1);
                CharacterVitals vitals = new CharacterVitals { currentHp = 30, maxHp = 30, maxMp = 12, maxStamina = 20f };
                byte[] pixels = new byte[160 * 90 * 3];
                pixels[0] = 255;
                Assert.IsTrue(ExpeditionCheckpoint.TrySaveCurrentSlot(source.Saves, _store, k_Mock, k_Point, vitals,
                    out _, null, null, pixels));
            }

            yield return LoadTitle();
            Image image = Slot(1).parent.Q<Image>("expedition-preview-1");
            Assert.That(image, Is.Not.Null);
            Assert.That(Slot(0).parent.Q<Image>(), Is.Null);
            Assert.That(Slot(1).parent.Q<Label>().text, Does.Contain("坑道の入口"));
            Assert.That(Slot(1).enabledInHierarchy, Is.True);
            Texture texture = image.image;
            Assert.That(texture.width, Is.EqualTo(160));
            Assert.That(texture.height, Is.EqualTo(90));

            ExpeditionTitle3D title = Find<ExpeditionTitle3D>(_title, "Expedition title");
            title.enabled = false;
            yield return null;
            Assert.IsTrue(texture == null);
            title.enabled = true;
            yield return WaitFor(() => Slot(1)?.parent.Q<Image>("expedition-preview-1") != null, "Preview should be rebuilt.");
        }
    }
}
#endif
