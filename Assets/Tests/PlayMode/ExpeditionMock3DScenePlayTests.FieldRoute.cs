#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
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
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private const string k_Grotto = "Assets/Scenes/ExpeditionEchoGrotto3D.unity";

        [UnityTest]
        public IEnumerator FieldRoute_SentinelCue_UsesHudCameraSoundAndLocalizedDialogue()
        {
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var hud = Find<ExpeditionHud3D>("[PLACEHOLDER] 3D warning HUD");
            var lines = hud.GetComponent<CombatLineDisplay3D>();
            var marker = hud.GetComponent<EdgeDirectionMarker3D>();
            Assert.IsNotNull(lines);
            Assert.IsNotNull(marker);
            Assert.AreSame(lines, CombatLineDisplay3D.Active);
            Assert.AreSame(marker, EdgeDirectionMarker3D.Active);
            var camera = knight.GetComponent<PlayerInput>().camera;
            Assert.AreSame(camera, new UnityEditor.SerializedObject(marker).FindProperty("gameplayCamera").objectReferenceValue);
            var boss = Find<BossEncounter3D>("Cave Sentinel encounter");
            var cues = boss.GetComponent<EncounterCues3D>();
            Assert.IsNotNull(cues);
            var settings = new UnityEditor.SerializedObject(cues);
            var sound = (AudioSource)settings.FindProperty("soundSource").objectReferenceValue;
            Assert.AreEqual(ExpeditionAudioChannel.SoundEffects, sound.GetComponent<ExpeditionAudioChannelSource>().Channel);
            Assert.IsFalse(sound.playOnAwake);
            var actions = settings.FindProperty("cues").GetArrayElementAtIndex(0).FindPropertyRelative("actions");
            var signal = Enumerable.Range(0, actions.arraySize).Select(actions.GetArrayElementAtIndex)
                .Single(action => action.FindPropertyRelative("type").enumValueIndex == (int)EncounterCueActionType.Sound);
            var clip = (AudioClip)signal.FindPropertyRelative("sound").objectReferenceValue;
            Assert.IsNotNull(clip);
            Assert.Greater(clip.samples, 0);
            Assert.IsTrue(boss.TryStartEncounter());
            yield return WaitForRoute(() => lines.IsShowing, "番人戦の台詞が出ない");
            Assert.AreEqual(1, cues.FiredCount);
            Assert.AreEqual("シスター", lines.ShownSpeaker);
            Assert.AreEqual("射撃が来ます！　柱の陰へ！", lines.ShownText);
            Assert.IsFalse(ConversationState.IsActive);
            Assert.IsTrue(knight.GetComponent<PlayerInput>().currentActionMap.enabled);
            boss.AbortEncounter();
            Assert.IsFalse(lines.IsShowing);
            var lua = ExpeditionQuest3DScenePlayTests.FindIntegrationType("PixelCrushers.DialogueSystem.DialogueLua");
            var set = lua.GetMethod("SetVariable", new[] { typeof(string), typeof(object) });
            try
            {
                set.Invoke(null, new object[] { "SentinelCover", "岩壁" });
                Assert.IsTrue(lines.TryShow("Expedition/Sentinel", 1));
                Assert.AreEqual("射撃が来ます！　岩壁の陰へ！", lines.ShownText);
            }
            finally
            {
                set.Invoke(null, new object[] { "SentinelCover", "柱" });
                lines.Clear();
            }
        }

        [UnityTest]
        public IEnumerator FieldRoute_CombatCameraFramesTheKnightAndPullsInAtWalls()
        {
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var camera = knight.GetComponent<PlayerInput>().camera;
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            PlaceKnight(knight, new Vector3(0, .04f, -8));
            yield return new WaitForSeconds(.5f);
            var feet = knight.transform.position;
            var view = camera.transform;
            Assert.That(feet.z - view.position.z, Is.InRange(3.1f, 4.4f));
            Assert.That(view.position.y - feet.y, Is.InRange(1.65f, 2.65f));
            var bottom = camera.WorldToViewportPoint(feet);
            var top = camera.WorldToViewportPoint(feet + Vector3.up * 1.8f);
            Assert.That(bottom.y, Is.InRange(.06f, .26f));
            Assert.That(top.y - bottom.y, Is.InRange(.38f, .55f));
            Assert.That(bottom.x, Is.InRange(.39f, .55f));
            var sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var body = sister.transform.Find("Sister presentation/Body").GetComponent<Renderer>();
            PlaceKnight(sister, feet + Vector3.back * 1.6f);
            yield return null;
            Assert.IsTrue(body.forceRenderingOff);
            Assert.IsTrue(sister.Body.enabled);
            PlaceKnight(sister, feet + Vector3.right * 2);
            yield return null;
            Assert.IsFalse(body.forceRenderingOff);
            PlaceKnight(knight, new Vector3(3.68f, .04f, -14));
            yield return null;
            Assert.Greater(view.position.z, -15.25f, "The camera must remain in front of the vault door.");
            PlaceKnight(knight, feet);
            yield return new WaitForSeconds(.5f);
            Assert.Greater(feet.z - view.position.z, 3.1f);
        }

        [UnityTest]
        public IEnumerator FieldRoute_MouseLookLeavesThePointerFreeWithAlt()
        {
            // 画面をまたぐ共有アクションの参照先を保つため、入力システム全体を入れ替えない。
            using var routing = new ModalTestInput();
            var keyboard = AddDeviceBeforeLoad<Keyboard>();
            var mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var input = knight.GetComponent<PlayerInput>();
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            // 壁に沿って上下する自動補正とは分け、通常の追従距離でマウスだけを調べる。
            PlaceKnight(knight, new Vector3(0, .04f, -8));
            yield return new WaitForSeconds(.5f);
            Assert.Greater(knight.transform.position.z - input.camera.transform.position.z, 3.1f);
            yield return new WaitForFixedUpdate();
            yield return null;
            var view = input.camera.transform;
            var start = view.rotation;
            InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(120, -45));
            InputSystem.Update();
            Assert.Greater(knight.GetComponent<PlayerCharacterInput3D>().ReadCameraLook(out _).x, 10f,
                $"map {input.currentActionMap} control {input.actions["Player/Look"].activeControl}");
            yield return null;
            yield return null;
            Assert.Greater(Quaternion.Angle(view.rotation, start), 10f);
            var frozen = view.rotation;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftAlt));
            InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(-120, 45));
            InputSystem.Update();
            Assert.AreEqual(Vector2.zero, knight.GetComponent<PlayerCharacterInput3D>().ReadCameraLook(out bool capture));
            Assert.IsFalse(capture);
            yield return null;
            yield return null;
            Assert.Less(Quaternion.Angle(view.rotation, frozen), .1f);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
        }

        [UnityTest]
        public IEnumerator FieldRoute_RightStickOrbitsInGameplayAndStopsInUi()
        {
            using var routing = new ModalTestInput();
            var pad = AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var input = knight.GetComponent<PlayerInput>();
            input.SwitchCurrentControlScheme("Gamepad", pad);
            yield return new WaitForFixedUpdate();
            yield return null;
            var view = input.camera.transform;
            var start = view.rotation;
            InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.right });
            InputSystem.Update();
            Assert.Greater(knight.GetComponent<PlayerCharacterInput3D>().ReadCameraLook(out _).x, 0,
                $"map {input.currentActionMap} control {input.actions["Player/Look"].activeControl}");
            yield return new WaitForSeconds(.2f);
            Assert.Greater(Quaternion.Angle(view.rotation, start), 12f);
            input.SwitchCurrentActionMap("UI");
            var frozen = view.rotation;
            yield return new WaitForSeconds(.12f);
            Assert.Less(Quaternion.Angle(view.rotation, frozen), .1f);
            InputSystem.QueueStateEvent(pad, new GamepadState());
            InputSystem.Update();
        }

        [UnityTest]
        public IEnumerator AuthoredWarp_FollowingSisterCannotBringKnightThroughLockedVaultDoor()
        {
            using var routing = new ModalTestInput();
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var door = Find<NpcInteraction3D>("Brass vault door");
            var loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Gamepad", pad);
            Assert.AreEqual(1, GameManager.Inventory.Add(4244, ItemCategory.CompanionMagic, 1, 1));
            Assert.IsTrue(loadout.TryEquipCooperation(4244));
            Assert.AreEqual(CooperationWarpDestination.BesideSister, loadout.CurrentWarpDestination);
            Vector3 outside = door.transform.position + new Vector3(0f, .04f, .75f);
            PlaceKnight(knight, outside + Vector3.right * 1.6f);
            for (int i = 0; i < 7; i++) { yield return new WaitForFixedUpdate(); }
            PlaceKnight(sister, outside + Vector3.left * 1.7f);
            for (int i = 0; i < 35 && sister.Motor.FeetPosition.x < outside.x - .1f; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(sister.Motor.FeetPosition.x, Is.EqualTo(outside.x).Within(.15f));
            Assert.That(sister.Motor.Facing.x, Is.GreaterThan(.95f));
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadRight));
            InputSystem.Update();
            InputSystem.QueueStateEvent(pad, new GamepadState());
            InputSystem.Update();
            yield return new WaitForFixedUpdate();

            Assert.IsTrue(door.gameObject.activeInHierarchy);
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(k_Mock, "expedition.mock.vault-open"));
            Assert.Greater(sister.GetComponent<CompanionController3D>().CooperationCooldownRemaining, 0f);
            Assert.Greater(knight.Motor.FeetPosition.z, door.transform.position.z);
            Assert.IsFalse(Find<NpcInteraction3D>("Vault cache").TryInteract(knight));
        }

        [UnityTest]
        public IEnumerator FieldRoute_VaultKeyOpensOnlyTheSideRoomAndRestoresWithTheSlot()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            var key = Find<NpcInteraction3D>("Brass vault key");
            var door = Find<NpcInteraction3D>("Brass vault door");
            var reward = Find<NpcInteraction3D>("Vault cache");
            var saves = GameManager.Saves;
            var stop = door.transform.position + Vector3.forward * 1.05f;
            yield return WalkNear(knight, stop);
            Assert.IsTrue(door.CanInteract(knight.Actor.Hash));
            Assert.IsFalse(door.TryInteract(knight));
            Assert.IsFalse(reward.TryInteract(knight));
            for (int i = 0; i < 28; i++)
            {
                knight.Motor.Simulate(Vector3.back, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.Greater(knight.Motor.FeetPosition.z, door.transform.position.z);
            Assert.IsNotNull(saves.Save(0));
            yield return WalkNear(knight, key.transform.position);
            yield return HoldPickupKey(keyboard);
            Assert.IsFalse(key.TryInteract(knight));
            Assert.AreEqual(1, GameManager.Inventory.GetCount(9130, ItemCategory.KeyItem));
            yield return WalkNear(knight, stop);
            Assert.IsTrue(door.CanInteract(knight.Actor.Hash));
            yield return HoldPickupKey(keyboard);
            yield return null;
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Mock, "expedition.mock.vault-open"));
            Assert.IsFalse(door.gameObject.activeInHierarchy);
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(k_Mock, "expedition.mock.sentinel.defeated"));
            yield return WalkNear(knight, reward.transform.position);
            Assert.IsTrue(reward.TryInteract(knight));
            Assert.IsFalse(reward.TryInteract(knight));
            yield return WalkNear(knight, stop);
            Assert.IsNotNull(saves.Save(1));
            Assert.IsTrue(saves.Load(0));
            yield return null;
            Assert.IsTrue(door.gameObject.activeInHierarchy);
            Assert.IsTrue(key.GetComponent<WorldItemPickup3D>().HasItems);
            Assert.IsFalse(door.TryInteract(knight));
            Assert.IsTrue(saves.Load(1));
            yield return null;
            Assert.IsFalse(door.gameObject.activeInHierarchy);
            Assert.IsFalse(reward.GetComponent<WorldItemPickup3D>().HasItems);
        }

        [UnityTest]
        public IEnumerator FieldRoute_DetonatorClearsTheGrottoCacheRoute()
        {
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            var streaming = GameManager.LevelStreaming;
            Assert.IsTrue(streaming.RequestAreaLoad(k_Grotto));
            yield return WaitForArea(streaming, k_Grotto);
            var rooms = SceneManager.GetSceneByPath(k_Grotto).GetRootGameObjects();
            var lever = rooms.SelectMany(o => o.GetComponentsInChildren<Lever3D>()).Single();
            var guards = rooms.SelectMany(o => o.GetComponentsInChildren<OrdinaryEnemySpawner3D>()).Single();
            var barrier = rooms.SelectMany(o => o.GetComponentsInChildren<Transform>()).Single(t => t.name == "Cracked barricade");
            var cache = rooms.SelectMany(o => o.GetComponentsInChildren<WorldItemPickup3D>()).Single();
            PlaceKnight(knight, lever.transform.position + new Vector3(.7f, .04f, 0));
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return WaitForRoute(() => guards.TryGetActiveActor("echo-west", out _)
                && guards.TryGetActiveActor("echo-east", out _), "Both sides of the barricade should be defended.");
            Assert.IsTrue(barrier.gameObject.activeInHierarchy);
            float distance = float.PositiveInfinity;
            Assert.IsTrue(Lever3D.TryFindInteraction(knight, ref distance, out var action));
            Assert.IsTrue(action.TryInteract(knight));
            yield return null;
            Assert.IsFalse(barrier.gameObject.activeInHierarchy);
            Assert.IsFalse(lever.gameObject.activeInHierarchy);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Grotto, OrdinaryEnemySpawner3D.DefeatFlagId("echo-west")));
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Grotto, OrdinaryEnemySpawner3D.DefeatFlagId("echo-east")));
            yield return WaitForRoute(() => !guards.TryGetActiveActor("echo-west", out _)
                && !guards.TryGetActiveActor("echo-east", out _), "The spawner should retire both guards on its next scan.");
            yield return WalkNear(knight, new Vector3(0, 0, 37));
            yield return WalkNear(knight, cache.transform.position);
            Assert.IsTrue(cache.GetComponent<NpcInteraction3D>().TryInteract(knight));
        }

        [UnityTest]
        public IEnumerator FieldRoute_KnightCanHearTheGhostAndResumeExploration()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            var ghost = Find<NpcInteraction3D>("Oathbound knight");
            var dialogue = ExpeditionQuest3DScenePlayTests.FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            yield return WalkNear(knight, ghost.transform.position + Vector3.back);
            Assert.IsTrue(ghost.CanInteract(knight.Actor.Hash));
            yield return HoldPickupKey(keyboard);
            Assert.IsTrue(ExpeditionQuest3DScenePlayTests.IsConversationActive(dialogue));
            yield return ExpeditionQuest3DScenePlayTests.CloseConversation(dialogue);
            Assert.IsTrue(ghost.CanInteract(knight.Actor.Hash));
        }

        [UnityTest]
        public IEnumerator FieldRoute_SentinelUnlocksStreamedGrottoAndThirdTravelPoint()
        {
            const string destination = "expedition.mock.echo-grotto";
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var travel = knight.GetComponent<ExpeditionFastTravel3D>();
            var stream = GameManager.LevelStreaming;
            var panel = Find<UIDocument>("Expedition fast travel panel").rootVisualElement;
            var camp = Find<ExpeditionFastTravelPoint3D>("[PLACEHOLDER] Expedition save point");
            var seal = Find<BoxCollider>("Sentinel arena north wall");
            Assert.IsTrue(seal.gameObject.activeInHierarchy && seal.enabled);
            Assert.IsFalse(SceneManager.GetSceneByPath(k_Grotto).isLoaded);
            ExpeditionSavePoint3D.PlaceKnight(knight, camp.transform.Find("Resume anchor").position, Quaternion.identity);
            Assert.IsTrue(travel.TryOpen(camp));
            Assert.That(panel.Q<Label>("fast-travel-discovery-progress").text, Does.Contain("1/3"));
            Assert.IsFalse(travel.TryTravel(destination));
            travel.Close();
            ExpeditionSavePoint3D.PlaceKnight(knight, new Vector3(0, .04f, -12.7f), Quaternion.identity);

            yield return ReachAndDefeatSentinel();
            yield return null;
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Mock, "expedition.mock.sentinel.defeated"));
            Assert.IsFalse(seal.gameObject.activeInHierarchy);
            Assert.IsFalse(stream.Orchestrator.IsLoaded(k_Grotto));
            var mine = SceneManager.GetSceneByPath(k_PassageB).GetRootGameObjects()
                .Single(o => o.name == "Deep mine travel point").GetComponent<ExpeditionFastTravelPoint3D>();
            yield return WalkNear(knight, mine.transform.position);
            Assert.IsTrue(travel.TryOpen(mine));
            Assert.That(panel.Q<Label>("fast-travel-discovery-progress").text, Does.Contain("2/3"));
            Assert.IsFalse(travel.TryTravel(destination));
            travel.Close();
            Assert.That(Find<Collider>("Sentinel arena floor").bounds.size.x, Is.GreaterThan(12));
            yield return WalkNear(knight, new Vector3(0, 0, 22f));
            yield return WalkForward(knight, 26.1f);
            yield return WaitForArea(stream, k_Grotto);
            var owner = stream.GetComponent<AddressableInitializer>();
            yield return CheckAddressableFloor(owner, k_Grotto, "Echo grotto floor", "echo-grotto");
            yield return WalkForward(knight, 32f);
            var cave = SceneManager.GetSceneByPath(k_Grotto);
            Assert.AreEqual(cave, knight.Motor.Ground.Surface.gameObject.scene);
            Assert.AreEqual(_mock, knight.gameObject.scene);
            var point = cave.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<ExpeditionFastTravelPoint3D>()).Single();
            yield return WalkNear(knight, point.transform.position);
            Assert.IsTrue(travel.TryOpen(point));
            Assert.That(panel.Q<Label>("fast-travel-discovery-progress").text, Does.Contain("3/3"));
            travel.Close();

            var props = cave.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<ExplosiveProp3D>()).ToArray();
            Assert.AreEqual(2, props.Length);
            var strike = AttackContext.Capture(knight.Actor, default, 1f, CharacterBelong.Ally, null);
            Assert.IsTrue(props.Single(o => o.name == "Trigger explosive").TryDetonate(strike, cave.GetPhysicsScene()));
            yield return null;
            Assert.IsTrue(props.All(o => o.HasDetonated));
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Grotto, "expedition.grotto.chain"));

            yield return WalkNear(knight, new Vector3(0, 0, 29f));
            yield return WalkNear(knight, new Vector3(0, 0, 24.4f));
            yield return WaitForRoute(() => !SceneManager.GetSceneByPath(k_Grotto).isLoaded, "Returning across the seal should release the grotto.");
            yield return WalkNear(knight, mine.transform.position);
            yield return camp.GetComponent<ExpeditionAutosave3D>().WaitForPendingSave();
            Assert.IsFalse(owner.TryGetStageMaterial("echo-grotto", out _));
            Assert.IsTrue(travel.TryOpen(mine));
            Assert.IsTrue(travel.TryTravel(destination));
            yield return WaitForRoute(() => !travel.IsTraveling, "Grotto transfer timed out.");
            Assert.IsFalse(travel.IsOpen, panel.Q<Label>("fast-travel-status")?.text);
            Assert.AreEqual(k_Grotto, stream.Orchestrator.ActiveScene);
            Assert.That(knight.transform.position.z, Is.GreaterThan(30));
            yield return null;
            var reloaded = SceneManager.GetSceneByPath(k_Grotto);
            Assert.IsFalse(reloaded.GetRootGameObjects().Any(o => o.GetComponentInChildren<ExplosiveProp3D>() != null));
            var guards = reloaded.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<OrdinaryEnemySpawner3D>()).Single();
            yield return new WaitForSeconds(.35f);
            Assert.IsFalse(guards.TryGetActiveActor("echo-west", out _));
            Assert.IsFalse(guards.TryGetActiveActor("echo-east", out _));
        }

        [UnityTest]
        public IEnumerator FieldRoute_EastBridge_LeavesTheCrossingQuietAndTheFormationBeyondTheScouts()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            EncounterCombat3D combat = Find<EncounterCombat3D>("East bridge battle");
            yield return EnterSisterBattle(knight, combat, sister);
            CharacterActor3D[] troops = Find<Transform>("3D combatants").GetComponentsInChildren<CharacterActor3D>();
            Assert.AreEqual(6, troops.Length);
            Assert.IsTrue(troops.All(unit => combat.Drives(unit) && unit.Definition.belong == CharacterBelong.Enemy));
            Assert.That(Find<Collider>("Room floor").bounds.size.z, Is.GreaterThanOrEqualTo(60f));
            Assert.That(Find<Collider>("Narrow bridge").bounds.size.x, Is.GreaterThanOrEqualTo(8f));
            CharacterActor3D captain = Find<CharacterActor3D>("[PLACEHOLDER] Enemy caster");
            ProjectileInfo bolt = captain.GetComponent<EncounterCombatant3D>().Attack.projectileInfo;
            Assert.AreEqual(BulletMoveType.Homing, bolt.trajectory);
            Assert.AreEqual(6f, bolt.homingStrength);
            Assert.That(bolt.homingAcceleration, Is.LessThan(0f));
            CharacterActor3D[] guards = troops.Where(unit => unit != captain &&
                (unit.transform.position - captain.transform.position).sqrMagnitude < 4f * 4f).ToArray();
            Assert.AreEqual(2, guards.Length);
            CharacterActor3D[] scouts = troops.Except(guards).Where(unit => unit != captain).ToArray();
            foreach (CharacterActor3D scout in scouts)
            {
                Assert.IsFalse(scout.GetComponent<EncounterCombatant3D>().Attack.projectileInfo.hasProjectile);
                Assert.IsTrue(troops.All(other => other == scout ||
                    (other.transform.position - scout.transform.position).sqrMagnitude > 12f * 12f));
            }

            List<DamageResult> damage = new List<DamageResult>();
            void Record(DamageResult hit, int from, int to) => damage.Add(hit);
            GameManager.Events.OnDamageDealtEvent += Record;
            try
            {
                yield return WalkNear(knight, new Vector3(27f, 0, -10.33f));
                yield return WalkNear(knight, new Vector3(27f, 0, 8f));
                for (int i = 0; i < 100; i++) { yield return new WaitForFixedUpdate(); }
                Assert.IsEmpty(damage, "橋を渡りきるまでは固定兵同士の交戦や先制射撃で被害が出ない");
                Assert.That((sister.transform.position - knight.transform.position).sqrMagnitude, Is.LessThan(5f * 5f));
                Assert.IsTrue(guards.All(unit => (unit.transform.position - captain.transform.position).sqrMagnitude < 4f * 4f));
            }
            finally { GameManager.Events.OnDamageDealtEvent -= Record; }
        }

        [UnityTest]
        public IEnumerator FieldRoute_EastBridge_DefaultSisterLeavesRoomToTurnBack()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            EncounterCombat3D combat = Find<EncounterCombat3D>("East bridge battle");
            yield return EnterSisterBattle(knight, combat, sister);
            Vector3 start = new Vector3(27f, 0.04f, -5f);
            PlaceKnight(knight, start);
            PlaceKnight(sister, start + Vector3.back * 3f);
            for (int i = 0; i < 60; i++)
            {
                knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(combat.Drives(sister));
            float gap = knight.transform.position.z - sister.transform.position.z;
            for (int i = 0; i < 30; i++)
            {
                knight.Motor.Simulate(Vector3.back, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(start.z - knight.transform.position.z, Is.GreaterThan(2.2f), $"折り返し前の間隔 {gap:F2}m");
            Assert.That(gap, Is.InRange(1.2f, 1.45f));
            Assert.That(Mathf.Abs(knight.transform.position.x - start.x), Is.LessThan(0.3f));
        }

        [UnityTest]
        public IEnumerator FieldRoute_EastBridge_SisterLocksOntoBothGuardsAndTheirCaptain()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            EncounterCombat3D combat = Find<EncounterCombat3D>("East bridge battle");
            yield return EnterSisterBattle(knight, combat, sister);
            CharacterActor3D captain = Find<CharacterActor3D>("[PLACEHOLDER] Enemy caster");
            CharacterActor3D[] enemies = new[] { captain, Find<CharacterActor3D>("Enemy vanguard A"),
                Find<CharacterActor3D>("Enemy vanguard B") };
            Vector3 origin = captain.transform.position - Vector3.forward * 9f;
            PlaceKnight(knight, origin + Vector3.right);
            PlaceKnight(sister, origin);
            Physics.SyncTransforms();
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            HashSet<ActorRef> locked = new HashSet<ActorRef>();
            for (int step = 0; step < 100 && locked.Count < enemies.Length; step++)
            {
                yield return new WaitForFixedUpdate();
                locked.Clear();
                foreach (CharacterActor3D target in enemies)
                {
                    GameManager.Projectiles3D.CollectLockWarnings(target.Actor, warnings);
                    if (warnings.Count > 0) { locked.Add(target.Actor); }
                }
            }
            CollectionAssert.AreEquivalent(enemies.Select(enemy => enemy.Actor), locked,
                "初期戦術のシスターが視認した奥の3体を同時に追尾弾で狙える");
            AttackInfo volley = sister.GetComponent<EncounterCombatant3D>().Attack;
            Assert.Greater(volley.mpCost, 0f);
            CharacterVitals after = GameManager.Data.GetVitals(sister.Actor.Hash);
            Assert.Less(after.currentMp, after.maxMp);
            Assert.GreaterOrEqual(after.currentMp, after.maxMp - volley.mpCost, "複数を狙ってもMPは一詠唱分");
        }

        [UnityTest]
        public IEnumerator FieldRoute_BridgeHonorsConfirmedSisterRulesAndResumesAfterRelease()
        {
            yield return LoadMock();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            var combat = Find<EncounterCombat3D>("East bridge battle");
            var sister = Find<CompanionController3D>("[PLACEHOLDER] Expedition sister");
            var actor = sister.GetComponent<CharacterActor3D>();
            yield return WalkNear(knight, new Vector3(5.8f, 0, -10.33f));
            yield return WalkNear(knight, new Vector3(9.5f, 0, -10.33f));
            Assert.IsTrue(combat.Drives(actor));
            Assert.IsNull(combat.ActiveOrder);

            var guard = new ActionSlot { execType = ActionExecType.Sustained,
                paramId = (int)SustainedAction.Guard, paramValue = 0.12f };
            var config = sister.GetAIConfig();
            config.modes = new[] { new AIMode { modeName = "防御", actions = new[] { guard },
                actionRules = new[] { new AIRule { probability = 100, actionIndex = 0,
                    conditions = new[] { new AICondition { conditionType = AIConditionType.MpRatio,
                        filter = new TargetFilter { includeSelf = true }, compareOp = CompareOp.LessEqual, operandA = 100 } } } },
                defaultActionIndex = -1, judgeInterval = new Vector2(0.05f, 0.05f) } };
            sister.ConfirmAIConfig(config);
            int hash = actor.Actor.Hash;
            bool Guarding() => GameManager.Data.GetDefenseState(hash).isGuarding;
            for (int i = 0; i < 80 && !Guarding(); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(Guarding(), "号令のない東橋でもシスターの戦術が有効になる");
            Assert.IsTrue(combat.TryIssue(knight, BroadcastAction.DefendPoint,
                position: knight.Motor.FeetPosition, surface: knight.Motor.Ground.Surface));
            for (int i = 0; i < 10; i++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(BroadcastAction.DefendPoint, combat.ActiveOrder);
            Assert.IsFalse(Guarding());
            Assert.IsTrue(combat.TryIssue(knight, BroadcastAction.ReleaseOrder));
            for (int i = 0; i < 40 && !Guarding(); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(combat.Drives(actor));
            Assert.IsTrue(Guarding(), "解除した後は戦闘中に元の戦術に戻る");
        }

        [UnityTest]
        public IEnumerator FieldRoute_BridgeRunsAGroupBattleWithTheExplorationParty()
        {
            yield return LoadMock();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            var battle = Find<EncounterGoal3D>("East bridge battle");
            var combat = battle.GetComponent<EncounterCombat3D>();
            Assert.IsFalse(battle.IsRunning);
            const string quest = "test.mine-survey.report";
            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(quest,
                new[] { new ExpeditionAidUnlocks.Completion(quest, species) }));
            var squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            var deployment = Find<ExpeditionSummonDeployment3D>("[PLACEHOLDER] Expedition sister");
            Assert.IsTrue(deployment.TryDeployConfirmed());
            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            Assert.IsTrue(MultiLockTargeting3D.TryGetActor(summons.Single().Actor, out var engineer));
            yield return WalkNear(knight, new Vector3(5.8f, 0, -10.33f));
            yield return WalkNear(knight, new Vector3(9.5f, 0, -10.33f));
            Assert.IsTrue(battle.IsGroupBattle && battle.IsRunning);
            Assert.IsTrue(combat.Drives(Find<CharacterActor3D>("Enemy vanguard A")));
            Assert.IsFalse(combat.Drives(Find<CharacterActor3D>("Shield ally A")));
            Assert.IsTrue(combat.Drives(Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister")));
            Assert.IsTrue(combat.Drives(engineer));
            Assert.IsFalse(deployment.CanReceiveExplorationOrders(knight));
            Assert.IsTrue(combat.TryIssue(knight, BroadcastAction.Rally));
            var captain = Find<CharacterActor3D>("[PLACEHOLDER] Enemy caster");
            var goal = Find<Transform>("Knight goal").position;
            PlaceKnight(knight, goal + Vector3.up * .04f);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(battle.IsRunning, "The banner alone must not bypass the captain.");
            yield return WalkNear(knight, goal - Vector3.forward * 3.5f);
            var strike = new AttackMotionData { motionValue = 100f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(knight.ObjectHash, strike,
                GameManager.Data, GameManager.Actors, out var context));
            var damage = CombatDataHelper.BuildDamageData(knight.ObjectHash, captain.ObjectHash, strike, context.AttackStats);
            context.ApplyTo(ref damage, captain.Actor);
            Assert.IsTrue(captain.GetComponent<DamageReceiver>().ReceiveDamage3D(damage, knight.transform.position).isKill);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(battle.IsRunning, "Defeating the captain alone must not capture the banner.");
            yield return WalkNear(knight, goal);
            yield return null;
            Assert.AreEqual(ChallengeState.Completed, battle.Result.state);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Mock, "expedition.mock.bridge-cleared"));
            Assert.IsTrue(deployment.CanReceiveExplorationOrders(knight));
        }

        [UnityTest]
        public IEnumerator FieldRoute_KnightCanCrossBothFlanksAndTheRaisedBridge()
        {
            yield return LoadMock();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            var formation = Find<Transform>("3D combatants");
            GameManager.Flags.SetLocalFlag(k_Mock, "expedition.mock.bridge-cleared", true);
            yield return WaitForRoute(() => !formation.gameObject.activeInHierarchy,
                "After capture the route must stay clear of the defending formation.");
            foreach (float x in new[] { 12.5f, 27f, 41.5f })
            {
                PlaceKnight(knight, new Vector3(x, .04f, -6));
                yield return WalkNear(knight, new Vector3(x, 0, 5));
                Assert.That(knight.Motor.FeetPosition.y, Is.EqualTo(x == 27f ? 1f : 0f).Within(.15f));
                yield return WalkNear(knight, new Vector3(x, 0, 16));
                Assert.That(knight.Motor.FeetPosition.y, Is.EqualTo(0).Within(.15f));
                Assert.IsFalse(formation.gameObject.activeInHierarchy);
            }
        }

        // 通常の遠征では休止している部隊も動かし、三方向の集団戦を引き続き検証する。
        private void DeployFullBridgeGarrison()
        {
            foreach (Transform unit in Find<Transform>("3D combatants")) { unit.gameObject.SetActive(true); }
        }

        [UnityTest]
        public IEnumerator FieldRoute_ContactOnBridgeAndWithdrawalAllowASecondAttempt()
        {
            yield return LoadMock();
            DeployFullBridgeGarrison();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            var battle = Find<EncounterGoal3D>("East bridge battle");
            yield return WalkNear(knight, new Vector3(5.8f, 0, -10.33f));
            yield return WalkNear(knight, new Vector3(10, 0, -10.33f));
            Assert.IsTrue(battle.IsRunning);
            var troops = Find<Transform>("3D combatants").GetComponentsInChildren<CharacterActor3D>();
            EncounterCombat3D combat = battle.GetComponent<EncounterCombat3D>();
            Assert.AreEqual(28, troops.Count(unit => combat.Drives(unit)
                && GameManager.Data.GetFlags(unit.Actor.Hash).Belong == CharacterBelong.Enemy));
            Assert.AreEqual(8, troops.Count(unit => combat.Drives(unit)
                && GameManager.Data.GetFlags(unit.Actor.Hash).Belong == CharacterBelong.Ally));
            var fighters = new HashSet<ActorRef>(troops.Select(unit => unit.Actor));
            var involved = new HashSet<ActorRef>();
            var lanes = new HashSet<float>();
            void Observe(DamageResult hit, int from, int to)
            {
                if (hit.totalDamage <= 0 || !fighters.Contains(hit.attackerRef) || !fighters.Contains(hit.defenderRef)) { return; }
                involved.Add(hit.attackerRef);
                involved.Add(hit.defenderRef);
                var victim = troops.First(unit => unit.Actor == hit.defenderRef);
                foreach (float lane in new[] { 12.5f, 27f, 41.5f })
                {
                    if (Mathf.Abs(victim.transform.position.x - lane) < 3f) { lanes.Add(lane); }
                }
            }
            GameManager.Events.OnDamageDealtEvent += Observe;
            try
            {
                for (int i = 0; i < 400 && (involved.Count < 10 || lanes.Count < 3); i++) { yield return new WaitForFixedUpdate(); }
                Assert.That(involved.Count, Is.GreaterThanOrEqualTo(10));
                CollectionAssert.AreEquivalent(new[] { 12.5f, 27f, 41.5f }, lanes,
                    string.Join(", ", troops.Where(unit => involved.Contains(unit.Actor)).Select(unit => unit.name)));
            }
            finally { GameManager.Events.OnDamageDealtEvent -= Observe; }
            yield return WalkNear(knight, new Vector3(5.7f, 0, -10.33f));
            Assert.IsFalse(battle.IsRunning);
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(k_Mock, "expedition.mock.bridge-cleared"));
            yield return WalkNear(knight, new Vector3(10, 0, -10.33f));
            Assert.IsTrue(battle.IsRunning);
            Assert.IsTrue(troops.All(unit => unit.IsAlive && !fighters.Contains(unit.Actor)));
        }

        private static IEnumerator WaitForRoute(System.Func<bool> ready, string message)
        {
            float deadline = Time.realtimeSinceStartup + 12f;
            while (!ready() && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsTrue(ready(), message);
        }
    }
}
#endif
