using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class CharacterActor3DPlayTests
    {
        private readonly List<Object> _created = new List<Object>();
        private ProjectileManager _projectiles;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            GameObject world = new GameObject("Mixed Physics World");
            world.SetActive(false);
            _projectiles = world.AddComponent<ProjectileManager>();
            world.AddComponent<GameManager>();
            world.SetActive(true);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _projectiles?.ClearAll();
            foreach (Object item in _created)
            {
                if (item != null) { Object.Destroy(item); }
            }
            _created.Clear();
            yield return null;
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator Registration_DisableAndReenable_RebindsGenerationAndSharedStats()
        {
            int legacyPlayer = CharacterRegistry.PlayerHash;
            CharacterActor3D actor = CreateActor3D(CharacterBelong.Ally, CharacterFeature.Player);
            ActorRef first = actor.Actor;
            Assert.IsTrue(first.IsValid);
            Assert.IsTrue(actor.IsAlive);
            Assert.AreSame(actor, GameManager.Data.GetManaged(first.Hash));
            Assert.AreSame(actor.GetComponent<DamageReceiver>(), actor.Damageable);
            Assert.AreSame(actor.GetComponent<CharacterMotor3D>(), actor.Motor);
            Assert.AreSame(actor.GetComponent<CharacterController>(), actor.Body);
            Assert.IsTrue(GameManager.Data.Uses3DPhysics(first.Hash));
            Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(first.Hash).Belong);
            Assert.AreEqual(legacyPlayer, CharacterRegistry.PlayerHash);
            Assert.IsFalse(CharacterRegistry.AllHashes.Contains(first.Hash));

            GameManager.Data.GetVitals(first.Hash).currentHp = 20;
            actor.enabled = false;
            Assert.IsFalse(actor.Actor.IsValid);
            Assert.IsFalse(actor.IsAlive);
            Assert.IsFalse(GameManager.Actors.IsCurrent(first));
            Assert.IsFalse(GameManager.IsCharacterValid(first.Hash));

            actor.enabled = true;
            Assert.AreEqual(first.Hash, actor.Actor.Hash);
            Assert.AreNotEqual(first, actor.Actor);
            GameManager.Instance.UnregisterCharacter(actor, first);
            Assert.IsTrue(GameManager.Actors.IsCurrent(actor.Actor));
            Assert.AreEqual(100, GameManager.Data.GetVitals(actor.Actor.Hash).currentHp);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ColliderLookup_DisableAndReenable_ReplacesBodyAndChildColliderGeneration()
        {
            CharacterActor3D character = CreateActor3D(CharacterBelong.Enemy, CharacterFeature.Minion,
                withChildCollider: true);
            BoxCollider childCollider = character.GetComponentInChildren<BoxCollider>();
            ActorRef first = character.Actor;
            Assert.That(GameManager.TryGetCharacterCollider(character.Body, out ActorRef body), Is.True);
            Assert.That(body, Is.EqualTo(first));
            Assert.That(GameManager.TryGetCharacterCollider(childCollider, out ActorRef child), Is.True);
            Assert.That(child, Is.EqualTo(first));

            character.enabled = false;
            Assert.That(GameManager.TryGetCharacterCollider(childCollider, out child), Is.True);
            Assert.That(child.IsValid, Is.False, "A disabled actor's physical collider is still not terrain.");
            character.gameObject.SetActive(false);
            character.enabled = true;
            character.gameObject.SetActive(true);

            ActorRef second = character.Actor;
            Assert.That(second, Is.Not.EqualTo(first));
            GameManager.Instance.UnregisterCharacter(character, first);
            Assert.That(GameManager.TryGetCharacterCollider(character.Body, out body), Is.True);
            Assert.That(body, Is.EqualTo(second));
            Assert.That(GameManager.TryGetCharacterCollider(childCollider, out child), Is.True);
            Assert.That(child, Is.EqualTo(second));

            character.gameObject.SetActive(false);
            Assert.That(GameManager.TryGetCharacterCollider(childCollider, out child), Is.False);
            Assert.That(child.IsValid, Is.False);
            yield return null;
        }

        [Test]
        public void ColliderLookup_WhenChildIsAttachedAndReparented_FollowsTheNewOwner()
        {
            CharacterActor3D first = CreateActor3D(CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D second = CreateActor3D(CharacterBelong.Ally, CharacterFeature.Minion);
            ActorRef firstGeneration = first.Actor;
            ActorRef secondGeneration = second.Actor;
            Assert.That(firstGeneration.IsValid && secondGeneration.IsValid, Is.True);

            GameObject child = new GameObject("Runtime child collider");
            _created.Add(child);
            Collider collider = child.AddComponent<BoxCollider>();
            Assert.That(GameManager.TryGetCharacterCollider(collider, out _), Is.False);

            child.transform.SetParent(first.transform, false);
            Assert.That(GameManager.TryGetCharacterCollider(collider, out ActorRef owner), Is.True);
            Assert.That(owner, Is.EqualTo(firstGeneration));

            child.transform.SetParent(second.transform, false);
            Assert.That(GameManager.TryGetCharacterCollider(collider, out owner), Is.True);
            Assert.That(owner, Is.EqualTo(secondGeneration));
            Collider addedComponent = child.AddComponent<SphereCollider>();
            Assert.That(GameManager.TryGetCharacterCollider(addedComponent, out owner), Is.True);
            Assert.That(owner, Is.EqualTo(secondGeneration));
            Assert.That(first.Actor, Is.EqualTo(firstGeneration));

            child.transform.SetParent(null, false);
            Assert.That(GameManager.TryGetCharacterCollider(collider, out _), Is.False);
            Assert.That(GameManager.TryGetCharacterCollider(addedComponent, out _), Is.False);
        }

        [Test]
        public void ColliderLookup_WhenNestedSubtreeMoves_FollowsTheNearestOwner()
        {
            CharacterActor3D outer = CreateActor3D(CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D inner = CreateActor3D(CharacterBelong.Ally, CharacterFeature.Minion);
            inner.transform.SetParent(outer.transform, false);
            ActorRef generation = outer.Actor;
            Assert.That(generation.IsValid && inner.Actor.IsValid, Is.True);

            GameObject socket = new GameObject("Outer socket");
            socket.transform.SetParent(outer.transform, false);
            GameObject innerSocket = new GameObject("Inner socket");
            innerSocket.transform.SetParent(inner.transform, false);
            GameObject attachment = new GameObject("Runtime attachment");
            _created.Add(attachment);
            attachment.transform.SetParent(socket.transform, false);
            GameObject nested = new GameObject("Nested collider");
            nested.transform.SetParent(attachment.transform, false);
            Collider collider = nested.AddComponent<BoxCollider>();
            Assert.That(GameManager.TryGetCharacterCollider(collider, out ActorRef owner), Is.True);
            Assert.That(owner, Is.EqualTo(generation));

            attachment.transform.SetParent(innerSocket.transform, false);
            Assert.That(GameManager.TryGetCharacterCollider(collider, out owner), Is.True);
            Assert.That(owner, Is.EqualTo(inner.Actor));

            attachment.transform.SetParent(null, false);
            Assert.That(GameManager.TryGetCharacterCollider(collider, out _), Is.False);
            Assert.That(GameManager.TryGetCharacterCollider(outer.Body, out owner), Is.True);
            Assert.That(owner, Is.EqualTo(generation));
            Object.DestroyImmediate(collider);
            Assert.That(GameManager.TryGetCharacterCollider(collider, out _), Is.False);
        }

        [Test, Performance]
        public void ColliderLookup_DuringRepeatedAttachmentChanges_DoesNotAllocate()
        {
            const string sample = "CharacterColliderAttachment.Lookup";
            CharacterActor3D character = CreateActor3D(CharacterBelong.Enemy, CharacterFeature.Minion);
            GameObject equipment = new GameObject("Runtime equipment");
            _created.Add(equipment);
            Collider collider = equipment.AddComponent<BoxCollider>();
            Transform attachment = equipment.transform;
            Transform parent = character.transform;
            ActorRef attached = default;
            bool detached = false;

            Measure.Method(() =>
            {
                attachment.SetParent(parent, false);
                GameManager.TryGetCharacterCollider(collider, out attached);
                attachment.SetParent(null, false);
                detached = !GameManager.TryGetCharacterCollider(collider, out _);
            }).SampleGroup(sample).WarmupCount(16).MeasurementCount(8).IterationsPerMeasurement(1).GC().Run();

            Assert.That(attached, Is.EqualTo(character.Actor));
            Assert.That(detached, Is.True);
            List<double> allocations = PerformanceTest.GetSampleGroup(sample + ".GC()").Samples;
            Assert.That(allocations, Is.Not.Empty);
            Assert.That(allocations, Is.All.EqualTo(0d));
        }

        [Test]
        public void ColliderLookup_WhenColliderIsTerrain_HasNoActor()
        {
            GameObject terrain = new GameObject("Terrain");
            _created.Add(terrain);
            Collider surface = terrain.AddComponent<BoxCollider>();
            Assert.That(GameManager.TryGetCharacterCollider(surface, out ActorRef actor), Is.False);
            Assert.That(actor.IsValid, Is.False);
        }

        [UnityTest]
        public IEnumerator Registered3DActor_IsExcludedFromLegacyObservationAndProjectiles()
        {
            BaseCharacter caster = CreateActor2D(CharacterBelong.Ally, new Vector2(-6f, 0f));
            BaseCharacter nearby2D = CreateActor2D(CharacterBelong.Enemy, Vector2.zero);
            CharacterActor3D nearby3D = CreateActor3D(CharacterBelong.Enemy, CharacterFeature.Minion);
            yield return null;
            GameManager.Instance.SimulationTick(0f, Time.time);

            Assert.IsTrue(GameManager.Actors.TryGet(caster.ObjectHash, out ActorRef source));
            Assert.IsTrue(GameManager.Actors.TryGet(nearby2D.ObjectHash, out ActorRef other2D));
            Assert.IsTrue(GameManager.Observation.Contains(other2D));
            Assert.IsFalse(GameManager.Observation.Contains(nearby3D.Actor));
            Assert.IsFalse(GameManager.TargetRelations.SetTarget(source, nearby3D.Actor));
            Assert.IsFalse(GameManager.TryGetTargetOffset(caster.ObjectHash, nearby3D.ObjectHash, out _));

            MagicDefinition magic = new MagicDefinition
            {
                magicType = MagicType.Attack,
                attackElement = Element.Slash,
                motionValue = 1f,
                bulletProfile = new BulletProfile
                {
                    moveType = BulletMoveType.Homing,
                    lifeTime = 5f,
                    hitLimit = 4,
                    perTargetHitLimit = 1,
                    explodeRadius = 1.5f
                }
            };
            Assert.IsNull(_projectiles.SpawnProjectile(nearby3D.Actor, magic, Vector2.zero, Vector2.right));
            ProjectileController shot = _projectiles.SpawnProjectile(source, magic, Vector2.zero, Vector2.right, nearby3D.Actor);
            Assert.IsNotNull(shot);
            Assert.IsFalse(shot.CoreProjectile.TargetRef.IsValid);
            Assert.IsFalse(shot.CoreProjectile.ExplicitTargetRef.IsValid);
            _projectiles.ProcessExplosion(shot.CoreProjectile, shot.CapturedMagic);
            Assert.That(GameManager.Data.GetVitals(other2D.Hash).currentHp, Is.LessThan(100));
            Assert.AreEqual(100, GameManager.Data.GetVitals(nearby3D.Actor.Hash).currentHp);
        }

        private CharacterActor3D CreateActor3D(CharacterBelong belong, CharacterFeature feature, bool withChildCollider = false)
        {
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(belong, feature);
            _created.Add(info);
            GameObject actorObject = new GameObject("3D actor");
            _created.Add(actorObject);
            actorObject.SetActive(false);
            if (withChildCollider)
            {
                GameObject child = new GameObject("Child collider");
                child.transform.SetParent(actorObject.transform, false);
                child.AddComponent<BoxCollider>();
            }
            CharacterActor3D actor = actorObject.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(info);
            actorObject.SetActive(true);
            return actor;
        }

        private BaseCharacter CreateActor2D(CharacterBelong belong, Vector2 position)
        {
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(belong, CharacterFeature.Minion);
            info.name = $"2D actor {_created.Count}";
            _created.Add(info);
            GameObject actorObject = TestSceneHelper.CreateBaseCharacterObjectWithDamageReceiver(info, position);
            _created.Add(actorObject);
            BaseCharacter actor = actorObject.GetComponent<BaseCharacter>();
            actor.Rigidbody.gravityScale = 0f;
            return actor;
        }
    }
}
