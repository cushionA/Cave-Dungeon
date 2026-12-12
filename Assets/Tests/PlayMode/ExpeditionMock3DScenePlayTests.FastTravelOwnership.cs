#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredTravelPoint_OnlyAnExpeditionOwnedPassageCanOpenAndRecordAVisit()
        {
            const string deepMineVisit = "expedition.fast-travel.visited.expedition.mock.deep-mine";
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            yield return new WaitForFixedUpdate();
            var input = knight.GetComponent<PlayerInput>();
            var travel = knight.GetComponent<ExpeditionFastTravel3D>();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            var checkpoint = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            Transform camp = checkpoint.transform.Find("Resume anchor");
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(deepMineVisit));

            yield return TestSceneHelper.LoadEditorScene(k_PassageB);
            Scene external = SceneManager.GetSceneByPath(k_PassageB);
            Assert.AreEqual(_mock.GetPhysicsScene(), external.GetPhysicsScene());
            Assert.IsFalse(streaming.IsLoadedAreaOf(_mock, external));
            StandAtDeepMinePoint(knight, external);
            yield return HoldPickupKey(keyboard);
            Assert.IsFalse(travel.IsOpen);
            Assert.AreEqual("Player", input.currentActionMap?.name);
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(deepMineVisit));

            ExpeditionSavePoint3D.PlaceKnight(knight, camp.position, camp.rotation);
            Assert.IsTrue(checkpoint.TrySaveCurrentSlot());
            var store = new SaveDataStore(_saveDirectory);
            var savedFlags = new FlagManager();
            SaveSlotData saved = store.ReadFromDisk(GameManager.Saves.ActiveSlotIndex);
            ((ISaveable)savedFlags).Deserialize(saved.entries[savedFlags.SaveId]);
            Assert.IsFalse(savedFlags.GetGlobalFlag(deepMineVisit));
            Assert.IsTrue(savedFlags.GetGlobalFlag("expedition.fast-travel.visited.expedition.mock.trailhead"));

            yield return SceneManager.UnloadSceneAsync(external);
            SaveManager saves = GameManager.Saves;
            ulong revisionBeforeAreaLoad = saves.ActiveSlotContentRevision;
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageB));
            yield return WaitForArea(streaming, k_PassageB);
            // The arrival autosave can otherwise change the slot after fast travel captures its revision.
            ExpeditionAutosave3D autosave = checkpoint.GetComponent<ExpeditionAutosave3D>();
            Assert.IsNotNull(autosave);
            yield return autosave.WaitForPendingSave();
            Assert.AreEqual(revisionBeforeAreaLoad + 1, saves.ActiveSlotContentRevision,
                "The owned passage arrival must publish its autosave before the travel request.");
            Scene owned = SceneManager.GetSceneByPath(k_PassageB);
            Assert.IsTrue(streaming.IsLoadedAreaOf(_mock, owned));
            StandAtDeepMinePoint(knight, owned);
            yield return HoldPickupKey(keyboard);
            Assert.IsTrue(travel.IsOpen);
            Assert.AreEqual("UI", input.currentActionMap?.name);
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag(deepMineVisit));

            VisualElement panel = Find<UIDocument>("Expedition fast travel panel").rootVisualElement;
            Submit(panel, "fast-travel-expedition.mock.trailhead");
            Assert.IsTrue(travel.IsTraveling, $"Trailhead request was rejected: {panel.Q<Label>("fast-travel-status")?.text}");
            float deadline = Time.realtimeSinceStartup + 5f;
            while (travel.IsTraveling && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(travel.IsOpen,
                $"Trailhead request did not close the menu: {panel.Q<Label>("fast-travel-status")?.text}");
            Assert.AreEqual("Player", input.currentActionMap?.name);
            Assert.That(Vector3.Distance(knight.transform.position, camp.position), Is.LessThan(0.12f));
        }

        private static void StandAtDeepMinePoint(CharacterActor3D knight, Scene passage)
        {
            Transform point = passage.GetRootGameObjects().Single(obj => obj.name == "Deep mine travel point").transform;
            ExpeditionSavePoint3D.PlaceKnight(knight, point.position + Vector3.up * 0.05f, point.rotation);
        }
    }
}
#endif
