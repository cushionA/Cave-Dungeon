using System;
using System.Collections;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using Unity.PerformanceTesting;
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

        private IEnumerator ProfileEncounter(int allies, int enemies)
        {
            GameObject root = new("Encounter profiling");
            SceneManager.MoveGameObjectToScene(root, _room);
            EncounterCombat3D encounter = root.AddComponent<EncounterCombat3D>();
            SetProfileField(encounter, "sightRange", 40f);
            SetProfileField(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            CreateSurface("Floor", Vector3.down * 0.25f, new Vector3(40f, 0.5f, 12f));

            CharacterMotor3D[] motors = new CharacterMotor3D[allies + enemies];
            for (int i = 0; i < motors.Length; i++)
            {
                bool ally = i < allies;
                int rowIndex = ally ? i : i - allies;
                float x = (rowIndex % 16) * 1.1f - 8f;
                float z = ally ? -2f : 2f + (rowIndex / 16) * 1.1f;
                CharacterActor3D actor = CreateActor(_room, $"Combatant {i}", new Vector3(x, 0.04f, z),
                    ally ? CharacterBelong.Ally : CharacterBelong.Enemy);
                EncounterCombatant3D member = actor.gameObject.AddComponent<EncounterCombatant3D>();
                SetProfileField(member, "home", actor.transform);
                Assert.IsTrue(encounter.Register(member));
                motors[i] = actor.Motor;
            }

            yield return new WaitForFixedUpdate();

            var runTick = (Action)typeof(EncounterCombat3D).GetMethod("FixedUpdate", k_InstanceFields)
                .CreateDelegate(typeof(Action), encounter);
            var observation = (EncounterObservation3D)typeof(EncounterCombat3D).GetField("_observation", k_InstanceFields)
                .GetValue(encounter);
            FieldInfo simulatedAt = typeof(CharacterMotor3D).GetField("_lastSimulatedFixedTime", k_InstanceFields);
            object previousStep = double.NegativeInfinity;
            long tick = observation.Tick;
            string group = $"Combat3D.Encounter.{allies}x{enemies}";
            Measure.Method(runTick).SetUp(() =>
                {
                    // The synchronous test runner leaves Unity's fixed clock unchanged between samples.
                    foreach (CharacterMotor3D motor in motors) { simulatedAt.SetValue(motor, previousStep); }
                })
                .SampleGroup(group).WarmupCount(k_ProfileWarmup).MeasurementCount(k_ProfileSamples)
                .IterationsPerMeasurement(1).GC().ProfilerMarkers(
                    "EncounterCombat3D.CaptureFrame", "EncounterCombat3D.Drive",
                    "EncounterCombat3D.PublishOrderReceipts", "EncounterObservation3D.Capture",
                    "CharacterMotor3D.Simulate").Run();
            Assert.That(observation.Tick, Is.GreaterThan(tick));
            Assert.That(observation.SightingsFor(CharacterBelong.Ally), Has.Count.EqualTo(allies * enemies));
            Assert.That(observation.SightingsFor(CharacterBelong.Enemy), Has.Count.EqualTo(allies * enemies));
            SampleGroup allocations = PerformanceTest.Active.SampleGroups.Find(sample => sample.Name == group + ".GC()");
            Assert.That(allocations.Samples, Is.Not.Empty.And.All.EqualTo(0d));
        }

        private IEnumerator ProfileProjectileTick(int count)
        {
            CharacterActor3D shooter = CreateActor(_room, "Shooter", Vector3.back * 3f, CharacterBelong.Ally);
            CharacterActor3D friendly = CreateActor(_room, "Friendly contact", Vector3.zero, CharacterBelong.Ally);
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
                bulletProfile = new BulletProfile { moveType = BulletMoveType.Straight, speed = 0.05f, lifeTime = 10f },
            };
            Physics.SyncTransforms();
            Vector3 origin = friendly.Body.bounds.center;

            for (int i = 0; i < count; i++)
            {
                Assert.IsTrue(manager.Spawn(_room, origin, Vector3.forward, shape, magic, default, context, default));
            }

            Measure.Method(() => manager.SimulationTick(k_PhysicsStep)).SampleGroup($"Combat3D.Projectiles.{count}")
                .WarmupCount(k_ProfileWarmup).MeasurementCount(k_ProfileSamples).IterationsPerMeasurement(1).GC()
                .ProfilerMarkers("ProjectileManager3D.Advance", "ProjectileManager3D.FindFirstContact").Run();
            Assert.That(manager.ActiveCount, Is.EqualTo(count));
            Assert.That(_hits, Is.Empty);
        }

        private static void SetProfileField(MonoBehaviour component, string field, object value)
            => component.GetType().GetField(field, k_InstanceFields).SetValue(component, value);
    }
}
