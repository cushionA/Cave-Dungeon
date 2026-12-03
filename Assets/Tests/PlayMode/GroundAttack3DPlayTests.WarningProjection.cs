using System;
using System.Collections;
using Game.Runtime;
using NUnit.Framework;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Game.Tests.PlayMode
{
    public sealed partial class GroundAttack3DPlayTests
    {
        [UnityTest]
        public IEnumerator WarningProjection_ClipsToTheMovingBoxFaceAndKeepsSimultaneousTexturesIndependent()
        {
            var platform = NewRoomObject("Moving platform", Vector3.up * 4f);
            platform.AddComponent<Rigidbody>().isKinematic = true;
            BoxCollider deck = CreateFloor("Deck", 4f, 10f);
            deck.transform.SetParent(platform.transform, true);
            var caster = CreateActor("Deck caster", new Vector3(0f, 4.15f, 0f));
            Settle(caster);
            Assert.That(caster.Motor.Ground.Surface, Is.SameAs(deck));
            Assert.IsTrue(GroundAttack3D.TryCreate(caster, 2f, out var blast));

            int before = GroundAttack3D.SurfaceProbeCount;
            GameObject wide = blast.ShowWarning();
            Assert.That(GroundAttack3D.SurfaceProbeCount - before, Is.LessThanOrEqualTo(2 * 64));
            Texture2D wideTexture = wide.GetComponent<SpriteRenderer>().sprite.texture;
            AssertMatchesNativePixels(blast, 2f, wideTexture);
            Color32[] original = wideTexture.GetPixels32();

            deck.size = new Vector3(2.125f, 0.5f, 10f);
            var next = CreateFloor("Adjacent collider on the same body", 4f, 3f);
            next.transform.position += Vector3.right * 2.5625f;
            next.transform.SetParent(platform.transform, true);
            platform.transform.SetPositionAndRotation(new Vector3(14f, 3f, -6f), Quaternion.Euler(11f, 23f, -7f));
            Physics.SyncTransforms();
            before = GroundAttack3D.SurfaceProbeCount;
            GameObject tilted = blast.ShowWarning();
            Assert.That(GroundAttack3D.SurfaceProbeCount - before, Is.LessThan(3228));
            Texture2D tiltedTexture = tilted.GetComponent<SpriteRenderer>().sprite.texture;
            AssertMatchesNativePixels(blast, 2f, tiltedTexture);
            Assert.That(tiltedTexture.GetPixels32(), Is.Not.EqualTo(original));
            CollectionAssert.AreEqual(original, wideTexture.GetPixels32());
            Object.Destroy(tilted);
            yield return null;
            yield return null;
            Assert.That(tiltedTexture == null, Is.True);
            Assert.That(wideTexture != null, Is.True);
        }

        [UnityTest]
        public IEnumerator WarningProjection_PreservesAGapBetweenFacesOfOneMeshCollider()
        {
            var surface = NewRoomObject("Two ledges in one collider", Vector3.up * 4f);
            surface.layer = LayerMask.NameToLayer("Ground");
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(-3, 0, -4), new Vector3(-3, 0, 4), new Vector3(-0.25f, 0, 4), new Vector3(-0.25f, 0, -4),
                    new Vector3(0.25f, 0, -4), new Vector3(0.25f, 0, 4), new Vector3(3, 0, 4), new Vector3(3, 0, -4) },
                triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 },
            };
            try
            {
                var collider = surface.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh;
                var caster = CreateActor("Left ledge caster", new Vector3(-0.85f, 4.15f, 0));
                Settle(caster);
                Assert.That(caster.Motor.Ground.Surface, Is.SameAs(collider));
                Assert.IsTrue(GroundAttack3D.TryCreate(caster, 2f, out var blast));
                GameObject warning = blast.ShowWarning();
                AssertMatchesNativePixels(blast, 2f, warning.GetComponent<SpriteRenderer>().sprite.texture);
            }
            finally { Object.Destroy(mesh); }
            yield return null;
        }

        private static void AssertMatchesNativePixels(GroundAttack3D area, float radius, Texture2D texture)
        {
            int size = texture.width;
            Assert.That((size, texture.height), Is.EqualTo((64, 64)));
            var supported = new bool[size * size];
            Vector3 right = area.Rotation * Vector3.right;
            Vector3 up = area.Rotation * Vector3.up;
            Vector3 normal = area.Normal;
            Vector3 center = area.Center;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) * (2f / size) - 1f;
                    float v = (y + 0.5f) * (2f / size) - 1f;
                    Vector3 samplePoint = center + (right * u + up * v) * radius;
                    supported[y * size + x] = u * u + v * v <= 1f
                        && area.Surface.Raycast(new Ray(samplePoint + normal * 0.08f, -normal), out var hit, 0.16f)
                        && Vector3.Dot(hit.normal, normal) > 0.9f;
                }
            }

            Color32[] actual = texture.GetPixels32();
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    bool edge = supported[i] && (x == 0 || x == size - 1 || y == 0 || y == size - 1
                        || !supported[i - 1] || !supported[i + 1] || !supported[i - size] || !supported[i + size]);
                    Color32 expected = supported[i] ? new Color32(255, 37, 34, edge ? (byte)215 : (byte)55) : default;
                    if (!actual[i].Equals(expected)) { Assert.Fail($"Warning pixel ({x}, {y}): expected {expected}, got {actual[i]}."); }
                }
            }
        }

        [UnityTest]
        public IEnumerator WarningProjection_WarmedBridgeCpuAndProbeCounts()
        {
            CreateFloor("Review bridge", 4f, 2f);
            CreateFloor("Review lower floor", 0f, 10f);
            var caster = CreateActor("Review caster", new Vector3(0f, 4.15f, 0f));
            Settle(caster);
            Assert.IsTrue(GroundAttack3D.TryCreate(caster, 2f, out var blast));
            const int samples = 31;
            var elapsed = new double[samples];
            var allocEvents = new long[samples];
            var allocBytes = new long[samples];
            var probeCounts = new int[samples];
            using var recorder = new ProfilerRecorder(ProfilerCategory.Memory, "GC.Alloc", 1,
                ProfilerRecorderOptions.WrapAroundWhenCapacityReached | ProfilerRecorderOptions.SumAllSamplesInFrame
                | ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            if (recorder.Valid) { recorder.Start(); }
            long calibrationStart = GC.GetAllocatedBytesForCurrentThread();
            var knownAllocation = new byte[4096];
            bool canReadBytes = GC.GetAllocatedBytesForCurrentThread() - calibrationStart >= 4096;
            if (recorder.Valid) { recorder.Stop(); }
            GC.KeepAlive(knownAllocation);
            yield return null;
            bool canCountAllocations = recorder.Valid && recorder.Count > 0 && recorder.GetSample(0).Count > 0;

            foreach (int count in new[] { 1, 2 })
            {
                var warnings = new GameObject[count];
                for (int sample = -3; sample < samples; sample++)
                {
                    if (canCountAllocations) { recorder.Reset(); recorder.Start(); }
                    long initialBytes = canReadBytes ? GC.GetAllocatedBytesForCurrentThread() : 0;
                    int before = GroundAttack3D.SurfaceProbeCount;
                    long start = Stopwatch.GetTimestamp();
                    for (int i = 0; i < count; i++) { warnings[i] = blast.ShowWarning(); }
                    long end = Stopwatch.GetTimestamp();
                    int queries = GroundAttack3D.SurfaceProbeCount - before;
                    long measuredBytes = canReadBytes ? GC.GetAllocatedBytesForCurrentThread() - initialBytes : 0;
                    if (canCountAllocations) { recorder.Stop(); }
                    foreach (var warning in warnings)
                    {
                        Assert.That(warning, Is.Not.Null);
                        Object.Destroy(warning);
                    }
                    yield return null;
                    yield return null;
                    if (sample < 0) { continue; }
                    elapsed[sample] = (end - start) * 1000d / Stopwatch.Frequency;
                    probeCounts[sample] = queries;
                    allocBytes[sample] = measuredBytes;
                    allocEvents[sample] = canCountAllocations && recorder.Count > 0 ? recorder.GetSample(0).Count : 0;
                }
                Array.Sort(elapsed);
                Array.Sort(probeCounts);
                Array.Sort(allocEvents);
                Array.Sort(allocBytes);
                string events = canCountAllocations ? allocEvents[15].ToString() : "unavailable";
                string bytes = canReadBytes ? allocBytes[15].ToString() : "unavailable";
                Debug.Log($"GROUND_WARNING bridge 64x64 simultaneous={count} n={samples}; probes min/median/max="
                    + $"{probeCounts[0]}/{probeCounts[15]}/{probeCounts[30]}; ms min/median/p95/max="
                    + $"{elapsed[0]:F3}/{elapsed[15]:F3}/{elapsed[29]:F3}/{elapsed[30]:F3}; calibrated GC events/bytes median={events}/{bytes}");
                Assert.That(probeCounts[0], Is.Positive);
                Assert.That(probeCounts[30], Is.LessThanOrEqualTo(count * 3228));
            }
        }
    }
}
