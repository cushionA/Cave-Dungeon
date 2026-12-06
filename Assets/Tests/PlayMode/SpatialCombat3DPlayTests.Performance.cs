using System;
using System.Collections;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using Unity.PerformanceTesting;
using Unity.PerformanceTesting.Measurements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        private const BindingFlags k_InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
        private const int k_ProfileWarmup = 5;
        private const int k_ProfileSamples = 20;

        [UnityTest, Performance]
        public IEnumerator CombatProfile_EncounterFourAlliesAndEightEnemies()
            => ProfileEncounter(4, 8);

        [UnityTest, Performance]
        public IEnumerator CombatProfile_EncounterSixteenAlliesAndThirtyTwoEnemies()
            => ProfileEncounter(16, 32);

        [UnityTest, Performance]
        public IEnumerator CombatProfile_SixteenProjectiles()
            => ProfileProjectileTick(16);

        [UnityTest, Performance]
        public IEnumerator CombatProfile_SixtyFourProjectiles()
            => ProfileProjectileTick(64);

        [UnityTest, Performance]
        public IEnumerator CombatProfile_SixtyFourLockedHomingProjectiles()
            => ProfileProjectileTick(64, homing: true);

        private IEnumerator ProfileEncounter(int allies, int enemies)
        {
            const int columns = 16;
            GameObject root = new("Encounter profiling");
            SceneManager.MoveGameObjectToScene(root, _room);
            EncounterCombat3D encounter = root.AddComponent<EncounterCombat3D>();
            SetProfileField(encounter, "sightRange", 40f);
            SetProfileField(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            CreateSurface("Floor", Vector3.down * 0.25f, new Vector3(40f, 0.5f, 12f));

            CharacterActor3D[] actors = new CharacterActor3D[allies + enemies];
            for (int i = 0; i < actors.Length; i++)
            {
                bool ally = i < allies;
                int rowIndex = ally ? i : i - allies;
                float x = (rowIndex % columns) * 1.1f - 8f;
                float z = ally ? -2f : 2f + (rowIndex / columns) * 1.1f;
                CharacterActor3D actor = CreateActor(_room, $"Combatant {i}", new Vector3(x, 0.04f, z),
                    ally ? CharacterBelong.Ally : CharacterBelong.Enemy);
                EncounterCombatant3D member = actor.gameObject.AddComponent<EncounterCombatant3D>();
                SetProfileField(member, "home", actor.transform);
                Assert.IsTrue(encounter.Register(member));
                actors[i] = actor;
            }

            yield return new WaitForFixedUpdate();

            Action runTick = (Action)typeof(EncounterCombat3D).GetMethod("FixedUpdate", k_InstanceFields)
                .CreateDelegate(typeof(Action), encounter);
            EncounterObservation3D observation = (EncounterObservation3D)typeof(EncounterCombat3D).GetField("_observation", k_InstanceFields)
                .GetValue(encounter);
            FieldInfo simulatedAt = typeof(CharacterMotor3D).GetField("_lastSimulatedFixedTime", k_InstanceFields);
            object previousStep = double.NegativeInfinity;
            string group = $"Combat3D.Encounter.{allies}x{enemies}";

            MeasureTicks(group + ".Unknown", profileMarkers: false);
            Assert.That(observation.SightingsFor(CharacterBelong.Ally), Is.Empty);
            Assert.That(observation.SightingsFor(CharacterBelong.Enemy), Is.Empty);
            foreach (CharacterActor3D actor in actors)
            {
                Assert.IsFalse(observation.TryChooseSighting(actor.Actor, default, out _));
            }

            // 交戦中の報告を標的ごとに1件ずつ登録し、配信と選択を計測する。
            for (int i = 0; i < enemies; i++)
            {
                Assert.IsTrue(encounter.ReportContact(actors[Mathf.Min(i % columns, allies - 1)], actors[allies + i]));
            }
            for (int i = 0; i < allies; i++)
            {
                Assert.IsTrue(encounter.ReportContact(actors[allies + i], actors[i]));
            }
            MeasureTicks(group, profileMarkers: true);
            AssertReportedTargets();

            BoxCollider cover = CreateSurface("Encounter cover", Vector3.up, new Vector3(40f, 2f, 0.2f));
            Physics.SyncTransforms();
            Vector3 origin = actors[0].Body.bounds.center;
            Vector3 offset = actors[allies].Body.bounds.center - origin;
            Assert.IsTrue(_room.GetPhysicsScene().Raycast(origin, offset.normalized, out RaycastHit obstruction,
                offset.magnitude, LayerMask.GetMask("Ground"), QueryTriggerInteraction.Ignore));
            Assert.That(obstruction.collider, Is.SameAs(cover));
            ResetMotorStep();
            runTick();
            AssertReportedTargets();

            void MeasureTicks(string name, bool profileMarkers)
            {
                long tick = observation.Tick;
                MethodMeasurement measurement = Measure.Method(runTick).SetUp(ResetMotorStep)
                    .SampleGroup(name).WarmupCount(k_ProfileWarmup).MeasurementCount(k_ProfileSamples)
                    .IterationsPerMeasurement(1).GC();
                if (profileMarkers)
                {
                    measurement.ProfilerMarkers("EncounterCombat3D.CaptureFrame", "EncounterCombat3D.Drive",
                        "EncounterCombat3D.PublishOrderReceipts", "EncounterObservation3D.Capture", "CharacterMotor3D.Simulate");
                }
                measurement.Run();
                Assert.That(observation.Tick, Is.GreaterThan(tick));
                SampleGroup allocations = PerformanceTest.Active.SampleGroups.Find(sample => sample.Name == name + ".GC()");
                Assert.That(allocations.Samples, Is.Not.Empty.And.All.EqualTo(0d));
            }

            void ResetMotorStep()
            {
                // 同じ固定時刻のサンプルでもモーターを毎回動かす。
                foreach (CharacterActor3D actor in actors) { simulatedAt.SetValue(actor.Motor, previousStep); }
            }

            void AssertReportedTargets()
            {
                Assert.That(observation.SightingsFor(CharacterBelong.Ally), Has.Count.EqualTo(enemies));
                Assert.That(observation.SightingsFor(CharacterBelong.Enemy), Has.Count.EqualTo(allies));
                for (int i = 0; i < actors.Length; i++)
                {
                    int targetIndex = i < allies ? allies + i : Mathf.Min((i - allies) % columns, allies - 1);
                    Assert.IsTrue(observation.TryChooseSighting(actors[i].Actor, default, out EncounterSighting3D report));
                    Assert.That(report.Target, Is.EqualTo(actors[targetIndex].Actor));
                }
            }
        }

        private IEnumerator ProfileProjectileTick(int count, bool homing = false)
        {
            CharacterActor3D shooter = CreateActor(_room, "Shooter", Vector3.back * 3f, CharacterBelong.Ally);
            CharacterActor3D friendly = CreateActor(_room, "Friendly contact", Vector3.zero, CharacterBelong.Ally);
            ActorRef target = homing
                ? CreateActor(_room, "Locked target", new Vector3(1f, 0f, 4f), CharacterBelong.Enemy).Actor
                : default;
            yield return null;

            ProjectileManager3D manager = GameManager.Projectiles3D;
            AttackContext context = AttackContext.Capture(shooter.Actor, default, 1f, CharacterBelong.Ally, null,
                targetRelations: AttackTargetRelation.Hostile);
            var shape = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile,
                projectileRadius = 0.08f,
                targetLayers = LayerMask.GetMask("Player", "Enemy"),
                obstructionLayers = LayerMask.GetMask("Ground"),
            };
            var magic = new MagicDefinition
            {
                magicType = MagicType.Attack,
                bulletProfile = new BulletProfile
                {
                    moveType = homing ? BulletMoveType.Homing : BulletMoveType.Straight,
                    speed = 0.05f,
                    lifeTime = 10f,
                },
            };
            Physics.SyncTransforms();
            Vector3 origin = friendly.Body.bounds.center;

            for (int i = 0; i < count; i++)
            {
                Assert.IsTrue(manager.Spawn(_room, origin, Vector3.forward, shape, magic, default, context, target));
            }

            string workload = homing ? "LockedHoming" : "Projectiles";
            Measure.Method(() => manager.SimulationTick(k_PhysicsStep)).SampleGroup($"Combat3D.{workload}.{count}")
                .WarmupCount(k_ProfileWarmup).MeasurementCount(k_ProfileSamples).IterationsPerMeasurement(1).GC()
                .ProfilerMarkers("ProjectileManager3D.Advance", "ProjectileManager3D.FindFirstContact").Run();
            Assert.That(manager.ActiveCount, Is.EqualTo(count));
            Assert.That(_hits, Is.Empty);
        }

        private static void SetProfileField(MonoBehaviour component, string field, object value)
            => component.GetType().GetField(field, k_InstanceFields).SetValue(component, value);
    }
}
