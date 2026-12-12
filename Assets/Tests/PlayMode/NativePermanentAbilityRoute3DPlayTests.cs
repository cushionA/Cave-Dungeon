#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class NativePermanentAbilityRoute3DPlayTests
    {
        private const string k_ScenePath = "Assets/Scenes/CharacterMotor3DTestScene.unity";
        private static readonly Vector3 k_GateApproach = new Vector3(4.4f, 0.12f, -0.55f);
        private readonly InputTestFixture _devices = new ProjectWideInputTestFixture();
        private readonly List<InputActionAsset> _actions = new();
        private Scene _scene;
        private Keyboard _keyboard;
        private Mouse _mouse;
        private EquipmentDefinition _core;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _devices.Setup();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadRoom();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_scene.isLoaded) { yield return SceneManager.UnloadSceneAsync(_scene); }
            TestSceneHelper.Cleanup();
            foreach (InputActionAsset actions in _actions) { Object.Destroy(actions); }
            _actions.Clear();
            if (_core != null) { Object.Destroy(_core); }
            _devices.TearDown();
            yield return null;
        }

        [UnityTest]
        public IEnumerator AuthoredOptionalRoute_GrantsWallKickThroughInteractionAndReopensAfterRevisit()
        {
            CharacterActor3D knight = FindInRoom<PlayerProgression3D>().GetComponent<CharacterActor3D>();
            BoxCollider gate = FindInRoom<AbilityGate3D>().GetComponent<BoxCollider>();
            NpcInteraction3D marker = FindInRoom<PermanentAbilityReward3D>().GetComponent<NpcInteraction3D>();
            SaveManager saves = GameManager.Saves;
            saves.SetSlotData(0, new SaveSlotData(0));
            Assert.IsTrue(saves.Load(0));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(gate.enabled);

            Place(knight.Motor, k_GateApproach);
            WalkTowardGate(knight.Motor);
            Assert.That(knight.Motor.FeetPosition.x, Is.LessThan(gate.transform.position.x));

            // 装備で開通させてから習得し、装備を外しても経路を通れることを確認する。
            _core = ScriptableObject.CreateInstance<EquipmentDefinition>();
            SetField(_core, "_slot", EquipSlot.Core);
            SetField(_core, "_grantedFlags", AbilityFlag.WallKick);
            GameManager.Equipment.Equip(knight.Actor.Hash, _core);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(gate.enabled);
            Place(knight.Motor, marker.transform.position + Vector3.up * 0.12f);
            Assert.IsTrue(marker.CanInteract(knight.Actor.Hash), "装備の一時能力は恒久取得を妨げない");
            yield return HoldInteract();
            Assert.IsFalse(marker.CanInteract(knight.Actor.Hash), "長押し操作で恒久取得済みになる");
            Assert.AreSame(_core, GameManager.Equipment.Unequip(knight.Actor.Hash, EquipSlot.Core));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(gate.enabled);
            Assert.That(GameManager.Data.GetFlags(knight.Actor.Hash).AbilityFlags & AbilityFlag.WallKick,
                Is.EqualTo(AbilityFlag.WallKick));

            Place(knight.Motor, new Vector3(4.55f, 0.12f, -3.4f));
            knight.Motor.Simulate(Vector3.right, true, Time.fixedDeltaTime);
            for (int i = 0; i < 8 && (knight.Motor.Collisions & CollisionFlags.Sides) == 0; i++)
            {
                knight.Motor.Simulate(Vector3.right, false, Time.fixedDeltaTime);
            }
            Assert.IsFalse(knight.Motor.IsGrounded);
            Assert.That(knight.Motor.Collisions & CollisionFlags.Sides, Is.EqualTo(CollisionFlags.Sides));
            SetKeys(Key.Space);
            yield return new WaitForFixedUpdate();
            SetKeys();
            Assert.That(knight.Motor.Velocity.x, Is.LessThan(-7.5f));

            Place(knight.Motor, k_GateApproach);
            WalkTowardGate(knight.Motor);
            Assert.That(knight.Motor.FeetPosition.x, Is.GreaterThan(gate.transform.position.x));
            saves.Save(1);

            ActorRef previous = knight.Actor;
            yield return SceneManager.UnloadSceneAsync(_scene);
            Assert.IsFalse(GameManager.Actors.IsCurrent(previous));
            Assert.IsTrue(saves.Load(0));
            yield return LoadRoom();
            knight = FindInRoom<PlayerProgression3D>().GetComponent<CharacterActor3D>();
            gate = FindInRoom<AbilityGate3D>().GetComponent<BoxCollider>();
            Assert.AreNotEqual(previous, knight.Actor);
            Assert.IsTrue(gate.enabled);
            Assert.IsTrue(saves.Load(1));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(gate.enabled);
            Place(knight.Motor, k_GateApproach);
            WalkTowardGate(knight.Motor);
            Assert.That(knight.Motor.FeetPosition.x, Is.GreaterThan(gate.transform.position.x));
        }

        [UnityTest]
        public IEnumerator OrdinaryTalk_WithRewardComponent_StillDispatchesItsExistingEvent()
        {
            CharacterActor3D knight = FindInRoom<PlayerProgression3D>().GetComponent<CharacterActor3D>();
            var npc = new GameObject("Conversation test");
            SceneManager.MoveGameObjectToScene(npc, _scene);
            npc.transform.position = knight.Motor.FeetPosition;
            NpcInteraction3D interaction = npc.AddComponent<NpcInteraction3D>();
            PermanentAbilityReward3D reward = npc.AddComponent<PermanentAbilityReward3D>();
            SetField(reward, "ability", AbilityFlag.WallKick);
            int talked = 0;
            var conversation = new UnityEngine.Events.UnityEvent();
            conversation.AddListener(() => talked++);
            SetField(interaction, "onInteracted", conversation);

            Assert.IsTrue(interaction.TryInteract(knight));
            Assert.AreEqual(1, talked);
            Assert.IsTrue(GameManager.Stats.CanGrantPermanentAbilityFlags(knight.Actor.Hash, AbilityFlag.WallKick));

            Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(knight.Actor.Hash, AbilityFlag.WallKick));
            Assert.IsTrue(interaction.TryInteract(knight));
            Assert.AreEqual(2, talked);
            yield return null;
        }

        private IEnumerator LoadRoom()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            PlayerInput input = FindInRoom<PlayerProgression3D>().GetComponent<PlayerInput>();
            InputActionAsset actions = InputActionAsset.FromJson(input.actions.ToJson());
            _actions.Add(actions);
            input.actions = actions;
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, _mouse);
            _devices.ScheduleFocusChangedEvent(true);
            yield return new WaitForFixedUpdate();
        }

        private T FindInRoom<T>() where T : Component => _scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>()).Single();

        private IEnumerator HoldInteract()
        {
            SetKeys(Key.E);
            yield return new WaitForSecondsRealtime(InputSystem.settings.defaultHoldTime + 0.1f);
            yield return new WaitForFixedUpdate();
            SetKeys();
        }

        private void SetKeys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }

        private static void Place(CharacterMotor3D motor, Vector3 position)
        {
            motor.enabled = false;
            motor.transform.position = position;
            Physics.SyncTransforms();
            motor.enabled = true;
            for (int i = 0; i < 15; i++) { motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
        }

        private static void WalkTowardGate(CharacterMotor3D motor)
        {
            for (int i = 0; i < 30; i++) { motor.Simulate(Vector3.right, false, Time.fixedDeltaTime); }
        }

        private static void SetField(object target, string name, object value)
        {
            System.Reflection.FieldInfo field = target.GetType().GetField(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(field, name);
            field.SetValue(target, value);
        }
    }
}
#endif
