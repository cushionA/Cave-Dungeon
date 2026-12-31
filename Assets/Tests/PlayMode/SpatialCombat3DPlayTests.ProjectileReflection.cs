using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator ProjectileReflection3D_ReusesArtAfterExpiryAndReleasesItWithTheLastCastingRoom()
        {
            var (knight, sister) = CreateShieldPair();
            CharacterActor3D otherKnight = CreateActor(_otherRoom, "Other knight", Vector3.zero,
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D otherSister = CreateActor(_otherRoom, "Other sister", Vector3.left * 2f,
                CharacterBelong.Ally, CharacterFeature.Companion);
            yield return null;
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 0.04f, 0.75f), Is.True);
            Sprite image = ActiveShieldArt(_room);
            Texture2D texture = image.texture;
            yield return new WaitForSeconds(0.08f);
            yield return null;
            Assert.That(_room.GetRootGameObjects().Any(root => root.name == "[Reflection Shield]" && root.activeSelf), Is.False);
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 2f, 0.75f), Is.True);
            Assert.That(ActiveShieldArt(_room), Is.SameAs(image));
            Assert.That(ProjectileReflectionShield3D.TryActivate(otherSister, otherKnight, 2f, 0.75f), Is.True);
            Assert.That(ActiveShieldArt(_otherRoom), Is.SameAs(image));

            yield return SceneManager.UnloadSceneAsync(_room);
            Assert.That(ActiveShieldArt(_otherRoom).texture, Is.SameAs(texture));
            yield return SceneManager.UnloadSceneAsync(_otherRoom);
            yield return null;
            Assert.That(image == null && texture == null, Is.True);
        }

        [UnityTest]
        public IEnumerator ProjectileReflection3D_FastHomingShotKeepsCapturedDamageAndHitsItsOriginalShooter()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = CreateActor(_room, "Sister", new Vector3(-2f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 4.5f));
            yield return null;
            CombatStats casterCombat = GameManager.Data.GetCombatStats(caster.Actor.Hash);
            casterCombat.attack = new ElementalStatus { slash = 35 };
            GameManager.Data.SetCombatStats(caster.Actor.Hash, casterCombat);
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 2f, 0.75f), Is.True);
            LaunchAtShieldBearer(caster, knight);

            var warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(knight.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));
            casterCombat = GameManager.Data.GetCombatStats(caster.Actor.Hash);
            casterCombat.attack = default;
            GameManager.Data.SetCombatStats(caster.Actor.Hash, casterCombat);
            CombatStats sisterCombat = GameManager.Data.GetCombatStats(sister.Actor.Hash);
            sisterCombat.attack = default;
            GameManager.Data.SetCombatStats(sister.Actor.Hash, sisterCombat);

            Step(0.22f);

            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            GameManager.Projectiles3D.CollectLockWarnings(knight.Actor, warnings);
            Assert.That(warnings, Is.Empty);
            AssertSingleHit(sister, caster, instanceId: 0);
            Assert.That(_hits[0].result.totalDamage, Is.GreaterThan(20));
            AssertHealthy(knight, sister);
        }

        [UnityTest]
        public IEnumerator ProjectileReflection3D_WithAutoSearchEnabled_KeepsTheReflectedHeading()
        {
            (CharacterActor3D knight, CharacterActor3D sister) = CreateShieldPair();
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 4.5f));
            CharacterActor3D fallback = CreateActor(_room, "Return-flight candidate", new Vector3(1.5f, 0.1f, 8.5f));
            yield return null;
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 2f, 0.75f), Is.True);
            LaunchAtShieldBearer(caster, knight, homingSearchRadius3D: 9f);
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            projectiles.CollectLockWarnings(knight.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));

            Step(0.06f);
            Assert.That(projectiles.ActiveCount, Is.EqualTo(1));
            projectiles.CollectLockWarnings(knight.Actor, warnings);
            Assert.That(warnings, Is.Empty);
            caster.transform.position += Vector3.left * 3.5f;
            SynchronizeWorld(_room);

            AdvanceProjectileFlight(10);
            Assert.That(projectiles.ActiveCount, Is.EqualTo(1));
            Assert.That(_hits, Is.Empty);
            AdvanceProjectileFlight(80);
            Assert.That(projectiles.ActiveCount, Is.Zero);
            Assert.That(_hits, Is.Empty);
            AssertHealthy(knight, sister, caster, fallback);
        }

        [UnityTest]
        public IEnumerator ProjectileReflection3D_NearerWallTakesPriority()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = CreateActor(_room, "Sister", new Vector3(-2f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 4.5f));
            yield return null;
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 2f, 0.75f), Is.True);
            LaunchAtShieldBearer(caster, knight);

            CreateSurface("Wall in front of the shield", new Vector3(0f, 1f, 1.9f), new Vector3(2f, 2f, 0.1f));
            Step(0.22f);

            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(_hits, Is.Empty);
            AssertHealthy(knight, sister, caster);
        }

        [UnityTest]
        public IEnumerator ProjectileReflection3D_UnprotectedRearStillTakesTheOriginalHit()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = CreateActor(_room, "Sister", new Vector3(-2f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, -4.5f));
            yield return null;
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 2f, 0.75f), Is.True);
            long original = LaunchAtShieldBearer(caster, knight);

            Step(0.22f);

            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            AssertSingleHit(caster, knight, original);
            AssertHealthy(caster, sister);
        }

        [UnityTest]
        public IEnumerator ProjectileReflection3D_DoesNotHitReplacementInTheOriginalShooterSlot()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = CreateActor(_room, "Sister", new Vector3(-2f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 4.5f));
            yield return null;
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 2f, 0.75f), Is.True);
            LaunchAtShieldBearer(caster, knight);

            Step(0.06f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            Assert.That(_hits, Is.Empty);
            var warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(knight.Actor, warnings);
            Assert.That(warnings, Is.Empty);

            ActorRef original = caster.Actor;
            caster.gameObject.SetActive(false);
            caster.gameObject.SetActive(true);
            Assert.That(caster.Actor.Hash, Is.EqualTo(original.Hash));
            Assert.That(caster.Actor, Is.Not.EqualTo(original));
            AdvanceProjectileFlight(90);

            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(_hits, Is.Empty);
            AssertHealthy(knight, sister, caster);
        }

        [UnityTest]
        public IEnumerator ProjectileReflection3D_ExpiredShieldLetsTheOriginalShotThrough()
        {
            var (knight, sister) = CreateShieldPair();
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 4.5f));
            yield return null;
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 0.04f, 0.75f), Is.True);
            yield return new WaitForSeconds(0.08f);

            long original = LaunchAtShieldBearer(caster, knight);
            Step(0.22f);

            AssertSingleHit(caster, knight, original);
            AssertHealthy(caster, sister);
        }

        [UnityTest]
        public IEnumerator ProjectileReflection3D_RecastStaysActiveAfterPreviousShieldIsDestroyed()
        {
            var (knight, sister) = CreateShieldPair();
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 4.5f));
            yield return null;
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 0.04f, 0.75f), Is.True);
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 2f, 0.75f), Is.True);
            yield return new WaitForSeconds(0.08f);

            LaunchAtShieldBearer(caster, knight);
            Step(0.22f);

            AssertSingleHit(sister, caster, instanceId: 0);
            AssertHealthy(knight, sister);
        }

        [UnityTest]
        public IEnumerator ProjectileReflection3D_BulletGrazingTheRimReflects()
            => AssertShotAtShieldEdge(0.8f, reflected: true);

        [UnityTest]
        public IEnumerator ProjectileReflection3D_BulletPassingOutsideTheRimReachesItsTarget()
            => AssertShotAtShieldEdge(0.86f, reflected: false);

        private IEnumerator AssertShotAtShieldEdge(float x, bool reflected)
        {
            var (knight, sister) = CreateShieldPair();
            CharacterActor3D target = CreateActor(_room, "Ally behind the rim", new Vector3(x, 0.1f, 0f),
                CharacterBelong.Ally);
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(x, 0.1f, 4.5f));
            yield return null;
            Assert.That(ProjectileReflectionShield3D.TryActivate(sister, knight, 2f, 0.75f), Is.True);

            // x は円盤の半径より大きい。弾の半径 0.08 だけが縁に届き得る。
            long original = LaunchAtShieldBearer(caster, target);
            Step(0.22f);

            if (reflected)
            {
                AssertSingleHit(sister, caster, instanceId: 0);
                AssertHealthy(target);
            }
            else
            {
                AssertSingleHit(caster, target, original);
                AssertHealthy(caster);
            }
            AssertHealthy(knight, sister);
        }

        private (CharacterActor3D knight, CharacterActor3D sister) CreateShieldPair()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = CreateActor(_room, "Sister", new Vector3(-2f, 0.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Companion);
            return (knight, sister);
        }

        private long LaunchAtShieldBearer(CharacterActor3D caster, CharacterActor3D bearer,
            float homingSearchRadius3D = 0f, ChildBulletConfig child = default)
        {
            Vector3 offset = bearer.transform.position - caster.transform.position;
            caster.transform.rotation = Quaternion.LookRotation(offset);
            SynchronizeWorld(_room);
            AttackInfo attack = CreateProjectile(BulletMoveType.Homing);
            attack.multiLockRange = 0f;
            attack.attack3D.targetLayers = LayerMask.GetMask("Player");
            attack.projectileInfo.speed = 50f;
            attack.projectileInfo.homingSearchRadius3D = homingSearchRadius3D;
            attack.projectileInfo.childBullet = child;
            Assert.That(GameManager.Actions.Execute3D(caster, attack, bearer.Actor, out long instanceId), Is.True);
            Step(0.18f);
            Step(0.025f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            Assert.That(_hits, Is.Empty);
            return instanceId;
        }
    }
}
