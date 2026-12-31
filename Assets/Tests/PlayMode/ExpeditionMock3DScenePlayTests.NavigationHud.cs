#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator LeverPrompt_FollowsAvailableInteractionAndClearsAfterUse()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            var host = new GameObject("Lever");
            host.SetActive(false);
            host.transform.position = knight.Motor.FeetPosition + Vector3.forward * 0.3f;
            var lever = host.AddComponent<Lever3D>();
            var interaction = new UnityEditor.SerializedObject(host.GetComponent<NpcInteraction3D>());
            interaction.FindProperty("interactionType").intValue = (int)InteractionType.Switch;
            interaction.ApplyModifiedPropertiesWithoutUndo();
            host.SetActive(true);
            // テスト用に差し替えた入力を騎士が固定更新で再登録してからHUDを確認する。
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(host.GetComponent<NpcInteraction3D>().CanInteract(knight.Actor.Hash));
            yield return null;
            yield return null;
            var prompt = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement.Q<Label>("hud-interaction");
            Assert.AreEqual("調べる", prompt.text);
            Assert.AreEqual(DisplayStyle.Flex, prompt.resolvedStyle.display);
            host.transform.position += Vector3.forward * 5f;
            yield return null;
            yield return null;
            Assert.AreEqual(DisplayStyle.None, prompt.resolvedStyle.display);
            host.transform.position -= Vector3.forward * 5f;
            yield return HoldPickupKey(keyboard);
            yield return null;
            Assert.IsTrue(lever.HasBeenPulled);
            Assert.AreEqual(DisplayStyle.None, prompt.resolvedStyle.display);
        }

        [UnityTest]
        public IEnumerator Preparation_ExcludesOnlyOpenTimeFromSavedSeconds()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var panel = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            var input = Find<PlayerInput>("[PLACEHOLDER] Knight");
            long SavedSeconds() => (long)GameManager.Saves.Save(0).entries[ExpeditionPlayTime.k_SaveId];
            long start = SavedSeconds();
            panel.Open();
            Assert.AreEqual("UI", input.currentActionMap.name);
            long version = GameManager.Spatial.Version;
            // 保存秒数は実時間ではなく完了した固定更新の積算。重いフレームでは実時間と差が出る。
            Assert.Greater(Time.timeScale, 0f);
            double opened = Time.fixedTimeAsDouble;
            yield return new WaitForSeconds(1.15f);
            Assert.Greater(Time.fixedTimeAsDouble - opened, 1d);
            Assert.Greater(GameManager.Spatial.Version, version);
            Assert.AreEqual(start, SavedSeconds());
            panel.enabled = false;
            Assert.AreEqual("Player", input.currentActionMap.name);
            Assert.Greater(Time.timeScale, 0f);
            double closed = Time.fixedTimeAsDouble;
            yield return new WaitForSeconds(1.15f);
            Assert.Greater(Time.fixedTimeAsDouble - closed, 1d);
            Assert.Greater(SavedSeconds(), start);
        }

        [UnityTest]
        public IEnumerator AuthoredMap_PlayerShortcutShowsVisitedAreasAndClosingRestoresGameplay()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerInput input = knight.GetComponent<PlayerInput>();
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            input.actions.FindAction("Player/Map", true).Enable();
            yield return new WaitForFixedUpdate();
            yield return null;
            VisualElement root = Find<UIDocument>("Expedition fast travel panel").rootVisualElement;

            yield return PressMapKey(keyboard, Key.M);
            Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
            yield return WaitForMapLayout(root);
            Assert.That(root.Q<Label>("map-progress").text, Does.Contain("1/6"));
            Assert.That(root.Q<Label>("map-area-0").text, Does.Contain("現在地"));
            Assert.That(root.Q<Label>("map-area-2").text, Does.Not.Contain("坑道奥"));
            Assert.That(root.Q("map-floor-0").ClassListContains("map-floor--current"), Is.True);
            Assert.That(root.Q("map-floor-3").ClassListContains("map-floor--unknown"), Is.True);
            Assert.That(root.Q<Label>("map-area-3").text, Is.EqualTo("未探索"));
            AssertMapLabelsAreSeparate(root, 6);
            Rect mine = root.Q("map-floor-0").worldBound;
            Rect passageA = root.Q("map-floor-1").worldBound;
            Rect passageB = root.Q("map-floor-2").worldBound;
            Rect arena = root.Q("map-floor-3").worldBound;
            Assert.That(mine.width, Is.GreaterThan(passageA.width * 2f));
            Assert.That(mine.center.y, Is.GreaterThan(passageA.center.y));
            Assert.That(passageA.center.y, Is.GreaterThan(passageB.center.y));
            Assert.That(passageB.center.y, Is.GreaterThan(arena.center.y));
            AssertAdjacentMapFloors(mine, passageA, "Mine and passage A");
            AssertAdjacentMapFloors(passageA, passageB, "Passages A and B");
            AssertAdjacentMapFloors(passageB, arena, "Passage B and the arena");
            VisualElement marker = root.Q("map-knight");
            Assert.IsTrue(mine.Contains(marker.worldBound.center));
            Assert.That(marker.visible, Is.True);
            float previousLeft = marker.style.left.value.value;
            float previousX = knight.Motor.FeetPosition.x;
            float previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            try
            {
                Assert.That(GameManager.Spatial.TryGetSlot(knight.Actor, out int slot), Is.True);
                GameManager.Spatial.ClearRow(slot);
                yield return null;
                Assert.That(marker.visible, Is.False, "The map should hide the previous marker while the row is unsampled.");

                ExpeditionSavePoint3D.PlaceKnight(knight, knight.transform.position + Vector3.right, knight.transform.rotation);
                GameManager.Spatial.ClearRow(slot);
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }

            yield return new WaitForFixedUpdate();
            Assert.That(GameManager.Spatial.TryGetSampled(knight.Actor, out ActorPose3D moved, out _, out _), Is.True);
            Assert.That(moved.feet.x, Is.GreaterThan(previousX));
            Assert.That(moved.feet.x, Is.EqualTo(knight.Motor.FeetPosition.x).Within(1e-4f));
            yield return null;
            yield return null;
            marker = root.Q("map-knight");
            Assert.That(marker.visible, Is.True);
            Assert.That(marker.style.left.value.value, Is.GreaterThan(previousLeft));
            Assert.That(root.Q("fast-travel-panel"), Is.Null);
            Submit(root, "map-close");
            yield return null;
            Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
            Assert.That(root.Q("expedition-map"), Is.Null);

            LevelStreamingOrchestrator streaming = GameManager.LevelStreaming.Orchestrator;
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(GameManager.LevelStreaming, k_PassageA);
            yield return StandOnMapArea(knight, new Vector3(0, 0.05f, 3.6f), k_PassageA, "passage-a");
            yield return PressMapKey(keyboard, Key.M);
            yield return WaitForMapLayout(root);
            Assert.That(root.Q<Label>("map-progress").text, Does.Contain("2/6"));
            Assert.That(root.Q<Label>("map-area-0").text, Does.Contain("訪問済み"));
            Assert.That(root.Q<Label>("map-area-1").text, Does.Contain("現在地"));
            yield return PressMapKey(keyboard, Key.Escape);
            Assert.That(root.Q("expedition-map"), Is.Null);
            Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));

            LevelStreamingOrchestrator.AreaPreload preload = streaming.RequestAreaPreload(k_PassageB);
            Assert.IsNotNull(preload);
            float deadline = Time.realtimeSinceStartup + 8f;
            while (!streaming.IsLoaded(k_PassageB) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsTrue(streaming.IsLoaded(k_PassageB));
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            input.SwitchCurrentControlScheme("Gamepad", pad);
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.Select));
            InputSystem.Update();
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            InputSystem.Update();
            yield return null;
            Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
            yield return WaitForMapLayout(root);
            Assert.That(root.Q<Label>("map-progress").text, Does.Contain("2/6"));
            Assert.That(root.Q<Label>("map-area-2").text, Is.EqualTo("未探索"));
            Submit(root, "map-close");
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageB));
            yield return WaitForArea(GameManager.LevelStreaming, k_PassageB);
            yield return StandOnMapArea(knight, new Vector3(0, 0.05f, 10f), k_PassageB, "passage-b");
            Collider bossFloor = Find<Collider>("Sentinel arena floor");
            Vector3 north = bossFloor.bounds.center;
            north.y = bossFloor.bounds.max.y;
            yield return StandOnMapArea(knight, north, k_Mock, "sentinel-arena");
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            yield return PressMapKey(keyboard, Key.M);
            yield return WaitForMapLayout(root);
            Assert.That(root.Q<Label>("map-progress").text, Does.Contain("4/6"));
            Assert.That(root.Q<Label>("map-area-4").text, Is.EqualTo("未探索"));
            Assert.That(root.Q<Label>("map-area-5").text, Is.EqualTo("未探索"));
            Assert.That(root.Q<Label>("map-area-3").text, Does.Contain("番人の闘技場").And.Contain("現在地"));
            Assert.That(root.Q("map-floor-2").ClassListContains("map-floor--visited"), Is.True);
            Submit(root, "map-close");
        }

        [UnityTest]
        public IEnumerator AuthoredMap_PinPlacedOnTheMapShowsOnTheMinimapAndSurvivesALoad()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerInput input = knight.GetComponent<PlayerInput>();
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            input.actions.FindAction("Player/Map", true).Enable();
            yield return new WaitForFixedUpdate();
            yield return null;
            yield return null;
            VisualElement root = Find<UIDocument>("Expedition fast travel panel").rootVisualElement;

            VisualElement minimap = root.Q("expedition-minimap");
            Assert.That(minimap, Is.Not.Null, "騎士の操作中はミニマップを出す");
            Assert.That(minimap.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            VisualElement cycle = Find<UIDocument>("Expedition next playthrough").rootVisualElement.Q("next-cycle-panel");
            Assert.IsFalse(minimap.worldBound.Overlaps(cycle.worldBound), "周回数がミニマップを隠しています");
            Assert.That(minimap.Q("minimap-floor-0"), Is.Not.Null, "いる区画を描く");
            Assert.That(minimap.Q("minimap-floor-3"), Is.Null, "未探索の区画は描かない");
            Assert.That(minimap.Q("minimap-knight").visible, Is.True);
            float deadline = Time.realtimeSinceStartup + 4f;
            while (!minimap.Q("minimap-sister").visible && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.That(minimap.Q("minimap-sister").visible, Is.True, "シスターの位置も出す");

            yield return PressMapKey(keyboard, Key.M);
            yield return WaitForMapLayout(root);
            Assert.That(minimap.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "全体マップを開いている間は隠す");
            VisualElement chart = root.Q("map-chart");
            Assert.That(chart.focusController.focusedElement, Is.SameAs(chart), "十字キーでピンの位置を選べる");
            VisualElement cursor = root.Q("map-cursor");
            float startLeft = cursor.style.left.value.value;
            for (int i = 0; i < 3; i++)
            {
                using NavigationMoveEvent right = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Right);
                right.target = chart;
                chart.SendEvent(right);
            }
            Assert.That(root.Q("map-cursor").style.left.value.value, Is.GreaterThan(startLeft));
            Assert.That(chart.focusController.focusedElement, Is.SameAs(chart), "カーソルの移動ではフォーカスを動かさない");

            SubmitChart(chart);
            Assert.That(GameManager.MapPins.Count, Is.EqualTo(1));
            Assert.That(root.Q("map-pin-0"), Is.Not.Null);
            Assert.That(root.Q<Label>("map-pin-status").text, Does.Contain("1/10"));
            Vector2 placed = GameManager.MapPins.Get(0);
            Assert.That(placed.x, Is.GreaterThan(knight.Motor.FeetPosition.x + 2f));
            GameManager.Saves.Save(0);
            SubmitChart(chart);
            Assert.That(GameManager.MapPins.Count, Is.Zero, "同じ場所でもう一度決定すると外す");
            Assert.That(root.Q("map-pin-0"), Is.Null);

            Submit(root, "map-close");
            yield return null;
            yield return null;
            Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
            Assert.That(minimap.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(minimap.Q("minimap-pin-0"), Is.Null);

            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return null;
            yield return null;
            Assert.That(GameManager.MapPins.Count, Is.EqualTo(1), "ピンはスロットに保存する");
            Assert.That(GameManager.MapPins.Get(0), Is.EqualTo(placed));
            Assert.That(root.Q("expedition-minimap").Q("minimap-pin-0"), Is.Not.Null, "ロード後のピンもミニマップに出す");
        }

        [UnityTest]
        public IEnumerator PauseMenu_MapButtonOpensTheMapWithTimeStoppedAndReturnsToThePause()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerInput input = knight.GetComponent<PlayerInput>();
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            input.actions.FindAction("Player/Menu", true).Enable();
            yield return new WaitForFixedUpdate();
            yield return null;
            VisualElement pauseRoot = Find<UIDocument>("Expedition consumable belt").rootVisualElement;
            VisualElement mapRoot = Find<UIDocument>("Expedition fast travel panel").rootVisualElement;
            float previousTimeScale = Time.timeScale;
            try
            {
                yield return PressMapKey(keyboard, Key.Escape);
                yield return null;
                Assert.That(pauseRoot.Q("pause-menu"), Is.Not.Null, "Esc でポーズ画面を開く");
                Assert.That(Time.timeScale, Is.Zero);
                Button mapButton = pauseRoot.Q<Button>("pause-map");
                Assert.That(mapButton, Is.Not.Null, "ポーズ画面に全体マップのボタンがある");

                Submit(pauseRoot, "pause-map");
                yield return WaitForMapLayout(mapRoot);
                Assert.That(pauseRoot.Q("pause-menu").style.display.value, Is.EqualTo(DisplayStyle.None), "地図の間はポーズ画面を隠す");
                Assert.That(Time.timeScale, Is.Zero, "ポーズから開いた地図では時間を止めたまま");
                Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
                SubmitChart(mapRoot.Q("map-chart"));
                Assert.That(GameManager.MapPins.Count, Is.EqualTo(1), "止まったままピンを置ける");

                Submit(mapRoot, "map-close");
                yield return null;
                yield return null;
                Assert.That(mapRoot.Q("expedition-map"), Is.Null);
                Assert.That(pauseRoot.Q("pause-menu").style.display.value, Is.EqualTo(DisplayStyle.Flex), "閉じるとポーズ画面に戻る");
                Assert.That(mapButton.focusController.focusedElement, Is.SameAs(mapButton));
                Assert.That(Time.timeScale, Is.Zero, "地図を閉じてもポーズは続く");
                Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
                Assert.That(mapRoot.Q("expedition-minimap").resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "ポーズ中はミニマップを隠す");

                Submit(pauseRoot, "pause-resume");
                yield return null;
                Assert.That(pauseRoot.Q("pause-menu"), Is.Null);
                Assert.That(Time.timeScale, Is.EqualTo(previousTimeScale), "再開すると時間を戻す");
                Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }
        }

        [UnityTest]
        public IEnumerator PauseMenu_MapOpenedFromThePause_CancelReturnsToThePauseAndEndingThePauseClosesIt()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerInput input = knight.GetComponent<PlayerInput>();
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            input.actions.FindAction("Player/Menu", true).Enable();
            yield return new WaitForFixedUpdate();
            yield return null;
            ConsumableBeltPanel3D pause = Find<ConsumableBeltPanel3D>("Expedition consumable belt");
            VisualElement pauseRoot = pause.GetComponent<UIDocument>().rootVisualElement;
            VisualElement mapRoot = Find<UIDocument>("Expedition fast travel panel").rootVisualElement;
            float previousTimeScale = Time.timeScale;
            try
            {
                yield return PressMapKey(keyboard, Key.Escape);
                yield return null;
                Submit(pauseRoot, "pause-map");
                yield return WaitForMapLayout(mapRoot);

                yield return PressMapKey(keyboard, Key.Escape);
                yield return null;
                Assert.That(mapRoot.Q("expedition-map"), Is.Null, "キャンセルで地図を閉じる");
                Assert.That(pauseRoot.Q("pause-menu"), Is.Not.Null, "キャンセルは地図だけを閉じ、ポーズは続く");
                Assert.That(pauseRoot.Q("pause-menu").style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(Time.timeScale, Is.Zero);
                Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));

                Submit(pauseRoot, "pause-map");
                yield return WaitForMapLayout(mapRoot);
                pause.enabled = false;
                yield return null;
                Assert.That(mapRoot.Q("expedition-map"), Is.Null, "ポーズが終わるときは地図も閉じる");
                Assert.That(Time.timeScale, Is.EqualTo(previousTimeScale), "時間を戻す");
                Assert.That(input.currentActionMap.name, Is.EqualTo("Player"), "騎士の操作へ戻す");
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }
        }

        [UnityTest]
        public IEnumerator AuthoredMap_DistantPin_UsesTheVisibleMarkAndKeepsTheCursorInView()
        {
            using ModalTestInput routing = new();
            Mouse mouse = AddDeviceBeforeLoad<Mouse>();
            AddDeviceBeforeLoad<Keyboard>();
            yield return LoadMock();
            yield return CheckDistantMapPin(Find<ExpeditionWorldMap3D>("Expedition fast travel panel"),
                Find<CharacterActor3D>("[PLACEHOLDER] Knight").GetComponent<PlayerInput>(), mouse);
        }

        internal static IEnumerator CheckDistantMapPin(ExpeditionWorldMap3D map, PlayerInput input, Mouse mouse,
            int northernReach = 0)
        {
            input.SwitchCurrentActionMap("UI");
            try
            {
                Assert.IsTrue(map.TryOpenFromPause(() => { }));
                VisualElement root = map.GetComponent<UIDocument>().rootVisualElement;
                yield return WaitForMapLayout(root);
                yield return null;
                yield return null;
                VisualElement chart = root.Q("map-chart");
                ScrollView scroll = chart.GetFirstAncestorOfType<ScrollView>();
                // 暁鐘の縦移動は地図上の6単位刻み。全高を上り切り、北端から4回分戻す。
                int steps = northernReach > 0 ? Mathf.CeilToInt(chart.contentRect.height / 6f) : 220;
                Move(NavigationMoveEvent.Direction.Up, steps);
                Move(NavigationMoveEvent.Direction.Down, 4);
                yield return null;
                yield return null;
                Vector2 point = root.Q("map-cursor").worldBound.center;
                Assert.Less(point.y, chart.worldBound.center.y, "遠方の北側の区画を選べること");
                if (northernReach > 0)
                {
                    VisualElement last = chart.Q($"map-floor-{northernReach}");
                    Assert.IsNotNull(last);
                    Assert.IsTrue(last.worldBound.Contains(point), $"第{northernReach}区画 {last.worldBound} にカーソル {point}");
                }
                Assert.IsTrue(scroll.contentViewport.worldBound.Contains(point), "カーソルを追って地図をスクロールする");
                SubmitChart(chart);
                yield return CheckAfterEdit(1);
                SubmitChart(chart);
                yield return CheckAfterEdit(0);
                yield return Click(point);
                yield return CheckAfterEdit(1);
                VisualElement pin = root.Q("map-pin-0");
                yield return Click(pin.worldBound.center + Vector2.up * (pin.worldBound.height * .34f));
                yield return CheckAfterEdit(0);
                yield return Click(point);
                yield return CheckAfterEdit(1);
                yield return Click(root.Q("map-pin-0").worldBound.center);
                yield return CheckAfterEdit(0);

                void Move(NavigationMoveEvent.Direction direction, int count)
                {
                    for (int i = 0; i < count; i++)
                    {
                        using NavigationMoveEvent step = NavigationMoveEvent.GetPooled(direction);
                        step.target = chart;
                        chart.SendEvent(step);
                    }
                }

                IEnumerator CheckAfterEdit(int count)
                {
                    yield return null;
                    yield return null;
                    Assert.AreEqual(count, GameManager.MapPins.Count);
                    VisualElement mark = root.Q("map-pin-0");
                    Assert.AreEqual(count > 0, mark != null);
                    Vector2 cursor = root.Q("map-cursor").worldBound.center;
                    Assert.IsTrue(scroll.contentViewport.worldBound.Contains(cursor));
                    Assert.IsTrue(scroll.contentViewport.worldBound.Contains(point), "ピンの編集後に現在地へ戻らないこと");
                    if (count > 0)
                    {
                        Vector2 center = mark.worldBound.center;
                        Assert.Less(Vector2.Distance(center, cursor), 2f, $"ピンの中心 {center} とカーソルの中心 {cursor}");
                        Assert.Less(Vector2.Distance(center, point), 2f, $"ピンの中心 {center} と指定した位置 {point}");
                    }
                }

                IEnumerator Click(Vector2 center)
                {
                    Vector2 top = RuntimePanelUtils.ScreenToPanel(chart.panel, Vector2.zero);
                    Vector2 bottom = RuntimePanelUtils.ScreenToPanel(chart.panel, new Vector2(Screen.width, Screen.height));
                    Vector2 screen = new Vector2((center.x - top.x) * Screen.width / (bottom.x - top.x),
                        Screen.height - (center.y - top.y) * Screen.height / (bottom.y - top.y));
                    yield return ExpeditionEvent3DScenePlayTests.ClickMouse(mouse, screen);
                }
            }
            finally
            {
                map.CloseOpenedFromPause();
                input.SwitchCurrentActionMap("Player");
            }
        }

        private static void SubmitChart(VisualElement chart)
        {
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = chart;
            chart.SendEvent(submit);
        }

        private static void AssertAdjacentMapFloors(Rect south, Rect north, string pair)
        {
            Assert.That(north.yMax, Is.GreaterThanOrEqualTo(south.yMin), $"{pair}: the north–south edges must touch or overlap.");
            Assert.That(Mathf.Min(south.xMax, north.xMax), Is.GreaterThan(Mathf.Max(south.xMin, north.xMin)),
                $"{pair}: the floor footprints must share an east–west span.");
        }

        internal static void AssertMapLabelsAreSeparate(VisualElement root, int areaCount)
        {
            var bounds = new Rect[areaCount];
            for (int i = 0; i < areaCount; i++)
            {
                bounds[i] = root.Q<Label>($"map-area-{i}").worldBound;
                Assert.That(bounds[i].height, Is.GreaterThan(0f));
                Rect floor = root.Q($"map-floor-{i}").worldBound;
                Assert.That(bounds[i].center.y, Is.InRange(floor.yMin, floor.yMax),
                    $"map-area-{i} {bounds[i]} is outside its floor {floor}");
                for (int j = 0; j < i; j++)
                {
                    Assert.IsFalse(bounds[i].Overlaps(bounds[j]),
                        $"map-area-{i} {bounds[i]} overlaps map-area-{j} {bounds[j]}");
                }
            }
        }

        private static IEnumerator WaitForMapLayout(VisualElement root)
        {
            float deadline = Time.realtimeSinceStartup + 8f;
            while (Time.realtimeSinceStartup < deadline)
            {
                VisualElement firstFloor = root.Q("map-floor-0");
                if (firstFloor != null && firstFloor.worldBound.width > 0f) { yield break; }
                yield return null;
            }
            Assert.Fail("The map must finish loading and lay out its floor chart after one open input.");
        }

        private static IEnumerator StandOnMapArea(CharacterActor3D knight, Vector3 position, string path, string id)
        {
            ExpeditionSavePoint3D.PlaceKnight(knight, position, Quaternion.identity);
            float deadline = Time.realtimeSinceStartup + 4f;
            string flag = "expedition.map.visited." + id;
            while (!GameManager.Flags.GetLocalFlag(path, flag) && Time.realtimeSinceStartup < deadline)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(knight.Motor.Ground.Surface, Is.Not.Null, $"The knight must land on {id}.");
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene.path, Is.EqualTo(path));
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(path, flag), $"The actual landing must discover {id}.");
        }

        private static IEnumerator PressMapKey(Keyboard keyboard, Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            InputSystem.Update();
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            yield return null;
        }

        [UnityTest]
        public IEnumerator CombatHud_GuardFollowsActualContactsAndChangesOnBreak()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var attacker = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            var receiver = knight.GetComponent<DamageReceiver>();
            var document = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD");
            var label = document.rootVisualElement.Q<Label>("hud-guard-result");
            Assert.IsNotNull(label);
            Assert.AreEqual(PickingMode.Ignore, label.pickingMode);
            receiver.SetGuarding(true);
            yield return null;
            Assert.AreEqual(DisplayStyle.None, label.style.display.value);
            Assert.AreEqual(GuardResult.Guarded, Strike(AttackFeature.JustGuardImmune, 1f));
            yield return null;
            Assert.AreEqual("ガード", label.text);
            Assert.AreEqual(DisplayStyle.Flex, label.style.display.value);
            receiver.SetGuarding(false);
            receiver.SetGuarding(true);
            Assert.AreEqual(GuardResult.JustGuard, Strike(default, 1f));
            yield return null;
            Assert.AreEqual("ジャストガード", label.text);
            Assert.IsTrue(label.ClassListContains("just-guard"));
            GameManager.Events.FireDamageDealt(new DamageResult
            {
                defenderRef = attacker.Actor, guardResult = GuardResult.GuardBreak,
            }, knight.Actor.Hash, attacker.Actor.Hash);
            yield return null;
            Assert.AreEqual("ジャストガード", label.text);
            GameManager.Data.GetResources(knight.Actor.Hash).currentStamina = 1f;
            Assert.AreEqual(GuardResult.GuardBreak, Strike(AttackFeature.JustGuardImmune, 100f));
            yield return null;
            Assert.AreEqual("ガード崩れ", label.text);
            Assert.IsTrue(label.ClassListContains("guard-break"));
            Assert.IsFalse(label.ClassListContains("just-guard"));
            yield return new WaitForSeconds(0.95f);
            yield return null;
            Assert.AreEqual(DisplayStyle.None, label.style.display.value);

            GuardResult Strike(AttackFeature feature, float guardDamage)
            {
                var motion = new AttackMotionData { motionValue = 1f, attackElement = Element.Slash };
                Assert.IsTrue(CombatDataHelper.TryCaptureAttack(attacker.Actor.Hash, motion,
                    GameManager.Data, GameManager.Actors, out AttackContext context));
                DamageData attack = CombatDataHelper.BuildDamageData(
                    attacker.Actor.Hash, knight.Actor.Hash, motion, context.AttackStats);
                context.ApplyTo(ref attack, knight.Actor);
                attack.feature = feature;
                attack.guardDamage = guardDamage;
                return receiver.ReceiveDamage3D(attack, knight.Body.bounds.center + knight.Motor.Facing).guardResult;
            }
        }

        [UnityTest]
        public IEnumerator CombatHud_DamageUsesResolvedHitsAndKeepsTheImpactOfEachGeneration()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D enemy = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            UIDocument document = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD");
            VisualElement root = document.rootVisualElement;
            ExpeditionHud3D hud = document.GetComponent<ExpeditionHud3D>();
            GameManager.Instance.enabled = false;
            Vector3 origin = knight.transform.position + Vector3.forward * 2f;
            ExpeditionSavePoint3D.PlaceKnight(enemy, origin, Quaternion.identity);
            ActorRef first = enemy.Actor;
            Hit(first, 0);
            yield return null;
            Assert.IsNull(root.Q("hud-damage-0"));
            Hit(first, 17);
            Hit(first, 12, true);
            yield return null;
            Label damage = root.Q<Label>("hud-damage-0");
            Assert.IsNotNull(damage);
            Assert.AreEqual("29", damage.text);
            Assert.AreEqual(DisplayStyle.Flex, damage.style.display.value);
            Assert.AreEqual("撃破", root.Q<Label>("hud-reaction-0").text);
            Vector3 impact = enemy.Body.bounds.center;
            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            Assert.AreNotEqual(first, enemy.Actor);
            ExpeditionSavePoint3D.PlaceKnight(enemy, origin + Vector3.right * 2f, Quaternion.identity);
            Hit(first, 100);
            Hit(enemy.Actor, 8);
            yield return null;
            Assert.AreEqual("29", damage.text);
            Assert.AreEqual("8", root.Q<Label>("hud-damage-1").text);
            Camera camera = knight.GetComponent<PlayerCharacterInput3D>().GameplayCamera;
            Assert.IsTrue(PlayerCharacterInput3D.TryProjectMark(camera, impact, out Vector2 screen));
            Vector2 panel = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screen.x, Screen.height - screen.y));
            Assert.AreEqual(root.Q("hud-reactions").WorldToLocal(panel).x, damage.style.translate.value.x.value, 1f);
            hud.enabled = false;
            Assert.IsNull(root.Q("hud-damage-0"));
            hud.enabled = true;
            yield return null;
            Hit(enemy.Actor, 11);
            yield return null;
            damage = root.Q<Label>("hud-damage-0");
            Assert.AreEqual("11", damage.text);
            yield return new WaitForSeconds(0.95f);
            yield return null;
            Assert.AreEqual(DisplayStyle.None, damage.style.display.value);
            ExpeditionSavePoint3D.PlaceKnight(enemy, camera.transform.position - camera.transform.forward * 10f,
                Quaternion.identity);
            Hit(enemy.Actor, 4);
            yield return null;
            Assert.AreEqual(DisplayStyle.None, damage.style.display.value);

            void Hit(ActorRef target, int amount, bool kill = false)
            {
                GameManager.Events.FireDamageDealt(new DamageResult
                {
                    attackerRef = knight.Actor, defenderRef = target, totalDamage = amount, isKill = kill,
                    guardResult = amount == 0 ? GuardResult.JustGuard : GuardResult.NoGuard,
                }, knight.Actor.Hash, target.Hash);
            }
        }

        [UnityTest]
        public IEnumerator CombatHud_EnemyReactionsFollowEachTargetAndClearAfterRecovery()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var first = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            var second = Find<CharacterActor3D>("Enemy vanguard A");
            var root = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement;
            GameManager.Instance.enabled = false;
            Place(first, -1f);
            Place(second, 1f);
            DamageResult dealt = Strike(first);
            Assert.AreEqual(HitReaction.Flinch, dealt.hitReaction);
            Assert.AreEqual(HitReaction.Knockback, Strike(second, new Vector2(1f, 1f)).hitReaction);
            yield return null;
            var weak = root.Q<Label>("hud-reaction-0");
            var strong = root.Q<Label>("hud-reaction-1");
            Assert.IsNotNull(weak);
            Assert.Greater(dealt.totalDamage, 0);
            Assert.AreEqual(dealt.totalDamage.ToString(), root.Q<Label>("hud-damage-0").text);
            Assert.IsNotNull(strong);
            Assert.AreEqual("怯み", weak.text);
            Assert.AreEqual("吹き飛び", strong.text);
            Assert.AreEqual(DisplayStyle.Flex, weak.style.display.value);
            Assert.AreEqual(DisplayStyle.Flex, strong.style.display.value);
            Assert.AreNotEqual(weak.style.translate, strong.style.translate);
            Rect firstDamage = root.Q<Label>("hud-damage-0").worldBound;
            Rect secondDamage = root.Q<Label>("hud-damage-1").worldBound;
            Assert.Greater(firstDamage.width, 0f);
            Assert.Greater(secondDamage.width, 0f);
            Assert.IsFalse(firstDamage.Overlaps(secondDamage), "二体のダメージが重なっています");
            foreach (Rect number in new[] { firstDamage, secondDamage })
            {
                Assert.IsFalse(number.Overlaps(weak.worldBound) || number.Overlaps(strong.worldBound),
                    "ダメージが被弾反応を隠しています");
            }
            GameManager.Actions.Execution.Tick(0.5f);
            yield return null;
            Assert.AreEqual(DisplayStyle.None, weak.style.display.value);
            GameManager.Data.GetResources(first.Actor.Hash).currentHp = 1;
            Assert.IsTrue(Strike(first).isKill);
            yield return null;
            Assert.AreEqual("撃破", weak.text);
            yield return new WaitForSeconds(0.95f);
            yield return null;
            Assert.AreEqual(DisplayStyle.None, weak.style.display.value);

            void Place(CharacterActor3D actor, float x)
            {
                ExpeditionSavePoint3D.PlaceKnight(actor, knight.transform.position + new Vector3(x, 0f, 2f),
                    Quaternion.LookRotation(Vector3.back));
                GameManager.Data.GetResources(actor.Actor.Hash).currentArmor = 0;
            }

            DamageResult Strike(CharacterActor3D actor, Vector2 force = default)
            {
                var motion = new AttackMotionData { motionValue = 1f, attackElement = Element.Slash };
                Assert.IsTrue(CombatDataHelper.TryCaptureAttack(knight.Actor.Hash, motion,
                    GameManager.Data, GameManager.Actors, out AttackContext context));
                DamageData hit = CombatDataHelper.BuildDamageData(knight.Actor.Hash, actor.Actor.Hash, motion, context.AttackStats);
                context.ApplyTo(ref hit, actor.Actor);
                hit.knockbackForce = force;
                return actor.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, knight.Body.bounds.center);
            }
        }

        [UnityTest]
        public IEnumerator CombatHud_EnemyGuardBreakAndWakeUpClearWhenControlReturns()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            GameManager.Instance.enabled = false;
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var enemy = Find<CharacterActor3D>("Enemy vanguard A");
            var root = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement;
            ExpeditionSavePoint3D.PlaceKnight(enemy, knight.transform.position + Vector3.forward * 2f,
                Quaternion.LookRotation(Vector3.back));
            int hash = enemy.Actor.Hash;
            var actions = GameManager.Actions;
            var receiver = enemy.GetComponent<DamageReceiver>();
            DamageData hit = DefenseDrillHit(knight, enemy);
            hit.feature = AttackFeature.JustGuardImmune;
            GameManager.Data.GetResources(hash).currentStamina = 1f;
            Assert.IsTrue(actions.TrySetGuarding(hash, true, out _));
            Assert.AreEqual(HitReaction.GuardBreak, receiver.ReceiveDamage3D(hit, knight.Body.bounds.center).hitReaction);
            yield return null;
            var label = root.Q<Label>("hud-reaction-0");
            Assert.IsNotNull(label);
            CheckReaction(ActState.GuardBroken, "ガード崩れ");
            actions.Execution.Tick(HitReactionLogic.k_GuardBreakStunDuration);
            yield return null;
            CheckRecovered();

            GameManager.Data.GetResources(hash).currentArmor = 0f;
            hit.knockbackForce = new Vector2(1f, 2f);
            Assert.AreEqual(HitReaction.Knockback, receiver.ReceiveDamage3D(hit, knight.Body.bounds.center).hitReaction);
            yield return null;
            CheckReaction(ActState.Knockbacked, "吹き飛び");
            for (int i = 0; i < 60 && GameManager.Data.GetFlags(hash).ActState == ActState.Knockbacked; i++)
            {
                yield return new WaitForFixedUpdate();
                actions.Execution.Tick(Time.fixedDeltaTime);
                actions.Tick();
            }
            yield return null;
            Assert.IsTrue(enemy.Motor.IsGrounded);
            CheckReaction(ActState.WakeUp, "起き上がり");
            actions.Execution.Tick(WakeUpLogic.k_DefaultWakeUpDuration);
            yield return null;
            CheckRecovered();

            void CheckReaction(ActState state, string caption)
            {
                Assert.AreEqual(state, GameManager.Data.GetFlags(hash).ActState);
                Assert.AreEqual(DisplayStyle.Flex, label.style.display.value);
                Assert.AreEqual(caption, label.text);
            }

            void CheckRecovered()
            {
                Assert.AreEqual(ActState.Neutral, GameManager.Data.GetFlags(hash).ActState);
                Assert.IsFalse(actions.IsMovementBlocked(hash));
                Assert.AreEqual(DisplayStyle.None, label.style.display.value);
            }
        }

        [UnityTest]
        public IEnumerator CombatHud_ChargeHasNoGaugeAndDoesNotHideGuardResult()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            AttackInfo heavy = knight.GetComponent<PlayerCombatLoadout3D>().ResolveWeaponActions().heavy;
            VisualElement root = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement;
            Assert.IsNull(root.Q("hud-charge"));
            Assert.IsNull(root.Q("hud-charge-fill"));
            Assert.IsNull(root.Q("hud-charge-label"));
            GameManager.Instance.enabled = false;
            var actions = GameManager.Actions;
            Assert.IsTrue(actions.ExecutePlayerAttack3D(knight, heavy, true, out long id));
            actions.Execution.Tick(heavy.GetMotion().preMotionDuration + heavy.chargeTimeMax * 0.5f);
            Assert.IsTrue(actions.Execution.TryGetInstance(id, out var hold));
            Assert.AreEqual(AnimationPhase.Charging, hold.phase);
            GameManager.Events.FireDamageDealt(new DamageResult
            {
                defenderRef = knight.Actor, guardResult = GuardResult.JustGuard,
            }, 0, knight.Actor.Hash);
            yield return null;
            Assert.AreEqual(DisplayStyle.Flex, root.Q("hud-guard-result").style.display.value);
            Assert.IsNull(root.Q("hud-charge"));
        }

        [UnityTest]
        public IEnumerator AuthoredHud_SisterReserveAndReturnTimeRemainVisibleWhenDepleted()
        {
            yield return LoadMock();
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            CompanionMpManager barrier = sister.GetComponent<CompanionController3D>().GetDamageBarrier(sister.Actor);
            VisualElement root = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement;
            float previous = Time.timeScale;
            Time.timeScale = 0f;
            try
            {
                yield return null;
                Label reserve = root.Q<Label>("hud-sister-reserve-value");
                Assert.IsNotNull(reserve);
                Assert.That(root.Q<Label>("hud-sister-mp-value").text, Does.StartWith("　MP "));
                Font font = reserve.resolvedStyle.unityFontDefinition.font;
                Assert.IsNotNull(font);
                foreach (char glyph in "予備復帰騎士") { Assert.IsTrue(font.HasCharacter(glyph)); }
                Assert.AreEqual("予備 175/175", reserve.text);
                VisualElement fill = root.Q("hud-sister-reserve");
                Assert.AreEqual(1f, fill.style.scale.value.value.x, 0.001f);
                barrier.ApplyBarrierDamage(barrier.CurrentMp);
                barrier.Tick(5f);
                yield return null;
                yield return null;
                Assert.AreEqual(12f, barrier.CurrentMp, 0.001f);
                Assert.AreEqual("予備 163/175", reserve.text);
                Assert.AreEqual(163f / 175f, fill.style.scale.value.value.x, 0.001f);
                Assert.AreEqual(DisplayStyle.Flex, root.Q("hud-sister").resolvedStyle.display);
                Assert.AreEqual(DisplayStyle.None, root.Q("hud-cooperation").resolvedStyle.display);
                Label recovery = root.Q<Label>("hud-sister-return");
                Assert.That(recovery.text, Does.Contain("16秒"));

                barrier.Tick(15.8f);
                yield return null;
                yield return null;
                Assert.IsFalse(sister.Body.enabled);
                Assert.AreEqual("予備 126/175", reserve.text);
                Assert.That(recovery.text, Does.Contain("1秒"));
                barrier.Tick(0.04f);
                yield return null;
                yield return null;
                Assert.IsTrue(sister.Body.enabled);
                Assert.AreEqual(50f, barrier.CurrentMp, 0.001f);
                Assert.AreEqual(DisplayStyle.None, recovery.resolvedStyle.display);
                Assert.AreEqual(DisplayStyle.Flex, root.Q("hud-cooperation").resolvedStyle.display);

                foreach (float expected in new[] { 50f, 50f, 25f })
                {
                    barrier.ApplyBarrierDamage(barrier.CurrentMp);
                    barrier.Tick(21f);
                    Assert.AreEqual(expected, barrier.CurrentMp, 0.001f);
                }
                yield return null;
                yield return null;
                Assert.AreEqual("予備 0/175", reserve.text);
                barrier.ApplyBarrierDamage(barrier.CurrentMp);
                barrier.Tick(20.8f);
                Assert.IsFalse(sister.Body.enabled);
                barrier.Tick(0.04f);
                Assert.IsTrue(sister.Body.enabled);
                Assert.AreEqual(5f, barrier.CurrentMp, 0.001f);
            }
            finally { Time.timeScale = previous; }
        }

        [UnityTest]
        public IEnumerator AuthoredHud_TracksPartyResourcesEffectsCurrencyAndEquippedCooperation()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            UIDocument document = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD");
            AddressableInitializer templates = GameManager.LevelStreaming.GetComponent<AddressableInitializer>();
            Assert.IsTrue(templates.TryGetStartupAsset(ExpeditionDocumentTemplates3D.HudAddress, out VisualTreeAsset template));
            Assert.AreSame(template, document.visualTreeAsset);
            VisualElement root = document.rootVisualElement;
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            int k = knight.Actor.Hash;
            int s = sister.Actor.Hash;
            float previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            try
            {
                GameManager.Data.GetResources(k).currentHp = 71;
                GameManager.Data.GetResources(k).currentMp = 21;
                GameManager.Data.GetResources(k).currentStamina = 33;
                GameManager.Data.GetResources(s).currentHp = 43;
                GameManager.Data.GetResources(s).currentMp = 19;
                GameManager.Currency.Add(37);
                yield return null;
                yield return null;
                Label knightHp = root.Q<Label>("hud-knight-hp-value");
                Label knightMp = root.Q<Label>("hud-knight-mp-value");
                Label knightStamina = root.Q<Label>("hud-knight-stamina-value");
                VisualElement knightHpFill = root.Q("hud-knight-hp");
                Assert.That(knightHp.text, Does.StartWith("HP 71/"));
                Assert.That(knightMp.text, Does.StartWith("　MP 21/"));
                Assert.That(knightStamina.text, Does.StartWith("　ST 33/"));
                Assert.That(root.Q<Label>("hud-sister-hp-value").text, Does.StartWith("HP 43/"));
                VisualElement stamina = root.Q("hud-knight-stamina");
                VisualElement shield = root.Q("hud-sister-mp");
                Assert.IsNotNull(stamina);
                Assert.IsNotNull(shield);
                Assert.AreEqual(33f / GameManager.Data.GetVitals(k).maxStamina, stamina.style.scale.value.value.x, .001f);
                Assert.AreEqual(19f / GameManager.Data.GetVitals(s).maxMp, shield.style.scale.value.value.x, .001f);
                Assert.That(knightHpFill.usageHints & UsageHints.DynamicTransform, Is.EqualTo(UsageHints.DynamicTransform));
                Assert.That(knightHpFill.style.width.keyword, Is.EqualTo(StyleKeyword.Null));
                StyleScale hpScale = knightHpFill.style.scale;
                StatusEffectInfo buff = new StatusEffectInfo
                {
                    effect = StatusEffectId.AttackUp, modifier = 0.5f, duration = 5f, maxStack = 2
                };
                GameManager.StatusEffects.Apply(s, buff, k);
                GameManager.StatusEffects.Apply(s, buff, k);
                GameManager.Data.GetResources(k).currentStamina = 34;
                yield return null;
                yield return null;
                Assert.That(knightStamina.text, Does.StartWith("　ST 34/"));
                Assert.That(knightHp.text, Does.StartWith("HP 71/"));
                Assert.That(knightMp.text, Does.StartWith("　MP 21/"));
                Assert.That(knightHpFill.style.scale, Is.EqualTo(hpScale));

                VisualElement effects = root.Q("hud-sister-effects");
                Assert.That(effects.childCount, Is.EqualTo(1));
                Assert.That(effects.Q<Label>("effect-stack").text, Is.EqualTo("2"));
                Assert.That(effects.Q<Label>("effect-time").text, Is.EqualTo("5"));
                GameManager.StatusEffects.Tick(1.25f);

                VisualElement knightRow = root.Q("hud-knight");
                GameManager.Data.GetFlags(k).IsVanished = true;
                yield return null;
                yield return null;
                Assert.That(knightRow.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(effects.Q<Label>("effect-time").text, Is.EqualTo("4"));
                GameManager.Data.GetResources(k).currentHp = 64;
                GameManager.Data.GetResources(k).currentMp = 17;
                GameManager.Data.GetResources(k).currentStamina = 29;
                GameManager.Data.GetFlags(k).IsVanished = false;
                yield return null;
                yield return null;
                Assert.That(knightRow.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(knightHp.text, Does.StartWith("HP 64/"));
                Assert.That(knightMp.text, Does.StartWith("　MP 17/"));
                Assert.That(knightStamina.text, Does.StartWith("　ST 29/"));
                Assert.That(knightHpFill.style.scale, Is.Not.EqualTo(hpScale));
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }
            Assert.That(root.Q("hud-sister-effects").childCount, Is.GreaterThan(0));
            Assert.That(root.Q("hud-knight-effects").childCount, Is.Zero);
            Assert.That(root.Q<Label>("hud-currency").text, Does.Contain(GameManager.Currency.Balance.ToString()));
            Assert.That(root.Q<Label>("hud-order").text, Does.Contain("集合"));
            Assert.That(root.Q<Label>("hud-cooperation").text, Does.Contain("無料"));
            int savedBalance = GameManager.Currency.Balance;
            GameManager.Saves.Save(0);
            Assert.IsTrue(GameManager.Currency.TrySpend(13));
            GameManager.StatusEffects.Remove(s, StatusEffectId.AttackUp);
            yield return null;
            yield return null;
            Assert.That(root.Q("hud-sister-effects").childCount, Is.Zero);
            Assert.That(root.Q<Label>("hud-currency").text, Is.EqualTo($"所持金 {savedBalance - 13}"));
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return null;
            yield return null;
            Assert.That(root.Q<Label>("hud-currency").text, Is.EqualTo($"所持金 {savedBalance}"));

            sister.gameObject.SetActive(false);
            yield return null;
            yield return null;
            Assert.That(root.Q("hud-sister").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
        }

        [UnityTest]
        public IEnumerator AuthoredHud_CooperationAndOrderReadTheSameSelectionsAsTheKnightsInput()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CompanionController3D sister = Find<CompanionController3D>("[PLACEHOLDER] Expedition sister");
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            InputActionAsset actions = knight.GetComponent<PlayerInput>().actions;
            actions.FindAction("Player/Cooperation", true).Enable();
            actions.FindAction("Player/FieldOrder", true).Enable();
            yield return new WaitForFixedUpdate();
            yield return null;
            VisualElement hud = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement;

            yield return PressMapKey(keyboard, Key.V);
            yield return new WaitForFixedUpdate();
            yield return null;
            yield return null;
            Assert.That(sister.CooperationCooldownRemaining, Is.GreaterThan(0f));
            Assert.That(hud.Q<Label>("hud-cooperation").text, Does.Contain("無料まで"));
            Assert.IsTrue(loadout.TryEquipCooperation(4242));
            yield return null;
            yield return null;
            Assert.That(hud.Q<Label>("hud-cooperation").text, Does.Contain("攻撃支援").And.EndWith("無料"));
            Assert.IsTrue(loadout.TryEquipCooperation(4241));
            yield return null;
            yield return null;
            Assert.That(hud.Q<Label>("hud-cooperation").text, Does.Contain("無料まで"));

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F));
            InputSystem.Update();
            _pickupDevices.currentTime += 0.5d;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            yield return null;
            yield return null;
            Assert.That(knight.GetComponent<PlayerCharacterInput3D>().ActiveFieldOrder, Is.EqualTo(BroadcastAction.FocusFire));
            Assert.That(hud.Q<Label>("hud-order").text, Does.Contain("集中攻撃"));
        }

        [UnityTest]
        public IEnumerator AuthoredHud_ShowsOnlyTheCurrentArenaAttemptAndPhase()
        {
            yield return LoadMock();
            VisualElement root = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement;
            Label shown = root.Q<Label>("hud-boss");
            Assert.IsNotNull(shown);
            Assert.That(root.Q("hud-boss-panel").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            BossEncounter3D encounter = Find<BossEncounter3D>("Cave Sentinel encounter");
            CharacterActor3D boss = Find<CharacterActor3D>("[PLACEHOLDER] Cave Sentinel");
            Collider arena = Find<Collider>("Sentinel arena floor");
            Vector3 feet = arena.bounds.center;
            feet.y = arena.bounds.max.y;
            ExpeditionSavePoint3D.PlaceKnight(knight, feet, Quaternion.identity);
            for (int i = 0; i < 10 && !encounter.IsRunning; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(encounter.IsRunning, $"ground={knight.Motor.Ground.Surface}");
            yield return null;
            yield return null;
            Assert.That(root.Q("hud-boss-panel").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(shown.text, Does.Contain("警戒"));
            VisualElement cycle = Find<ExpeditionNextPlaythroughPanel>("Expedition next playthrough")
                .GetComponent<UIDocument>().rootVisualElement.Q("next-cycle-panel");
            Assert.IsFalse(root.Q("hud-boss-panel").worldBound.Overlaps(cycle.worldBound),
                "The cycle indicator must leave the boss name, phase, and health legible.");
            int hp = GameManager.Data.GetVitals(boss.Actor.Hash).maxHp / 3;
            GameManager.Data.GetResources(boss.Actor.Hash).currentHp = hp;
            yield return new WaitForFixedUpdate();
            yield return null;
            yield return null;
            Assert.That(shown.text, Does.Contain("抵抗").And.Contain($"HP {hp}/"));
            encounter.AbortEncounter();
            yield return null;
            yield return null;
            Assert.That(root.Q("hud-boss-panel").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
        }
    }
}
#endif
