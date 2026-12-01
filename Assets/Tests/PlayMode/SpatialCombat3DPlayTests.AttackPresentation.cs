using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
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
