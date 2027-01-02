#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        private const string k_Journey = "Assets/Scenes/LongExpedition3D.unity";
        private const string k_JourneyTitle = "Assets/Scenes/LongExpeditionTitle.unity";
        private const string k_FirstReach = "Assets/Scenes/LongExpedition/Reach01.unity";

        [UnityTest]
        public IEnumerator StarterSupplies_RestAndResumeTwice_KeepsReceiptsAfterSpending()
        {
            for (int visit = 0; visit < 3; visit++)
            {
                yield return LaunchJourney();
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
                yield return new WaitForFixedUpdate();
                Scene camp = SceneManager.GetActiveScene();
                CharacterActor3D knight = Find<CharacterActor3D>(camp, k_CampKnight);
                foreach ((string name, int id, int count) in new[] { ("Healing draught supplies", 4101, 3), ("Ember flask supplies", 4102, 2) })
                {
                    NpcInteraction3D supply = Find<NpcInteraction3D>(camp, name);
                    ExpeditionSavePoint3D.PlaceKnight(knight, supply.transform.position + Vector3.up * .04f, Quaternion.identity);
                    if (visit == 0)
                    {
                        Assert.IsTrue(supply.TryInteract(knight), name);
                    }
                    else
                    {
                        Assert.IsFalse(supply.CanInteract(knight.Actor.Hash), name);
                        Assert.IsFalse(supply.TryInteract(knight), name);
                    }
                    Assert.IsFalse(supply.gameObject.activeSelf, name);
                    Assert.AreEqual(visit < 2 ? count : count - 1, GameManager.Inventory.GetConsumableCount(id), name);
                    if (visit == 1) { Assert.AreEqual(1, GameManager.Inventory.Remove(id, 1)); }
                }
                if (visit == 2) { yield break; }
                ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>(camp, k_CampSavePoint);
                ExpeditionSavePoint3D.PlaceKnight(knight, point.transform.position + Vector3.up * .04f, Quaternion.identity);
                Assert.IsTrue(point.TrySaveCurrentSlot());
                yield return UnloadJourney();
            }
        }

        [UnityTest]
        public IEnumerator LongExpeditionTitle_StartAndResume_RestoresDiscoveredWaystone()
        {
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsTrue(GameManager.LevelStreaming.RequestAreaLoad(k_FirstReach));
            yield return WaitFor(() => GameManager.LevelStreaming.Orchestrator.IsAvailableArea(k_FirstReach), "最初の床の開通");
            Scene camp = SceneManager.GetActiveScene();
            yield return Find<ExpeditionAutosave3D>(camp, "[PLACEHOLDER] Expedition save point").WaitForPendingSave();
            Assert.IsTrue(File.Exists(SlotFile(0)));
            yield return UnloadJourney();
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            camp = SceneManager.GetActiveScene();
            ExpeditionFastTravel3D travel = Find<ExpeditionFastTravel3D>(camp, "[PLACEHOLDER] Knight");
            Assert.IsTrue(travel.TryOpen(Find<ExpeditionFastTravelPoint3D>(camp, "[PLACEHOLDER] Expedition save point")));
            Assert.IsTrue(travel.TryTravel("reach-01"));
            yield return WaitFor(() => !travel.IsTraveling, "復元後の転移");
            Assert.IsFalse(travel.IsOpen);
            Assert.That(travel.transform.position.z, Is.EqualTo(30f).Within(.2f));
        }

        [UnityTest]
        public IEnumerator LongExpeditionTitle_RetryWithLoadedReach_HandsOffUiInputOnce()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new();
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            List<(int systems, int modules)> owners = new();
            List<string> warnings = new();
            try
            {
                yield return LaunchJourney();
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
                yield return new WaitForFixedUpdate();
                SpendReserve(SceneManager.GetActiveScene(), shouldUseDraught: true);
                Assert.IsTrue(GameManager.LevelStreaming.RequestAreaLoad(k_FirstReach));
                yield return WaitFor(() => GameManager.LevelStreaming.Orchestrator.IsAvailableArea(k_FirstReach), "最初の床の開通");
                Scene camp = SceneManager.GetActiveScene();
                yield return Find<ExpeditionAutosave3D>(camp, "[PLACEHOLDER] Expedition save point").WaitForPendingSave();
                Scene reach = SceneManager.GetSceneByPath(k_FirstReach);
                OrdinaryEnemySpawner3D enemies = reach.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<OrdinaryEnemySpawner3D>()).Single();
                CharacterActor3D knight = Find<CharacterActor3D>(camp, "[PLACEHOLDER] Knight");
                ExpeditionSavePoint3D.PlaceKnight(knight, new Vector3(0f, .04f, 396f), Quaternion.identity);
                yield return WaitFor(() => enemies.TryGetActiveActor("captain", out _), "第一区画の隊長の出現");
                Assert.IsTrue(enemies.TryGetActiveActor("captain", out CharacterActor3D captain));
                DefeatKnight(camp, captain);
                Button retry = Find<UIDocument>(camp, "Expedition next playthrough")
                    .rootVisualElement.Q<Button>("expedition-defeat-retry");
                yield return WaitFor(() => retry.focusController?.focusedElement == retry, "再挑戦の初期選択");

                SceneManager.sceneLoaded += ObserveLoad;
                Application.logMessageReceived += ObserveWarning;
                yield return Tap(GamepadButton.South);
                yield return WaitFor(() => !camp.isLoaded && !_title.isLoaded && SceneManager.GetActiveScene().path == k_Journey,
                    "区画を解放して新しい野営地で再挑戦");
                Assert.IsFalse(reach.isLoaded);
                Assert.That(owners, Is.EqualTo(new[] { (1, 1), (1, 1) }), "タイトルと野営地へ遷移する時点の有効な入力系統");
                Assert.IsEmpty(warnings);
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();

                Scene resumed = SceneManager.GetActiveScene();
                yield return new WaitForFixedUpdate();
                AssertSisterStock(160f, 2);
                Assert.AreEqual(resumed, EventSystem.current.gameObject.scene);
                yield return Tap(GamepadButton.Start);
                Button resume = Find<UIDocument>(resumed, "Expedition consumable belt").rootVisualElement.Q<Button>("pause-resume");
                yield return ConfirmOnce(resume);
                Assert.IsFalse(Find<ConsumableBeltPanel3D>(resumed, "Expedition consumable belt").IsPaused);
                ExpeditionFastTravel3D travel = Find<ExpeditionFastTravel3D>(resumed, "[PLACEHOLDER] Knight");
                Assert.IsTrue(travel.TryOpen(Find<ExpeditionFastTravelPoint3D>(resumed, "[PLACEHOLDER] Expedition save point")));
                Button destination = Find<UIDocument>(resumed, "Expedition fast travel panel")
                    .rootVisualElement.Q<Button>("fast-travel-reach-01");
                yield return ConfirmOnce(destination);
                yield return WaitFor(() => !travel.IsTraveling && !travel.IsOpen, "再挑戦後の転移");
                Assert.That(travel.transform.position.z, Is.EqualTo(30f).Within(.2f));
            }
            finally
            {
                SceneManager.sceneLoaded -= ObserveLoad;
                Application.logMessageReceived -= ObserveWarning;
                InputSystem.RemoveDevice(pad);
            }

            void ObserveLoad(Scene scene, LoadSceneMode mode)
            {
                string path = ExpeditionSceneLoading.CanonicalPath(scene.path);
                if (path == k_JourneyTitle) { _title = scene; }
                else if (path != k_Journey) { return; }
                owners.Add((Active<EventSystem>(), Active<BaseInputModule>()));
            }

            static int Active<T>() where T : Behaviour => Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt).Where(scene => scene.isLoaded).SelectMany(scene => scene.GetRootGameObjects())
                .SelectMany(root => root.GetComponentsInChildren<T>()).Count(component => component.isActiveAndEnabled);

            void ObserveWarning(string message, string stack, LogType type)
            {
                if (type == LogType.Warning && message.Contains("event system", System.StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add(message);
                }
            }

            IEnumerator ConfirmOnce(Button button)
            {
                Assert.IsNotNull(button);
                yield return WaitFor(() => button.focusController?.focusedElement == button, button.name);
                int submits = 0;
                button.RegisterCallback<NavigationSubmitEvent>(_ => submits++, TrickleDown.TrickleDown);
                yield return Tap(GamepadButton.South);
                Assert.AreEqual(1, submits, button.name);
            }

            IEnumerator Tap(GamepadButton button)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator SisterRecovery_MockBeltRestoresOnlyTheCurrentSistersReserve() => CheckSisterDraught(false);

        [UnityTest]
        public IEnumerator SisterRecovery_LongBeltRestoresOnlyTheCurrentSistersReserve() => CheckSisterDraught(true);

        private IEnumerator CheckSisterDraught(bool journey)
        {
            const int itemId = 4103;
            if (journey) { yield return LaunchJourney(); }
            else
            {
                yield return LoadTitle();
                Submit(Slot(0));
                yield return WaitFor(WorldStarted, "遠征の起動");
            }
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return new WaitForFixedUpdate();
            Scene scene = SceneManager.GetActiveScene();
            var knight = Find<CharacterActor3D>(scene, "[PLACEHOLDER] Knight");
            var sister = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<CompanionController3D>()).Single();
            var use = knight.GetComponent<PlayerItemUse3D>();
            var item = use.Items.SingleOrDefault(entry => entry.ItemId == itemId);
            Assert.IsNotNull(item, "騎士の消耗品にシスターのMP薬を登録する");
            BuySisterDraughts(scene, knight);
            var mp = sister.Mp;
            Assert.IsFalse(use.TryUseActive(), "予備が満タンなら開始しない");
            mp.ConsumeMp(40f);
            float depleted = mp.CurrentMp;
            mp.StartMpRecovery();
            mp.Tick(1f);
            Assert.AreEqual(depleted + 6f, mp.CurrentMp, .001f, "両方の野営地で専念時に追加回復する");
            mp.StopMpRecovery();
            mp.Tick(13f);
            var execution = GameManager.Actions.Execution;
            float reserve = mp.ReserveMp;
            float current = mp.CurrentMp;
            GameManager.Data.GetResources(knight.Actor.Hash).currentHp -= 10;
            int hp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            Assert.IsTrue(use.TryUseActive());
            Assert.AreEqual(3, GameManager.Inventory.GetConsumableCount(itemId));
            execution.Tick(item.UseAction.GetMotion().preMotionDuration);
            Assert.AreEqual(2, GameManager.Inventory.GetConsumableCount(itemId));
            Assert.AreEqual(reserve + 25f, mp.ReserveMp, .001f);
            Assert.AreEqual(current, mp.CurrentMp);
            Assert.AreEqual(hp, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp);
            execution.Tick(1f);
            Assert.IsTrue(use.TryUseActive());
            mp.RestoreReserveMp(mp.MaxReserveMp);
            execution.Tick(1f);
            Assert.AreEqual(2, GameManager.Inventory.GetConsumableCount(itemId), "発動前に予備が満タンになった");
            mp.ConsumeMp(15f);
            mp.Tick(1f);
            Assert.IsTrue(use.TryUseActive());
            mp.ApplyBarrierDamage(mp.CurrentMp);
            execution.Tick(1f);
            Assert.AreEqual(2, GameManager.Inventory.GetConsumableCount(itemId), "発動前にシスターが消滅した");
            Assert.IsFalse(use.TryUseActive());
        }

        private static void BuySisterDraughts(Scene scene, CharacterActor3D knight)
        {
            const int itemId = 4103;
            NpcInteraction3D merchant = Find<NpcInteraction3D>(scene, "[PLACEHOLDER] Expedition mock merchant");
            ExpeditionSavePoint3D.PlaceKnight(knight, merchant.transform.position + new Vector3(0f, .05f, -.65f), Quaternion.identity);
            GameManager.Currency.Add(60);
            int balance = GameManager.Currency.Balance;
            Assert.IsTrue(merchant.TryInteract(knight));
            VisualElement shop = Find<UIDocument>(scene, "Expedition mock shop panel").rootVisualElement.Q("expedition-shop");
            VisualElement display = shop.Q($"item-display-Consumable-{itemId}");
            Assert.IsNotNull(display);
            Assert.That(display.Q<Label>("item-display-details").text, Does.Contain("予備MP"));
            Button buy = display.parent.Query<Button>().ToList().Single(b => b.name?.StartsWith("shop-buy-") == true);
            for (int i = 0; i < 3; i++) { ConfigPanelTestInput.Submit(buy); }
            ConfigPanelTestInput.Submit(shop.Q<Button>("shop-close"));
            Assert.AreEqual(balance - 60, GameManager.Currency.Balance);
            Assert.AreEqual(3, GameManager.Inventory.GetConsumableCount(itemId));
            Assert.IsTrue(GameManager.ConsumableBelt.TryAssign(0, itemId));
            Assert.IsTrue(GameManager.ConsumableBelt.TrySelect(0));
        }

        [UnityTest]
        public IEnumerator SisterRecovery_FractionalDeficitMatchesGaugeAndDraughtUse()
        {
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return new WaitForFixedUpdate();
            Scene scene = SceneManager.GetActiveScene();
            CharacterActor3D knight = Find<CharacterActor3D>(scene, "[PLACEHOLDER] Knight");
            BuySisterDraughts(scene, knight);
            CompanionController3D sister = Sister(scene);
            CompanionMpManager mp = sister.Mp;
            PlayerItemUse3D use = knight.GetComponent<PlayerItemUse3D>();
            VisualElement hud = Find<UIDocument>(scene, "[PLACEHOLDER] 3D warning HUD").rootVisualElement;
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            yield return null;
            CheckReserve(175f, 3);
            Assert.IsFalse(use.TryUseActive());
            foreach (float damage in new[] { .5f, 1f })
            {
                mp.ApplyBarrierDamage(damage);
                mp.Tick(1f);
                yield return null;
                int count = GameManager.Inventory.GetConsumableCount(4103);
                CheckReserve(175f - damage, count);
                Assert.IsTrue(use.TryUseActive());
                execution.Tick(1f);
                yield return null;
                CheckReserve(175f, count - 1);
            }

            mp.ApplyBarrierDamage(.5f);
            mp.Tick(1f);
            Assert.IsTrue(use.TryUseActive());
            GameManager.Saves.SetActiveSlot(1);
            GameManager.Saves.SetActiveSlot(0);
            execution.Tick(1f);
            yield return null;
            CheckReserve(174.5f, 1);
            Assert.IsTrue(use.TryUseActive());
            sister.enabled = false;
            execution.Tick(1f);
            Assert.AreEqual(1, GameManager.Inventory.GetConsumableCount(4103));

            void CheckReserve(float reserve, int count)
            {
                Assert.AreEqual(count, GameManager.Inventory.GetConsumableCount(4103));
                Assert.AreEqual(reserve, mp.ReserveMp, .0001f);
                Assert.AreEqual($"予備 {Mathf.FloorToInt(reserve)}/175", hud.Q<Label>("hud-sister-reserve-value").text);
                Assert.AreEqual(reserve / 175f, hud.Q("hud-sister-reserve").style.scale.value.value.x, .0001f);
            }
        }

        private static CompanionController3D Sister(Scene scene) => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<CompanionController3D>()).Single();

        private static void SpendReserve(Scene scene, bool shouldUseDraught)
        {
            CharacterActor3D knight = Find<CharacterActor3D>(scene, "[PLACEHOLDER] Knight");
            BuySisterDraughts(scene, knight);
            CompanionMpManager mp = Sister(scene).Mp;
            mp.ApplyBarrierDamage(40f);
            mp.Tick(30f);
            if (shouldUseDraught)
            {
                Assert.IsTrue(knight.GetComponent<PlayerItemUse3D>().TryUseActive());
                GameManager.Actions.Execution.Tick(1f);
            }
            AssertSisterStock(shouldUseDraught ? 160f : 135f, shouldUseDraught ? 2 : 3);
        }

        private static void AssertSisterStock(float reserve, int count)
        {
            Assert.AreEqual(4103, GameManager.ConsumableBelt.ActiveItemId);
            Assert.AreEqual(count, GameManager.Inventory.GetConsumableCount(4103));
            Assert.AreEqual(reserve, Sister(SceneManager.GetActiveScene()).Mp.ReserveMp, .0001f);
        }

        [UnityTest]
        public IEnumerator SisterRecovery_ResumeAfterUsingDraught_RefillsOnlyUponReturningToCamp()
            => CheckResumeAndReturn(shouldUseDraught: true);

        [UnityTest]
        public IEnumerator SisterRecovery_ResumeWithoutDraught_LeavesStockAndRefillsOnlyUponReturningToCamp()
            => CheckResumeAndReturn(shouldUseDraught: false);

        private IEnumerator CheckResumeAndReturn(bool shouldUseDraught)
        {
            float reserve = shouldUseDraught ? 160f : 135f;
            int stock = shouldUseDraught ? 2 : 3;
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return new WaitForFixedUpdate();
            Scene camp = SceneManager.GetActiveScene();
            SpendReserve(camp, shouldUseDraught);
            Assert.IsTrue(GameManager.LevelStreaming.RequestAreaLoad(k_FirstReach));
            yield return WaitFor(() => GameManager.LevelStreaming.Orchestrator.IsAvailableArea(k_FirstReach), "最初の床の開通");
            yield return Find<ExpeditionAutosave3D>(camp, "[PLACEHOLDER] Expedition save point").WaitForPendingSave();
            AssertSisterStock(reserve, stock);
            yield return UnloadJourney();
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return new WaitForFixedUpdate();
            AssertSisterStock(reserve, stock);
            LevelStreamingOrchestrator streaming = GameManager.LevelStreaming.Orchestrator;
            Assert.IsTrue(GameManager.LevelStreaming.RequestAreaLoad(k_FirstReach));
            yield return WaitFor(() => streaming.IsAvailableArea(k_FirstReach), "再開後の第一区画");
            AssertSisterStock(reserve, stock);
            Assert.IsTrue(GameManager.LevelStreaming.RequestAreaLoad(k_Journey));
            Assert.AreEqual(k_Journey, GameManager.Flags.CurrentMapId);
            AssertSisterStock(175f, stock);
        }

        [UnityTest]
        public IEnumerator SisterRecovery_ResumeWhileVanished_PreservesFractionAndSupportsLegacySaves()
        {
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return new WaitForFixedUpdate();
            Scene camp = SceneManager.GetActiveScene();
            CharacterActor3D knight = Find<CharacterActor3D>(camp, "[PLACEHOLDER] Knight");
            BuySisterDraughts(camp, knight);
            CompanionMpManager mp = Sister(camp).Mp;
            mp.ApplyBarrierDamage(mp.CurrentMp);
            mp.Tick(1f);
            Assert.IsTrue(mp.IsVanished);
            float reserve = mp.ReserveMp;
            Assert.AreEqual(172.6f, reserve, .0001f);
            ExpeditionSavePoint3D save = Find<ExpeditionSavePoint3D>(camp, "[PLACEHOLDER] Expedition save point");
            Assert.IsTrue(save.TryAutosaveCurrentSlot(knight.Actor));
            yield return UnloadJourney();
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return new WaitForFixedUpdate();
            AssertSisterStock(reserve, 3);
            yield return UnloadJourney();
            SaveSlotData legacy = _store.ReadFromDisk(0);
            Assert.IsTrue(legacy.entries.Remove("ExpeditionCompanionReserve"));
            Assert.IsTrue(_store.TryWriteToDisk(legacy));
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            yield return new WaitForFixedUpdate();
            AssertSisterStock(175f, 3);
        }

        private const string k_Training = "Assets/Scenes/LongExpeditionTutorial.unity";

        [UnityTest]
        public IEnumerator TrainingTrace_FreshRunsHitTheSameTargetWithoutSaving() => TrainingRuns(false);

        [UnityTest]
        public IEnumerator TrainingTrace_ApproachFromFourMetres() => TrainingRuns(true);

        private IEnumerator TrainingRuns(bool approach)
        {
            using var routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            try
            {
                // 訓練から出発する前に破棄し、新しいゲームで同じ条件からやり直す。
                (int hp, float mp, float stamina, int actors, int weapon, int definition)? first = null;
                for (int trial = 0; trial < 2; trial++)
                {
                    yield return LaunchJourney(skipTraining: false);
                    var knight = Find<CharacterActor3D>(SceneManager.GetActiveScene(), k_CampKnight);
                    var target = SceneManager.GetSceneByPath(k_Training).GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<ExplosiveProp3D>()).Single();
                    Assert.IsFalse(target.HasDetonated);
                    ExpeditionSavePoint3D.PlaceKnight(knight, target.transform.position + new Vector3(0, .04f, approach ? -4f : -1.2f), Quaternion.identity);
                    yield return new WaitForFixedUpdate();
                    var vitals = GameManager.Data.GetVitals(knight.Actor.Hash);
                    int actors = GameManager.Data.Count;
                    var input = knight.GetComponent<PlayerCharacterInput3D>();
                    string probe = System.Environment.GetEnvironmentVariable("CAVE_PROBE_DIR");
                    string scenario = approach ? "approach" : "static";
                    string label = approach ? "training-approach-4m" : "training-static-1.2m";
                    var trace = input.BeginInputTrace(string.IsNullOrEmpty(probe) ? label : scenario, series: "scripted");
                    GamepadState movement = default;
                    if (approach)
                    {
                        movement.leftStick = Vector2.up;
                        InputSystem.QueueStateEvent(pad, movement);
                        yield return WaitFor(() => target.transform.position.z - knight.transform.position.z <= 2f, "的の手前2 mまで前進");
                        Assert.IsFalse(target.HasDetonated);
                        Assert.Greater(knight.Motor.Velocity.z, 0f);
                    }
                    InputSystem.QueueStateEvent(pad, movement.WithButton(GamepadButton.RightShoulder));
                    yield return null;
                    yield return new WaitForFixedUpdate();
                    InputSystem.QueueStateEvent(pad, default(GamepadState));
                    yield return WaitFor(() => target.HasDetonated, "訓練の的への弱攻撃");
                    var request = trace.Rows.Single(r => r.kind == "Input");
                    var start = trace.Rows.Single(r => r.kind == "Started" && r.request == request.request);
                    Assert.AreEqual(1, request.request);
                    Assert.IsTrue(trace.Rows.Any(r => r.request == request.request && r.phase == "Active"));
                    var conditions = (vitals.currentHp, vitals.currentMp, vitals.currentStamina, actors, request.weapon, start.definition);
                    first ??= conditions;
                    Assert.AreEqual(first.Value, conditions);
                    if (!string.IsNullOrEmpty(probe))
                    {
                        File.WriteAllText(Path.Combine(probe, $"{scenario}-{trial}.json"), trace.Mark("detonated"));
                    }
                    string directory = System.Environment.GetEnvironmentVariable("CAVE_COMBAT_TRACE_DIR");
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                        string file = Path.Combine(directory, $"training-{trial}-{System.Guid.NewGuid():N}.json");
                        File.WriteAllText(file, trace.Mark("訓練の的が起爆"));
                    }
                    yield return UnloadJourney();
                    Assert.IsFalse(File.Exists(SlotFile(0)));
                    Assert.IsFalse(SceneManager.GetSceneByPath(k_Training).isLoaded);
                }
            }
            finally { InputSystem.RemoveDevice(pad); }
        }

        [UnityTest]
        public IEnumerator LongExpeditionTitle_NewDataTrainsWithLiveControls_ThenResumesInCamp()
        {
            using var routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            try
            {
                yield return LaunchJourney(skipTraining: false);
                Scene camp = SceneManager.GetActiveScene();
                Scene training = SceneManager.GetSceneByPath(k_Training);
                CharacterActor3D knight = Find<CharacterActor3D>(camp, k_CampKnight);
                var controller = knight.GetComponent<PlayerCharacterInput3D>();
                Assert.IsFalse(File.Exists(SlotFile(0)));
                Assert.IsTrue(training.isLoaded);
                Assert.AreEqual(camp.GetPhysicsScene(), training.GetPhysicsScene());
                Assert.That(knight.transform.position.z, Is.EqualTo(-114f).Within(.25f));
                Assert.That(controller.GetInteractionPrompt(out _), Does.Contain("移動"));
                yield return Hold(new GamepadState { leftStick = Vector2.up }, 12);
                Assert.That(knight.transform.position.z, Is.GreaterThan(-114f));
                Assert.That(controller.GetInteractionPrompt(out _), Does.Contain("右スティック"));
                yield return Hold(new GamepadState { rightStick = Vector2.up }, 3);
                yield return Hold(new GamepadState().WithButton(GamepadButton.LeftShoulder), 5);
                Assert.That(controller.GetInteractionPrompt(out _), Does.Contain("回避"));
                yield return Hold(new GamepadState().WithButton(GamepadButton.South), 2);
                yield return new WaitForSeconds(.9f);
                Assert.That(controller.GetInteractionPrompt(out _), Does.Contain("弱攻撃"));
                ExplosiveProp3D target = training.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ExplosiveProp3D>()).Single();
                ExpeditionSavePoint3D.PlaceKnight(knight, target.transform.position + new Vector3(0, .04f, -1.2f), Quaternion.identity);
                yield return Hold(new GamepadState().WithButton(GamepadButton.RightShoulder), 2);
                yield return WaitFor(() => target.HasDetonated, "弱攻撃が訓練の的に当たる");
                Assert.IsTrue(knight.IsAlive);
                yield return new WaitForSeconds(.8f);
                Assert.That(controller.GetInteractionPrompt(out _), Does.Contain("命中"));
                ExpeditionSavePoint3D.PlaceKnight(knight, new Vector3(0, .04f, -49.75f), Quaternion.identity);
                yield return new WaitForFixedUpdate();
                Assert.That(controller.GetInteractionPrompt(out _), Does.Contain("野営地へ出発"));
                yield return Hold(new GamepadState().WithButton(GamepadButton.East), 10);
                yield return WaitForTrainingExit(camp);
                yield return UnloadJourney();
                yield return LaunchJourney();
                Assert.IsFalse(SceneManager.GetSceneByPath(k_Training).isLoaded);
                Assert.AreEqual(k_Journey, GameManager.LevelStreaming.GetSceneKey(GameManager.LevelStreaming.Orchestrator.ActiveScene));
            }
            finally { InputSystem.RemoveDevice(pad); }

            IEnumerator Hold(GamepadState state, int frames)
            {
                InputSystem.QueueStateEvent(pad, state);
                yield return null;
                for (int i = 0; i < frames; i++) { yield return new WaitForFixedUpdate(); }
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                yield return null;
            }
        }

        private IEnumerator WaitForTrainingExit(Scene camp)
        {
            yield return WaitFor(() => !SceneManager.GetSceneByPath(k_Training).isLoaded
                && !GameManager.LevelStreaming.Orchestrator.IsLoaded(k_Training), "訓練場の解放");
            Assert.AreEqual(k_Journey, GameManager.LevelStreaming.GetSceneKey(GameManager.LevelStreaming.Orchestrator.ActiveScene));
            CharacterActor3D knight = Find<CharacterActor3D>(camp, k_CampKnight);
            Assert.That(knight.transform.position.z, Is.InRange(-23f, -5f));
            yield return Find<ExpeditionAutosave3D>(camp, k_CampSavePoint).WaitForPendingSave();
            Assert.IsTrue(File.Exists(SlotFile(0)));
        }

        private IEnumerator LaunchJourney(bool skipTraining = true)
        {
            bool fresh = !File.Exists(SlotFile(0));
            yield return LoadTitle(titlePath: k_JourneyTitle);
            Submit(Slot(0));
            yield return WaitFor(() => SceneManager.GetActiveScene().path == k_Journey && !_title.isLoaded, "野営地の起動", timeoutSeconds: 30f);
            if (!fresh)
            {
                Assert.IsFalse(GameManager.LevelStreaming.Orchestrator.IsAreaLoadPending(k_Training));
                Assert.IsFalse(SceneManager.GetSceneByPath(k_Training).isLoaded);
                yield break;
            }
            Scene camp = SceneManager.GetActiveScene();
            CharacterActor3D knight = Find<CharacterActor3D>(camp, k_CampKnight);
            yield return WaitFor(() => GameManager.LevelStreaming.Orchestrator.IsAvailableArea(k_Training)
                && knight.transform.position.z < -100f && knight.Motor.IsGrounded, "新規データの訓練場");
            if (!skipTraining) { yield break; }
            Lever3D lever = SceneManager.GetSceneByPath(k_Training).GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Lever3D>()).Single(item => item.name == "Skip training");
            ExpeditionSavePoint3D.PlaceKnight(knight, lever.transform.position + new Vector3(0, .04f, -.75f), Quaternion.identity);
            Assert.IsTrue(lever.GetComponent<NpcInteraction3D>().TryInteract(knight));
            yield return WaitForTrainingExit(camp);
        }

        private IEnumerator UnloadJourney()
        {
            Scene camp = SceneManager.GetSceneByPath(k_Journey);
            if (!camp.isLoaded) { yield break; }
            yield return Find<ExpeditionAutosave3D>(camp, "[PLACEHOLDER] Expedition save point").WaitForPendingSave();
            SceneManager.SetActiveScene(_testScene);
            Scene training = SceneManager.GetSceneByPath(k_Training);
            if (training.isLoaded) { yield return SceneManager.UnloadSceneAsync(training); }
            Scene reach = SceneManager.GetSceneByPath(k_FirstReach);
            if (reach.isLoaded) { yield return SceneManager.UnloadSceneAsync(reach); }
            yield return SceneManager.UnloadSceneAsync(camp);
            TestSceneHelper.Cleanup();
            yield return null;
        }
    }
}
#endif
