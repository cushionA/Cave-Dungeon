using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using Unity.Profiling;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;
using Object = UnityEngine.Object;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Game.Tests.PlayMode
{
    public sealed class EncounterObservation3DPlayTests
    {
        private const int k_StageWarmupBatches = 3;
        private const int k_StageMeasuredBatches = 12;
        private const int k_CapturesPerBatch = 64;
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
        public IEnumerator Capture_WhenOpponentsAreUnreported_OpenAndCoveredActorsStayUnknown()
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

            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Is.Empty);
            Assert.That(_observation.SightingsFor(CharacterBelong.Enemy), Is.Empty);
            Assert.That(_observation.SightingsFor(CharacterBelong.Neutral), Is.Empty);
            foreach (ActorRef target in new[] { open.Actor, hidden.Actor, above.Actor, neutral.Actor, remote.Actor, unlisted.Actor })
            {
                Assert.That(_observation.CanSee(ally.Actor, target), Is.False);
                Assert.That(_observation.TryChooseSighting(ally.Actor, target, out _), Is.False);
            }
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

        [Test, Performance, Category("AITerrainProfile")]
        public void ProfileCaptureStages_WhenTwoFactionsAreDenseOrSpread_MeasuresDirectedSight()
        {
            const int groups = 16;
            const int enemiesPerGroup = 2;
            const float sightRange = 48f;
            LayerMask obstructions = LayerMask.GetMask("Ground");
            CharacterActor3D[] actors = new CharacterActor3D[groups * (1 + enemiesPerGroup)];
            for (int i = 0; i < actors.Length; i++)
            {
                CharacterBelong faction = i < groups ? CharacterBelong.Ally : CharacterBelong.Enemy;
                actors[i] = CreateActor(_room, $"Capture participant {i}", Vector3.zero, faction);
            }
            ActorRef[] participants = actors.Select(actor => actor.Actor).ToArray();
            Assert.That(GameManager.Spatial.Count, Is.EqualTo(participants.Length));

            long beforeCalibration = GC.GetAllocatedBytesForCurrentThread();
            byte[] calibration = new byte[4096];
            bool canReadAllocationBytes = GC.GetAllocatedBytesForCurrentThread() - beforeCalibration >= calibration.Length;
            GC.KeepAlive(calibration);

            foreach (bool dense in new[] { true, false })
            {
                float spacing = dense ? 2f : 64f;
                for (int i = 0; i < groups; i++)
                {
                    float x = i * spacing;
                    actors[i].transform.position = new Vector3(x, 0f, -2f);
                    int firstEnemy = groups + enemiesPerGroup * i;
                    actors[firstEnemy].transform.position = new Vector3(x - 0.5f, 0f, 2f);
                    actors[firstEnemy + 1].transform.position = new Vector3(x + 0.5f, 0f, 2f);
                }

                _observation.Capture(participants, sightRange, obstructions, _room);
                (ActorRef observer, ActorRef target)[] allyReports = GetPairs(CharacterBelong.Ally);
                (ActorRef observer, ActorRef target)[] enemyReports = GetPairs(CharacterBelong.Enemy);
                EncounterObservation3D.CaptureMeasurements counts = _observation.CaptureMeasured(participants, sightRange, obstructions, _room);
                Assert.That(counts.DistanceChecks, Is.Zero);
                Assert.That(counts.Raycasts, Is.Zero);
                Assert.That(allyReports, Is.Empty);
                Assert.That(enemyReports, Is.Empty);
                Assert.That(GetPairs(CharacterBelong.Ally), Is.Empty);
                Assert.That(GetPairs(CharacterBelong.Enemy), Is.Empty);
                Assert.That(_observation.TryChooseSighting(participants[0], default, out _), Is.False);
                Assert.That(_observation.CanSee(participants[0], participants[groups]), Is.False);
                MeasureCaptureStages(dense ? "Dense" : "Spread", participants, sightRange, obstructions, canReadAllocationBytes);
            }

            const float outOfRange = 0.25f;
            EncounterObservation3D.CaptureMeasurements rejected = _observation.CaptureMeasured(participants, outOfRange, obstructions, _room);
            Assert.That(rejected.DistanceChecks, Is.Zero);
            Assert.That(rejected.Raycasts, Is.Zero);
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Is.Empty);
            Assert.That(_observation.SightingsFor(CharacterBelong.Enemy), Is.Empty);
            SampleGroup group = new SampleGroup("Native3D.Stages.SpreadOutOfRange.PairLoop", SampleUnit.Microsecond);
            for (int batch = -k_StageWarmupBatches; batch < k_StageMeasuredBatches; batch++)
            {
                long ticks = 0;
                for (int i = 0; i < k_CapturesPerBatch; i++)
                {
                    ticks += _observation.CaptureMeasured(participants, outOfRange, obstructions, _room).PairLoopTicks;
                }
                if (batch >= 0) { Measure.Custom(group, ticks * (1_000_000d / Stopwatch.Frequency / k_CapturesPerBatch)); }
            }
        }

        private void MeasureCaptureStages(string layout, ActorRef[] participants, float sightRange, LayerMask obstructions,
            bool canReadAllocationBytes)
        {
            const int clockPairs = 1024;
            double toMicroseconds = 1_000_000d / Stopwatch.Frequency / k_CapturesPerBatch;
            string prefix = "Native3D.Stages." + layout + ".";
            for (int batch = -k_StageWarmupBatches; batch < k_StageMeasuredBatches; batch++)
            {
                long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < k_CapturesPerBatch; i++)
                {
                    _observation.Capture(participants, sightRange, obstructions, _room);
                }
                long normalTicks = Stopwatch.GetTimestamp() - start;
                long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

                long syncTicks = 0, spatialTicks = 0, pairsTicks = 0, rayTicks = 0;
                int distanceChecks = 0, rays = 0;
                start = Stopwatch.GetTimestamp();
                for (int i = 0; i < k_CapturesPerBatch; i++)
                {
                    EncounterObservation3D.CaptureMeasurements sample = _observation.CaptureMeasured(participants, sightRange, obstructions, _room);
                    syncTicks += sample.SyncTicks;
                    spatialTicks += sample.SpatialTicks;
                    pairsTicks += sample.PairLoopTicks;
                    rayTicks += sample.RaycastTicks;
                    distanceChecks += sample.DistanceChecks;
                    rays += sample.Raycasts;
                }
                long measuredTicks = Stopwatch.GetTimestamp() - start;

                long emptyTicks = 0;
                for (int i = 0; i < clockPairs; i++)
                {
                    long tick = Stopwatch.GetTimestamp();
                    emptyTicks += Stopwatch.GetTimestamp() - tick;
                }
                if (batch < 0) { continue; }

                Record("Capture", SampleUnit.Microsecond, normalTicks * toMicroseconds);
                if (canReadAllocationBytes) { Record("CaptureBytes", SampleUnit.Byte, (double)allocatedBytes / k_CapturesPerBatch); }
                Record("MeasuredCapture", SampleUnit.Microsecond, measuredTicks * toMicroseconds);
                Record("SyncTransforms", SampleUnit.Microsecond, syncTicks * toMicroseconds);
                Record("SampleSpatial", SampleUnit.Microsecond, spatialTicks * toMicroseconds);
                Record("PairLoopIncludingRays", SampleUnit.Microsecond, pairsTicks * toMicroseconds);
                Record("RaycastsTotal", SampleUnit.Microsecond, rayTicks * toMicroseconds);
                Record("DistanceCheckCount", SampleUnit.Undefined, (double)distanceChecks / k_CapturesPerBatch);
                Record("RaycastCount", SampleUnit.Undefined, (double)rays / k_CapturesPerBatch);
                Record("EmptyClockInterval", SampleUnit.Nanosecond, emptyTicks * (1_000_000_000d / Stopwatch.Frequency / clockPairs));
            }

            void Record(string metric, SampleUnit unit, double value) =>
                Measure.Custom(new SampleGroup(prefix + metric, unit), value);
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

            CharacterActor3D sister = observers[0];
            GameManager.Data.GetFlags(sister.Actor.Hash).Feature |= CharacterFeature.Companion;
            foreach (bool covered in new[] { false, true })
            {
                wall.enabled = covered;
                string suffix = covered ? "Covered" : "Open";
                MeasureSamples(Capture, "Native3D.Capture." + suffix);

                long tick = _observation.Tick;
                MeasureSelections(suffix);
                Assert.That(_observation.Tick, Is.EqualTo(tick));
                Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Has.Count.EqualTo(covered ? 0 : 1));
                Assert.That(_observation.SightingsFor(CharacterBelong.Enemy), Is.Empty);
                foreach (CharacterActor3D target in targets)
                {
                    Assert.That(_observation.KnowsTarget(target.Actor, sister.Actor), Is.False);
                }
                for (int i = 0; i < observers.Length; i++)
                {
                    if (covered) { Assert.That(chosen[i].Target.IsValid, Is.False); continue; }
                    Assert.That(chosen[i].Observer, Is.EqualTo(sister.Actor));
                    Assert.That(chosen[i].Target, Is.EqualTo(targets[0].Actor));
                    Assert.That(chosen[i].ObservationTick, Is.EqualTo(tick));
                    Assert.That(chosen[i].Position, Is.EqualTo(targets[0].Motor.FeetPosition));
                    Assert.That(chosen[i].World, Is.EqualTo(world));
                    Assert.That(chosen[i].GroundSurface, Is.SameAs(floor));
                    Assert.That(_observation.CanSee(observers[i].Actor, chosen[i].Target), Is.EqualTo(i == 0));
                }
            }

            // シスターに最も近い候補との間だけを遮り、次の有効な候補が報告されることを確かめる。
            float targetSpacing = 36f / (targets.Length - 1);
            wall.transform.position = new Vector3(-18f, 0.8f, 0f);
            wall.size = new Vector3(targetSpacing * 0.3f, 2f, 0.04f);
            MeasureSamples(Capture, "Native3D.Capture.Mixed");
            MeasureSelections("Mixed");
            EncounterObservation3D.CaptureMeasurements sampled =
                _observation.CaptureMeasured(participants, sightRange, obstruction, _room, sister.Actor);
            Assert.That(sampled.Raycasts, Is.EqualTo(2));
            Assert.That(_observation.CanSee(sister.Actor, targets[0].Actor), Is.False);
            Assert.That(_observation.CanSee(sister.Actor, targets[1].Actor), Is.True);
            foreach (EncounterSighting3D sighting in chosen)
            {
                Assert.That(sighting.Observer, Is.EqualTo(sister.Actor));
                Assert.That(sighting.Target, Is.EqualTo(targets[1].Actor));
                Assert.That(sighting.GroundSurface, Is.SameAs(floor));
            }

            void Capture() => _observation.Capture(participants, sightRange, obstruction, _room, sister.Actor);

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
            CharacterActor3D sister = CreateActor(first, "Observer", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            ActorRef observer = sister.Actor;
            ActorRef local = CreateActor(first, "Local enemy", Vector3.forward, CharacterBelong.Enemy).Actor;
            CharacterActor3D remoteAlly = CreateActor(second, "Remote ally", Vector3.zero, CharacterBelong.Ally);
            ActorRef reporter = remoteAlly.Actor;
            CharacterActor3D remoteEnemy = CreateActor(second, "Remote enemy", Vector3.right, CharacterBelong.Enemy);
            ActorRef remote = remoteEnemy.Actor;
            Assert.That(first.GetPhysicsScene(), Is.EqualTo(second.GetPhysicsScene()));
            Assert.That(GameManager.Spatial.TryGetSampled(observer, out _, out ActorMotion3D firstMotion, out _), Is.True);
            Assert.That(GameManager.Spatial.TryGetSampled(remote, out _, out ActorMotion3D secondMotion, out _), Is.True);
            Assert.That(secondMotion.sceneSlot, Is.Not.EqualTo(firstMotion.sceneSlot));
            Assert.That(GameManager.Spatial.Scenes.TryGetScene(secondMotion.sceneSlot, out Scene scene, out PhysicsScene world), Is.True);
            Assert.That(scene, Is.EqualTo(second));
            Assert.That(world, Is.EqualTo(first.GetPhysicsScene()));

            _observation.ReportContact(remoteAlly, remoteEnemy);
            _observation.Capture(new[] { observer, local, reporter, remote }, 4f, LayerMask.GetMask("Ground"), sister: observer);

            Assert.That(_observation.CanSee(observer, local), Is.True);
            Assert.That(_observation.KnowsTarget(reporter, remote), Is.True);
            Assert.That(_observation.CanSee(observer, remote), Is.False);
            Assert.That(_observation.TryChooseSighting(observer, remote, out _), Is.False);
            Assert.That(_observation.TryChooseSighting(reporter, local, out _), Is.False);

            ActorRef otherWorld = CreateActor(_otherRoom, "Enemy in another physics world", Vector3.right, CharacterBelong.Enemy).Actor;
            _observation.Capture(new[] { observer, local, reporter, remote, otherWorld }, 4f, LayerMask.GetMask("Ground"), first, observer);

            Assert.That(_observation.KnowsTarget(observer, remote), Is.True);
            Assert.That(_observation.CanSee(observer, otherWorld), Is.False);
            Assert.That(_observation.TryChooseSighting(observer, otherWorld, out _), Is.False);

            yield return SceneManager.UnloadSceneAsync(second);
            Assert.That(GameManager.Spatial.Scenes.TryGetScene(secondMotion.sceneSlot, out _, out _), Is.False);
            Assert.That(GameManager.Spatial.Scenes.TryGetScene(firstMotion.sceneSlot, out _, out _), Is.True);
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
            _observation.ReportContact(first, near);
            _observation.Capture(participants, 5f, obstacles);
            ActorRef firstReporter = _observation.SightingsFor(CharacterBelong.Ally).First().Observer;
            CharacterActor3D recipient = second;
            Assert.That(firstReporter, Is.EqualTo(first.Actor));
            Assert.IsTrue(_observation.TryChooseSighting(recipient.Actor, near.Actor, out EncounterSighting3D initial));
            long tick = initial.ObservationTick;
            Vector3 capturedPosition = near.Motor.FeetPosition;

            recipient.transform.position = new Vector3(0f, 0f, 8f);
            near.transform.position = new Vector3(0f, 1f, 2.5f);
            Assert.That(_observation.TryChooseSighting(recipient.Actor, default, out EncounterSighting3D sighting), Is.True);
            Assert.That(sighting.Target, Is.EqualTo(near.Actor));
            Assert.That(sighting.Observer, Is.EqualTo(firstReporter));
            Assert.That(sighting.ObservationTick, Is.EqualTo(tick));
            Assert.That(sighting.Position, Is.EqualTo(capturedPosition));
            Assert.That(_observation.TryChooseSighting(unlisted, default, out _), Is.False);

            _observation.Capture(participants, 5f, obstacles);
            Assert.That(_observation.TryChooseSighting(recipient.Actor, near.Actor, out EncounterSighting3D report), Is.True);
            Assert.That(report.Observer, Is.EqualTo(firstReporter));
            Assert.That(report.ObservationTick, Is.EqualTo(tick));
            Assert.That(report.Position, Is.EqualTo(capturedPosition));
            _observation.ReportContact(first, near);
            _observation.Capture(participants, 5f, obstacles);
            Assert.That(_observation.TryChooseSighting(recipient.Actor, near.Actor, out EncounterSighting3D refreshed), Is.True);
            Assert.That(refreshed.ObservationTick, Is.GreaterThan(tick));
            Assert.That(refreshed.Position, Is.EqualTo(near.Motor.FeetPosition));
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
            CharacterActor3D recipient = CreateActor(_room, "Observer", new Vector3(0f, 0f, -2f), CharacterBelong.Ally, CharacterFeature.Companion);
            ActorRef observer = recipient.Actor;
            CharacterActor3D reporter = CreateActor(_room, "Scout", new Vector3(2f, 0f, 2f), CharacterBelong.Ally);
            ActorRef scout = reporter.Actor;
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

            _observation.ReportContact(reporter, upper);
            _observation.ReportContact(recipient, lower);
            _observation.Capture(participants, 8f, obstacles, sister: observer);
            Assert.That(_observation.TryChooseSighting(observer, lower.Actor, out EncounterSighting3D lowerSight), Is.True);
            Assert.That(_observation.TryChooseSighting(observer, upper.Actor, out EncounterSighting3D upperSight), Is.True);
            Assert.That(lowerSight.Observer, Is.EqualTo(observer));
            Assert.That(upperSight.Observer, Is.EqualTo(scout));
            Assert.That(upperSight.Position.x, Is.EqualTo(lowerSight.Position.x));
            Assert.That(upperSight.Position.z, Is.EqualTo(lowerSight.Position.z));
            Assert.That(upperSight.Position.y - lowerSight.Position.y, Is.GreaterThan(1.9f));
            Assert.That(lowerSight.GroundSurface, Is.EqualTo(lowerFloor));
            Assert.That(upperSight.GroundSurface, Is.EqualTo(upperFloor));
            Assert.That(lowerSight.World, Is.EqualTo(world));
            Assert.That(upperSight.World, Is.EqualTo(world));

            wall.enabled = true;
            _observation.ReportContact(reporter, upper);
            _observation.Capture(participants, 8f, obstacles);
            Assert.That(_observation.TryChooseSighting(observer, upper.Actor, out EncounterSighting3D report), Is.True);
            Assert.That(report.Observer, Is.EqualTo(scout));
            Assert.That(report.ObservationTick, Is.GreaterThan(upperSight.ObservationTick));
            Assert.That(report.Position, Is.EqualTo(upperSight.Position));
            Assert.That(report.World, Is.EqualTo(world));
            Assert.That(report.GroundSurface, Is.EqualTo(upperFloor));

            upperFloor.enabled = false;
            Assert.That(upper.Motor.Ground.Surface, Is.EqualTo(upperFloor));
            _observation.ReportContact(reporter, upper);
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
            CharacterActor3D ally = CreateActor(_room, "Observer", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = CreateActor(_room, "Recycled target", new Vector3(0f, 0f, 3f), CharacterBelong.Enemy);
            ActorRef original = enemy.Actor;
            BoxCollider wall = CreateWall(new Vector3(5f, 0.8f, 1.5f));
            LayerMask obstacles = LayerMask.GetMask("Ground");
            ActorRef[] participants = { ally.Actor, original };
            _observation.Capture(participants, 5f, obstacles, sister: ally.Actor);
            Assert.That(_observation.CanSee(ally.Actor, original), Is.True);

            wall.transform.position = new Vector3(0f, 0.8f, 1.5f);
            _observation.Capture(participants, 5f, obstacles, sister: ally.Actor);
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Is.Empty);

            wall.transform.position = new Vector3(5f, 0.8f, 1.5f);
            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            ActorRef replacement = enemy.Actor;
            Assert.That(replacement.Hash, Is.EqualTo(original.Hash));
            Assert.That(replacement, Is.Not.EqualTo(original));

            _observation.Capture(participants, 5f, obstacles, sister: ally.Actor);
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Is.Empty);
            participants[1] = replacement;
            _observation.Capture(participants, 5f, obstacles, sister: ally.Actor);
            Assert.That(_observation.CanSee(ally.Actor, original), Is.False);
            Assert.That(_observation.CanSee(ally.Actor, replacement), Is.True);

            enemy.Body.enabled = false;
            _observation.Capture(participants, 5f, obstacles, sister: ally.Actor);
            Assert.That(_observation.CanSee(ally.Actor, replacement), Is.False);
            Assert.That(_observation.CanSee(replacement, ally.Actor), Is.False);
            enemy.Body.enabled = true;
            _observation.Capture(participants, 5f, obstacles, sister: ally.Actor);
            Assert.That(_observation.CanSee(ally.Actor, replacement), Is.True);

            GameManager.Data.GetFlags(replacement.Hash).IsVanished = true;
            _observation.Capture(participants, 5f, obstacles, sister: ally.Actor);
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Is.Empty);
            GameManager.Data.GetFlags(replacement.Hash).IsVanished = false;
            GameManager.Data.GetResources(replacement.Hash).currentHp = 0;
            _observation.Capture(participants, 5f, obstacles, sister: ally.Actor);
            Assert.That(_observation.SightingsFor(CharacterBelong.Enemy), Is.Empty);
            Assert.That(_observation.CanSee(ally.Actor, replacement), Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Capture_WhenParticipantsAreReorderedOrDuplicated_ProducesStableReports()
        {
            CharacterActor3D actorA = CreateActor(_room, "Ally A", Vector3.left, CharacterBelong.Ally);
            CharacterActor3D actorB = CreateActor(_room, "Ally B", Vector3.right, CharacterBelong.Ally);
            CharacterActor3D actorC = CreateActor(_room, "Enemy A", Vector3.forward, CharacterBelong.Enemy);
            CharacterActor3D actorD = CreateActor(_room, "Enemy B", Vector3.back, CharacterBelong.Enemy);
            ActorRef a = actorA.Actor, b = actorB.Actor, c = actorC.Actor, d = actorD.Actor;
            foreach (CharacterActor3D ally in new[] { actorB, actorA })
            {
                foreach (CharacterActor3D enemy in new[] { actorD, actorC })
                {
                    _observation.ReportContact(ally, enemy);
                    _observation.ReportContact(enemy, ally);
                }
            }
            _observation.Capture(new[] { b, d, a, b, c, c }, 4f, Physics.DefaultRaycastLayers);
            (ActorRef observer, ActorRef target)[] allyPairs = GetPairs(CharacterBelong.Ally);
            (ActorRef observer, ActorRef target)[] enemyPairs = GetPairs(CharacterBelong.Enemy);
            Assert.That(allyPairs, Has.Length.EqualTo(2));
            Assert.That(enemyPairs, Has.Length.EqualTo(2));

            _observation.Capture(new[] { c, a, d, b }, 4f, Physics.DefaultRaycastLayers);
            Assert.That(GetPairs(CharacterBelong.Ally), Is.EqualTo(allyPairs));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.EqualTo(enemyPairs));
            foreach (CharacterBelong faction in new[] { CharacterBelong.Ally, CharacterBelong.Enemy })
            {
                IReadOnlyList<EncounterSighting3D> reports = _observation.SightingsFor(faction);
                int index = 0;
                foreach (EncounterSighting3D report in reports)
                {
                    Assert.That(reports[index++], Is.EqualTo(report));
                }
                Assert.That(reports.Count, Is.EqualTo(index));
                Assert.Throws<ArgumentOutOfRangeException>(() => { _ = reports[-1]; });
                Assert.Throws<ArgumentOutOfRangeException>(() => { _ = reports[reports.Count]; });
            }
            foreach (ActorRef recipient in new[] { a, b })
            {
                Assert.That(_observation.TryChooseSighting(recipient, default, out EncounterSighting3D tied), Is.True);
                Assert.That((tied.Target, tied.Observer), Is.EqualTo((allyPairs[0].target, actorA.Actor)));
            }
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally | CharacterBelong.Enemy), Is.Empty);
            yield return null;
        }

        [Test]
        public void Capture_WhenEncounterExceeds64Actors_RetainsOnlyCurrentDirectedReports()
        {
            const int count = 65;
            CharacterActor3D[] actors = Enumerable.Range(0, count)
                .Select(i => CreateActor(_room, $"Matrix actor {i}", new Vector3(100f + 2f * i, 0f, 0f), CharacterBelong.Enemy))
                .OrderBy(actor => actor.Actor.Hash).ToArray();
            ActorRef[] participants = actors.Select(actor => actor.Actor).ToArray();
            ActorRef observer = participants[1];
            ActorRef near = participants[63];
            ActorRef behindWall = participants[64];
            GameManager.Data.GetFlags(observer.Hash).Belong = CharacterBelong.Ally;
            GameManager.Data.GetFlags(observer.Hash).Feature = CharacterFeature.Companion;
            actors[1].transform.position = Vector3.zero;
            actors[63].transform.position = 2f * Vector3.right;
            actors[64].transform.position = 1.6f * Vector3.forward;
            // 最も近い64番を壁で隠す。次の候補63番がシスターの報告に載る。
            BoxCollider wall = CreateWall(new Vector3(0f, 0.8f, 2f));
            wall.size = Vector3.one;
            LayerMask obstacles = LayerMask.GetMask("Ground");
            IReadOnlyList<EncounterSighting3D> enemies = _observation.SightingsFor(CharacterBelong.Enemy);

            _observation.Capture(participants, 4f, obstacles, sister: observer);
            Assert.That(GetPairs(CharacterBelong.Ally), Is.EqualTo(new[] { (observer, near) }));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.Empty);
            Assert.That(_observation.CanSee(observer, near), Is.True);
            Assert.That(_observation.CanSee(observer, behindWall), Is.False);
            Assert.That(_observation.CanSee(behindWall, observer), Is.False);

            _observation.Capture(new[] { observer, near }, 4f, obstacles, sister: observer);
            Assert.That(enemies, Is.Empty);
            Assert.That(_observation.CanSee(behindWall, observer), Is.False);
            _observation.Capture(Array.Empty<ActorRef>(), 4f, obstacles);
            Assert.That(enemies, Is.Empty);
            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Is.Empty);
            Assert.That(_observation.CanSee(observer, near), Is.False);
            Assert.That(_observation.TryChooseSighting(observer, default, out _), Is.False);

            actors[63].transform.position = Vector3.right * 50f;
            wall.enabled = false;
            _observation.Capture(participants, 4f, obstacles, sister: observer);
            Assert.That(GetPairs(CharacterBelong.Ally), Is.EqualTo(new[] { (observer, behindWall) }));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.Empty);
            Assert.That(_observation.CanSee(observer, near), Is.False);
            Assert.That(_observation.CanSee(observer, participants[0]), Is.False);
            Assert.That(_observation.CanSee(observer, behindWall), Is.True);

            Assert.That(_observation.SightingsFor(CharacterBelong.Ally), Has.Count.EqualTo(1));
            Assert.That(_observation.SightingsFor(CharacterBelong.Enemy), Is.Empty);
        }

        private (ActorRef observer, ActorRef target)[] GetPairs(CharacterBelong faction) => _observation.SightingsFor(faction)
            .Select(sighting => (sighting.Observer, sighting.Target)).ToArray();

        [UnityTest]
        public IEnumerator Capture_WhenEnemyHasOwnSight_ReportsOnlyAlliesInsideDistanceAndViewAngle()
        {
            CharacterActor3D enemy = CreateActor(_room, "Enemy with own sight", Vector3.zero, CharacterBelong.Enemy);
            enemy.Definition.perception = new PerceptionProfile(10f, 90f, 0f);
            CharacterActor3D front = CreateActor(_room, "Ally in front", new Vector3(0f, 0f, 8f), CharacterBelong.Ally);
            CharacterActor3D behind = CreateActor(_room, "Ally behind", new Vector3(0f, 0f, -3f), CharacterBelong.Ally);
            CharacterActor3D far = CreateActor(_room, "Ally beyond sight", new Vector3(0f, 0f, 12f), CharacterBelong.Ally);
            CharacterActor3D covered = CreateActor(_room, "Ally behind wall", new Vector3(2f, 0f, 3f), CharacterBelong.Ally);
            // 正面の味方への射線にはかからない幅で、視野内の味方との間だけをふさぐ。
            BoxCollider wall = CreateWall(new Vector3(1f, 0.8f, 1.5f));
            wall.size = new Vector3(1f, 2f, 0.3f);
            wall.transform.rotation = Quaternion.Euler(0f, Mathf.Atan2(2f, 3f) * Mathf.Rad2Deg, 0f);
            ActorRef[] participants = { enemy.Actor, front.Actor, behind.Actor, far.Actor, covered.Actor };

            // 遭遇の共通の視界（4m）ではなく、敵自身の視野距離（10m）を使う。
            _observation.Capture(participants, 4f, LayerMask.GetMask("Ground"));

            Assert.That(GetPairs(CharacterBelong.Enemy), Is.EqualTo(new[] { (enemy.Actor, front.Actor) }));
            Assert.That(GetPairs(CharacterBelong.Ally), Is.Empty);
            Assert.That(_observation.TryChooseSighting(enemy.Actor, front.Actor, out EncounterSighting3D sighting), Is.True);
            Assert.That(sighting.Position.z, Is.EqualTo(8f).Within(0.01f));

            enemy.Definition.perception = default;
            _observation.ClearKnowledge();
            _observation.Capture(participants, 4f, LayerMask.GetMask("Ground"));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.Empty, "知覚が未設定の敵は自分から探さない");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Capture_WhenTwoEnemiesSeeSameAlly_KeepsTheCloserObserverRegardlessOfOrder()
        {
            CharacterActor3D far = CreateActor(_room, "Far enemy", Vector3.zero, CharacterBelong.Enemy);
            CharacterActor3D near = CreateActor(_room, "Near enemy", new Vector3(0f, 0f, 5f), CharacterBelong.Enemy);
            far.Definition.perception = new PerceptionProfile(10f, 90f, 0f);
            near.Definition.perception = new PerceptionProfile(10f, 90f, 0f);
            CharacterActor3D ally = CreateActor(_room, "Seen ally", new Vector3(0f, 0f, 8f), CharacterBelong.Ally);

            _observation.Capture(new[] { far.Actor, near.Actor, ally.Actor }, 0f, LayerMask.GetMask("Ground"));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.EqualTo(new[] { (near.Actor, ally.Actor) }));

            _observation.ClearKnowledge();
            _observation.Capture(new[] { near.Actor, far.Actor, ally.Actor }, 0f, LayerMask.GetMask("Ground"));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.EqualTo(new[] { (near.Actor, ally.Actor) }), "並び順によらない");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Capture_WhenEnemyHearsAlly_ReportsOnlyNoisyAlliesThroughWalls()
        {
            CharacterActor3D enemy = CreateActor(_room, "Listening enemy", Vector3.zero, CharacterBelong.Enemy);
            enemy.Definition.perception = new PerceptionProfile(0f, 0f, 6f);
            CharacterActor3D attacker = CreateActor(_room, "Attacking ally behind wall", new Vector3(0f, 0f, -4f), CharacterBelong.Ally);
            CharacterActor3D quiet = CreateActor(_room, "Quiet ally", new Vector3(3f, 0f, 0f), CharacterBelong.Ally);
            CharacterActor3D distant = CreateActor(_room, "Attacking ally out of hearing", new Vector3(0f, 0f, 8f), CharacterBelong.Ally);
            CreateWall(new Vector3(0f, 0.8f, -2f));
            GameManager.Data.GetFlags(attacker.Actor.Hash).ActState = ActState.Attacking;
            GameManager.Data.GetFlags(distant.Actor.Hash).ActState = ActState.Attacking;
            ActorRef[] participants = { enemy.Actor, attacker.Actor, quiet.Actor, distant.Actor };

            _observation.Capture(participants, 16f, LayerMask.GetMask("Ground"));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.EqualTo(new[] { (enemy.Actor, attacker.Actor) }));

            // 気づいた地点は報告として残り、静かになっても調べ終えるまで共有する。
            GameManager.Data.GetFlags(attacker.Actor.Hash).ActState = ActState.Neutral;
            _observation.Capture(participants, 16f, LayerMask.GetMask("Ground"));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.EqualTo(new[] { (enemy.Actor, attacker.Actor) }));
            Assert.That(_observation.TryChooseSighting(enemy.Actor, attacker.Actor, out EncounterSighting3D report), Is.True);
            _observation.Investigated(report);
            _observation.Capture(participants, 16f, LayerMask.GetMask("Ground"));
            Assert.That(GetPairs(CharacterBelong.Enemy), Is.Empty);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Capture_SisterReplacesHeardContactWithDirectSightOnNextTick()
        {
            var sister = CreateActor(_room, "Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var target = CreateActor(_room, "Raider", Vector3.back * 2f, CharacterBelong.Enemy);
            ActorRef[] participants = { sister.Actor, target.Actor };
            sister.Definition.perception = new PerceptionProfile(8f, 90f, 5f);
            GameManager.Data.GetFlags(target.Actor.Hash).ActState = ActState.AttackPrep;
            LayerMask mask = LayerMask.GetMask("Ground");
            _observation.Capture(participants, 8f, mask, _room, sister.Actor);
            var heard = _observation.SightingsFor(CharacterBelong.Ally).Single();
            Assert.AreEqual(target.Actor, heard.Target);
            Assert.IsFalse(_observation.CanSee(sister.Actor, target.Actor));
            sister.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            sister.Definition.perception = new PerceptionProfile(8f, 90f, 0f);
            _observation.Capture(participants, 8f, mask, _room, sister.Actor);
            var seen = _observation.SightingsFor(CharacterBelong.Ally).Single();
            Assert.AreEqual(heard.Target, seen.Target);
            Assert.AreEqual(sister.Actor, seen.Observer);
            Assert.Greater(seen.ObservationTick, heard.ObservationTick);
            Assert.IsTrue(_observation.CanSee(sister.Actor, target.Actor));
            yield return null;
        }

        [UnityTest, Performance]
        public IEnumerator ProfileLook_TenPerceptiveEnemiesAgainstTwoAllies()
        {
            var actors = new List<ActorRef>();
            for (int i = 0; i < 10; i++)
            {
                var guard = CreateActor(_room, "Guard " + i, new Vector3(i - 4.5f, 0f, 0f), CharacterBelong.Enemy);
                guard.Definition.perception = new PerceptionProfile(15f, 120f, 0f);
                actors.Add(guard.Actor);
            }
            actors.Add(CreateActor(_room, "Knight", new Vector3(-1, 0, 8), CharacterBelong.Ally, CharacterFeature.Player).Actor);
            actors.Add(CreateActor(_room, "Ally", new Vector3(1, 0, 8), CharacterBelong.Ally).Actor);
            LayerMask mask = LayerMask.GetMask("Ground");
            for (int i = 0; i < 16; i++) { _observation.Capture(actors, 15f, mask, _room); }
            var sample = _observation.CaptureMeasured(actors, 15f, mask, _room);
            Assert.AreEqual(20, sample.Raycasts);
            Assert.AreEqual(2, _observation.SightingsFor(CharacterBelong.Enemy).Count);
            const int ticks = 16;
            const int batches = 30;
            var totals = new double[batches];
            var rays = new double[batches];
            var group = new SampleGroup("EncounterObservation3D.Look", SampleUnit.Microsecond);
            using var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "EncounterObservation3D.Look", 1,
                ProfilerRecorderOptions.WrapAroundWhenCapacityReached | ProfilerRecorderOptions.SumAllSamplesInFrame |
                ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            yield return null;
            for (int b = 0; b < batches; b++)
            {
                for (int i = 0; i < ticks; i++) { _observation.Capture(actors, 15f, mask, _room); }
                yield return null;
                Assert.AreEqual(10 * ticks, recorder.GetSample(0).Count);
                totals[b] = recorder.LastValue / (1000d * ticks);
                Measure.Custom(group, totals[b]);
                long rayTicks = 0;
                for (int i = 0; i < ticks; i++) { rayTicks += _observation.CaptureMeasured(actors, 15f, mask, _room).RaycastTicks; }
                rays[b] = rayTicks * 1_000_000d / Stopwatch.Frequency / ticks;
                yield return null;
            }
            Array.Sort(totals);
            Array.Sort(rays);
            Debug.Log($"[Look] us/tick mean={totals.Average():F3} median={(totals[14]+totals[15])/2:F3} " +
                $"p95={totals[28]:F3} 20 rays mean={rays.Average():F3} p95={rays[28]:F3}");
        }

        [UnityTest]
        public IEnumerator Capture_SisterSightLimit_SkipsCoverAndForgetsLostTargets()
        {
            CharacterActor3D sister = CreateActor(_room, "Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D front = CreateActor(_room, "Guard", Vector3.forward * 2f, CharacterBelong.Enemy);
            CharacterActor3D hidden = CreateActor(_room, "Behind wall", Vector3.back * 3f, CharacterBelong.Enemy);
            CharacterActor3D left = CreateActor(_room, "Left", Vector3.left * 4f, CharacterBelong.Enemy);
            CharacterActor3D right = CreateActor(_room, "Right", Vector3.right * 5f, CharacterBelong.Enemy);
            CharacterActor3D far = CreateActor(_room, "Far", Vector3.forward * 6f, CharacterBelong.Enemy);
            ActorRef[] participants = new[] { sister.Actor, far.Actor, right.Actor, front.Actor, hidden.Actor, left.Actor };
            CreateWall(new Vector3(0, .8f, -1.5f));
            LayerMask walls = LayerMask.GetMask("Ground");
            _observation.Capture(participants, 8f, walls, _room, sister.Actor);
            Assert.That(GetPairs(CharacterBelong.Ally), Is.EqualTo(new[] { (sister.Actor, front.Actor) }));

            _observation.Capture(participants, 8f, walls, _room, sister.Actor, sisterSightLimit: 3);
            CollectionAssert.AreEquivalent(new[] { (sister.Actor, front.Actor), (sister.Actor, left.Actor),
                (sister.Actor, right.Actor) }, GetPairs(CharacterBelong.Ally));
            Assert.IsFalse(_observation.CanSee(sister.Actor, hidden.Actor));
            Assert.IsTrue(_observation.CanSee(sister.Actor, right.Actor));

            CreateWall(new Vector3(0, .8f, 1f));
            _observation.Capture(participants, 8f, walls, _room, sister.Actor, sisterSightLimit: 3);
            Assert.IsFalse(_observation.KnowsTarget(sister.Actor, front.Actor));
            Assert.That(GetPairs(CharacterBelong.Ally), Has.Length.EqualTo(2));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Capture_WhenSisterHasViewAngle_SeesOnlyEnemiesInFrontAndHearsTheRest()
        {
            CharacterActor3D sister = CreateActor(_room, "Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D behind = CreateActor(_room, "Near enemy behind", new Vector3(0f, 0f, -2f), CharacterBelong.Enemy);
            CharacterActor3D front = CreateActor(_room, "Enemy in front", new Vector3(0f, 0f, 3f), CharacterBelong.Enemy);
            ActorRef[] participants = { sister.Actor, behind.Actor, front.Actor };
            LayerMask obstructions = LayerMask.GetMask("Ground");

            _observation.Capture(participants, 8f, obstructions, _room, sister.Actor);
            Assert.That(_observation.CanSee(sister.Actor, behind.Actor), Is.True, "既定は全周で最も近い敵を見る");

            sister.Definition.perception = new PerceptionProfile(0f, 120f, 0f);
            _observation.ClearKnowledge();
            _observation.Capture(participants, 8f, obstructions, _room, sister.Actor);
            Assert.That(_observation.CanSee(sister.Actor, behind.Actor), Is.False);
            Assert.That(_observation.CanSee(sister.Actor, front.Actor), Is.True);
            Assert.That(GetPairs(CharacterBelong.Ally), Is.EqualTo(new[] { (sister.Actor, front.Actor) }));

            sister.Definition.perception = new PerceptionProfile(0f, 120f, 5f);
            GameManager.Data.GetFlags(behind.Actor.Hash).ActState = ActState.AttackPrep;
            _observation.ClearKnowledge();
            _observation.Capture(participants, 8f, obstructions, _room, sister.Actor);
            Assert.That(_observation.CanSee(sister.Actor, behind.Actor), Is.False, "聞こえた相手は見えたことにしない");
            Assert.That(_observation.CanSee(sister.Actor, front.Actor), Is.True);
            Assert.That(GetPairs(CharacterBelong.Ally),
                Is.EquivalentTo(new[] { (sister.Actor, front.Actor), (sister.Actor, behind.Actor) }));
            yield return null;
        }

        private CharacterActor3D CreateActor(Scene scene, string name, Vector3 position, CharacterBelong faction, CharacterFeature feature = CharacterFeature.Minion)
        {
            CharacterInfo character = TestSceneHelper.CreateTestCharacterInfo(faction, feature);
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
