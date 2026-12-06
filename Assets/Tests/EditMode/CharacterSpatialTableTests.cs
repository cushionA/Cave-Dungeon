using Game.Core;
using NUnit.Framework;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools.Constraints;
using Is = NUnit.Framework.Is;

namespace Game.Tests.EditMode
{
    public class CharacterSpatialTableTests
    {
        private const int k_RowBytes = 16;
        private CharacterSpatialTable _table;

        [SetUp]
        public void SetUp() => _table = new CharacterSpatialTable(16);

        [TearDown]
        public void TearDown() => _table.Dispose();

        private static ActorPose3D Pose(float x) => new ActorPose3D(new Vector3(x, 0f, 0f), x);
        private static ActorMotion3D Motion(float x) => new ActorMotion3D(Vector3.one * x, 1, ActorMotionFlags.Sampled, 0);
        private static ActorBody3D Body(float x) => new ActorBody3D(new Vector3(x, 1f, 0f), 0.3f);

        private void AddAndWrite(ActorRef actor, float x)
        {
            Assert.That(_table.Add(actor), Is.True);
            Assert.That(_table.TryGetSlot(actor, out int slot), Is.True);
            _table.Write(slot, Pose(x), Motion(x), Body(x));
        }

        [Test]
        public void CharacterSpatialTable_WhenActorAdded_FindsRowOnlyForSameGenerationAfterWrite()
        {
            ActorRef actor = new ActorRef(11, 1);
            Assert.That(_table.Add(actor), Is.True);
            Assert.That(_table.Add(new ActorRef(11, 2)), Is.False, "同じハッシュの二重登録");
            Assert.That(_table.Add(default), Is.False);

            Assert.That(_table.TryGetSlot(new ActorRef(11, 2), out _), Is.False, "世代が違う参照");
            Assert.That(_table.TryGetSampled(actor, out _, out _, out _), Is.False, "未書き込みの行");

            Assert.That(_table.TryGetSlot(actor, out int slot), Is.True);
            _table.Write(slot, Pose(3f), Motion(3f), Body(3f));
            Assert.That(_table.TryGetSampled(actor, out ActorPose3D pose, out ActorMotion3D motion, out ActorBody3D body), Is.True);
            Assert.That(pose.feet, Is.EqualTo(new Vector3(3f, 0f, 0f)));
            Assert.That(motion.velocity, Is.EqualTo(Vector3.one * 3f));
            Assert.That(body.center, Is.EqualTo(new Vector3(3f, 1f, 0f)));

            _table.ClearRow(slot);
            Assert.That(_table.TryGetSampled(actor, out _, out _, out _), Is.False, "3D以外に戻った行");
        }

        [Test]
        public void CharacterSpatialTable_WhenMiddleRowRemoved_MovesLastRowWithItsValues()
        {
            ActorRef first = new ActorRef(1, 1);
            ActorRef middle = new ActorRef(2, 2);
            ActorRef last = new ActorRef(3, 3);
            AddAndWrite(first, 1f);
            AddAndWrite(middle, 2f);
            AddAndWrite(last, 3f);

            Assert.That(_table.Remove(middle.Hash), Is.True);
            Assert.That(_table.Remove(middle.Hash), Is.False);

            Assert.That(_table.Count, Is.EqualTo(2));
            Assert.That(_table.TryGetSlot(middle, out _), Is.False);
            Assert.That(_table.TryGetSlot(last, out int moved), Is.True);
            Assert.That(moved, Is.EqualTo(1));
            Assert.That(_table.ActorAt(moved), Is.EqualTo(last));
            Assert.That(_table.TryGetSampled(last, out ActorPose3D pose, out _, out ActorBody3D body), Is.True);
            Assert.That(pose.feet.x, Is.EqualTo(3f));
            Assert.That(body.center.x, Is.EqualTo(3f));
            Assert.That(_table.TryGetSampled(first, out ActorPose3D kept, out _, out _), Is.True);
            Assert.That(kept.feet.x, Is.EqualTo(1f));
        }

