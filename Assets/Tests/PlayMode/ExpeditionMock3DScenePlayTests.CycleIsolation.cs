#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Text.RegularExpressions;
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
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private const string k_ArenaVisited = "expedition.map.visited.sentinel-arena";

        [UnityTest]
        public IEnumerator CycleIsolation_StandingInArena_DoesNotRediscoverItAfterConfirmation()
            => RestartFromOldLocation(holdKey: false, failFirstLoad: false);

        [UnityTest]
        public IEnumerator CycleIsolation_HoldingInteractAtKey_DoesNotCarryTheKeyIntoTheNewCycle()
            => RestartFromOldLocation(holdKey: true, failFirstLoad: false);

        [UnityTest]
        public IEnumerator CycleIsolation_WhenSceneLoadFails_KeepsTheOldRoomInactiveUntilRetry()
            => RestartFromOldLocation(holdKey: true, failFirstLoad: true);

        private IEnumerator RestartFromOldLocation(bool holdKey, bool failFirstLoad)
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            if (holdKey)
            {
                NpcInteraction3D key = Find<NpcInteraction3D>("Brass vault key");
                PlaceKnight(knight, key.transform.position + new Vector3(0f, .05f, -.65f));
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(key.CanInteract(knight.Actor.Hash));
            }
            else
            {
                Collider arena = Find<Collider>("Sentinel arena floor");
                Vector3 location = arena.bounds.center;
                location.y = arena.bounds.max.y;
                yield return StandOnMapArea(knight, location, k_Mock, "sentinel-arena");
            }

            ExpeditionNextPlaythroughPanel panel = Find<ExpeditionNextPlaythroughPanel>("Expedition next playthrough");
            panel.MarkCampaignCleared();
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            int slot = GameManager.Saves.ActiveSlotIndex;
            Scene old = _mock;
            var store = new SaveDataStore(_saveDirectory);
            void OnNextScene(Scene scene, LoadSceneMode mode)
            {
                if (mode != LoadSceneMode.Single || scene.path != k_Mock) { return; }
                _mock = scene;
                ExpeditionEvent3DScenePlayTests.UseSaveStore(scene, store);
            }

            SceneManager.sceneLoaded += OnNextScene;
            try
            {
                if (failFirstLoad) { panel.LoadCatalogForTest = _ => throw new IOException("試験用の読込失敗"); }
                Submit(root, "next-cycle-open");
                Submit(root, "next-cycle-confirm");
                AssertNextCycle();
                if (holdKey)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                    InputSystem.Update();
                    _pickupDevices.currentTime += InputSystem.settings.defaultHoldTime + .05;
                    InputSystem.Update();
                }
                yield return new WaitForFixedUpdate();
                AssertNextCycle();
                if (holdKey)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                }
                if (failFirstLoad)
                {
                    Assert.AreEqual(old, _mock);
                    Assert.AreEqual("開始シーンを開く", root.Q<Button>("next-cycle-open").text);
                    panel.LoadCatalogForTest = null;
                    Submit(root, "next-cycle-open");
                }
                yield return new WaitUntil(() => _mock != old, System.TimeSpan.FromSeconds(15),
                    () => Assert.Fail("次周の到着を確認できませんでした。"));
            }
            finally { SceneManager.sceneLoaded -= OnNextScene; }

            yield return new WaitForFixedUpdate();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            AssertNextCycle();
            CharacterActor3D next = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            Assert.IsTrue(next.GetComponent<PlayerInput>().inputIsActive);
            Assert.IsTrue(next.GetComponent<PlayerCharacterInput3D>().isActiveAndEnabled);
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            Assert.IsTrue(point.TryAutosaveCurrentSlot(next.Actor));
            using var resumed = new GameManagerCore();
            resumed.Saves.SetActiveSlot(slot);
            Assert.IsTrue(ExpeditionCheckpoint.TryRestoreCurrentSlot(resumed.Saves, store, k_Mock, point.SavePointId, out _));
            Assert.AreEqual(2, resumed.Playthrough.CycleNumber);
            Assert.IsFalse(resumed.Flags.GetLocalFlag(k_Mock, k_ArenaVisited));
            Assert.AreEqual(0, resumed.Inventory.GetCount(9130, ItemCategory.KeyItem));

            static void AssertNextCycle()
            {
                Assert.AreEqual(2, GameManager.Playthrough.CycleNumber);
                Assert.IsFalse(GameManager.Flags.GetLocalFlag(k_Mock, k_ArenaVisited));
                Assert.AreEqual(0, GameManager.Inventory.GetCount(9130, ItemCategory.KeyItem));
            }
        }

        [UnityTest]
        public IEnumerator CycleIsolation_WhenSavingFails_RemainsInTheOldCycleAndCanPickUpTheKey()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            NpcInteraction3D key = Find<NpcInteraction3D>("Brass vault key");
            PlaceKnight(knight, key.transform.position + new Vector3(0f, .05f, -.65f));
            yield return new WaitForFixedUpdate();
            ExpeditionNextPlaythroughPanel panel = Find<ExpeditionNextPlaythroughPanel>("Expedition next playthrough");
            string blocked = Path.Combine(_saveDirectory, "blocked");
            Directory.CreateDirectory(_saveDirectory);
            File.WriteAllText(blocked, "blocked");
            panel.SetStoreForTest(new SaveDataStore(blocked));
            panel.MarkCampaignCleared();
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            Submit(root, "next-cycle-open");
            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveDataStore\] 一時ファイル書き込みに失敗しました"));
            Submit(root, "next-cycle-confirm");
            Assert.AreEqual(1, GameManager.Playthrough.CycleNumber);
            Assert.That(root.Q<Label>("next-cycle-status").text, Does.Contain("保存できませんでした"));
            yield return HoldPickupKey(keyboard);
            Assert.AreEqual(1, GameManager.Inventory.GetCount(9130, ItemCategory.KeyItem));
        }
    }
}
#endif
