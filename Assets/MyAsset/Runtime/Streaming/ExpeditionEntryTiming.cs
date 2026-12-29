using System;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Game.Runtime
{
    /// <summary>計測を指定した Player だけで区画読込前後の時刻を集め、計測窓の後にまとめて出力する。</summary>
    internal sealed class ExpeditionEntryTiming : MonoBehaviour
    {
        private const int k_FrameCount = 6;
        private const int k_SaveTimeoutFrames = 300;
        private long _lastLateUpdate;

        internal sealed class Trace
        {
            private const int k_MaxSamples = 48;
            private readonly (string label, int frame, long ticks, long interval)[] _samples = new (string, int, long, long)[k_MaxSamples];
            private int _count;
            internal readonly string Path;
            internal bool Loaded;
            internal bool Saving;
            internal int ReadyFrame = -1;
            internal int Frames;

            internal Trace(string path)
            {
                Path = path;
                Mark("request");
            }

            internal void Mark(string label, long interval = 0)
            {
                if (_count >= _samples.Length) { return; }
                _samples[_count++] = (label, Time.frameCount, Stopwatch.GetTimestamp(), interval);
            }

            internal void Report(string result)
            {
                const double k_Milliseconds = 1000.0;
                double ms = k_Milliseconds / Stopwatch.Frequency;
                StringBuilder log = new StringBuilder("[EntryTiming] ").Append(Path);
                for (int i = 0; i < _count; i++)
                {
                    (string label, int frame, long ticks, long interval) = _samples[i];
                    log.AppendFormat(CultureInfo.InvariantCulture, "\n{0} +{1:F2}ms {2}", frame, (ticks - _samples[0].ticks) * ms, label);
                    if (interval > 0) { log.AppendFormat(CultureInfo.InvariantCulture, " dt={0:F2}ms", interval * ms); }
                }
                if (_count == k_MaxSamples) { log.Append("\nsample-limit"); }
                Debug.Log(log.Append('\n').Append(result).Append(" frames=").Append(Frames).ToString());
            }
        }

        internal Trace Current { get; private set; }

        internal void Begin(string path)
        {
            if (Current != null) { Current.Report("superseded"); }
            Current = new Trace(path);
        }

        internal void Ready(bool active)
        {
            if (Current == null) { return; }
            Current.Mark(active ? "active" : "preloaded");
            Current.ReadyFrame = Time.frameCount;
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            RenderPipelineManager.beginCameraRendering += BeginRendering;
            RenderPipelineManager.endCameraRendering += EndRendering;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            RenderPipelineManager.beginCameraRendering -= BeginRendering;
            RenderPipelineManager.endCameraRendering -= EndRendering;
            Current = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Current == null || !string.Equals(Current.Path, scene.path, StringComparison.OrdinalIgnoreCase)) { return; }
            Current.Loaded = true;
            Current.Mark("scene-loaded");
        }

        private void BeginRendering(ScriptableRenderContext context, Camera camera) => MarkCamera(camera, "camera-begin");
        private void EndRendering(ScriptableRenderContext context, Camera camera) => MarkCamera(camera, "camera-end");

        private void MarkCamera(Camera camera, string label)
        {
            // 保存用の SingleCameraRequest は同じカメラを一時テクスチャへ描画する。
            if (Current != null && Current.Loaded && Current.Frames < k_FrameCount && camera.targetTexture == null
                && camera.cameraType == CameraType.Game && camera.CompareTag("MainCamera")) { Current.Mark(label); }
        }

        private void LateUpdate()
        {
            long previous = _lastLateUpdate;
            _lastLateUpdate = Stopwatch.GetTimestamp();
            if (Current == null || Current.ReadyFrame < 0) { return; }
            if (Current.Frames < k_FrameCount)
            {
                Current.Mark("late", previous == 0 ? 0 : _lastLateUpdate - previous);
                Current.Frames++;
            }
            if (Current.Frames < k_FrameCount || (Current.Saving && Time.frameCount - Current.ReadyFrame < k_SaveTimeoutFrames)) { return; }
            Current.Report(Current.Saving ? "save-timeout" : "done");
            Current = null;
        }
    }
}