        [Test]
        public void CharacterSpatialTable_WhenBodyUsesLayer31_PreservesMotionFlagsAndPlanarPosition()
        {
            ActorRef actor = new ActorRef(21, 1);
            ActorMotionFlags flags = ActorMotionFlags.None;
            foreach (ActorMotionFlags value in System.Enum.GetValues(typeof(ActorMotionFlags))) { flags |= value; }
            Assert.That(_table.Add(actor), Is.True);
            Assert.That(_table.TryGetPlanarPosition(actor.Hash, out _), Is.False);
            Assert.That(_table.TryGetSlot(actor, out int slot), Is.True);
            _table.Write(slot, new ActorPose3D(new Vector3(-3f, 4f, 7f), 0f),
                new ActorMotion3D(default, 1, flags, 0, bodyLayer: 31), default);

            Assert.That(_table.TryGetSampled(actor, out _, out ActorMotion3D motion, out _), Is.True);
            Assert.That(motion.BodyLayer, Is.EqualTo(31));
            Assert.That(motion.flags, Is.EqualTo(flags));
            Assert.That(_table.TryGetPlanarPosition(actor.Hash, out Vector2 position), Is.True);
            Assert.That(position, Is.EqualTo(new Vector2(-3f, 7f)));
        }

        [TestCase(-1)]
        [TestCase(32)]
        public void ActorMotion_WhenBodyLayerIsOutOfRange_RejectsTheValue(int layer)
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                new ActorMotion3D(default, 1, ActorMotionFlags.Sampled, 0, layer));
        }

        [Test]
        public void GetPlanarPosition_WhenSpatialSampleIsMissing_ReturnsTheLegacyXYPosition()
        {
            const int hash = 22;
            CharacterVitals vitals = new CharacterVitals { position = new Vector2(4f, -5f) };
            using SoACharaDataDic data = new SoACharaDataDic(16);
            data.Add(hash, vitals, default, default, default);
            Assert.That(data.GetPlanarPosition(hash), Is.EqualTo(vitals.position));

            using GameManagerCore world = new GameManagerCore();
            world.Initialize(16);
            world.RegisterCharacter(hash, vitals, default, default, default);
            Assert.That(world.Spatial.Count, Is.EqualTo(1));
            Assert.That(world.Spatial.TryGetPlanarPosition(hash, out _), Is.False);
            Assert.That(world.Data.GetPlanarPosition(hash), Is.EqualTo(vitals.position));
        }

        [Test]
        public void CharacterSpatialTable_WhenCapacityExceeded_GrowsAndKeepsEveryRow()
        {
            const int k_Actors = 40;
            for (int i = 1; i <= k_Actors; i++) { AddAndWrite(new ActorRef(i, i), i); }

            Assert.That(_table.Capacity, Is.GreaterThanOrEqualTo(k_Actors));
            Assert.That(_table.Count, Is.EqualTo(k_Actors));
            Assert.That(_table.Poses.Length, Is.EqualTo(k_Actors), "読み取り用の列は登録数だけを含む");
            for (int i = 1; i <= k_Actors; i++)
            {
                Assert.That(_table.TryGetSampled(new ActorRef(i, i), out ActorPose3D pose, out _, out _), Is.True);
                Assert.That(pose.feet.x, Is.EqualTo((float)i));
            }
        }

        [Test]
        public void CharacterSpatialTable_RowStructs_AreSixteenBytesAndDisposeReleasesColumns()
        {
            Assert.That(UnsafeUtility.SizeOf<ActorPose3D>(), Is.EqualTo(k_RowBytes));
            Assert.That(UnsafeUtility.SizeOf<ActorMotion3D>(), Is.EqualTo(k_RowBytes));
            Assert.That(UnsafeUtility.SizeOf<ActorBody3D>(), Is.EqualTo(k_RowBytes));

            AddAndWrite(new ActorRef(5, 5), 5f);
            _table.Dispose();
            _table.Dispose();
            Assert.That(_table.IsDisposed, Is.True);
            Assert.That(_table.TryGetSlot(new ActorRef(5, 5), out _), Is.False);
            Assert.Throws<System.ObjectDisposedException>(() => _table.Add(new ActorRef(6, 6)));
        }

        [Test]
        public void SceneSlots_WhenLookingUpRegisteredScene_DoesNotAllocate()
        {
            Scene scene = SceneManager.GetActiveScene();
            SceneSlots slots = _table.Scenes;
            byte slot = slots.GetOrAdd(scene);
            Assert.That(slot, Is.Not.Zero);
            Assert.That(slots.GetOrAdd(scene), Is.EqualTo(slot));

            Assert.That(() =>
            {
                for (int lookup = 0; lookup < 64; lookup++) { slots.GetOrAdd(scene); }
            }, Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void CharacterSpatialIds_WhenObjectsRegistered_ResolveSameObjectAndRejectInvalidOnes()
        {
            Scene scene = SceneManager.GetActiveScene();
            Assert.That(_table.Scenes.GetOrAdd(default), Is.EqualTo(0));
            byte slot = _table.Scenes.GetOrAdd(scene);
            Assert.That(slot, Is.Not.EqualTo(0));
            Assert.That(_table.Scenes.GetOrAdd(scene), Is.EqualTo(slot));
            Assert.That(_table.Scenes.TryGetScene(slot, out Scene resolved, out PhysicsScene world), Is.True);
            Assert.That(resolved, Is.EqualTo(scene));
            Assert.That(world, Is.EqualTo(scene.GetPhysicsScene()));
            Assert.That(_table.Scenes.TryGetScene(0, out _, out _), Is.False);

            GameObject floor = new GameObject("Spatial id floor");
            try
            {
                BoxCollider collider = floor.AddComponent<BoxCollider>();
                Assert.That(_table.Surfaces.GetOrAdd(null), Is.EqualTo(0));
                ushort id = _table.Surfaces.GetOrAdd(collider);
                Assert.That(id, Is.Not.EqualTo(0));
                Assert.That(_table.Surfaces.GetOrAdd(collider), Is.EqualTo(id));
                Assert.That(_table.Surfaces.Resolve(id), Is.SameAs(collider));

                Object.DestroyImmediate(floor);
                Assert.That(_table.Surfaces.Resolve(id), Is.Null, "破棄されたコライダー");
            }
            finally
            {
                if (floor != null) { Object.DestroyImmediate(floor); }
            }
        }

        [Test]
        public void ColliderIds_WhenBatchNeedsMoreIds_ReclaimsOnlyDestroyedCollider()
        {
            const int needed = ushort.MaxValue - 1;
            GameObject liveFloor = new GameObject("Live floor");
            GameObject destroyedFloor = new GameObject("Destroyed floor");
            GameObject replacementFloor = new GameObject("Replacement floor");
            try
            {
                ColliderIdRegistry surfaces = _table.Surfaces;
                BoxCollider live = liveFloor.AddComponent<BoxCollider>();
                BoxCollider destroyed = destroyedFloor.AddComponent<BoxCollider>();
                ushort liveId = surfaces.GetOrAdd(live);
                ushort destroyedId = surfaces.GetOrAdd(destroyed);
                Assert.That(surfaces.Count, Is.EqualTo(2));
                Assert.That(surfaces.HasCapacityFor(1), Is.True);
                Assert.That(surfaces.HasCapacityFor(needed), Is.False);
                Object.DestroyImmediate(destroyedFloor);
                Assert.That(surfaces.Resolve(destroyedId), Is.Null);

                surfaces.ReclaimDestroyedIfNeeded(needed);

                Assert.That(surfaces.Count, Is.EqualTo(1));
                Assert.That(surfaces.HasCapacityFor(needed), Is.True);
                Assert.That(surfaces.Resolve(liveId), Is.SameAs(live));
                Assert.That(surfaces.GetOrAdd(live), Is.EqualTo(liveId));
                Assert.That(surfaces.Resolve(destroyedId), Is.Null);
                BoxCollider replacement = replacementFloor.AddComponent<BoxCollider>();
                Assert.That(surfaces.GetOrAdd(replacement), Is.EqualTo(destroyedId));
                Assert.That(surfaces.Resolve(destroyedId), Is.SameAs(replacement));
                Assert.That(surfaces.Resolve(liveId), Is.SameAs(live));
                Assert.That(surfaces.Count, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(liveFloor);
                if (destroyedFloor != null) { Object.DestroyImmediate(destroyedFloor); }
                Object.DestroyImmediate(replacementFloor);
            }
        }
    }
}
