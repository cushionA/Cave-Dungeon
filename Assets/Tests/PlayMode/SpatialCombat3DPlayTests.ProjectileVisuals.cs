using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using Unity.PerformanceTesting;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [UnityTest, Performance]
        public IEnumerator ProjectileReflection3D_ProfilesArtAcrossExpiredCasts()
        {
            var (knight, sister) = CreateShieldPair();
            yield return null;
            using ProfilerRecorder gc = AllocationRecorder();
            HashSet<Sprite> sprites = new();
            HashSet<Texture2D> textures = new();
            for (int cast = 0; cast < 7; cast++)
            {
                gc.Start();
                long start = Stopwatch.GetTimestamp();
                bool activated = ProjectileReflectionShield3D.TryActivate(sister, knight, 0.02f, 0.75f);
                long elapsed = Stopwatch.GetTimestamp() - start;
                long allocations = FinishAllocationCount(gc);
                Assert.That(activated, Is.True);
                Sprite art = ActiveShieldArt(_room);
                int newSprites = sprites.Add(art) ? 1 : 0;
                int newTextures = textures.Add(art.texture) ? 1 : 0;
                string group = cast == 0 ? "ReflectShield.Cold" : "ReflectShield.Warm";
                Measure.Custom(new SampleGroup(group + ".NativeSprites", SampleUnit.Undefined), newSprites);
                Measure.Custom(new SampleGroup(group + ".NativeTextures", SampleUnit.Undefined), newTextures);
                Measure.Custom(new SampleGroup(group + ".Activate", SampleUnit.Millisecond), elapsed * 1000d / Stopwatch.Frequency);
                Measure.Custom(new SampleGroup(group + ".GCAllocations", SampleUnit.Undefined), allocations);
                Assert.That(newSprites + newTextures, Is.EqualTo(cast == 0 ? 2 : 0));
                yield return new WaitForSeconds(0.04f);
                yield return null;
                Assert.That(_room.GetRootGameObjects().Any(root => root.name == "[Reflection Shield]" && root.activeSelf), Is.False);
            }
        }

        private static Sprite ActiveShieldArt(Scene scene)
            => scene.GetRootGameObjects().Single(root => root.name == "[Reflection Shield]" && root.activeSelf)
                .GetComponent<SpriteRenderer>().sprite;

        [UnityTest, Performance]
        public IEnumerator ProjectileVisuals3D_RepeatedSingleAndSpreadShotsReuseTheWarmVolley()
        {
            CharacterActor3D owner = CreateActor(_room, "Volley caster", Vector3.zero);
#if UNITY_EDITOR
            GameObject template = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/MyAsset/Data/PLACEHOLDER_Bolt3D.prefab");
            Assert.That(template, Is.Not.Null);
#else
            GameObject template = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(template, _room);
#endif
            yield return null;
            ProjectileManager3D manager = GameManager.Projectiles3D;
            AttackContext context = VisualTestContext(owner);
            AttackProfile3D shape = new AttackProfile3D { projectileRadius = 0.12f };
            MagicDefinition magic = VisualTestMagic(template);
            using ProfilerRecorder gc = AllocationRecorder();
            HashSet<GameObject> seen = new();
            for (int wave = 0; wave <= 12; wave++)
            {
                bool cold = wave == 0;
                magic.bulletCount = wave % 2 == 0 ? 4 : 1;
                gc.Start();
                long start = Stopwatch.GetTimestamp();
                manager.SpawnSpread(_room, Vector3.up, Vector3.forward, 40f, shape, magic, default, context, default, default);
                long elapsed = Stopwatch.GetTimestamp() - start;
                long allocations = FinishAllocationCount(gc);

                GameObject[] visible = VisualRoots(_room).Where(root => root.activeSelf).ToArray();
                Assert.That(visible.Length, Is.EqualTo(magic.bulletCount));
                int newVisuals = visible.Count(root => seen.Add(root));
                gc.Start();
                start = Stopwatch.GetTimestamp();
                manager.SimulationTick(0.2f);
                elapsed += Stopwatch.GetTimestamp() - start;
                allocations += FinishAllocationCount(gc);
                string group = cold ? "Projectile.ColdSpread" : magic.bulletCount == 1 ? "Projectile.WarmSingle" : "Projectile.WarmSpread";
                Measure.Custom(new SampleGroup(group + ".NativeRoots", SampleUnit.Undefined), newVisuals);
                Measure.Custom(new SampleGroup(group + ".SpawnAndRetire", SampleUnit.Millisecond), elapsed * 1000d / Stopwatch.Frequency);
                Measure.Custom(new SampleGroup(group + ".GCAllocations", SampleUnit.Undefined), allocations);
                Assert.That(newVisuals, Is.EqualTo(cold ? 4 : 0));
                Assert.That(manager.ActiveCount, Is.Zero);
                yield return null;
                Assert.That(visible.All(root => root != null && !root.activeSelf), Is.True);
            }

            yield return SceneManager.UnloadSceneAsync(_room);
            Assert.That(seen.All(root => root == null), Is.True);
        }

        [UnityTest]
        public IEnumerator ProjectileVisuals3D_VolleyAboveIdleLimit_DestroysVisualsBeyondTheLimit()
        {
            CharacterActor3D owner = CreateActor(_room, "Volley caster", Vector3.zero);
            GameObject template = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(template, _room);
            yield return null;
            ProjectileManager3D manager = GameManager.Projectiles3D;
            MagicDefinition magic = VisualTestMagic(template);
            magic.bulletCount = PooledCombatVisual3D.k_MaxIdlePerPrefab + 8;

            manager.SpawnSpread(_room, Vector3.up, Vector3.forward, 40f, new AttackProfile3D { projectileRadius = 0.12f },
                magic, default, VisualTestContext(owner), default, default);
            Assert.That(VisualRoots(_room).Count(root => root.activeSelf), Is.EqualTo(magic.bulletCount));
            manager.SimulationTick(0.2f);
            Assert.That(manager.ActiveCount, Is.Zero);
            yield return null;

            GameObject[] idle = VisualRoots(_room).ToArray();
            Assert.That(idle.Length, Is.EqualTo(PooledCombatVisual3D.k_MaxIdlePerPrefab));
            Assert.That(idle.All(root => !root.activeSelf), Is.True);
        }

        [UnityTest]
        public IEnumerator ProjectileVisuals3D_AddressableViewAndHitCue_UseWorldPreloadAcrossRoomUnload()
        {
            const string boltGuid = "d5a11a461223b1241986230b56e5e789";
            yield return GameManager.Instance.PreloadCombatAssetsAsync().ToCoroutine();
            GameObject template = GameManager.ResolveCombatPrefab3D(boltGuid, null);
            Assert.That(template, Is.Not.Null);

            GameObject dot = GameManager.ResolveCombatPrefab3D("11909815ab7f96f83aeb5580f0d19121", null);
            Assert.That(dot, Is.Not.Null);
            Assert.That(dot.GetComponent<SpriteRenderer>().sprite, Is.Not.Null);
            CollectionAssert.AreEquivalent(new[] { typeof(Transform), typeof(SpriteRenderer) },
                dot.GetComponentsInChildren<Component>(true).Select(component => component.GetType()));

            GameManager.Instance.PrewarmProjectileVisuals(_room);
            GameObject[] warmed = VisualRoots(_room).ToArray();
            Assert.That(warmed.Count(root => root.transform.GetChild(0).name == template.name + "(Clone)"), Is.EqualTo(4));
            Assert.That(warmed.All(root => !root.activeSelf), Is.True);

            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Target", new Vector3(0f, 0.1f, 5f));
            AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
            attack.projectileInfo.projectilePrefabReference = new AssetReferenceGameObject(boltGuid);
            attack.effectSoundInfo.hitEffectReference = new AssetReferenceGameObject(boltGuid);
            yield return null;
            SynchronizeWorld(_room);

            Assert.That(GameManager.Actions.Execute3D(caster, attack, out long cast), Is.True);
            Step(0.22f);
            GameObject shot = VisualRoots(_room).Single(root => root.activeSelf);
            CollectionAssert.Contains(warmed, shot);
            Assert.That(shot.transform.GetChild(0).name, Is.EqualTo(template.name + "(Clone)"));
            Step(0.55f);
            AssertSingleHit(caster, target, cast);
            GameObject emission = _room.GetRootGameObjects().Single(root => root.name == "[Attack Presentation 3D]");
            Assert.That(emission.transform.Find(template.name + "(Clone)"), Is.Not.Null);

            yield return SceneManager.UnloadSceneAsync(_room);
            Assert.That(shot == null && emission == null, Is.True);
            Assert.That(GameManager.ResolveCombatPrefab3D(boltGuid, null), Is.SameAs(template));
        }

        [UnityTest]
        public IEnumerator ProjectileVisuals3D_ParticlesAndTrails_HaveFreshStateOnEveryLaunch()
        {
            CharacterActor3D owner = CreateActor(_room, "Particle caster", Vector3.zero);
            GameObject template = new("Particle and trail template");
            SceneManager.MoveGameObjectToScene(template, _otherRoom);
            ParticleSystem particles = template.AddComponent<ParticleSystem>();
            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = false;
            GameObject trailChild = new("Trail");
            trailChild.transform.SetParent(template.transform, false);
            trailChild.AddComponent<TrailRenderer>();
            yield return null;

            ProjectileManager3D manager = GameManager.Projectiles3D;
            AttackContext context = VisualTestContext(owner);
            AttackProfile3D shape = new() { projectileRadius = 0.12f };
            MagicDefinition magic = VisualTestMagic(template);
            Assert.That(manager.Spawn(_room, Vector3.up, Vector3.forward, shape, magic, default, context, default), Is.True);
            GameObject root = VisualRoots(_room).Single(root => root.activeSelf);
            ParticleSystem instance = root.GetComponentInChildren<ParticleSystem>();
            TrailRenderer trail = root.GetComponentInChildren<TrailRenderer>();
            instance.Emit(1);
            trail.AddPosition(Vector3.up);
            trail.AddPosition(Vector3.up + Vector3.forward);
            Assert.That(instance.particleCount, Is.EqualTo(1));
            Assert.That(trail.positionCount, Is.GreaterThan(0));
            manager.SimulationTick(0.2f);

            magic.bulletProfile.spawnDelay = 0.1f;
            for (int cast = 0; cast < 6; cast++)
            {
                Assert.That(manager.Spawn(_room, 3f * Vector3.up, Vector3.right, shape, magic, default, context, default), Is.True);
                Assert.That(VisualRoots(_room).Single(), Is.SameAs(root));
                Assert.That(root.activeSelf || instance.isPlaying || trail.emitting, Is.False);
                Assert.That(instance.particleCount, Is.Zero);
                Assert.That(trail.positionCount, Is.Zero);
                manager.SimulationTick(0.11f);
                Assert.That(root.activeSelf && instance.isPlaying && trail.emitting, Is.True);
                manager.SimulationTick(0.2f);
            }

            yield return SceneManager.UnloadSceneAsync(_room);
            Assert.That(root == null, Is.True);
        }

        [UnityTest]
        public IEnumerator ProjectileVisuals3D_ResetFallbackRadiusHeadingAndDelayAndKeepPrefabPhysicsDisabled()
        {
            CharacterActor3D owner = CreateActor(_room, "Caster", Vector3.zero);
            yield return null;
            ProjectileManager3D manager = GameManager.Projectiles3D;
            AttackContext context = VisualTestContext(owner);
            AttackProfile3D shape = new AttackProfile3D { projectileRadius = 0.1f };
            MagicDefinition magic = VisualTestMagic(null);
            Assert.That(manager.Spawn(_room, Vector3.up, Vector3.forward, shape, magic, default, context, default), Is.True);
            GameObject sphere = VisualRoots(_room).Single();
            manager.SimulationTick(0.2f);

            shape.projectileRadius = 0.4f;
            magic.bulletProfile.spawnDelay = 0.5f;
            Vector3 start = new Vector3(3f, 4f, 5f);
            Assert.That(manager.Spawn(_room, start, Vector3.right, shape, magic, default, context, default), Is.True);
            Assert.That(VisualRoots(_room).Single(), Is.SameAs(sphere));
            Assert.That(sphere.activeSelf, Is.False);
            Assert.That(sphere.transform.position, Is.EqualTo(start));
            Assert.That(Vector3.Dot(sphere.transform.forward, Vector3.right), Is.GreaterThan(0.999f));
            Assert.That(sphere.transform.GetChild(0).localScale, Is.EqualTo(Vector3.one * 0.8f));
            manager.SimulationTick(0.51f);
            Assert.That(sphere.activeSelf, Is.True);
            manager.SimulationTick(0.2f);

            GameObject template = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(template, _room);
            Rigidbody templatePhysics = template.AddComponent<Rigidbody>();
            magic = VisualTestMagic(template);
            GameObject last = null;
            for (int cast = 0; cast < 2; cast++)
            {
                Assert.That(manager.Spawn(_room, start, Vector3.forward, shape, magic, default, context, default), Is.True);
                GameObject root = VisualRoots(_room).Single(item => item.activeSelf);
                Assert.That(root, Is.Not.SameAs(sphere));
                if (last != null) { Assert.That(root, Is.SameAs(last)); }
                Assert.That(root.GetComponentInChildren<Collider>().enabled, Is.False);
                Rigidbody body = root.GetComponentInChildren<Rigidbody>();
                Assert.That(body.isKinematic && !body.detectCollisions, Is.True);
                last = root;
                manager.SimulationTick(0.2f);
            }

            Assert.That(template.GetComponent<Collider>().enabled, Is.True);
            Assert.That(templatePhysics.isKinematic, Is.False);
            manager.enabled = false;
            yield return null;
            Assert.That(last == null && sphere == null, Is.True);
            Assert.That(template != null, Is.True);
        }

        [UnityTest]
        public IEnumerator ProjectileVisuals3D_FreshScriptedClonesKeepTheirLifecycleAndOtherRoomsShotsSurviveUnload()
        {
            CharacterActor3D owner = CreateActor(_room, "Caster", Vector3.zero);
            CharacterActor3D other = CreateActor(_otherRoom, "Other caster", Vector3.zero);
            GameObject template = new("Runtime visual template");
            SceneManager.MoveGameObjectToScene(template, _room);
            template.AddComponent<ConsumableEffectSceneRecorder>();
            yield return null;
            ProjectileManager3D manager = GameManager.Projectiles3D;
            AttackContext context = VisualTestContext(owner);
            AttackProfile3D shape = new AttackProfile3D { projectileRadius = 0.12f };
            MagicDefinition magic = VisualTestMagic(template);
            for (int cast = 0; cast < 2; cast++)
            {
                Assert.That(manager.Spawn(_room, Vector3.up, Vector3.right, shape, magic, default, context, default), Is.True);
                GameObject visual = VisualRoots(_room).Single(root => root.activeSelf);
                ConsumableEffectSceneRecorder instance = visual.GetComponentInChildren<ConsumableEffectSceneRecorder>();
                Assert.That(instance.AwakeScene, Is.EqualTo(_room));
                Assert.That(instance.EnableCount, Is.EqualTo(1));
                manager.SimulationTick(0.2f);
                yield return null;
                Assert.That(visual == null, Is.True);
            }

            magic = VisualTestMagic(null);
            magic.bulletProfile.lifeTime = 1f;
            Assert.That(manager.Spawn(_room, Vector3.up, Vector3.right, shape, magic, default, context, default), Is.True);
            Assert.That(manager.Spawn(_otherRoom, Vector3.up, Vector3.right, shape, magic, default,
                VisualTestContext(other), default), Is.True);
            GameObject otherVisual = VisualRoots(_otherRoom).Single();
            yield return SceneManager.UnloadSceneAsync(_room);
            Assert.That(manager.ActiveCount, Is.EqualTo(1));
            Assert.That(otherVisual.activeSelf, Is.True);
            manager.SimulationTick(1f);
            Assert.That(otherVisual.activeSelf, Is.False);
        }

        // Match the Performance Testing package's Measure.Method().GC() counter for main-thread allocations.
        private static ProfilerRecorder AllocationRecorder()
        {
            ProfilerRecorder gc = new(ProfilerCategory.Memory, "GC.Alloc", 1,
                ProfilerRecorderOptions.WrapAroundWhenCapacityReached | ProfilerRecorderOptions.SumAllSamplesInFrame
                | ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            Assert.That(gc.Valid, Is.True);
            gc.Start();
            System.GC.KeepAlive(new byte[4096]);
            Assert.That(FinishAllocationCount(gc), Is.Positive, "The main-thread GC.Alloc counter must see a known allocation.");
            return gc;
        }

        private static long FinishAllocationCount(ProfilerRecorder gc)
        {
            gc.Stop();
            long count = gc.Count > 0 ? gc.GetSample(0).Count : 0;
            gc.Reset();
            return count;
        }

        private static IEnumerable<GameObject> VisualRoots(Scene scene)
            => scene.GetRootGameObjects().Where(root => root.name == "[Projectile 3D]");

        private static AttackContext VisualTestContext(CharacterActor3D owner)
            => AttackContext.Capture(owner.Actor, default, 1f, GameManager.Data.GetFlags(owner.Actor.Hash).Belong,
                null, targetRelations: AttackTargetRelation.All);

        private static MagicDefinition VisualTestMagic(GameObject template)
            => new MagicDefinition
            {
                magicType = MagicType.Attack,
                projectilePrefab = template,
                bulletProfile = new BulletProfile { moveType = BulletMoveType.Straight, speed = 5f, lifeTime = 0.1f },
            };
    }
}
