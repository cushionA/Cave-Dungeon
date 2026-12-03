using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed class EncounterObservation3DPlayTests
    {
        private readonly List<CharacterInfo> _characters = new List<CharacterInfo>();
        private readonly List<Scene> _additionalScenes = new List<Scene>();
        private readonly EncounterObservation3D _observation = new EncounterObservation3D();
        private Scene _room;
        private Scene _otherRoom;

        [UnitySetUp]
        public IEnumerator CreateRooms()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            CreateSceneParameters parameters = new CreateSceneParameters(LocalPhysicsMode.Physics3D);
            _room = SceneManager.CreateScene("EncounterObservationRoom", parameters);
            _otherRoom = SceneManager.CreateScene("EncounterObservationOtherRoom", parameters);
        }

        [UnityTearDown]
        public IEnumerator UnloadRooms()
        {
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            if (_otherRoom.isLoaded) { yield return SceneManager.UnloadSceneAsync(_otherRoom); }
            foreach (Scene scene in _additionalScenes)
            {
                if (scene.isLoaded) { yield return SceneManager.UnloadSceneAsync(scene); }
            }
            _additionalScenes.Clear();
            foreach (CharacterInfo character in _characters) { Object.Destroy(character); }
            _characters.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator Capture_WhenRoomIsOccluded_ReportsOnlyReachableOpponentsToEachFaction()
        {
            CharacterActor3D ally = CreateActor(_room, "Ally observer", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D open = CreateActor(_room, "Visible enemy", new Vector3(0f, 0f, 3f), CharacterBelong.Enemy);
            CharacterActor3D hidden = CreateActor(_room, "Covered enemy", new Vector3(0f, 0f, -3f), CharacterBelong.Enemy);
            CharacterActor3D above = CreateActor(_room, "Enemy above range", new Vector3(0f, 6f, 0f), CharacterBelong.Enemy);
            CharacterActor3D neutral = CreateActor(_room, "Neutral actor", new Vector3(1f, 0f, 0f), CharacterBelong.Neutral);
            CharacterActor3D unlisted = CreateActor(_room, "Unlisted enemy", new Vector3(1f, 0f, 2f), CharacterBelong.Enemy);
            CharacterActor3D remote = CreateActor(_otherRoom, "Enemy in another world", Vector3.forward, CharacterBelong.Enemy);
            CreateWall(new Vector3(0f, 0.8f, -1.5f));
            CreateWall(new Vector3(0f, 0.8f, 1.5f)).isTrigger = true;

            ActorRef[] participants = { ally.Actor, open.Actor, hidden.Actor, above.Actor, neutral.Actor, remote.Actor };
            _observation.Capture(participants, 4f, LayerMask.GetMask("Ground"));

            EncounterSighting3D allyReport = _observation.SightingsFor(CharacterBelong.Ally).Single();
            Assert.That(allyReport.Observer, Is.EqualTo(ally.Actor));
            Assert.That(allyReport.Target, Is.EqualTo(open.Actor));
            Assert.That(allyReport.Position, Is.EqualTo(open.Motor.FeetPosition));
            EncounterSighting3D enemyReport = _observation.SightingsFor(CharacterBelong.Enemy).Single();
            Assert.That(enemyReport.Observer, Is.EqualTo(open.Actor));
            Assert.That(enemyReport.Target, Is.EqualTo(ally.Actor));
            Assert.That(_observation.SightingsFor(CharacterBelong.Neutral), Is.Empty);
            Assert.That(_observation.CanSee(ally.Actor, open.Actor), Is.True);
            Assert.That(_observation.CanSee(ally.Actor, hidden.Actor), Is.False);
            Assert.That(_observation.CanSee(ally.Actor, above.Actor), Is.False);
            Assert.That(_observation.CanSee(ally.Actor, unlisted.Actor), Is.False);
            Assert.That(_observation.CanSee(ally.Actor, remote.Actor), Is.False);
            yield return null;
        }

        [UnityTest, Performance, Category("AITerrainProfile")]
        public IEnumerator ProfileNativeSight_FourObserversAndEightTargets()
        {
            yield return ProfileNativeSight(4, 8);
        }

        [UnityTest, Performance, Category("AITerrainProfile")]
        public IEnumerator ProfileNativeSight_SixteenObserversAndThirtyTwoTargets()
        {
            yield return ProfileNativeSight(16, 32);
        }

        private IEnumerator ProfileNativeSight(int observerCount, int targetCount)
        {
            const float sightRange = 48f;
            ActorRef[] participants = new ActorRef[observerCount + targetCount];
            CharacterActor3D[] observers = new CharacterActor3D[observerCount];
            CharacterActor3D[] targets = new CharacterActor3D[targetCount];
            EncounterSighting3D[] chosen = new EncounterSighting3D[observerCount];
            EncounterSighting3D[] enemyChoices = new EncounterSighting3D[targetCount];
            LayerMask obstruction = LayerMask.GetMask("Ground");
            for (int i = 0; i < observerCount; i++)
            {
                float x = Mathf.Lerp(-18f, 18f, (float)i / (observerCount - 1));
                observers[i] = CreateActor(_room, $"Observer {i}", new Vector3(x, 0f, -2f), CharacterBelong.Ally);
                participants[i] = observers[i].Actor;
            }
            for (int i = 0; i < targetCount; i++)
            {
                float x = Mathf.Lerp(-18f, 18f, (float)i / (targetCount - 1));
                targets[i] = CreateActor(_room, $"Target {i}", new Vector3(x, 0f, 2f), CharacterBelong.Enemy);
                participants[observerCount + i] = targets[i].Actor;
            }
            BoxCollider wall = CreateWall(new Vector3(0f, 0.8f, 0f));
            wall.size = new Vector3(40f, 2f, 0.3f);

            GameObject floorObject = NewObject(_room, "Target support", new Vector3(0f, -0.25f, 2f));
            floorObject.layer = LayerMask.NameToLayer("Ground");
            BoxCollider floor = floorObject.AddComponent<BoxCollider>();
            floor.size = new Vector3(40f, 0.5f, 2f);
            Physics.SyncTransforms();
            for (int step = 0; step < 12 && targets.Any(target => target.Motor.Ground.Surface != floor); step++)
            {
                foreach (CharacterActor3D target in targets)
                {
                    target.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                }
                yield return new WaitForFixedUpdate();
            }
            Assert.That(targets.All(target => target.Motor.Ground.Surface == floor), Is.True);
            PhysicsScene world = _room.GetPhysicsScene();

            foreach (bool covered in new[] { false, true })
            {
                wall.enabled = covered;
                string suffix = covered ? "Covered" : "Open";
                MeasureSamples(Capture, "Native3D.Capture." + suffix);

                long tick = _observation.Tick;
                MeasureSelections(suffix);
                Assert.That(_observation.Tick, Is.EqualTo(tick));
                int expectedPerFaction = covered ? 0 : observerCount * targetCount;
                Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Has.Count.EqualTo(expectedPerFaction));
                Assert.That(_observation.SightingsFor(CharacterBelong.Enemy), Has.Count.EqualTo(expectedPerFaction));
                for (int i = 0; i < observerCount; i++)
                {
                    if (covered)
                    {
                        Assert.That(chosen[i].Target.IsValid, Is.False);
                        continue;
                    }
                    Assert.That(chosen[i].Observer, Is.EqualTo(observers[i].Actor));
                    Assert.That(chosen[i].ObservationTick, Is.EqualTo(tick));
                    Assert.That(_observation.CanSee(observers[i].Actor, chosen[i].Target), Is.True);
                    Vector3 feet = observers[i].Motor.FeetPosition;
                    float nearest = targets.Min(target => (target.Motor.FeetPosition - feet).sqrMagnitude);
                    Assert.That((chosen[i].Position - feet).sqrMagnitude, Is.EqualTo(nearest).Within(0.001f));
                }
            }

            // 左半分の受信者だけが最寄りの敵を直接見失う。右端の味方からは左端の敵も見える。
            wall.transform.position = new Vector3(-10.5f, 0.8f, 0f);
            wall.size = new Vector3(20f, 2f, 0.04f);
            MeasureSamples(Capture, "Native3D.Capture.Mixed");
            long mixedTick = _observation.Tick;
            MeasureSelections("Mixed");
            Assert.That(_observation.Tick, Is.EqualTo(mixedTick));
            for (int i = 0; i < observers.Length; i++)
            {
                ActorRef recipient = observers[i].Actor;
                Vector3 feet = observers[i].Motor.FeetPosition;
                EncounterSighting3D sighting = chosen[i];
                CharacterActor3D nearest = targets.OrderBy(target => (target.Motor.FeetPosition - feet).sqrMagnitude).First();
                bool direct = i >= observers.Length / 2;
                Assert.That(sighting.Target, Is.EqualTo(nearest.Actor), $"Recipient {i} must retain its nearest target through direct sight or a report.");
                Assert.That(sighting.ObservationTick, Is.EqualTo(mixedTick));
                Assert.That(sighting.Position, Is.EqualTo(nearest.Motor.FeetPosition));
                Assert.That(sighting.World, Is.EqualTo(world));
                Assert.That(sighting.GroundSurface, Is.SameAs(floor));
                Assert.That(sighting.Observer == recipient, Is.EqualTo(direct));
                Assert.That(_observation.CanSee(sighting.Observer, sighting.Target), Is.True);
                // 攻撃を許可する受信者本人の目撃は、味方の報告では追加されない。
                Assert.That(_observation.CanSee(recipient, sighting.Target), Is.EqualTo(direct));
            }

            void Capture() => _observation.Capture(participants, sightRange, obstruction, _room);

            void MeasureSelections(string suffix)
            {
                MeasureSamples(() => Choose(0, chosen), "Native3D.SharedTargetSelection." + suffix);
                MeasureSamples(() => Choose(observerCount, enemyChoices), "Native3D.EnemyTargetSelection." + suffix);
                CheckAgainstReports(observers, chosen, CharacterBelong.Ally);
                CheckAgainstReports(targets, enemyChoices, CharacterBelong.Enemy);
            }

            void Choose(int offset, EncounterSighting3D[] results)
            {
                for (int i = 0; i < results.Length; i++)
                {
                    _observation.TryChooseSighting(participants[offset + i], default, out results[i]);
                }
            }

            void CheckAgainstReports(CharacterActor3D[] recipients, EncounterSighting3D[] results, CharacterBelong faction)
            {
                IReadOnlyList<EncounterSighting3D> sightings = _observation.SightingsFor(faction);
                for (int i = 0; i < recipients.Length; i++)
                {
                    ActorRef recipient = recipients[i].Actor;
                    Vector3 feet = recipients[i].Motor.FeetPosition;
                    EncounterSighting3D expected = default;
                    float nearest = float.PositiveInfinity;
                    foreach (EncounterSighting3D sighting in sightings)
                    {
                        float distance = (sighting.Position - feet).sqrMagnitude;
                        bool directReport = sighting.Target == expected.Target && sighting.Observer == recipient;
                        if (distance >= nearest && !directReport) { continue; }
                        expected = sighting;
                        nearest = distance;
                    }
                    Assert.That(results[i], Is.EqualTo(expected));
                }
            }
        }

        private static void MeasureSamples(Action action, string name) =>
            Measure.Method(action).SampleGroup(name).WarmupCount(3).MeasurementCount(12).IterationsPerMeasurement(64).GC().Run();

        [UnityTest]
        public IEnumerator Capture_WhenAdditiveScenesSharePhysics_SeparatesTheirSightings()
        {
            Scene first = SceneManager.CreateScene("FirstAdditiveEncounter");
            Scene second = SceneManager.CreateScene("SecondAdditiveEncounter");
            _additionalScenes.Add(first);
            _additionalScenes.Add(second);
            ActorRef observer = CreateActor(first, "Observer", Vector3.zero, CharacterBelong.Ally).Actor;
            ActorRef local = CreateActor(first, "Local enemy", Vector3.forward, CharacterBelong.Enemy).Actor;
            ActorRef reporter = CreateActor(second, "Remote ally", Vector3.zero, CharacterBelong.Ally).Actor;
            ActorRef remote = CreateActor(second, "Remote enemy", Vector3.right, CharacterBelong.Enemy).Actor;
            Assert.That(first.GetPhysicsScene(), Is.EqualTo(second.GetPhysicsScene()));

            _observation.Capture(new[] { observer, local, reporter, remote }, 4f, LayerMask.GetMask("Ground"));

            Assert.That(_observation.CanSee(observer, local), Is.True);
            Assert.That(_observation.CanSee(reporter, remote), Is.True);
            Assert.That(_observation.CanSee(observer, remote), Is.False);
            Assert.That(_observation.TryChooseSighting(observer, remote, out _), Is.False);
            Assert.That(_observation.TryChooseSighting(reporter, local, out _), Is.False);

            ActorRef otherWorld = CreateActor(_otherRoom, "Enemy in another physics world", Vector3.right, CharacterBelong.Enemy).Actor;
            _observation.Capture(new[] { observer, local, reporter, remote, otherWorld }, 4f, LayerMask.GetMask("Ground"), first);

            Assert.That(_observation.CanSee(observer, remote), Is.True);
            Assert.That(_observation.CanSee(observer, otherWorld), Is.False);
            Assert.That(_observation.TryChooseSighting(observer, otherWorld, out _), Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator TryChooseSighting_WhenRecipientMovesOrLosesSight_UsesOnlyCapturedFacts()
        {
            CharacterActor3D first = CreateActor(_room, "First ally", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D second = CreateActor(_room, "Second ally", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D near = CreateActor(_room, "Raised enemy", new Vector3(0f, 1f, 2f), CharacterBelong.Enemy);
            CharacterActor3D far = CreateActor(_room, "Far enemy", new Vector3(0f, 0f, 4f), CharacterBelong.Enemy);
            ActorRef unlisted = CreateActor(_room, "Unlisted ally", Vector3.right, CharacterBelong.Ally).Actor;
            ActorRef[] participants = { first.Actor, second.Actor, near.Actor, far.Actor };
            int obstacles = LayerMask.GetMask("Ground");
            _observation.Capture(participants, 5f, obstacles);
            ActorRef firstReporter = _observation.SightingsFor(CharacterBelong.Ally).First().Observer;
            CharacterActor3D recipient = firstReporter == first.Actor ? second : first;
            long tick = _observation.Tick;
            Vector3 capturedPosition = near.Motor.FeetPosition;

            recipient.transform.position = new Vector3(0f, 0f, 8f);
            near.transform.position = new Vector3(0f, 1f, 2.5f);
            Assert.That(_observation.TryChooseSighting(recipient.Actor, default, out EncounterSighting3D sighting), Is.True);
            Assert.That(sighting.Target, Is.EqualTo(near.Actor));
            Assert.That(sighting.Observer, Is.EqualTo(recipient.Actor));
            Assert.That(sighting.ObservationTick, Is.EqualTo(tick));
            Assert.That(sighting.Position, Is.EqualTo(capturedPosition));
            Assert.That(_observation.TryChooseSighting(unlisted, default, out _), Is.False);

            _observation.Capture(participants, 5f, obstacles);
            Assert.That(_observation.TryChooseSighting(recipient.Actor, near.Actor, out EncounterSighting3D report), Is.True);
            Assert.That(report.Observer, Is.EqualTo(firstReporter));
            Assert.That(report.ObservationTick, Is.EqualTo(_observation.Tick));
            Assert.That(_observation.CanSee(recipient.Actor, near.Actor), Is.False);

            _observation.Capture(new[] { recipient.Actor, near.Actor, far.Actor }, 5f, obstacles);
            Assert.That(_observation.TryChooseSighting(recipient.Actor, near.Actor, out _), Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Capture_ReportsDistinctSupportsUntilTheFloorOrSightIsLost()
        {
            BoxCollider lowerFloor = NewObject(_room, "Lower floor", new Vector3(0f, -0.25f, 2f)).AddComponent<BoxCollider>();
            BoxCollider upperFloor = NewObject(_room, "Upper floor", new Vector3(0f, 1.75f, 2f)).AddComponent<BoxCollider>();
            lowerFloor.size = upperFloor.size = new Vector3(1.6f, 0.5f, 1.6f);
            CharacterActor3D lower = CreateActor(_room, "Lower target", new Vector3(0f, 0.04f, 2f), CharacterBelong.Enemy);
            CharacterActor3D upper = CreateActor(_room, "Upper target", new Vector3(0f, 2.04f, 2f), CharacterBelong.Enemy);
            ActorRef observer = CreateActor(_room, "Observer", new Vector3(0f, 0f, -2f), CharacterBelong.Ally).Actor;
            ActorRef scout = CreateActor(_room, "Scout", new Vector3(2f, 0f, 2f), CharacterBelong.Ally).Actor;
            BoxCollider wall = CreateWall(new Vector3(0f, 1.5f, 0f));
            wall.size = new Vector3(1.5f, 3f, 0.3f);
            wall.enabled = false;
            ActorRef[] participants = { observer, scout, lower.Actor, upper.Actor };
            LayerMask obstacles = LayerMask.GetMask("Ground");
            PhysicsScene world = _room.GetPhysicsScene();
            Physics.SyncTransforms();
            for (int step = 0; step < 12 && (lower.Motor.Ground.Surface != lowerFloor || upper.Motor.Ground.Surface != upperFloor); step++)
            {
                lower.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                upper.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(lower.Motor.Ground.Surface, Is.EqualTo(lowerFloor));
            Assert.That(upper.Motor.Ground.Surface, Is.EqualTo(upperFloor));

            _observation.Capture(participants, 8f, obstacles);
            Assert.That(_observation.TryChooseSighting(observer, lower.Actor, out EncounterSighting3D lowerSight), Is.True);
            Assert.That(_observation.TryChooseSighting(observer, upper.Actor, out EncounterSighting3D upperSight), Is.True);
            Assert.That(lowerSight.Observer, Is.EqualTo(observer));
            Assert.That(upperSight.Observer, Is.EqualTo(observer));
            Assert.That(upperSight.Position.x, Is.EqualTo(lowerSight.Position.x));
            Assert.That(upperSight.Position.z, Is.EqualTo(lowerSight.Position.z));
            Assert.That(upperSight.Position.y - lowerSight.Position.y, Is.GreaterThan(1.9f));
            Assert.That(lowerSight.GroundSurface, Is.EqualTo(lowerFloor));
            Assert.That(upperSight.GroundSurface, Is.EqualTo(upperFloor));
            Assert.That(lowerSight.World, Is.EqualTo(world));
            Assert.That(upperSight.World, Is.EqualTo(world));

            wall.enabled = true;
            _observation.Capture(participants, 8f, obstacles);
            Assert.That(_observation.TryChooseSighting(observer, upper.Actor, out EncounterSighting3D report), Is.True);
            Assert.That(report.Observer, Is.EqualTo(scout));
            Assert.That(report.ObservationTick, Is.EqualTo(_observation.Tick).And.GreaterThan(upperSight.ObservationTick));
            Assert.That(report.Position, Is.EqualTo(upperSight.Position));
            Assert.That(report.World, Is.EqualTo(world));
            Assert.That(report.GroundSurface, Is.EqualTo(upperFloor));

            upperFloor.enabled = false;
            Assert.That(upper.Motor.Ground.Surface, Is.EqualTo(upperFloor));
            _observation.Capture(participants, 8f, obstacles);
            Assert.That(_observation.TryChooseSighting(observer, upper.Actor, out EncounterSighting3D unsupported), Is.True);
            Assert.That(unsupported.GroundSurface, Is.Null);
            Assert.That(_observation.TryChooseSighting(observer, lower.Actor, out EncounterSighting3D supported), Is.True);
            Assert.That(supported.GroundSurface, Is.EqualTo(lowerFloor));
            Assert.That(report.GroundSurface, Is.EqualTo(upperFloor));

            _observation.Capture(new[] { observer, lower.Actor, upper.Actor }, 8f, obstacles);
            Assert.That(_observation.TryChooseSighting(observer, upper.Actor, out _), Is.False);
        }

        [UnityTest]
        public IEnumerator Capture_WhenTerrainMovesOrTargetReusesItsHash_RebuildsCurrentSightings()
        {
            CharacterActor3D ally = CreateActor(_room, "Observer", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D enemy = CreateActor(_room, "Recycled target", new Vector3(0f, 0f, 3f), CharacterBelong.Enemy);
            ActorRef original = enemy.Actor;
            BoxCollider wall = CreateWall(new Vector3(5f, 0.8f, 1.5f));
            LayerMask obstacles = LayerMask.GetMask("Ground");
            ActorRef[] participants = { ally.Actor, original };
            _observation.Capture(participants, 5f, obstacles);
            Assert.That(_observation.CanSee(ally.Actor, original), Is.True);

            wall.transform.position = new Vector3(0f, 0.8f, 1.5f);
            _observation.Capture(participants, 5f, obstacles);
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Is.Empty);

            wall.transform.position = new Vector3(5f, 0.8f, 1.5f);
            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            ActorRef replacement = enemy.Actor;
            Assert.That(replacement.Hash, Is.EqualTo(original.Hash));
            Assert.That(replacement, Is.Not.EqualTo(original));

            _observation.Capture(participants, 5f, obstacles);
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Is.Empty);
            participants[1] = replacement;
            _observation.Capture(participants, 5f, obstacles);
            Assert.That(_observation.CanSee(ally.Actor, original), Is.False);
            Assert.That(_observation.CanSee(ally.Actor, replacement), Is.True);

            GameManager.Data.GetFlags(replacement.Hash).IsVanished = true;
            _observation.Capture(participants, 5f, obstacles);
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Is.Empty);
            GameManager.Data.GetFlags(replacement.Hash).IsVanished = false;
            GameManager.Data.GetVitals(replacement.Hash).currentHp = 0;
            _observation.Capture(participants, 5f, obstacles);
            Assert.That(_observation.SightingsFor(CharacterBelong.Enemy), Is.Empty);
            Assert.That(_observation.CanSee(ally.Actor, replacement), Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Capture_WhenParticipantsAreReorderedOrDuplicated_ProducesStableReports()
        {
            ActorRef a = CreateActor(_room, "Ally A", Vector3.left, CharacterBelong.Ally).Actor;
            ActorRef b = CreateActor(_room, "Ally B", Vector3.right, CharacterBelong.Ally).Actor;
            ActorRef c = CreateActor(_room, "Enemy A", Vector3.forward, CharacterBelong.Enemy).Actor;
            ActorRef d = CreateActor(_room, "Enemy B", Vector3.back, CharacterBelong.Enemy).Actor;
            _observation.Capture(new[] { b, d, a, b, c, c }, 4f, Physics.DefaultRaycastLayers);
            (ActorRef observer, ActorRef target)[] allyPairs = GetPairs(CharacterBelong.Ally);
            (ActorRef observer, ActorRef target)[] enemyPairs = GetPairs(CharacterBelong.Enemy);
            Assert.That(allyPairs, Has.Length.EqualTo(4));
            Assert.That(enemyPairs, Has.Length.EqualTo(4));

            _observation.Capture(new[] { c, a, d, b }, 4f, Physics.DefaultRaycastLayers);
            Assert.That(GetPairs(CharacterBelong.Ally), Is.EqualTo(allyPairs));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.EqualTo(enemyPairs));
            foreach (ActorRef recipient in new[] { a, b })
            {
                Assert.That(_observation.TryChooseSighting(recipient, default, out EncounterSighting3D tied), Is.True);
                Assert.That((tied.Target, tied.Observer), Is.EqualTo((allyPairs[0].target, recipient)));
            }
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally | CharacterBelong.Enemy), Is.Empty);
            yield return null;
        }

        private (ActorRef observer, ActorRef target)[] GetPairs(CharacterBelong faction) => _observation.SightingsFor(faction)
            .Select(sighting => (sighting.Observer, sighting.Target)).ToArray();

        private CharacterActor3D CreateActor(Scene scene, string name, Vector3 position, CharacterBelong faction)
        {
            CharacterInfo character = TestSceneHelper.CreateTestCharacterInfo(faction, CharacterFeature.Minion);
            _characters.Add(character);
            GameObject gameObject = NewObject(scene, name, position);
            gameObject.SetActive(false);
            gameObject.layer = LayerMask.NameToLayer(faction == CharacterBelong.Ally ? "Player" : "Enemy");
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

        private BoxCollider CreateWall(Vector3 position)
        {
            GameObject wall = NewObject(_room, "Wall", position);
            wall.layer = LayerMask.NameToLayer("Ground");
            BoxCollider collider = wall.AddComponent<BoxCollider>();
            collider.size = new Vector3(3f, 2f, 0.3f);
            return collider;
        }

        private static GameObject NewObject(Scene scene, string name, Vector3 position)
        {
            GameObject gameObject = new GameObject(name);
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            gameObject.transform.position = position;
            return gameObject;
        }
    }
}
