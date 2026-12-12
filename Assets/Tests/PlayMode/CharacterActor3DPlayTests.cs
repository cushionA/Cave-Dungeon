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

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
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
            CharacterActor3D actor = CreateActor3D(CharacterBelong.Ally, CharacterFeature.Player);
            ActorRef first = actor.Actor;
            Assert.IsTrue(first.IsValid);
            Assert.IsTrue(actor.IsAlive);
            Assert.AreSame(actor, GameManager.Data.GetManaged(first.Hash));
            Assert.AreSame(actor.GetComponent<DamageReceiver>(), actor.Damageable);
            Assert.AreSame(actor.GetComponent<CharacterMotor3D>(), actor.Motor);
            Assert.AreSame(actor.GetComponent<CharacterController>(), actor.Body);
            Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(first.Hash).Belong);

            GameManager.Data.GetResources(first.Hash).currentHp = 20;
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
        public IEnumerator Registration_WhenDamageReceiverAwakensBeforeActor_SharesKeyAcrossReenable()
        {
            GameObject actorObject = new GameObject("Actor assembled after receiver Awake");
            _created.Add(actorObject);
            DamageReceiver receiver = actorObject.AddComponent<DamageReceiver>();
            int key = receiver.ObjectHash;
            Assert.That(key, Is.Not.Zero);

            GameObject otherObject = new GameObject("Independent damage receiver");
            _created.Add(otherObject);
            DamageReceiver other = otherObject.AddComponent<DamageReceiver>();
            Assert.That(other.ObjectHash, Is.Not.Zero);
            Assert.That(other.ObjectHash, Is.Not.EqualTo(key));

            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo();
            _created.Add(info);
            CharacterActor3D actor = actorObject.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(info);
            Assert.That(actor.ObjectHash, Is.EqualTo(key));

            yield return null;
            ActorRef first = actor.Actor;
            Assert.That(first.IsValid, Is.True);
            Assert.That(first.Hash, Is.EqualTo(key));
            Assert.That(receiver.IsAlive, Is.True);

            actorObject.SetActive(false);
            Assert.That(actor.Actor.IsValid, Is.False);
            actorObject.SetActive(true);
            Assert.That(receiver.ObjectHash, Is.EqualTo(key));
            Assert.That(actor.Actor.IsValid, Is.True);
            Assert.That(actor.Actor.Hash, Is.EqualTo(key));
            Assert.That(actor.Actor, Is.Not.EqualTo(first));
        }

        [UnityTest]
        public IEnumerator ObjectKey_WhenLastComponentIsDestroyed_ReleasesLookup()
        {
            GameObject actorObject = new GameObject("Shared key lifetime");
            _created.Add(actorObject);
            CharacterActor3D actor = actorObject.AddComponent<CharacterActor3D>();
            DamageReceiver receiver = actor.Damageable;
            EntityId objectId = actorObject.GetEntityId();
            int key = actor.ObjectHash;
            Assert.That(ActorObjectKeys.TryGetKey(objectId, out int lookupKey), Is.True);
            Assert.That(lookupKey, Is.EqualTo(key));
            Assert.That(receiver.ObjectHash, Is.EqualTo(key));

            Object.Destroy(actor);
            yield return null;
            Assert.That(actor == null, Is.True);
            Assert.That(ActorObjectKeys.TryGetKey(objectId, out lookupKey), Is.True);
            Assert.That(lookupKey, Is.EqualTo(key));

            Object.Destroy(receiver);
            yield return null;
            Assert.That(receiver == null, Is.True);
            Assert.That(actorObject != null, Is.True);
            Assert.That(ActorObjectKeys.TryGetKey(objectId, out _), Is.False);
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
    }
}
