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
        public IEnumerator WarningProjection_FullCirclesFollowTiltedSupportAndRetireIndependently()
        {
            var platform = NewRoomObject("Moving platform", Vector3.up * 4f);
            platform.AddComponent<Rigidbody>().isKinematic = true;
            BoxCollider deck = CreateFloor("Deck", 4f, 2f);
            deck.transform.SetParent(platform.transform, true);
            var caster = CreateActor("Deck caster", new Vector3(0f, 4.15f, 1f));
            Settle(caster);
            Assert.That(caster.Motor.Ground.Surface, Is.SameAs(deck));
            Assert.IsTrue(GroundAttack3D.TryCreate(caster, 2f, out var wide));
            Assert.IsTrue(GroundAttack3D.TryCreate(caster, 0.75f, out var narrow));

            int before = GroundAttack3D.SurfaceProbeCount;
            var firstLease = _presentation.ShowGroundImpact(wide);
            GameObject first = firstLease.GameObject;
            GameObject second = _presentation.ShowGroundImpact(narrow).GameObject;
            Assert.That(GroundAttack3D.SurfaceProbeCount, Is.EqualTo(before));
            Sprite shared = first.GetComponent<SpriteRenderer>().sprite;
            Assert.That(second.GetComponent<SpriteRenderer>().sprite, Is.SameAs(shared));

            Vector3 localCenter = deck.transform.InverseTransformPoint(wide.Center);
            platform.transform.SetPositionAndRotation(new Vector3(14f, 3f, -6f), Quaternion.Euler(11f, 23f, -7f));
            Physics.SyncTransforms();
            yield return null;
            yield return null;
            Vector3 center = deck.transform.TransformPoint(localCenter);
            Assert.That(Vector3.Distance(center, wide.Center), Is.LessThan(0.002f));
            Assert.That(Vector3.Dot(first.transform.forward, deck.transform.up), Is.GreaterThan(0.999f));
            Assert.That(Vector3.Dot(second.transform.forward, deck.transform.up), Is.GreaterThan(0.999f));
            AssertFullCircleAt(first, wide, 2f, center + deck.transform.right * 1.5f);
            AssertFullCircleAt(second, narrow, 0.75f, center);
            Assert.That(GroundAttack3D.SurfaceProbeCount, Is.EqualTo(before));

            firstLease.Hide();
            yield return null;
            Assert.That(first.activeSelf, Is.False);
            Assert.That(second.activeInHierarchy, Is.True);
            Assert.That(second.GetComponent<SpriteRenderer>().sprite, Is.SameAs(shared));
            Assert.That(shared.texture != null, Is.True);
        }

        [UnityTest]
        public IEnumerator WarningProjection_ReusesTheSameComponentsAndIgnoresExpiredLeases()
        {
            BoxCollider floor = CreateFloor("Floor", 0f, 8f);
            var caster = CreateActor("Caster", new Vector3(0f, 0.15f, 0f));
            Settle(caster);
            Assert.IsTrue(GroundAttack3D.TryCreate(caster, 1f, out var firstArea));
            var first = _presentation.ShowGroundImpact(firstArea);
            GameObject original = first.GameObject;
            var renderer = original.GetComponent<SpriteRenderer>();
            var warning = original.GetComponent<GroundAttackWarning3D>();

            floor.enabled = false;
            yield return null;
            yield return null;
            Assert.IsFalse(original.activeSelf);
            floor.enabled = true;
            Settle(caster);
            Assert.IsTrue(GroundAttack3D.TryCreate(caster, 2f, out var nextArea));

            for (int i = 0; i < 32; i++)
            {
                var current = _presentation.ShowGroundImpact(nextArea);
                Assert.That(current.GameObject, Is.SameAs(original));
                Assert.That(original.GetComponent<SpriteRenderer>(), Is.SameAs(renderer));
                Assert.That(original.GetComponent<GroundAttackWarning3D>(), Is.SameAs(warning));
                Assert.That(original.transform.localScale.x, Is.EqualTo(4f));
                first.Hide();
                Assert.IsTrue(original.activeSelf, "A stale action or projectile must not hide the current warning.");
                current.Hide();
                current.Hide();
                Assert.IsFalse(original.activeSelf);
            }

            yield return null;
            Assert.That(original, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator WarningProjection_ContinuesAcrossAGapInOneMeshCollider()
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
                Vector3 gap = surface.transform.position;
                Assert.IsFalse(collider.Raycast(new Ray(gap + Vector3.up, Vector3.down), out _, 2f));
                int before = GroundAttack3D.SurfaceProbeCount;
                GameObject warning = _presentation.ShowGroundImpact(blast).GameObject;
                AssertFullCircleAt(warning, blast, 2f, gap);
                Assert.That(GroundAttack3D.SurfaceProbeCount, Is.EqualTo(before));
            }
            finally { Object.Destroy(mesh); }
            yield return null;
        }

        private void AssertFullCircleAt(GameObject warning, GroundAttack3D area, float radius, Vector3 inside)
        {
            SpriteRenderer renderer = warning.GetComponent<SpriteRenderer>();
            Assert.IsTrue(renderer.enabled && warning.activeInHierarchy);
            Sprite sprite = renderer.sprite;
            Assert.That(Vector3.Distance(renderer.bounds.center, area.Center), Is.LessThan(0.04f));
            Assert.That(Vector3.Dot(warning.transform.forward, area.Normal), Is.GreaterThan(0.999f));
            Vector3 extents = sprite.bounds.extents;
            Assert.That(renderer.transform.TransformVector(Vector3.right * extents.x).magnitude, Is.EqualTo(radius).Within(0.002f));
            Assert.That(renderer.transform.TransformVector(Vector3.up * extents.y).magnitude, Is.EqualTo(radius).Within(0.002f));

            // Even a headless player can check that the renderer uses the same full, unmasked disk.
            var another = _presentation.ShowGroundImpact(area);
            try { Assert.That(sprite, Is.SameAs(another.GameObject.GetComponent<SpriteRenderer>().sprite)); }
            finally { another.Hide(); }

            Vector3 local = renderer.transform.InverseTransformPoint(inside) - sprite.bounds.center;
            Vector2 normalized = new Vector2(local.x / extents.x, local.y / extents.y);
            Assert.That(normalized.sqrMagnitude, Is.LessThan(0.9f * 0.9f));
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) { return; }

            Texture2D source = sprite.texture;
            RenderTexture previous = RenderTexture.active;
            RenderTexture buffer = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32);
            var readable = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(source, buffer);
                RenderTexture.active = buffer;
                readable.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
                Color fill = readable.GetPixel(Mathf.FloorToInt((normalized.x + 1f) * source.width / 2f),
                    Mathf.FloorToInt((normalized.y + 1f) * source.height / 2f));
                Assert.That(fill.a, Is.InRange(0.1f, 0.4f), "The interior glows over the edge or gap.");
                Assert.That(fill.r, Is.GreaterThan(fill.g));
                Assert.That(readable.GetPixel(source.width - 2, source.height / 2).a, Is.GreaterThan(0.7f));
                Assert.That(readable.GetPixel(0, 0).a, Is.LessThan(0.01f));
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(buffer);
                Object.Destroy(readable);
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
                var warnings = new GroundAttackWarning3D.Lease[count];
                for (int sample = -3; sample < samples; sample++)
                {
                    if (canCountAllocations) { recorder.Reset(); recorder.Start(); }
                    long initialBytes = canReadBytes ? GC.GetAllocatedBytesForCurrentThread() : 0;
                    int before = GroundAttack3D.SurfaceProbeCount;
                    long start = Stopwatch.GetTimestamp();
                    for (int i = 0; i < count; i++) { warnings[i] = _presentation.ShowGroundImpact(blast); }
                    long end = Stopwatch.GetTimestamp();
                    int queries = GroundAttack3D.SurfaceProbeCount - before;
                    long measuredBytes = canReadBytes ? GC.GetAllocatedBytesForCurrentThread() - initialBytes : 0;
                    if (canCountAllocations) { recorder.Stop(); }
                    foreach (var warning in warnings)
                    {
                        Assert.That(warning.GameObject, Is.Not.Null);
                        warning.Hide();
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
                Debug.Log($"GROUND_WARNING bridge simultaneous={count} n={samples}; probes min/median/max="
                    + $"{probeCounts[0]}/{probeCounts[15]}/{probeCounts[30]}; ms min/median/p95/max="
                    + $"{elapsed[0]:F3}/{elapsed[15]:F3}/{elapsed[29]:F3}/{elapsed[30]:F3}; calibrated GC events/bytes median={events}/{bytes}");
                Assert.That(probeCounts[30], Is.Zero, "Drawing full disks must not query the floor.");
            }
        }
    }
}
