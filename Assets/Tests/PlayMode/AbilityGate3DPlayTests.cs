using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class AbilityGate3DPlayTests
    {
        private static readonly Vector3 k_GatePosition = new Vector3(17f, 9f, 21f);
        private readonly List<ScriptableObject> _assets = new();
        private readonly List<Scene> _rooms = new();
        private Scene _previous;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _previous = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(CreateRoom("Ability gate owner", LocalPhysicsMode.None));
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            SceneManager.SetActiveScene(_previous);
            foreach (Scene room in _rooms)
            {
                if (room.isLoaded) { yield return SceneManager.UnloadSceneAsync(room); }
            }
            _rooms.Clear();
            TestSceneHelper.Cleanup();
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            yield return null;
        }

        [UnityTest]
        public IEnumerator AbilityGate3D_EquipUnequipAndGrant_ControlPassageAcrossAreaReentry()
        {
            CharacterActor3D knight = CreateActor(CharacterFeature.Player);
            ActorRef owner = knight.Actor;
            Scene room = CreateRoom("Ability gate area", LocalPhysicsMode.None);
            BoxCollider barrier = CreateGate(room, knight, AbilityFlag.GlideFloat);
            AssertBarrier(barrier, true);

            EquipmentDefinition core = ScriptableObject.CreateInstance<EquipmentDefinition>();
            _assets.Add(core);
            SetField(core, "_slot", EquipSlot.Core);
            SetField(core, "_grantedFlags", AbilityFlag.GlideFloat);
            GameManager.Equipment.Equip(owner.Hash, core);
            yield return new WaitForFixedUpdate();
            AssertBarrier(barrier, false);

            Assert.AreSame(core, GameManager.Equipment.Unequip(owner.Hash, EquipSlot.Core));
            yield return new WaitForFixedUpdate();
            AssertBarrier(barrier, true);

            GameManager.Equipment.Equip(owner.Hash, core);
            yield return new WaitForFixedUpdate();
            AssertBarrier(barrier, false);

            // 装備で解放済みの能力を素体へ追加しても、装備解除で失われない。
            Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(owner.Hash, AbilityFlag.GlideFloat));
            Assert.AreSame(core, GameManager.Equipment.Unequip(owner.Hash, EquipSlot.Core));
            yield return new WaitForFixedUpdate();
            Assert.That(GameManager.Data.GetEquipmentStatus(owner.Hash).activeFlags, Is.EqualTo(AbilityFlag.None));
            AssertBarrier(barrier, false);

            yield return SceneManager.UnloadSceneAsync(room);
            Assert.AreEqual(owner, knight.Actor);
            Scene revisited = CreateRoom("Ability gate area revisited", LocalPhysicsMode.None);
            AssertBarrier(CreateGate(revisited, knight, AbilityFlag.GlideFloat), false);
        }

        [UnityTest]
        public IEnumerator AbilityGate3D_WhenAbilityIsRemovedInsideARotatedBarrier_WaitsForTheCapsuleToClear()
        {
            CharacterActor3D knight = CreateActor(CharacterFeature.Player);
            ActorRef owner = knight.Actor;
            BoxCollider barrier = CreateGate(knight.gameObject.scene, knight, AbilityFlag.GlideFloat);
            barrier.size = new Vector3(0.08f, 2f, 6f);
            barrier.center = new Vector3(0.2f, 0f, 0.5f);
            barrier.transform.rotation = Quaternion.Euler(0f, 45f, 20f);
            barrier.transform.localScale = new Vector3(1.5f, 1f, 0.8f);

            EquipmentDefinition core = ScriptableObject.CreateInstance<EquipmentDefinition>();
            _assets.Add(core);
            SetField(core, "_slot", EquipSlot.Core);
            SetField(core, "_grantedFlags", AbilityFlag.GlideFloat);
            GameManager.Equipment.Equip(owner.Hash, core);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(barrier.enabled);

            Vector3 gateCenter = barrier.transform.TransformPoint(barrier.center);
            Vector3 capsuleCenter = knight.Body.bounds.center;
            Vector3 normal = barrier.transform.right;
            knight.transform.position += gateCenter + normal * (knight.Body.radius * 0.5f) - capsuleCenter;
            Physics.SyncTransforms();
            Assert.AreSame(core, GameManager.Equipment.Unequip(owner.Hash, EquipSlot.Core));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(barrier.enabled, "The body still overlaps the thin barrier.");

            knight.transform.position += normal * (knight.Body.radius * 1.5f);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(barrier.enabled, "The body cleared the actual box even though it is still within its world AABB.");
            Assert.IsTrue(barrier.bounds.Contains(knight.Body.bounds.center));
        }

        [UnityTest]
        public IEnumerator AbilityGate3D_WhenKnightLifeEnds_RechecksTheNewRegistration()
        {
            CharacterActor3D knight = CreateActor(CharacterFeature.Player);
            ActorRef previous = knight.Actor;
            Assert.IsTrue(GameManager.Equipment.GrantAbilityFlags(previous.Hash, AbilityFlag.GlideFloat));
            BoxCollider barrier = CreateGate(knight.gameObject.scene, knight, AbilityFlag.GlideFloat);
            AssertBarrier(barrier, false);

            knight.enabled = false;
            yield return new WaitForFixedUpdate();
            AssertBarrier(barrier, true);

            knight.enabled = true;
            Assert.AreNotEqual(previous, knight.Actor);
            yield return new WaitForFixedUpdate();
            AssertBarrier(barrier, true);

            Assert.IsTrue(GameManager.Equipment.GrantAbilityFlags(knight.Actor.Hash, AbilityFlag.GlideFloat));
            yield return new WaitForFixedUpdate();
            AssertBarrier(barrier, false);

            barrier.GetComponent<AbilityGate3D>().enabled = false;
            AssertBarrier(barrier, true);
        }

        [UnityTest]
        public IEnumerator AbilityGate3D_WhenOwnerOrRequirementIsInvalid_KeepsTheRouteClosed()
        {
            CharacterActor3D knight = CreateActor(CharacterFeature.Player);
            CharacterActor3D summon = CreateActor(CharacterFeature.Summon);
            GameManager.Equipment.GrantAbilityFlags(knight.Actor.Hash, AbilityFlag.GlideFloat);
            GameManager.Equipment.GrantAbilityFlags(summon.Actor.Hash, AbilityFlag.GlideFloat);

            BoxCollider valid = CreateGate(knight.gameObject.scene, knight, AbilityFlag.GlideFloat);
            AssertBarrier(valid, false);
            valid.gameObject.SetActive(false);

            BoxCollider summonBarrier = CreateGate(knight.gameObject.scene, summon, AbilityFlag.GlideFloat);
            AssertBarrier(summonBarrier, true);
            summonBarrier.gameObject.SetActive(false);
            AssertBarrier(CreateGate(knight.gameObject.scene, knight, AbilityFlag.GlideFloat | AbilityFlag.Swim), true);
            Scene foreign = CreateRoom("Unrelated 3D physics scene", LocalPhysicsMode.Physics3D);
            AssertBarrier(CreateGate(foreign, knight, AbilityFlag.GlideFloat), true);
            yield return null;
        }

        [UnityTest]
        public IEnumerator AbilityGate3D_DisablingComponentWithKnightInside_DoesNotEnableTheBarrierOnTheKnight()
        {
            CharacterActor3D knight = CreateActor(CharacterFeature.Player);
            ActorRef owner = knight.Actor;
            BoxCollider barrier = CreateGate(knight.gameObject.scene, knight, AbilityFlag.GlideFloat);
            EquipmentDefinition core = ScriptableObject.CreateInstance<EquipmentDefinition>();
            _assets.Add(core);
            SetField(core, "_slot", EquipSlot.Core);
            SetField(core, "_grantedFlags", AbilityFlag.GlideFloat);
            GameManager.Equipment.Equip(owner.Hash, core);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(barrier.enabled);

            knight.transform.position += barrier.transform.position - knight.Body.bounds.center;
            Physics.SyncTransforms();
            AbilityGate3D gate = barrier.GetComponent<AbilityGate3D>();
            gate.enabled = false;
            Assert.IsFalse(barrier.enabled, "騎士に重なる実コライダーを有効化しない");

            Assert.AreSame(core, GameManager.Equipment.Unequip(owner.Hash, EquipSlot.Core));
            gate.enabled = true;
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(barrier.enabled);
            knight.transform.position += Vector3.right * 2f;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(barrier.enabled);
        }

        private Scene CreateRoom(string name, LocalPhysicsMode physics)
        {
            Scene room = SceneManager.CreateScene(name, new CreateSceneParameters(physics));
            _rooms.Add(room);
            return room;
        }

        private CharacterActor3D CreateActor(CharacterFeature feature)
        {
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(feature: feature);
            _assets.Add(info);
            var root = new GameObject(feature.ToString());
            root.SetActive(false);
            CharacterActor3D actor = root.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(info);
            root.SetActive(true);
            Assert.IsTrue(actor.Actor.IsValid);
            return actor;
        }

        private static BoxCollider CreateGate(Scene room, CharacterActor3D knight, AbilityFlag required)
        {
            var root = new GameObject("Ability gate barrier");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, room);
            root.transform.position = k_GatePosition;
            BoxCollider barrier = root.AddComponent<BoxCollider>();
            AbilityGate3D gate = root.AddComponent<AbilityGate3D>();
            SetField(gate, "knight", knight);
            SetField(gate, "closedCollider", barrier);
            SetField(gate, "requiredAbility", required);
            root.SetActive(true);
            return barrier;
        }

        private static void AssertBarrier(BoxCollider barrier, bool blocked)
        {
            Assert.AreEqual(blocked, barrier.enabled);
            Physics.SyncTransforms();
            PhysicsScene world = barrier.gameObject.scene.GetPhysicsScene();
            bool hit = world.Raycast(k_GatePosition - 2f * Vector3.right, Vector3.right, out RaycastHit contact,
                4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            Assert.AreEqual(blocked, hit);
            if (blocked) { Assert.AreSame(barrier, contact.collider); }
        }

        private static void SetField(object target, string field, object value)
        {
            FieldInfo info = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(info, field);
            info.SetValue(target, value);
        }
    }
}
