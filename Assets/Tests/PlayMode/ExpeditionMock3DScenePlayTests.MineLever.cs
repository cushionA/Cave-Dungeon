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
        public IEnumerator MineLever_PullBeforeSurvey_ReturnWithEngineerAndCollectTheSideChest()
        {
            const string released = "test.streaming.optional-chest-ready";
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            PlayerCharacterInput3D controls = knight.GetComponent<PlayerCharacterInput3D>();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageB));
            yield return WaitForArea(streaming, k_PassageB);
            Scene area = SceneManager.GetSceneByPath(k_PassageB);
            T InLane<T>() where T : Component => area.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<T>(true)).Single();

            Lever3D lever = InLane<Lever3D>();
            WorldItemPickup3D chest = InLane<WorldItemPickup3D>();
            Label guide = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement.Q<Label>("hud-mine-guide");
            Vector3 approach = lever.transform.position + Vector3.right * 0.42f + Vector3.up * 0.05f;
            PlaceKnight(knight, approach);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(chest.gameObject.activeInHierarchy);
            Assert.That(controls.GetInteractionPrompt(out bool canPull), Does.Contain("工兵"));
            Assert.IsTrue(canPull);
            Assert.IsNotNull(GameManager.Saves.Save(0));
            yield return HoldPickupKey(keyboard);
            yield return null;
            yield return null;
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_PassageB, released));
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(k_PassageA, released));
            Assert.IsFalse(lever.gameObject.activeInHierarchy);
            Assert.IsFalse(chest.gameObject.activeInHierarchy);
            Assert.That(guide.text, Does.Contain("解除済み").And.Contain("工兵長"));
            Assert.AreEqual(DisplayStyle.Flex, guide.resolvedStyle.display);
            Assert.IsNotNull(GameManager.Saves.Save(1));
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsTrue(lever.IsReady, "前の記録に戻ると、同じレバーをもう一度使える");
            Assert.IsTrue(GameManager.Saves.Load(1));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsFalse(lever.gameObject.activeInHierarchy);
            Assert.IsFalse(chest.gameObject.activeInHierarchy);

            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            PlaceKnight(knight, new Vector3(0f, 0.05f, 3.6f));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(streaming.RequestAreaUnload(k_PassageB));
            float deadline = Time.realtimeSinceStartup + 8f;
            while (streaming.Orchestrator.IsLoaded(k_PassageB) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(streaming.Orchestrator.IsLoaded(k_PassageB));
            yield return CompleteSurveyForEngineer();
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageB));
            yield return WaitForArea(streaming, k_PassageB);
            area = SceneManager.GetSceneByPath(k_PassageB);
            PlaceKnight(knight, approach);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(InLane<Lever3D>().gameObject.activeInHierarchy);
            chest = InLane<WorldItemPickup3D>();
            Assert.IsTrue(chest.gameObject.activeInHierarchy);
            Assert.IsTrue(InLane<EncounterCombatant3D>().Actor.IsAlive);
            int stock = GameManager.Inventory.GetConsumableCount(4101);
            PlaceKnight(knight, chest.transform.position + Vector3.back * 0.8f + Vector3.up * 0.05f);
            yield return new WaitForFixedUpdate();
            Assert.That(controls.GetInteractionPrompt(out _), Does.Contain("開ける"));
            yield return HoldPickupKey(keyboard);
            Assert.AreEqual(stock + 1, GameManager.Inventory.GetConsumableCount(4101));
            Assert.IsFalse(chest.HasItems);
        }
    }
}
#endif
