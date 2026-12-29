// Unity 6000.7.0f1 の一時プロジェクト専用。My Assets の Download だけを使う。
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

public static class DownloadPixelPackages
{
    private static readonly (string Title, string Version, string File)[] Products =
    {
        ("Dialogue System for Unity", "2.4.1", "Dialogue System for Unity.unitypackage"),
        ("Quest Machine", "1.2.79", "Quest Machine.unitypackage"),
        ("Love/Hate", "1.10.78", "LoveHate.unitypackage")
    };

    private enum Step { Open, Assets, Search, Select, Releases, Download, Wait }
    private static Step step;
    private static int product;
    private static double next, deadline;
    private static EditorWindow window;

    public static void Begin()
    {
        deadline = EditorApplication.timeSinceStartup + 180;
        EditorApplication.ExecuteMenuItem("Window/Package Management/Package Manager");
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        double now = EditorApplication.timeSinceStartup;
        if (now < next) return;
        next = now + 1;
        try
        {
            if (now >= deadline) throw new TimeoutException();
            Advance();
        }
        catch (Exception)
        {
            Debug.LogError($"Pixel: stopped {step} {product}");
            EditorApplication.Exit(1);
        }
    }

    private static void Advance()
    {
        if (step == Step.Open)
        {
            window = Resources.FindObjectsOfTypeAll<EditorWindow>()
                .SingleOrDefault(w => w.GetType().Name == "PackageManagerWindow");
            if (window == null) return;
            window.position = new Rect(30, 60, 1170, 820);
            step = Step.Assets;
            return;
        }

        var (title, version, file) = Products[product];
        var labels = window.rootVisualElement.Query<TextElement>().ToList()
            .Where(t => t.worldBound.width > 0 && t.enabledInHierarchy).ToList();
        bool selected = labels.Any(t => t.name == "detailTitle" && t.text == title);
        switch (step)
        {
            case Step.Assets:
                if (Click(labels.SingleOrDefault(t => t.text == "My Assets"))) step = Step.Search;
                break;
            case Step.Search:
                window.rootVisualElement.Q<ToolbarSearchField>().value = "Pixel Crushers";
                step = Step.Select;
                break;
            case Step.Select:
                if (Click(labels.SingleOrDefault(t => t.name == "packageName" && t.text == title)))
                    step = Step.Releases;
                break;
            case Step.Releases:
                if (selected && Click(labels.SingleOrDefault(t => t.name == "releasesButton")))
                    step = Step.Download;
                break;
            case Step.Download:
                if (!selected || !labels.Any(t => t.text == "Pixel Crushers")) return;
                var release = labels.FirstOrDefault(t => t.name == "version");
                if (release == null) return;
                if (release.text != version) throw new InvalidOperationException();
                if (Click(labels.SingleOrDefault(t => t.parent?.name == "mainButton" && t.name == "label" && t.text == "Download")))
                    step = Step.Wait;
                break;
            case Step.Wait:
                string path = Environment.GetEnvironmentVariable("ASSETSTORE_CACHE_PATH");
                if (!Directory.EnumerateFiles(path, file, SearchOption.AllDirectories).Any()) return;
                if (++product == Products.Length) EditorApplication.Exit(0);
                else step = Step.Select;
                break;
        }
    }

    private static bool Click(TextElement label)
    {
        if (label == null) return false;
        var point = label.worldBound.center;
        var target = label.panel.Pick(point);
        if (target == null || !(target == label || target.Contains(label) || label.Contains(target)))
            return false;
        window.Focus();
        foreach (var kind in new[] { EventType.MouseDown, EventType.MouseUp })
            window.SendEvent(new Event { type = kind, mousePosition = point, button = 0, clickCount = 1 });
        return true;
    }
}
