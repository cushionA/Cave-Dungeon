#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        private VisualElement Root<T>() where T : Component =>
            All<T>(_entrance).Single().GetComponent<UIDocument>().rootVisualElement;

        [UnityTest]
        public IEnumerator FirstReach_Minimap_ProjectsBranchesAndStopsAtWalls()
        {
            yield return LoadReach(1);
            _knight.GetComponent<PlayerInput>().SwitchCurrentActionMap("Player");
            VisualElement root = Root<ExpeditionWorldMap3D>();
            using var preferences = new DeviceSettingsTestScope();
            Assert.IsFalse(ExpeditionDeviceSettings.LongExpeditionMinimap);
            yield return null;
            yield return null;
            Assert.AreNotEqual(DisplayStyle.Flex, root.Q("expedition-minimap")?.resolvedStyle.display);
            ExpeditionDeviceSettings.LongExpeditionMinimap = true;
            CharacterActor3D sister = All<CompanionController3D>(_entrance).Single().GetComponent<CharacterActor3D>();
            Assert.IsTrue(GameManager.MapPins.TryAdd(new Vector2(4, 40)));
            foreach ((int x, int z, Vector2 open, Vector2 closed) in new[]
            {
                (0, 40, Vector2.right, Vector2.up), (0, 40, Vector2.left, Vector2.up),
                (20, 80, Vector2.right, Vector2.left),
                (60, 80, Vector2.left, Vector2.right), (-20, 140, Vector2.left, Vector2.right),
                (40, 220, Vector2.left, Vector2.right)
            })
            {
                foreach (float angle in new[] { 0f, 90f })
                {
                    ExpeditionSavePoint3D.PlaceKnight(_knight, new Vector3(x, .04f, z), Quaternion.Euler(0, angle, 0));
                    ExpeditionSavePoint3D.PlaceKnight(sister, _knight.transform.position + Vector3.back * 2f, Quaternion.identity);
                    _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                    yield return new WaitForFixedUpdate();
                    // 同じ固定更新で採取した位置と表示を比較する間に、シスターが追従して移動するのを防ぐ。
                    float timeScale = Time.timeScale;
                    try
                    {
                        Time.timeScale = 0f;
                        yield return null;
                        yield return null;
                    }
                    finally { Time.timeScale = timeScale; }
                    VisualElement floor = root.Q("minimap-floor-1");
                    Assert.IsNotNull(floor);
                    Assert.IsNull(root.Q("minimap-floor-2"));
                    VisualElement frame = root.Q("expedition-minimap");
                    Vector2 center = root.Q("minimap-knight").worldBound.center;
                    Assert.That(Vector2.Distance(frame.worldBound.center, center), Is.LessThan(4f));
                    Vector2 At(Vector2 delta) => center + new Vector2(delta.x, -delta.y) * (160f / 30f);
                    bool Contains(Vector2 direction) => floor.Children().Any(cell => cell.worldBound.Contains(At(direction * 13f)));
                    Assert.IsTrue(Contains(open), $"({x}, {z}) {angle}° {open}");
                    Assert.IsFalse(Contains(closed), $"({x}, {z}) {angle}° {closed}");
                    Assert.That(root.Q("minimap-knight").style.rotate.value.angle.value, Is.EqualTo(angle).Within(1f));
                    Assert.IsTrue(GameManager.Spatial.TryGetSampled(sister.Actor, out ActorPose3D allyPose, out _, out _));
                    Assert.IsTrue(GameManager.Spatial.TryGetSampled(_knight.Actor, out ActorPose3D knightPose, out _, out _));
                    Vector3 delta = allyPose.feet - knightPose.feet;
                    VisualElement mark = root.Q("minimap-sister");
                    Assert.IsTrue(mark.visible);
                    // 床の北西を原点とする投影座標と、画面上での騎士からの相対位置を両方調べる。
                    Vector2 offset = new Vector2(delta.x, -delta.z) * (160f / 30f);
                    Translate origin = root.Q("minimap-world").style.translate.value;
                    Vector2 projection = new Vector2(mark.style.left.value.value + origin.x.value,
                        mark.style.top.value.value + origin.y.value) - Vector2.one * 80f;
                    Assert.That(Vector2.Distance(projection, offset), Is.LessThan(.02f));
                    Assert.That(Vector2.Distance(mark.worldBound.center, center + offset), Is.LessThan(3f));
                    if (x == 0 && z == 40)
                    {
                        Assert.That(Vector2.Distance(root.Q("minimap-pin-0").worldBound.center, At(Vector2.right * 4)), Is.LessThan(3f));
                    }
                }
            }
        }

        [UnityTest]
        public IEnumerator FastTravel_AllReaches_HighlightsTheFocusedDestinationAndClose()
        {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            try
            {
                PlayerInput player = _knight.GetComponent<PlayerInput>();
                if (!player.user.valid)
                {
                    player.enabled = false;
                    player.enabled = true;
                }
                player.SwitchCurrentControlScheme("Gamepad", pad);
                yield return NavigateDestinations(pad);
            }
            finally { InputSystem.RemoveDevice(pad); }
        }

        private IEnumerator NavigateDestinations(Gamepad pad)
        {
            ExpeditionFastTravel3D travel = _knight.GetComponent<ExpeditionFastTravel3D>();
            ExpeditionFastTravelPoint3D home = All<ExpeditionFastTravelPoint3D>(_entrance).Single();
            PlaceAt(home.transform.position.z, home.transform.position.x + .8f);
            for (int i = 1; i <= k_Total; i++) { GameManager.Flags.SetGlobalFlag($"expedition.fast-travel.visited.reach-{i:00}", true); }
            Assert.IsTrue(travel.TryOpen(home));
            VisualElement root = Root<ExpeditionWorldMap3D>();
            Button first = root.Q<Button>("fast-travel-reach-01");
            Button last = root.Q<Button>("fast-travel-reach-72");
            Button close = root.Q<Button>("fast-travel-close");
            yield return null;
            yield return null;
            yield return null;
            Assert.AreSame(first, root.focusController.focusedElement);
            Assert.Greater(first.resolvedStyle.borderLeftWidth, last.resolvedStyle.borderLeftWidth);
            AssertContrast(first);
            AssertContrast(last);
            AssertContrast(close);
            for (int reach = 2; reach <= k_Total; reach++)
            {
                yield return Tap(GamepadButton.DpadDown);
                Assert.AreSame(root.Q<Button>($"fast-travel-reach-{reach:00}"), root.focusController.focusedElement, $"第{reach}区画");
            }
            Assert.Greater(last.resolvedStyle.borderLeftWidth, first.resolvedStyle.borderLeftWidth);
            Assert.IsTrue(last.GetFirstAncestorOfType<ScrollView>().contentViewport.worldBound.Contains(last.worldBound.center));
            yield return Tap(GamepadButton.DpadDown);
            Assert.AreSame(close, root.focusController.focusedElement);
            Assert.Greater(close.resolvedStyle.borderLeftWidth, last.resolvedStyle.borderLeftWidth);
            yield return Tap(GamepadButton.DpadUp);
            Assert.AreSame(last, root.focusController.focusedElement);
            yield return Tap(GamepadButton.DpadDown);
            Assert.AreSame(close, root.focusController.focusedElement);
            last.SetEnabled(false);
            yield return null;
            yield return null;
            Assert.AreNotEqual(first.resolvedStyle.backgroundColor, last.resolvedStyle.backgroundColor);
            yield return Tap(GamepadButton.South);
            Assert.IsFalse(travel.IsOpen);

            IEnumerator Tap(GamepadButton button)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                yield return null;
            }
        }

        private static void AssertContrast(Button button)
        {
            float Luminance(Color color)
            {
                Color linear = color.linear;
                return .2126f * linear.r + .7152f * linear.g + .0722f * linear.b;
            }
            float text = Luminance(button.resolvedStyle.color);
            float background = Luminance(button.resolvedStyle.backgroundColor);
            Assert.That((Mathf.Max(text, background) + .05f) / (Mathf.Min(text, background) + .05f),
                Is.GreaterThanOrEqualTo(4.5f), button.name);
        }

        [UnityTest]
        public IEnumerator SecondReach_GuideAndSisterPrompt_TrackBothRelays()
        {
            yield return LoadReach(2);
            _knight.GetComponent<PlayerCharacterInput3D>().enabled = true;
            PlayerInput input = _knight.GetComponent<PlayerInput>();
            input.SwitchCurrentActionMap("Player");
            CharacterActor3D sister = All<CompanionController3D>(_entrance).Single().GetComponent<CharacterActor3D>();
            Lever3D[] levers = All<Lever3D>(SceneManager.GetSceneByPath(Reach(2)))
                .Where(l => l.name == "Handle").OrderBy(l => l.transform.position.z).ToArray();
            VisualElement hud = Root<ExpeditionHud3D>();
            Label guide = hud.Q<Label>("hud-mine-guide");
            Label prompt = hud.Q<Label>("hud-interaction");

            IEnumerator CheckGuide(float x, float z, string hint, bool nearby)
            {
                PlaceAt(z, x);
                ExpeditionSavePoint3D.PlaceKnight(sister, _knight.transform.position + Vector3.back * (nearby ? 1.5f : 6f), Quaternion.identity);
                yield return null;
                yield return null;
                Assert.AreEqual(DisplayStyle.Flex, guide.resolvedStyle.display);
                Assert.That(guide.text, Does.Contain(hint));
                Assert.AreEqual(nearby ? DisplayStyle.Flex : DisplayStyle.None, prompt.resolvedStyle.display);
                if (nearby)
                {
                    Assert.That(prompt.text, Does.Contain("シスターと話す"));
                    Assert.IsFalse(prompt.worldBound.Overlaps(guide.worldBound));
                }
            }

            yield return CheckGuide(0, k_Length + 28, "レバーを二つ", true);
            Pull(levers[0]);
            yield return CheckGuide(-76.6f, k_Length + 80, "残る仕掛け　沈んだ桟橋を上げる", true);
            yield return CheckGuide(-70.5f, k_Length + 80, "沈んだ桟橋を上げる", false);
            yield return CheckGuide(0, k_Length + 354, "封印中", true);

            Vector3 next = levers[1].transform.position;
            PlaceAt(next.z - .75f, next.x);
            ExpeditionSavePoint3D.PlaceKnight(sister, _knight.transform.position + Vector3.back * 1.5f, Quaternion.identity);
            yield return null;
            yield return null;
            Assert.That(prompt.text, Does.Contain("沈んだ桟橋を上げる"));
            Assert.AreEqual(DisplayStyle.None, guide.resolvedStyle.display);
            Pull(levers[1]);
            yield return CheckGuide(0, k_Length + 354, "開通　泥の下から", true);
            yield return CheckGuide(0, k_Length + 28, "開通済み", true);
            input.SwitchCurrentActionMap("UI");
            yield return null;
            yield return null;
            Assert.AreEqual(DisplayStyle.None, guide.resolvedStyle.display);
            Assert.AreEqual(DisplayStyle.None, prompt.resolvedStyle.display);
        }

        [UnityTest]
        public IEnumerator FourthReach_BossHud_AvoidsMinimapAndCycle() => CheckBossHud(4);

        [UnityTest]
        public IEnumerator FinalReach_BossHud_AvoidsMinimapAndCycle() => CheckBossHud(k_Total);

        private IEnumerator CheckBossHud(int number)
        {
            using var preferences = new DeviceSettingsTestScope();
            ExpeditionDeviceSettings.LongExpeditionMinimap = true;
            if (number > 24) { GameManager.NextPlaythrough.MarkCleared(); }
            yield return LoadReach(number);
            _knight.GetComponent<PlayerInput>().SwitchCurrentActionMap("Player");
            BossEncounter3D encounter = All<BossEncounter3D>(SceneManager.GetSceneByPath(Reach(number))).Single();
            PlaceAt((number - 1) * k_Length + 390);
            for (int i = 0; i < 120 && !encounter.IsRunning; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(encounter.IsRunning);
            UIDocument doc = All<ExpeditionHud3D>(_entrance).Single().GetComponent<UIDocument>();
            VisualElement root = doc.rootVisualElement;
            VisualElement boss = root.Q("hud-boss-panel");
            Label label = root.Q<Label>("hud-boss");
            VisualElement bar = root.Q("hud-boss-hp").parent;
            VisualElement party = root.Q(className: "expedition-party");
            VisualElement cycle = Root<ExpeditionNextPlaythroughPanel>().Q("next-cycle-panel");
            VisualElement map = Root<ExpeditionWorldMap3D>().Q("expedition-minimap");
            int hash = encounter.ActiveBoss.ObjectHash;
            int max = GameManager.Data.GetVitalLimits(hash).maxHp;
            int count = number == k_Total ? 3 : 2;
            for (int phase = 0; phase < count; phase++)
            {
                if (phase > 0)
                {
                    GameManager.Data.GetResources(hash).currentHp = phase == 1 ? max / 3 : max / 4;
                    yield return new WaitForFixedUpdate();
                }
                foreach (int width in new[] { 640, 1280, 1920 })
                {
                    RenderTexture previous = doc.panelSettings.targetTexture;
                    RenderTexture target = RenderTexture.GetTemporary(width, width * 9 / 16, 24);
                    try
                    {
                        doc.panelSettings.targetTexture = target;
                        yield return null;
                        yield return null;
                        Assert.AreEqual(phase, encounter.CurrentPhase);
                        Assert.That(label.text, Does.Contain(encounter.name).And.Contain(encounter.CurrentPhaseName)
                            .And.Contain($"HP {GameManager.Data.GetResources(hash).currentHp}/{max}"));
                        if (number > 24)
                        {
                            Assert.AreEqual(DisplayStyle.Flex, cycle.Q<Button>("next-cycle-open").resolvedStyle.display);
                        }
                        AssertSeparate(root.panel.visualTree.worldBound, party, cycle, map, boss);
                        Assert.Greater(boss.worldBound.yMin, cycle.worldBound.yMax, "周回欄の下に番人の情報を表示する");
                        AssertSeparate(boss.worldBound, label, bar);
                        Assert.IsFalse(label.isElided);
                    }
                    finally
                    {
                        doc.panelSettings.targetTexture = previous;
                        RenderTexture.ReleaseTemporary(target);
                    }
                }
            }
        }

        private static void AssertSeparate(Rect screen, params VisualElement[] elements)
        {
            for (int i = 0; i < elements.Length; i++)
            {
                VisualElement element = elements[i];
                Assert.IsNotNull(element);
                Assert.AreEqual(DisplayStyle.Flex, element.resolvedStyle.display, element.name);
                Rect r = element.worldBound;
                Assert.IsTrue(r.width > 0 && r.height > 0 && r.xMin >= screen.xMin && r.yMin >= screen.yMin
                    && r.xMax <= screen.xMax && r.yMax <= screen.yMax, $"{element.name} {r} / {screen}");
                for (int j = 0; j < i; j++)
                {
                    Assert.IsFalse(r.Overlaps(elements[j].worldBound), $"{element.name} {r} / {elements[j].name} {elements[j].worldBound}");
                }
            }
        }
    }
}
#endif
