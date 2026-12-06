using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using Unity.PerformanceTesting;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator AttackPresentation3D_WithRegisteredMeleeAssets_PlaysOnceAtActivationAndHit()
        {
            CharacterActor3D attacker = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Target", new Vector3(0f, 0.1f, 2f));
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateAttack(AttackShape3D.Melee);
            EffectSoundInfo cue = CreateAttackPresentation();
            attack.effectSoundInfo = cue;
            Assert.That(GameManager.Actions.Execute3D(attacker, attack, out long swing), Is.True);
            attack.effectSoundInfo = default;
            Step(0.1f);
            Assert.That(FindCueSources(cue.attackSound), Is.Empty);
            Assert.That(FindCueSources(cue.hitSound), Is.Empty);

            Step(0.12f);
            AssertSingleHit(attacker, target, swing);
            AssertCue(cue.attackSound, cue.castEffect, attacker.Body.bounds.center);
            AssertCue(cue.hitSound, cue.hitEffect, target.Body.bounds.center);

            Step(0.5f);
            Assert.That(FindCueSources(cue.attackSound), Has.Count.EqualTo(1));
            Assert.That(FindCueSources(cue.hitSound), Has.Count.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator AttackPresentation3D_WithProjectileHitAfterShooterRetires_PlaysTheCapturedHitCue()
        {
            CharacterActor3D attacker = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Target", new Vector3(0f, 0.1f, 6f));
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
            EffectSoundInfo cue = CreateAttackPresentation();
            attack.effectSoundInfo = cue;
            Assert.That(GameManager.Actions.Execute3D(attacker, attack, out long shot), Is.True);
            Step(0.22f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            AssertCue(cue.attackSound, cue.castEffect, attacker.Body.bounds.center);
            Assert.That(FindCueSources(cue.hitSound), Is.Empty);

            ActorRef shooter = attacker.Actor;
            attacker.gameObject.SetActive(false);
            Assert.IsFalse(GameManager.Actions.TryGetAttackSettings(attack, ActionVariant.Default, out _),
                "The last shooter has retired. The in-flight shot must own its captured hit presentation.");
            AdvanceProjectileFlight(45);
            Assert.That(_hits, Has.Count.EqualTo(1));
            AssertHit(shooter, target, shot);
            AssertCue(cue.hitSound, cue.hitEffect, target.Body.bounds.center);
        }

        [UnityTest]
        public IEnumerator AttackPresentation3D_WhenInterruptedOrNoHitResolves_SkipsUnreachedCues()
        {
            CharacterActor3D attacker = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Target", new Vector3(0f, 0.1f, 2f));
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateAttack(AttackShape3D.Melee);
            EffectSoundInfo cue = CreateAttackPresentation();
            attack.effectSoundInfo = cue;
            Assert.That(GameManager.Actions.Execute3D(attacker, attack, out long interrupted), Is.True);
            Step(0.1f);
            Assert.That(GameManager.Actions.Execution.Cancel(interrupted, force: true), Is.True);
            Step(0.3f);
            Assert.That(FindCueSources(cue.attackSound), Is.Empty);
            Assert.That(FindCueSources(cue.hitSound), Is.Empty);

            target.transform.position += Vector3.forward * 5f;
            SynchronizeWorld(_room);
            Assert.That(GameManager.Actions.Execute3D(attacker, attack, out _), Is.True);
            Step(0.22f);
            AssertCue(cue.attackSound, cue.castEffect, attacker.Body.bounds.center);
            Assert.That(FindCueSources(cue.hitSound), Is.Empty);
            Step(0.4f);

            target.transform.position -= Vector3.forward * 5f;
            SynchronizeWorld(_room);
            GameManager.Actions.SetActionEffects(target.Actor.Hash, new[]
            {
                new ActionEffect { type = ActionEffectType.Invincible, duration = 1f },
            });
            Assert.That(GameManager.Actions.Execute3D(attacker, attack, out _), Is.True);
            Step(0.22f);
            Assert.That(FindCueSources(cue.attackSound), Has.Count.EqualTo(2));
            Assert.That(FindCueSources(cue.hitSound), Is.Empty);
            Assert.That(_hits, Is.Empty);
            AssertHealthy(target);
        }

        [UnityTest]
        public IEnumerator AttackPresentation3D_RecyclesOverlappingEmittersWhileGameTimeIsPaused()
        {
            CharacterActor3D attacker = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CreateActor(_room, "Target", new Vector3(0f, 0.1f, 2f));
            yield return null;
            SynchronizeWorld(_room);
            AudioClip clip = AudioClip.Create("Short attack sound", 800, 1, 8_000, false);
            _assets.Add(clip);
            AttackInfo attack = CreateAttack(AttackShape3D.Melee);
            GameObject effect = new GameObject("Paused cast effect");
            SceneManager.MoveGameObjectToScene(effect, _otherRoom);
            attack.effectSoundInfo = new EffectSoundInfo { attackSound = clip, hitSound = clip, castEffect = effect };
            Assert.That(GameManager.Actions.Execute3D(attacker, attack, out _), Is.True);
            Step(0.22f);
            List<AudioSource> first = FindCueSources(clip);
            Assert.That(first, Has.Count.EqualTo(2));
            Transform cast = first[0].transform.Find(effect.name + "(Clone)")
                ?? first[1].transform.Find(effect.name + "(Clone)");
            Assert.That(cast != null, Is.True);
            Vector3 effectPosition = cast.position;

            float originalScale = Time.timeScale;
            try
            {
                Time.timeScale = 0f;
                float timeout = Time.realtimeSinceStartup + 3f;
                while (FindCueSources(clip).Count > 0 && Time.realtimeSinceStartup < timeout) { yield return null; }
                foreach (AudioSource source in first)
                {
                    Assert.That(source != null, Is.True);
                    Assert.That(source.clip, Is.Null);
                }
                Assert.That(cast.gameObject.activeInHierarchy, Is.True);
                Assert.That(cast.position, Is.EqualTo(effectPosition));
            }
            finally { Time.timeScale = originalScale; }

            Step(0.5f);
            Assert.That(GameManager.Actions.Execute3D(attacker, attack, out _), Is.True);
            Step(0.22f);
            CollectionAssert.AreEquivalent(first, FindCueSources(clip));
            yield return SceneManager.UnloadSceneAsync(_room);
            foreach (AudioSource source in first) { Assert.That(source == null, Is.True); }
        }

        [UnityTest]
        public IEnumerator AttackPresentation3D_BurstAboveIdleLimit_DestroysEffectsBeyondTheLimit()
        {
            const string prefabName = "Burst hit effect";
            GameObject prefab = new(prefabName);
            SceneManager.MoveGameObjectToScene(prefab, _otherRoom);
            AttackPresentationCue cue = new(prefab, null);
            int limit = PooledCombatVisual3D.k_MaxIdlePerPrefab;
            int count = limit + 8;
            for (int i = 0; i < count; i++)
            {
                AttackPresentation3D.Play(_room, Vector3.right * i, Quaternion.identity, cue);
            }

            GameObject pool = _room.GetRootGameObjects().Single(root => root.name == "[Attack Presentation 3D]");
            GameObject[] effects = pool.transform.Cast<Transform>()
                .Where(child => child.name == prefabName + "(Clone)").Select(child => child.gameObject).ToArray();
            Assert.That(effects, Has.Length.EqualTo(count));
            Assert.That(effects.All(effect => effect.activeSelf), Is.True);

            yield return new WaitForSeconds(1.3f);
            yield return null;

            Assert.That(effects.Count(effect => effect != null), Is.EqualTo(limit));
            Assert.That(effects.All(effect => effect == null || !effect.activeSelf), Is.True);
        }

        [UnityTest, Performance]
        public IEnumerator AttackPresentation3D_ParticleExpiry_ReusesEffectWithoutAllocating()
        {
            const string effectName = "Pooled hit effect";
            const string cloneName = effectName + "(Clone)";
            GameObject templates = new("Inactive attack effect templates");
            SceneManager.MoveGameObjectToScene(templates, _otherRoom);
            templates.SetActive(false);
            // Prevent the scene template itself from running the authored Destroy stop action.
            GameObject effect = new(effectName);
            effect.transform.SetParent(templates.transform, false);
            ParticleSystem template = effect.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = template.main;
            main.playOnAwake = true;
            main.loop = false;
            main.duration = 0.4f;
            main.startLifetime = 2f;
            main.stopAction = ParticleSystemStopAction.Destroy;
            ParticleSystem.EmissionModule emission = template.emission;
            emission.enabled = false;
            AttackPresentationCue cue = new(effect, null);

            AttackPresentation3D.Play(_room, Vector3.zero, Quaternion.identity, cue);
            Transform pool = null;
            foreach (GameObject root in _room.GetRootGameObjects())
            {
                if (root.name == "[Attack Presentation 3D]") { pool = root.transform; break; }
            }
            Assert.That(pool, Is.Not.Null);
            ParticleSystem instance = pool.Find(cloneName).GetComponent<ParticleSystem>();
            instance.Emit(1);
            yield return new WaitForSeconds(1.3f);
            Assert.That(instance != null && instance.gameObject.activeInHierarchy, Is.True,
                "A live particle outlasts the old fixed effect lifetime.");

            using ProfilerRecorder gc = AllocationRecorder();
            for (int cast = 0; cast < 6; cast++)
            {
                instance.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                yield return null;
                yield return null;
                Assert.That(instance != null && !instance.gameObject.activeSelf, Is.True);
                Assert.That(effect != null, Is.True);

                Vector3 position = Vector3.right * (cast + 1);
                gc.Start();
                AttackPresentation3D.Play(_room, position, Quaternion.identity, cue);
                long allocations = FinishAllocationCount(gc);
                Measure.Custom(new SampleGroup("AttackPresentation.WarmHit.GCAllocations", SampleUnit.Undefined), allocations);
                Assert.That(allocations, Is.Zero);
                Assert.That(pool.Find(cloneName).gameObject, Is.SameAs(instance.gameObject));
                Assert.That(instance.transform.position, Is.EqualTo(position));
                Assert.That(instance.particleCount, Is.Zero);
                Assert.That(instance.isPlaying && instance.gameObject.activeInHierarchy, Is.True);
                instance.Emit(1);
                yield return null;
            }

            yield return SceneManager.UnloadSceneAsync(_room);
            Assert.That(instance == null, Is.True);
        }

        [Test]
        public void AttackPresentation3D_AtVoiceLimit_ReusesOldestEmitter()
        {
            AudioClip clip = AudioClip.Create("Voice limit test", 8000, 1, 8000, false);
            _assets.Add(clip);
            AttackPresentationCue cue = new(null, clip);
            for (int i = 0; i < 32; i++)
            {
                AttackPresentation3D.Play(_room, Vector3.right * i, Quaternion.identity, cue);
            }
            List<AudioSource> initialVoices = FindCueSources(clip);
            Assert.That(initialVoices, Has.Count.EqualTo(32));
            AudioSource oldest = initialVoices.Find(source => source.transform.position == Vector3.zero);
            AudioSource next = initialVoices.Find(source => source.transform.position == Vector3.right);

            AttackPresentation3D.Play(_room, Vector3.forward, Quaternion.identity, cue);

            CollectionAssert.AreEquivalent(initialVoices, FindCueSources(clip));
            Assert.That(oldest.transform.position, Is.EqualTo(Vector3.forward));
            Assert.That(next.transform.position, Is.EqualTo(Vector3.right));
        }

        [UnityTest]
        public IEnumerator AttackPresentation3D_WithDormantParticles_KeepsStaticEffectVisible()
        {
            GameObject template = new("Static presentation prefab");
            SceneManager.MoveGameObjectToScene(template, _otherRoom);
            template.AddComponent<SpriteRenderer>();
            GameObject particles = new("Dormant child");
            particles.SetActive(false);
            particles.transform.SetParent(template.transform, false);
            particles.AddComponent<ParticleSystem>();

            AttackPresentation3D.Play(_room, Vector3.zero, Quaternion.identity, new AttackPresentationCue(template, null));
            yield return null;
            yield return null;

            Transform clone = null;
            foreach (GameObject root in _room.GetRootGameObjects())
            {
                if (root.name == "[Attack Presentation 3D]") { clone = root.transform.Find(template.name + "(Clone)"); break; }
            }
            Assert.That(clone != null && clone.gameObject.activeInHierarchy, Is.True);
        }

        [UnityTest]
        public IEnumerator AttackPresentation3D_WithLoopingParticles_StopsEmissionThenDrainsBeforeReuse()
        {
            GameObject template = new("Looping presentation prefab");
            SceneManager.MoveGameObjectToScene(template, _otherRoom);
            ParticleSystem particles = template.AddComponent<ParticleSystem>();
            particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = particles.main;
            main.loop = true;
            main.duration = 0.1f;
            main.startLifetime = 2f;

            float startedAt = Time.time;
            AttackPresentationCue cue = new(template, null);
            AttackPresentation3D.Play(_room, Vector3.zero, Quaternion.identity, cue);
            ParticleSystem instance = null;
            foreach (GameObject root in _room.GetRootGameObjects())
            {
                if (root.name == "[Attack Presentation 3D]")
                {
                    instance = root.transform.Find(template.name + "(Clone)").GetComponent<ParticleSystem>();
                    break;
                }
            }
            Assert.That(instance, Is.Not.Null);
            yield return new WaitForSeconds(0.2f);
            Assert.That(instance.isEmitting, Is.True, "The authored 0.1-second cycle repeats during the emission window.");

            while (Time.time < startedAt + 1.3f) { yield return null; }
            Assert.That(instance.isEmitting, Is.False);
            Assert.That(instance.particleCount, Is.Positive);
            Assert.That(instance.gameObject.activeInHierarchy, Is.True);

            instance.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            yield return null;
            yield return null;
            Assert.That(instance.gameObject.activeSelf, Is.False);
            AttackPresentation3D.Play(_room, Vector3.right, Quaternion.identity, cue);
            Assert.That(instance.gameObject.activeSelf && instance.main.loop, Is.True);
        }

        private EffectSoundInfo CreateAttackPresentation()
        {
            GameObject castEffect = new GameObject("Cast presentation prefab");
            GameObject hitEffect = new GameObject("Hit presentation prefab");
            SceneManager.MoveGameObjectToScene(castEffect, _otherRoom);
            SceneManager.MoveGameObjectToScene(hitEffect, _otherRoom);
            AudioClip attackSound = AudioClip.Create("Attack presentation sound", 8_000, 1, 8_000, false);
            AudioClip hitSound = AudioClip.Create("Hit presentation sound", 8_000, 1, 8_000, false);
            _assets.Add(attackSound);
            _assets.Add(hitSound);
            return new EffectSoundInfo
            {
                castEffect = castEffect, hitEffect = hitEffect, attackSound = attackSound, hitSound = hitSound,
            };
        }

        private List<AudioSource> FindCueSources(AudioClip clip)
        {
            List<AudioSource> sources = new List<AudioSource>();
            foreach (GameObject root in _room.GetRootGameObjects())
            {
                foreach (AudioSource source in root.GetComponentsInChildren<AudioSource>(true))
                {
                    if (source.clip == clip) { sources.Add(source); }
                }
            }
            return sources;
        }

        private void AssertCue(AudioClip clip, GameObject effect, Vector3 location)
        {
            List<AudioSource> sources = FindCueSources(clip);
            Assert.That(sources, Has.Count.EqualTo(1), clip.name);
            AudioSource source = sources[0];
            Assert.That(source.spatialBlend, Is.EqualTo(1f));
            Assert.That(Vector3.Distance(source.transform.position, location), Is.LessThan(0.03f));
            Transform clone = source.transform.Find(effect.name + "(Clone)");
            Assert.That(clone, Is.Not.Null);
            Assert.That(clone.gameObject.scene, Is.EqualTo(_room));
            Assert.That(Vector3.Distance(clone.position, location), Is.LessThan(0.03f));
        }
    }
}
