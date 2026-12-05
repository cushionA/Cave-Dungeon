using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Utils;
using CharacterInfo = Game.Core.CharacterInfo;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed class CharacterSpatialSync3DPlayTests
    {
        private const int k_MaxGroundingSteps = 12;
        private readonly List<CharacterInfo> _characters = new List<CharacterInfo>();
        private Scene _room;

        [UnitySetUp]
        public IEnumerator CreateRoom()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            _room = SceneManager.CreateScene("CharacterSpatialRoom", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        }

        [UnityTearDown]
        public IEnumerator UnloadRoom()
        {
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            foreach (CharacterInfo character in _characters) { Object.Destroy(character); }
            _characters.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator Register_WhenActorEnabled_WritesItsCurrentFeetCenterAndScene()
        {
            CharacterActor3D actor = CreateActor("Registered", new Vector3(1f, 0f, 2f));

            AssertRowMatches(actor);
            Assert.That(GameManager.Spatial.TryGetSampled(actor.Actor, out _, out ActorMotion3D motion, out _), Is.True);
            Assert.That(motion.IsBodyEnabled, Is.True);
            Assert.That(GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out Scene scene, out PhysicsScene world), Is.True);
            Assert.That(scene, Is.EqualTo(_room));
            Assert.That(world, Is.EqualTo(_room.GetPhysicsScene()));
            yield return null;
        }

        [UnityTest]
        public IEnumerator FixedStep_WhenBodyEnabledChanges_RecordsFlagAndKeepsSpatialRow()
        {
            CharacterActor3D actor = CreateActor("Toggled body", new Vector3(0f, 3f, 0f));
            actor.transform.localScale = Vector3.one * 1.5f;
            actor.Body.enabled = false;
            yield return new WaitForFixedUpdate();

            Assert.That(GameManager.Spatial.TryGetSampled(actor.Actor, out ActorPose3D pose, out ActorMotion3D motion,
                out ActorBody3D body), Is.True);
            Assert.That(motion.IsBodyEnabled, Is.False);
            Assert.That(body.HeightFromFeet(pose.feet), Is.EqualTo(2.4f).Within(1e-4f));

            actor.Body.enabled = true;
            yield return new WaitForFixedUpdate();

            Assert.That(GameManager.Spatial.TryGetSampled(actor.Actor, out _, out motion, out _), Is.True);
            Assert.That(motion.IsBodyEnabled, Is.True);
        }

        [UnityTest]
        public IEnumerator FixedStep_WhenActorMoved_RewritesRowAfterAllFixedUpdates()
        {
            CharacterActor3D actor = CreateActor("Moved", Vector3.zero);
            long before = GameManager.Spatial.Version;
            Vector3 destination = new Vector3(3f, 0f, -2f);

            actor.transform.position = destination;
            actor.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            yield return new WaitForFixedUpdate();

            Assert.That(GameManager.Spatial.Version, Is.GreaterThan(before));
            AssertRowMatches(actor);
            Assert.That(GameManager.Spatial.TryGetSampled(actor.Actor, out ActorPose3D pose, out _, out _), Is.True);
            Assert.That(pose.feet, Is.EqualTo(destination).Using(Vector3EqualityComparer.Instance));
            Assert.That(pose.yawRadians, Is.EqualTo(Mathf.PI * 0.5f).Within(1e-4f));
        }

        [UnityTest]
        public IEnumerator Capture_WhenParticipantAndOtherActorMove_RefreshesOnlyParticipantBeforeFixedSync()
        {
            CharacterActor3D participant = CreateActor("Participant", Vector3.zero);
            CharacterActor3D other = CreateActor("Other", Vector3.right * 2f);
            CharacterSpatialTable spatial = GameManager.Spatial;
            long before = spatial.Version;
            Assert.That(spatial.TryGetSampled(other.Actor, out ActorPose3D previous, out _, out _), Is.True);
            Vector3 destination = new Vector3(3f, 0f, -2f);
            Vector3 otherDestination = new Vector3(5f, 0f, -2f);
            participant.transform.position = destination;
            other.transform.position = otherDestination;

            EncounterObservation3D observation = new EncounterObservation3D();
            observation.Capture(new[] { participant.Actor }, 0f, 0);

            Assert.That(spatial.TryGetSampled(participant.Actor, out ActorPose3D captured, out _, out _), Is.True);
            Assert.That(captured.feet, Is.EqualTo(destination).Using(Vector3EqualityComparer.Instance));
            Assert.That(spatial.TryGetSampled(other.Actor, out ActorPose3D otherPose, out _, out _), Is.True);
            Assert.That(otherPose.feet, Is.EqualTo(previous.feet));
            Assert.That(spatial.Version, Is.EqualTo(before));

            yield return new WaitForFixedUpdate();

            Assert.That(spatial.Version, Is.GreaterThan(before));
            Assert.That(spatial.TryGetSampled(other.Actor, out otherPose, out _, out _), Is.True);
            Assert.That(otherPose.feet, Is.EqualTo(otherDestination).Using(Vector3EqualityComparer.Instance));
        }

        [UnityTest]
        public IEnumerator Unregister_WhenMiddleActorDisabled_RemovesItsRowAndKeepsOthersCorrect()
        {
            CharacterActor3D first = CreateActor("First", new Vector3(-2f, 0f, 0f));
            CharacterActor3D middle = CreateActor("Middle", Vector3.zero);
            CharacterActor3D last = CreateActor("Last", new Vector3(2f, 0f, 0f));
            ActorRef removed = middle.Actor;
            int count = GameManager.Spatial.Count;

            middle.gameObject.SetActive(false);

            Assert.That(GameManager.Spatial.Count, Is.EqualTo(count - 1));
            Assert.That(GameManager.Spatial.TryGetSlot(removed, out _), Is.False);
            AssertRowMatches(first);
            AssertRowMatches(last);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Sample_WhenActorStandsOnFloor_RecordsGroundedFlagAndSameFloorCollider()
        {
            GameObject floorObject = NewObject("Floor", new Vector3(0f, -0.25f, 0f));
            BoxCollider floor = floorObject.AddComponent<BoxCollider>();
            floor.size = new Vector3(2f, 0.5f, 2f);
            CharacterActor3D actor = CreateActor("Standing", new Vector3(0f, 0.04f, 0f));
            Physics.SyncTransforms();
            for (int step = 0; step < k_MaxGroundingSteps && actor.Motor.Ground.Surface != floor; step++)
            {
                actor.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(actor.Motor.Ground.Surface, Is.EqualTo(floor));

            GameManager.SampleCharacterSpatial();

            Assert.That(GameManager.Spatial.TryGetSampled(actor.Actor, out _, out ActorMotion3D motion, out _), Is.True);
            Assert.That(motion.IsGrounded, Is.True);
            Assert.That(GameManager.Spatial.Surfaces.Resolve(motion.groundSurfaceId), Is.SameAs(floor));
            AssertRowMatches(actor);
        }

        private static void AssertRowMatches(CharacterActor3D actor)
        {
            Assert.That(GameManager.Spatial.TryGetSampled(actor.Actor, out ActorPose3D pose, out ActorMotion3D motion,
                out ActorBody3D body), Is.True, actor.name);
            Assert.That(pose.feet, Is.EqualTo(actor.Motor.FeetPosition), actor.name);
            Assert.That(body.center, Is.EqualTo(actor.Body.transform.TransformPoint(actor.Body.center)), actor.name);
            Assert.That(body.center, Is.EqualTo(actor.Body.bounds.center).Using(Vector3EqualityComparer.Instance), actor.name);
            Assert.That(motion.velocity, Is.EqualTo(actor.Motor.Velocity), actor.name);
        }

        private CharacterActor3D CreateActor(string name, Vector3 position)
        {
            CharacterInfo character = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Ally, CharacterFeature.Minion);
            _characters.Add(character);
            GameObject gameObject = NewObject(name, position);
            gameObject.SetActive(false);
            gameObject.layer = LayerMask.NameToLayer("Player");
            CharacterController body = gameObject.AddComponent<CharacterController>();
            body.height = 1.6f;
            body.radius = 0.3f;
            body.center = Vector3.up * 0.8f;
            CharacterActor3D actor = gameObject.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(character);
            gameObject.SetActive(true);
            Assert.That(actor.Actor.IsValid, Is.True);
            return actor;
        }

        private GameObject NewObject(string name, Vector3 position)
        {
            GameObject gameObject = new GameObject(name);
            SceneManager.MoveGameObjectToScene(gameObject, _room);
            gameObject.transform.position = position;
            return gameObject;
        }
    }
}
