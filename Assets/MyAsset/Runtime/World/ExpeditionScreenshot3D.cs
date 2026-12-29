using System;
using Game.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    internal static class ExpeditionScreenshot3D
    {
        /// <summary>デスクトップや別シーンの UI を含めず、保存する遠征のカメラだけを小さく描く。</summary>
        internal static byte[] Capture(Scene world, ExpeditionEntryTiming.Trace timing = null)
        {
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
                RenderTexture.active = buffer;
                readable = new Texture2D(k_Width, k_Height, TextureFormat.RGBA32, false);
                timing?.Mark("readback-begin");
                readable.ReadPixels(new Rect(0, 0, k_Width, k_Height), 0, 0, false);
                timing?.Mark("readback-end");
                byte[] rgba = readable.GetRawTextureData();
                byte[] rgb = new byte[SaveDataStore.k_ScreenshotBytes];
                for (int i = 0, j = 0; i < rgb.Length; i += 3, j += 4)
                {
                    rgb[i] = rgba[j];
                    rgb[i + 1] = rgba[j + 1];
                    rgb[i + 2] = rgba[j + 2];
                }
                return rgb;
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
    }
}
