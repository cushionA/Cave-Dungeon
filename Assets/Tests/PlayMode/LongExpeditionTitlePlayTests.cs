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

        private IEnumerator LaunchJourney()
        {
            yield return LoadTitle(titlePath: k_JourneyTitle);
            Submit(Slot(0));
            yield return WaitFor(() => SceneManager.GetActiveScene().path == k_Journey && !_title.isLoaded, "野営地の起動", timeoutSeconds: 30f);
        }

        private IEnumerator UnloadJourney()
        {
            Scene camp = SceneManager.GetSceneByPath(k_Journey);
            if (!camp.isLoaded) { yield break; }
            yield return Find<ExpeditionAutosave3D>(camp, "[PLACEHOLDER] Expedition save point").WaitForPendingSave();
            SceneManager.SetActiveScene(_testScene);
            Scene reach = SceneManager.GetSceneByPath(k_FirstReach);
            if (reach.isLoaded) { yield return SceneManager.UnloadSceneAsync(reach); }
            yield return SceneManager.UnloadSceneAsync(camp);
            TestSceneHelper.Cleanup();
            yield return null;
        }
    }
}
#endif
