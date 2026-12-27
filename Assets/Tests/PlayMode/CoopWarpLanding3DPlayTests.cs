using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class CoopWarpLanding3DPlayTests
    {
        private readonly CoopWarpLanding3D _landing = new();
        private readonly List<ScriptableObject> _assets = new();
        private Scene _previous;
        private Scene _room;
        private Scene _foreign;
        private Scene _foreignFloor;
        private CharacterActor3D _knight;
        private CharacterActor3D _anchor;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _previous = SceneManager.GetActiveScene();
            _room = SceneManager.CreateScene(nameof(CoopWarpLanding3DPlayTests), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_room);
            new GameObject("World").AddComponent<GameManager>();
            _knight = Actor("Knight", new Vector3(5f, 0f, 4f), CharacterFeature.Player);
            _anchor = Actor("Anchor", Vector3.zero, CharacterFeature.Companion);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_previous.isLoaded) { SceneManager.SetActiveScene(_previous); }
            if (_foreignFloor.isLoaded) { yield return SceneManager.UnloadSceneAsync(_foreignFloor); }
            if (_foreign.isLoaded) { yield return SceneManager.UnloadSceneAsync(_foreign); }
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [Test]
        public void Behind_UsesTheActualYawAndMovesOnlyTheKnight()
        {
            Floor();
            Vector3 anchorStart = _anchor.transform.position;
            Assert.IsTrue(GameManager.Spatial.TryGetSampled(_anchor.Actor, out ActorPose3D anchorBefore, out _, out _));
            _anchor.transform.rotation = Quaternion.Euler(0f, 55f, 0f);
            _knight.transform.rotation = Quaternion.Euler(0f, 120f, 0f);
            _knight.Body.center += Vector3.right * 0.13f;
            _knight.Motor.Simulate(Vector3.forward, false, 0.02f);
            Vector3 expectedFacing = _anchor.transform.forward;
            Assert.IsTrue(_landing.TryWarp(_knight, _anchor, behind: true));
            Vector3 expectedFeet = _anchor.Motor.FeetPosition - _anchor.transform.forward * 1.5f;
            Vector3 difference = _knight.Motor.FeetPosition - expectedFeet;
            Assert.That(Vector3.ProjectOnPlane(difference, Vector3.up).magnitude, Is.LessThan(0.015f));
            Assert.That(_knight.Motor.FeetPosition.y, Is.InRange(0f, 0.1f));
            Assert.Greater(Vector3.Dot(expectedFacing, _knight.Motor.Facing), .999f);
            Assert.AreEqual(Vector3.zero, _knight.Motor.Velocity);
            Assert.AreEqual(anchorStart, _anchor.transform.position);

            Assert.IsTrue(GameManager.Spatial.TryGetSampled(_knight.Actor, out ActorPose3D pose,
                out ActorMotion3D motion, out ActorBody3D body));
            Assert.AreEqual(_knight.Motor.FeetPosition, pose.feet);
            Assert.AreEqual(_knight.Body.transform.TransformPoint(_knight.Body.center), body.center);
            Assert.AreEqual(_knight.Motor.Velocity, motion.velocity);
            Assert.IsTrue(GameManager.Spatial.TryGetSampled(_anchor.Actor, out ActorPose3D anchorAfter, out _, out _));
            Assert.AreEqual(anchorBefore.yawRadians, anchorAfter.yawRadians);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Wall_StopsAtNearestFaceAndRestoresFullDistanceWhenOpened(bool behind)
        {
            Floor();
            Vector3 axis = behind ? Vector3.back : Vector3.right;
            Vector3 size = behind ? new Vector3(4f, 2f, .1f) : new Vector3(.1f, 2f, 4f);
            Box("Trigger", axis * .6f + Vector3.up, size).isTrigger = true;
            BoxCollider farWall = Box("Far wall", axis * 1.7f + Vector3.up, size);
            BoxCollider door = Box("Closed door", axis * 1.25f + Vector3.up, size);
            Assert.IsTrue(_landing.TryWarp(_knight, _anchor, behind));
            float distance = Vector3.Dot(_knight.Motor.FeetPosition, axis);
            Assert.That(distance, Is.InRange(.84f, .90f), "Leave room for the knight's radius before the door.");
            Assert.That(Vector3.Cross(_knight.Motor.FeetPosition, axis).magnitude, Is.LessThan(.1f));
            door.enabled = false;
            Assert.IsTrue(_landing.TryWarp(_knight, _anchor, behind));
            Assert.That(Vector3.Dot(_knight.Motor.FeetPosition, axis), Is.InRange(1.29f, 1.35f));
            farWall.enabled = false;
            Assert.IsTrue(_landing.TryWarp(_knight, _anchor, behind));
            Assert.That(Vector3.Dot(_knight.Motor.FeetPosition, axis), Is.EqualTo(1.5f).Within(.01f));
        }

        [Test]
        public void Wall_NoSpaceBehindTargetRejectsWithoutCrossing()
        {
            Floor();
            Box("Thin wall", Vector3.back * .75f + Vector3.up, new Vector3(4f, 2f, .18f));
            Vector3 start = _knight.transform.position;
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, true));
            Assert.AreEqual(start, _knight.transform.position);
        }

        [Test]
        public void Beside_UsesAnOpenNeighbourAndRechecksTheFloorAtExecution()
        {
            BoxCollider floor = Floor();
            Box("Occupied right side", new Vector3(1.5f, 1f, 0f), new Vector3(1f, 2f, 1f));
            Assert.IsTrue(_landing.TryFind(_knight, _anchor, behind: false, out Pose open));
            Assert.That(open.position.x, Is.LessThan(-1f));
            Vector3 start = _knight.transform.position;
            floor.enabled = false;
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, behind: false));
            Assert.AreEqual(start, _knight.transform.position);
            floor.enabled = true;
            Assert.IsTrue(_landing.TryWarp(_knight, _anchor, behind: false));
            Assert.That(Vector3.Distance(open.position, _knight.transform.position), Is.LessThan(0.01f));
            Assert.Greater(Vector3.Dot(_knight.Motor.Facing, Vector3.right), .999f);
        }

        [Test]
        public void Behind_RejectsMissingFloorNarrowLedgeSteepGroundAndOccupiedCapsule()
        {
            Vector3 start = _knight.transform.position;
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, true));
            Vector3 site = Vector3.back * 1.5f;
            BoxCollider ledge = Box("Narrow ledge", site + Vector3.down * 0.1f, new Vector3(0.08f, 0.2f, 1f));
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, true));
            ledge.enabled = false;
            BoxCollider ramp = Box("Steep ramp", site + Vector3.down * 0.05f, new Vector3(3f, 0.1f, 2f));
            ramp.transform.rotation = Quaternion.Euler(0f, 0f, 60f);
            _knight.Body.slopeLimit = 35f;
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, true));
            ramp.transform.rotation = Quaternion.Euler(0f, 0f, 15f);
            Assert.IsTrue(_landing.TryFind(_knight, _anchor, true, out _));
            ramp.enabled = false;
            BoxCollider floor = Floor();
            BoxCollider ceiling = Box("Low ceiling", site + Vector3.up * 1.2f, new Vector3(2f, 0.3f, 2f));
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, true));
            Assert.AreEqual(start, _knight.transform.position);
            ceiling.enabled = false;
            floor.isTrigger = true;
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, true));
            floor.isTrigger = false;
            Assert.IsTrue(_landing.TryWarp(_knight, _anchor, true));
        }

        [UnityTest]
        public IEnumerator Warp_RejectsForeignSceneAndMissingTargetOrDisabledBody()
        {
            Floor();
            Vector3 start = _knight.transform.position;
            _foreign = SceneManager.CreateScene("Foreign warp room", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.MoveGameObjectToScene(_anchor.gameObject, _foreign);
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, false));
            SceneManager.MoveGameObjectToScene(_anchor.gameObject, _room);
            _knight.Body.enabled = false;
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, false));
            _knight.Body.enabled = true;
            Object.Destroy(_anchor.gameObject);
            yield return null;
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, false));
            Assert.AreEqual(start, _knight.transform.position);
        }

        [Test]
        public void Warp_RejectsAnUnmanagedFloorOrTargetSharingTheSamePhysicsWorld()
        {
            _foreign = SceneManager.CreateScene("Warp actors");
            _foreignFloor = SceneManager.CreateScene("Unmanaged nearby geometry");
            Assert.AreEqual(_foreign.GetPhysicsScene(), _foreignFloor.GetPhysicsScene());
            SceneManager.MoveGameObjectToScene(_knight.gameObject, _foreign);
            SceneManager.MoveGameObjectToScene(_anchor.gameObject, _foreign);
            BoxCollider floor = Floor();
            SceneManager.MoveGameObjectToScene(floor.gameObject, _foreignFloor);
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, true));
            SceneManager.MoveGameObjectToScene(floor.gameObject, _foreign);
            Assert.IsTrue(_landing.TryFind(_knight, _anchor, true, out _));
            SceneManager.MoveGameObjectToScene(_anchor.gameObject, _foreignFloor);
            Assert.IsFalse(_landing.TryWarp(_knight, _anchor, true));
        }

        private CharacterActor3D Actor(string name, Vector3 position, CharacterFeature feature)
        {
            GameObject body = new GameObject(name);
            body.SetActive(false);
            body.transform.position = position + Vector3.up * 0.04f;
            CharacterController controller = body.AddComponent<CharacterController>();
            controller.height = 1.6f;
            controller.radius = 0.3f;
            controller.center = Vector3.up * 0.8f;
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            var info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Ally, feature);
            _assets.Add(info);
            actor.SetCharacterInfoForTest(info);
            body.SetActive(true);
            return actor;
        }

        private static BoxCollider Floor() => Box("Ground", Vector3.down * 0.25f, new Vector3(20f, 0.5f, 20f));

        private static BoxCollider Box(string name, Vector3 center, Vector3 size)
        {
            GameObject root = new GameObject(name);
            root.transform.position = center;
            BoxCollider collider = root.AddComponent<BoxCollider>();
            collider.size = size;
            return collider;
        }
    }
}
