#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Runtime;
using Game.Core;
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
        public IEnumerator MineGuide_FollowsTheActiveInteractionAndHidesOnInputLoss()
        {
            using var route = new ModalTestInput();
            var pad = AddDeviceBeforeLoad<Gamepad>();
            var keyboard = AddDeviceBeforeLoad<Keyboard>();
            var mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var player = knight.GetComponent<PlayerInput>();
            player.SwitchCurrentControlScheme("Gamepad", pad);
            var hud = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD");
            var guide = hud.rootVisualElement.Q<Label>("hud-mine-guide");
            Assert.IsNotNull(guide);
            yield return null;
            yield return null;
            Assert.That(guide.text, Does.Contain("真鍮の鍵").And.Contain("Y").And.Contain("長押し").And.Not.Contain("Hold"));
            player.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            yield return null;
            yield return null;
            Assert.That(guide.text, Does.StartWith("E 長押し").And.Contain("真鍮の鍵"));
            player.SwitchCurrentControlScheme("Gamepad", pad);
            var post = Find<NpcInteraction3D>("Drill muster post");
            PlaceKnight(knight, post.transform.position + new Vector3(0f, .05f, -.45f));
            yield return null;
            yield return null;
            Assert.That(guide.text, Does.Contain("工兵長").And.Not.Contain("長押し"));
            const string quest = "test.mine-survey.report";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(quest,
                new[] { new ExpeditionAidUnlocks.Completion(quest, "goblin-engineer") }));
            yield return null;
            yield return null;
            Assert.That(guide.text, Does.Contain("タイムアタック"));
            Assert.That(guide.text, Does.Contain("Y"));
            Assert.AreEqual(DisplayStyle.Flex, guide.resolvedStyle.display);
            player.GetComponent<PlayerCharacterInput3D>().enabled = false;
            yield return null;
            yield return null;
            Assert.AreEqual(DisplayStyle.None, guide.resolvedStyle.display);
        }

        [UnityTest]
        public IEnumerator MineGuide_LockedRetreatLeavesTheSavePointAvailable()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlaceKnight(knight, Find<NpcInteraction3D>("Drill retreat post").transform.position);
            yield return new WaitForFixedUpdate();
            Assert.That(knight.GetComponent<PlayerCharacterInput3D>().GetInteractionPrompt(out _), Does.Contain("セーブ"));
        }

        [UnityTest]
        public IEnumerator MineGuide_HoldContinuesToShowTheSelectedTarget()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var controls = knight.GetComponent<PlayerCharacterInput3D>();
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            PlaceKnight(knight, Find<NpcInteraction3D>("Healing draught supplies").transform.position);
            yield return new WaitForFixedUpdate();
            Assert.That(controls.GetInteractionPrompt(out _), Does.Contain("回復薬"));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            InputSystem.Update();
            Assert.AreEqual(InputActionPhase.Started, _pickupActions.FindAction("Player/Interact", true).phase);
            PlaceKnight(knight, Find<NpcInteraction3D>("[PLACEHOLDER] Expedition save point").transform.position);
            Assert.That(controls.GetInteractionPrompt(out _), Does.Contain("回復薬"));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            Assert.That(controls.GetInteractionPrompt(out _), Does.Contain("セーブ"));
        }

        [UnityTest]
        public IEnumerator MineGuide_CameraKeepsTheKnightInSightWhenBackedAgainstTheVaultDoor()
        {
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            var camera = knight.GetComponent<PlayerInput>().camera;
            PlaceKnight(knight, new Vector3(3.68f, .04f, -14.76f));
            yield return new WaitForSeconds(.35f);
            var feet = knight.transform.position;
            var body = feet + Vector3.up * 1.2f;
            Assert.Greater(camera.transform.position.z, -15.25f);
            Assert.Greater(Vector3.Distance(camera.transform.position, body), 2f);
            var center = camera.WorldToViewportPoint(body);
            Assert.That(center.z, Is.GreaterThan(0));
            Assert.That(center.y, Is.InRange(.08f, .65f));
            var foe = camera.WorldToViewportPoint(body + Vector3.forward * 2.2f);
            Assert.That(foe.y, Is.InRange(.2f, .98f));
            PlaceKnight(knight, new Vector3(0, .04f, -8));
            yield return new WaitForSeconds(.6f);
            Assert.Greater(knight.transform.position.z - camera.transform.position.z, 3.1f);
        }

        [UnityTest]
        public IEnumerator MineGuide_CameraRemainsInsideThePassageAtBothWalls()
        {
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var camera = knight.GetComponent<PlayerInput>().camera;
            var orbit = camera.GetComponent<CameraFollow3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            var streaming = GameManager.LevelStreaming;
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            PlaceKnight(knight, new Vector3(0, .04f, 3.75f));
            foreach (float yaw in new[] { 90f, -90f })
            {
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(CameraFollow3D).GetField("_yaw", flags).SetValue(orbit, yaw);
                yield return new WaitForSeconds(.35f);
                Assert.Less(Mathf.Abs(camera.transform.position.x), 2.5f, $"yaw={yaw}");
                Assert.That(Vector3.Angle(Vector3.forward, camera.transform.forward), Is.EqualTo(90).Within(1));
            }
        }

        [UnityTest]
        public IEnumerator MineGuide_StreamedPassageUsesTheSamePavingOnBothSides()
        {
            yield return LoadMock();
            var streaming = GameManager.LevelStreaming;
            var owner = streaming.GetComponent<AddressableInitializer>();
            foreach (var (area, stage) in new[] { (k_PassageA, "passage-a"), (k_PassageB, "passage-b") })
            {
                Assert.IsTrue(streaming.RequestAreaLoad(area));
                yield return WaitForArea(streaming, area);
                Assert.IsTrue(owner.TryGetStageMaterial(stage, out Material surface));
                Assert.AreSame(Find<MeshRenderer>("Mine floor").sharedMaterial.shader, surface.shader);
                Assert.AreEqual(3f, surface.GetFloat("_Finish"));
            }
        }

        [UnityTest]
        public IEnumerator MineGuide_RoleSilhouettesAndLandmarksDoNotChangePhysics()
        {
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var vanguard = Find<CharacterActor3D>("Enemy vanguard A");
            var caster = Find<CharacterActor3D>("[PLACEHOLDER] Enemy caster");
            var roles = new[] { knight.transform.Find("Armour"), sister.transform.Find("Sister presentation/Body"),
                vanguard.transform.Find("Visual/Body/Body"), caster.transform.Find("Visual/Body/Body") };
            Assert.AreEqual(4, roles.Select(t => t.GetComponent<MeshFilter>().sharedMesh).Distinct().Count());
            var hall = Find<MeshFilter>("Mine galleries");
            Assert.IsNotNull(hall.sharedMesh);
            var hallSkin = hall.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.IsFalse(hallSkin.shader.name.Contains("Error"));
            Assert.IsTrue(hallSkin.shader.isSupported);
            Assert.AreEqual(3f, Find<MeshRenderer>("Mine floor").sharedMaterial.GetFloat("_Finish"));
            Assert.AreEqual(1f, roles[0].GetComponent<MeshRenderer>().sharedMaterial.GetFloat("_Finish"));
            Assert.AreEqual(0, hall.GetComponentsInChildren<Collider>(true).Length);
            Assert.IsTrue(_mock.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<TextMesh>(true))
                .All(sign => !sign.GetComponent<MeshRenderer>().enabled), "旧固定看板が視界を遮っています");
        }
    }
}
#endif
