// モック計測専用。ビルドの一時コピーにだけ配置する。
using System;
using System.Collections;
using System.Globalization;
using Game.Runtime;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

public sealed class ExpeditionPlayerProbe : MonoBehaviour
{
    private const string k_A = "Assets/Scenes/StreamingAreaA3DTestScene.unity";
    private const string k_B = "Assets/Scenes/StreamingAreaB3DTestScene.unity";
    private const string k_World = "Assets/Scenes/ExpeditionMock3DScene.unity";
    private const int k_Samples = 60;
    private double _start;
    private double _deadline;
    private bool _failed;
    private static double Now => Time.realtimeSinceStartupAsDouble;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("CAVE_PLAYER_PROBE") != "1") { return; }
        var obj = new GameObject(nameof(ExpeditionPlayerProbe));
        DontDestroyOnLoad(obj);
        obj.AddComponent<ExpeditionPlayerProbe>();
    }

    private void Fail(string step)
    {
        if (_failed) { return; }
        _failed = true;
        Debug.LogError("[ExpeditionProbe] failed " + step);
        Application.Quit(1);
    }

    private void Update()
    {
        if (Now > _deadline) { Fail("timeout"); }
    }

    private void Report(string phase, double since, double p95 = 0)
    {
        string timing = string.Format(CultureInfo.InvariantCulture,
            "[ExpeditionProbe] {0} elapsedMs={1:F2} p95Ms={2:F2} allocated={3} reserved={4} managed={5}",
            phase, (Now - since) * 1000, p95, Profiler.GetTotalAllocatedMemoryLong(),
            Profiler.GetTotalReservedMemoryLong(), Profiler.GetMonoUsedSizeLong());
        Debug.Log(timing);
    }

    private IEnumerator Start()
    {
        _start = Now;
        _deadline = Now + 180;
        Debug.Log($"[ExpeditionProbe] {Application.unityVersion} {SystemInfo.graphicsDeviceName} {Screen.width}x{Screen.height}");
        Button slot = null;
        while (slot == null || !slot.enabledInHierarchy)
        {
            yield return null;
            var title = FindAnyObjectByType<ExpeditionTitle3D>();
            if (title != null) { slot = title.GetComponent<UIDocument>().rootVisualElement?.Q<Button>("expedition-slot-0"); }
        }
        if (slot.text != "はじめから") { Fail("slot 0 is not empty"); yield break; }
        Report("title", _start);
        double request = Now;
        using (var submit = NavigationSubmitEvent.GetPooled())
        {
            submit.target = slot;
            slot.SendEvent(submit);
        }
        while (!SceneManager.GetSceneByPath(k_World).isLoaded || GameManager.Instance == null
            || GameManager.LevelStreaming == null || GameManager.LevelStreaming.Orchestrator == null)
        {
            yield return null;
        }
        yield return null;
        Report("world", request);
        LevelStreamingController streaming = GameManager.LevelStreaming;
        var owner = streaming.GetComponent<AddressableInitializer>();
        if (owner == null) { Fail("owner"); yield break; }
        for (int i = 0; i < 3; ++i)
        {
            bool second = i == 1;
            string path = second ? k_B : k_A;
            string stage = second ? "passage-b" : "passage-a";
            double begin = Now;
            if (!streaming.RequestAreaLoad(path)) { Fail("request " + stage); yield break; }
            while (!streaming.Orchestrator.IsLoaded(path)) { yield return null; }
            if (!SceneManager.GetSceneByPath(path).isLoaded || !owner.TryGetStageMaterial(stage, out var material)
                || material == null) { Fail("load " + stage); yield break; }
            Report(i == 2 ? "revisit-a" : stage, begin);
            if (!second) { continue; }
            double leave = Now;
            if (!streaming.RequestAreaUnload(k_A)) { Fail("unload"); yield break; }
            while (streaming.Orchestrator.IsLoaded(k_A)) { yield return null; }
            if (owner.TryGetStageMaterial("passage-a", out _) || !owner.TryGetStageMaterial("passage-b", out _))
            { Fail("ownership"); yield break; }
            Report("release-a", leave);
        }
        for (int i = 0; i < 10; ++i) { yield return null; }
        var samples = new double[k_Samples];
        double window = Now, previous = window;
        for (int i = 0; i < samples.Length; ++i)
        {
            yield return null;
            double now = Now;
            samples[i] = (now - previous) * 1000;
            previous = now;
        }
        Array.Sort(samples);
        Report("done", window, samples[(int)Math.Ceiling(k_Samples * .95) - 1]);
        Application.Quit(0);
    }
}
