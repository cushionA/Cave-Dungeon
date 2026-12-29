using System.Collections;
using System.Collections.Generic;
using System.Reflection;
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
        private readonly List<Scene> _additionalScenes = new List<Scene>();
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
            foreach (Scene scene in _additionalScenes)
            {
                if (scene.isLoaded) { yield return SceneManager.UnloadSceneAsync(scene); }
            }
            _additionalScenes.Clear();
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
        public IEnumerator LockCandidate_WhenTargetMovesBetweenSamples_UsesTheSharedCenterUntilSynced()
        {
            CharacterActor3D owner = CreateActor("Owner", Vector3.zero);
            CharacterActor3D target = CreateActor("Target", Vector3.forward * 2f, CharacterBelong.Enemy);
            ActorRef targetRef = target.Actor;
            MultiLockTargeting3D targeting = new MultiLockTargeting3D();
            AttackProfile3D shape = new AttackProfile3D
            {
                shape = AttackShape3D.Melee,
                targetLayers = 1 << target.gameObject.layer,
            };
            Assert.That(GameManager.Spatial.TryGetSampled(targetRef, out _, out _, out ActorBody3D initial), Is.True);

            target.transform.position += Vector3.right * 3f;
            Physics.SyncTransforms();
            Assert.That(TryPick(targetRef, out Vector3 previous), Is.True);
            Assert.That(previous, Is.EqualTo(initial.center).Using(Vector3EqualityComparer.Instance));

            long version = GameManager.Spatial.Version;
            ExpeditionSavePoint3D.PlaceKnight(target, target.transform.position, Quaternion.identity);
            Assert.That(TryPick(targetRef, out Vector3 current), Is.True);
            Assert.That(current, Is.EqualTo(initial.center + Vector3.right * 3f).Using(Vector3EqualityComparer.Instance));
            Assert.That(GameManager.Spatial.Version, Is.EqualTo(version));

            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            Assert.That(TryPick(targetRef, out _), Is.False);
            Assert.That(TryPick(target.Actor, out _), Is.True);
            yield return null;

            bool TryPick(ActorRef actor, out Vector3 center) => targeting.TryGetCandidate(owner, actor, shape,
                AttackTargetRelation.Hostile, 10f, requireSight: false, out center);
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
        public IEnumerator FixedStep_WhenSharedSimulationIsDisabled_UpdatesTheSpatialTable()
        {
            CharacterActor3D actor = CreateActor("Moves without shared simulation", Vector3.zero);
            GameManager.Instance.enabled = false;
            long version = GameManager.Spatial.Version;
            Vector3 destination = new Vector3(2f, 0f, 3f);
            actor.transform.position = destination;

            yield return new WaitForFixedUpdate();

            Assert.That(GameManager.Spatial.Version, Is.GreaterThan(version));
            Assert.That(GameManager.Spatial.TryGetSampled(actor.Actor, out ActorPose3D pose, out _, out _), Is.True);
            Assert.That(pose.feet, Is.EqualTo(destination).Using(Vector3EqualityComparer.Instance));
        }

        [UnityTest]
        public IEnumerator FixedStep_WhenManagerObjectIsInactive_RefreshesAndRemovesRowsForOtherScenes()
        {
            CharacterActor3D actor = CreateActor("Moves while manager is inactive", Vector3.zero);
            ActorRef identity = actor.Actor;
            GameManager manager = GameManager.Instance;
            CharacterSpatialTable spatial = GameManager.Spatial;
            manager.gameObject.SetActive(false);
            try
            {
                Vector3 destination = new Vector3(4f, 0f, 3f);
                actor.transform.position = destination;
                yield return new WaitForFixedUpdate();

                Assert.That(GameManager.TryGetTargetSpatial(identity, out ActorPose3D pose, out _, out _), Is.True);
                Assert.That(pose.feet, Is.EqualTo(destination).Using(Vector3EqualityComparer.Instance));

                yield return SceneManager.UnloadSceneAsync(_room);
                Assert.That(spatial.TryGetSlot(identity, out _), Is.False);
                Assert.That(GameManager.TryGetTargetSpatial(identity, out _, out _, out _), Is.False);
            }
            finally
            {
                manager.gameObject.SetActive(true);
            }
        }

        [UnityTest]
        public IEnumerator TargetSpatial_WhenActorDiesVanishesOrDisablesItsBody_RejectsIt()
        {
            CharacterActor3D actor = CreateActor("Target", Vector3.zero);
            ActorRef identity = actor.Actor;
            SoACharaDataDic data = GameManager.Data;
            Assert.That(GameManager.TryGetTargetSpatial(identity, out _, out _, out _), Is.True);

            int previousHp = data.GetVitals(identity.Hash).currentHp;
            data.GetResources(identity.Hash).currentHp = 0;
            Assert.That(GameManager.TryGetTargetSpatial(identity, out _, out _, out _), Is.False);
            data.GetResources(identity.Hash).currentHp = previousHp;

            data.GetFlags(identity.Hash).IsVanished = true;
            Assert.That(GameManager.TryGetTargetSpatial(identity, out _, out _, out _), Is.False);
            data.GetFlags(identity.Hash).IsVanished = false;

            actor.Body.enabled = false;
            GameManager.SampleCharacterSpatial(actor);
            Assert.That(GameManager.TryGetTargetSpatial(identity, out _, out _, out _), Is.False);
            actor.Body.enabled = true;
            GameManager.SampleCharacterSpatial(actor);
            Assert.That(GameManager.TryGetTargetSpatial(identity, out _, out _, out _), Is.True);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Guard_WhenStartedWithADirection_UpdatesFacingBeforeTheNextFixedStep()
        {
            CharacterActor3D actor = CreateActor("Directed guard", Vector3.zero);
            long version = GameManager.Spatial.Version;
            Assert.That(GameManager.Actions.TrySetGuarding(actor.Actor.Hash, true, out long id,
                direction3D: Vector2.right), Is.True);
            Assert.That(id, Is.Not.Zero);
            Assert.That(GameManager.Spatial.TryGetSampled(actor.Actor, out ActorPose3D pose, out _, out _), Is.True);
            Assert.That(pose.HorizontalForward, Is.EqualTo(Vector3.right).Using(Vector3EqualityComparer.Instance));
            Assert.That(GameManager.Spatial.Version, Is.EqualTo(version));
            yield return null;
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
            Assert.AreEqual(new Vector2(destination.x, destination.z), GameManager.Data.GetPlanarPosition(participant.Actor.Hash));
            Assert.AreEqual(new Vector2(previous.feet.x, previous.feet.z), GameManager.Data.GetPlanarPosition(other.Actor.Hash));
            Assert.That(spatial.Version, Is.EqualTo(before));

            yield return new WaitForFixedUpdate();

            Assert.That(spatial.Version, Is.GreaterThan(before));
            Assert.That(spatial.TryGetSampled(other.Actor, out otherPose, out _, out _), Is.True);
            Assert.That(otherPose.feet, Is.EqualTo(otherDestination).Using(Vector3EqualityComparer.Instance));
            Assert.AreEqual(new Vector2(otherPose.feet.x, otherPose.feet.z), GameManager.Data.GetPlanarPosition(other.Actor.Hash));
        }

        [UnityTest]
        public IEnumerator Capture_WhenTwoSceneSlotsAreNeeded_RetriesWithReclaimedSlot()
        {
            // アンロードを待つ間も、固定更新末尾の同期で古い番号を書き換えない。
            GameManager.Instance.enabled = false;
            Scene expired = SceneManager.CreateScene("Expired spatial scene");
            Scene scoutScene = SceneManager.CreateScene("New scout scene");
            Scene enemyScene = SceneManager.CreateScene("New enemy scene");
            _additionalScenes.Add(expired);
            _additionalScenes.Add(scoutScene);
            _additionalScenes.Add(enemyScene);
            Assert.That(scoutScene.GetPhysicsScene(), Is.EqualTo(enemyScene.GetPhysicsScene()));

            CharacterActor3D scout = CreateActor("Scout", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            Vector3 enemyPosition = Vector3.forward * 2f;
            CharacterActor3D enemy = CreateActor("Enemy", enemyPosition, CharacterBelong.Enemy);
            CharacterActor3D other = CreateActor("Nonparticipant", Vector3.right * 4f);
            CharacterSpatialTable spatial = GameManager.Spatial;
            SceneManager.MoveGameObjectToScene(scout.gameObject, scoutScene);
            SceneManager.MoveGameObjectToScene(enemy.gameObject, enemyScene);
            SceneManager.MoveGameObjectToScene(other.gameObject, expired);
            GameManager.SampleCharacterSpatial(other);
            Assert.That(spatial.TryGetSampled(other.Actor, out ActorPose3D expiredPose,
                out ActorMotion3D expiredMotion, out ActorBody3D expiredBody), Is.True);

            // 移動による自動登録の後、二つの移動先を空間表でまだ取得していない状態を作る。
            spatial.Scenes.Clear();
            Assert.That(spatial.Scenes.GetOrAdd(_room), Is.Not.Zero);
            byte expiredSlot = spatial.Scenes.GetOrAdd(expired);
            Assert.That(expiredSlot, Is.Not.Zero);
            SceneManager.MoveGameObjectToScene(other.gameObject, _room);
            yield return SceneManager.UnloadSceneAsync(expired);

            Assert.That(spatial.Scenes.Count, Is.EqualTo(2));
            Assert.That(spatial.Scenes.TryGetScene(expiredSlot, out _, out _), Is.False);
            // 非参加者の行にアンロード前の番号が残っている状態を作る。
            Assert.That(spatial.TryGetSlot(other.Actor, out int otherSlot), Is.True);
            ActorMotion3D staleMotion = new ActorMotion3D(expiredMotion.velocity, expiredSlot,
                expiredMotion.flags, expiredMotion.groundSurfaceId);
            spatial.Write(otherSlot, expiredPose, staleMotion, expiredBody);
            // 未使用の番号が1つだけ残っている状態を再現する。
            FieldInfo nextSlot = typeof(SceneSlots).GetField("_next", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(nextSlot, Is.Not.Null);
            nextSlot.SetValue(spatial.Scenes, (int)byte.MaxValue);

            EncounterObservation3D observation = new EncounterObservation3D();
            observation.Capture(new[] { scout.Actor, enemy.Actor }, 6f, 0, scoutScene, scout.Actor);

            Assert.That(observation.CanSee(scout.Actor, enemy.Actor), Is.True);
            Assert.That(observation.TryChooseSighting(scout.Actor, enemy.Actor, out EncounterSighting3D report), Is.True);
            Assert.That(report.Observer, Is.EqualTo(scout.Actor));
            Assert.That(report.World, Is.EqualTo(enemyScene.GetPhysicsScene()));
            Assert.That(report.Position, Is.EqualTo(enemyPosition).Using(Vector3EqualityComparer.Instance));
            Assert.That(spatial.TryGetSampled(scout.Actor, out _, out ActorMotion3D scoutMotion, out _), Is.True);
            Assert.That(spatial.TryGetSampled(enemy.Actor, out _, out ActorMotion3D enemyMotion, out _), Is.True);
            Assert.That(scoutMotion.sceneSlot, Is.Not.EqualTo(enemyMotion.sceneSlot));
            Assert.That(new[] { scoutMotion.sceneSlot, enemyMotion.sceneSlot }, Does.Contain(expiredSlot));
            Assert.That(spatial.Scenes.TryGetScene(scoutMotion.sceneSlot, out Scene observedScout, out _), Is.True);
            Assert.That(observedScout, Is.EqualTo(scoutScene));
            Assert.That(spatial.Scenes.TryGetScene(enemyMotion.sceneSlot, out Scene observedEnemy, out _), Is.True);
            Assert.That(observedEnemy, Is.EqualTo(enemyScene));
            Assert.That(spatial.TryGetSampled(other.Actor, out _, out ActorMotion3D afterOther, out _), Is.True);
            Assert.That(spatial.Scenes.TryGetScene(afterOther.sceneSlot, out Scene observedOther, out _), Is.True);
            Assert.That(observedOther, Is.EqualTo(_room), "回収した番号が非参加者の古い行に残らない");

            long version = spatial.Version;
            observation.Capture(new[] { scout.Actor, enemy.Actor }, 6f, 0, scoutScene, scout.Actor);
            Assert.That(observation.CanSee(scout.Actor, enemy.Actor), Is.True);
            Assert.That(spatial.Version, Is.EqualTo(version), "空きがなくても既存の番号だけを使う観測では全行同期しない");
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

        private CharacterActor3D CreateActor(string name, Vector3 position, CharacterBelong belong = CharacterBelong.Ally,
            CharacterFeature feature = CharacterFeature.Minion)
        {
            CharacterInfo character = TestSceneHelper.CreateTestCharacterInfo(belong, feature);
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
