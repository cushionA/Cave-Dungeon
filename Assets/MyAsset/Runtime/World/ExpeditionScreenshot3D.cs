using System;
using System.Threading.Tasks;
using Game.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal static class ExpeditionScreenshot3D
    {
        internal static byte[] Capture(Scene world) => Capture(world, false, null, out _);

        internal static Task<byte[]> CaptureForAutosave(Scene world, ExpeditionEntryTiming.Trace timing)
        {
            byte[] pixels = Capture(world, true, timing, out Task<byte[]> pending);
            return pending ?? Task.FromResult(pixels);
        }

        /// <summary>デスクトップや別シーンの UI を含めず、保存する遠征のカメラだけを小さく描く。</summary>
        private static byte[] Capture(Scene world, bool allowAsync, ExpeditionEntryTiming.Trace timing, out Task<byte[]> pending)
        {
            pending = null;
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
            Camera camera = Camera.main;
            if (camera == null || camera.gameObject.scene != world) return null;

            const int k_Width = SaveDataStore.k_ScreenshotWidth;
            const int k_Height = SaveDataStore.k_ScreenshotHeight;
            RenderTexture active = RenderTexture.active;
            RenderTexture target = camera.targetTexture;
            RenderTexture buffer = null;
            Texture2D readable = null;
            try
            {
                UniversalRenderPipeline.SingleCameraRequest request = new UniversalRenderPipeline.SingleCameraRequest();
                if (!RenderPipeline.SupportsRenderRequest(camera, request)) return null;
                buffer = RenderTexture.GetTemporary(k_Width, k_Height, 24, RenderTextureFormat.ARGB32);
                request.destination = buffer;
                timing?.Mark("preview-begin");
                RenderPipeline.SubmitRenderRequest(camera, request);
                timing?.Mark("preview-submitted");
                if (allowAsync && SystemInfo.supportsAsyncGPUReadback)
                {
                    timing?.Mark("readback-begin");
                    pending = Readback(buffer, timing);
                    buffer = null; // GPU の処理が終わるまでコールバックが保持する。
                    return null;
                }
                RenderTexture.active = buffer;
                readable = new Texture2D(k_Width, k_Height, TextureFormat.RGBA32, false);
                timing?.Mark("readback-begin");
                readable.ReadPixels(new Rect(0, 0, k_Width, k_Height), 0, 0, false);
                timing?.Mark("readback-end");
                return ToRgb(readable.GetRawTextureData<byte>());
            }
            catch (Exception error)
            {
                Debug.LogWarning($"遠征の画像を取得できませんでした。保存は続けます。{error.Message}");
                return null;
            }
            finally
            {
                RenderTexture.active = active;
                if (camera != null && camera.targetTexture != target) camera.targetTexture = target;
                if (readable != null) UnityEngine.Object.Destroy(readable);
                if (buffer != null) RenderTexture.ReleaseTemporary(buffer);
            }
        }

        private static Task<byte[]> Readback(RenderTexture buffer, ExpeditionEntryTiming.Trace timing)
        {
            var result = new TaskCompletionSource<byte[]>();
            // セーブやシーンが破棄されても、この要求に属する画像だけを完了時に解放する。
            void Complete(AsyncGPUReadbackRequest request)
            {
                if (result.Task.IsCompleted) { return; }
                byte[] pixels = null;
                try
                {
                    if (!request.hasError) { pixels = ToRgb(request.GetData<byte>()); }
                }
                catch (Exception error)
                {
                    Debug.LogWarning($"遠征の画像を読み出せませんでした。保存は続けます。{error.Message}");
                }
                finally
                {
                    timing?.Mark("readback-end");
                    result.SetResult(pixels);
                    if (buffer != null) { RenderTexture.ReleaseTemporary(buffer); }
                }
            }

            AsyncGPUReadbackRequest read = AsyncGPUReadback.Request(buffer, 0, TextureFormat.RGBA32, Complete);
            if (read.hasError) { Complete(read); }
            return result.Task;
        }

        // GPU の結果や Texture2D が有効なうちに保存用の RGB だけをコピーする。
        internal static byte[] ToRgb(NativeArray<byte> rgba)
        {
            if (rgba.Length != SaveDataStore.k_ScreenshotWidth * SaveDataStore.k_ScreenshotHeight * 4) { return null; }
            byte[] rgb = new byte[SaveDataStore.k_ScreenshotBytes];
            for (int i = 0, j = 0; i < rgb.Length; i += 3, j += 4)
            {
                rgb[i] = rgba[j];
                rgb[i + 1] = rgba[j + 1];
                rgb[i + 2] = rgba[j + 2];
            }
            return rgb;
        }
    }
}
