using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        private static ChildBulletConfig Split(int count = 1, float angle = 0f) => new()
        {
            trigger = ChildBulletTrigger.OnHit, count = count, spreadAngle = angle,
            profile = new BulletProfile { speed = 10f, lifeTime = 1f },
        };

        [UnityTest]
        public IEnumerator ChildBullet_DirectHitSpreadsAtImpactAndStopsAtOneGeneration()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D first = CreateActor(_room, "First", Vector3.forward * 3f);
            CharacterActor3D next = CreateActor(_room, "Next", Vector3.forward * 6f);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
            attack.projectileInfo.childBullet = Split(3, 60f);
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, out long id));
            Step(0.19f);
            Step(0.02f);
            Step(0.35f);
            AssertSingleHit(caster, first, id);
            Assert.AreEqual(3, GameManager.Projectiles3D.ActiveCount);
            GameObject[] children = VisualRoots(_room).Where(root => root.activeSelf)
                .OrderBy(root => root.transform.forward.x).ToArray();
            Assert.AreEqual(3, children.Length);
            Assert.That(children[0].transform.position.z, Is.InRange(2f, 3f));
            for (int i = 0; i < children.Length; i++)
            {
                Assert.AreEqual(children[0].transform.position, children[i].transform.position);
                Assert.AreEqual((i - 1) * 0.5f, children[i].transform.forward.x, 0.01f);
            }
            Step(0.4f);
            AssertHit(caster.Actor, next, id);
            Assert.AreEqual(2, _hits.Count);
            Assert.AreEqual(2, GameManager.Projectiles3D.ActiveCount);
            Step(1f);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        private static readonly ChildBulletTrigger[] s_TimeTriggers =
        {
            ChildBulletTrigger.OnActivate, ChildBulletTrigger.OnTimer, ChildBulletTrigger.OnInterval,
            ChildBulletTrigger.OnDestroy,
        };

        [UnityTest]
        public IEnumerator ChildBullet_UsesFlightTimeAndEmitsAtEachCrossedPosition(
            [ValueSource(nameof(s_TimeTriggers))] ChildBulletTrigger trigger)
        {
            CharacterActor3D owner = CreateActor(_room, "Owner", Vector3.zero);
            yield return null;
            ProjectileManager3D manager = GameManager.Projectiles3D;
            AttackProfile3D shape = new() { projectileRadius = 0.1f };
            MagicDefinition magic = VisualTestMagic(null);
            magic.bulletProfile.appearDelay = 0.125f;
            magic.bulletProfile.lifeTime = 0.7f;
            magic.childBullet = Split();
            magic.childBullet.trigger = trigger;
            magic.childBullet.seconds = 0.2f;
            magic.childBullet.profile.speed = 1f;
            Assert.IsTrue(manager.Spawn(_room, Vector3.up, Vector3.forward, shape, magic, default,
                VisualTestContext(owner), default));
            Step(0.1f);
            Assert.AreEqual(1, manager.ActiveCount);
            Step(0.65f);
            float[] positions = VisualRoots(_room).Where(v => v.activeSelf).Select(v => v.transform.position.z)
                .OrderBy(z => z).ToArray();
            int expected = trigger == ChildBulletTrigger.OnInterval ? 4 : trigger == ChildBulletTrigger.OnDestroy ? 1 : 2;
            Assert.AreEqual(expected, positions.Length);
            Assert.AreEqual(3.125f, positions[^1], 0.001f);
            for (int i = 0; i < positions.Length - 1; i++)
            {
                Assert.AreEqual(trigger == ChildBulletTrigger.OnActivate ? 0f : i + 1f, positions[i], 0.001f);
            }
            Step(0.1f);
            Assert.AreEqual(trigger == ChildBulletTrigger.OnInterval ? 3 : 1, manager.ActiveCount);
            if (trigger == ChildBulletTrigger.OnDestroy)
            {
                Assert.AreEqual(3.5f, VisualRoots(_room).Single(v => v.activeSelf).transform.position.z, 0.001f);
            }
            manager.ClearAll();
            Assert.AreEqual(0, manager.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ChildBullet_IntervalIncludesTheFinalFlightStep()
        {
            CharacterActor3D owner = CreateActor(_room, "Owner", Vector3.zero);
            yield return null;
            ProjectileManager3D manager = GameManager.Projectiles3D;
            AttackProfile3D shape = new() { projectileRadius = 0.1f };
            MagicDefinition magic = VisualTestMagic(null);
            magic.bulletProfile.lifeTime = 1f;
            magic.childBullet = Split();
            magic.childBullet.trigger = ChildBulletTrigger.OnInterval;
            magic.childBullet.seconds = 0.2f;
            Assert.IsTrue(manager.Spawn(_room, Vector3.up, Vector3.forward, shape, magic, default,
                VisualTestContext(owner), default));
            for (int i = 0; i < 10; i++) { Step(0.1f); }
            Assert.AreEqual(5, manager.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ChildBullet_RejectsRestorationEvenWhenSpawnedDirectly()
        {
            CharacterActor3D owner = CreateActor(_room, "Owner", Vector3.zero);
            yield return null;
            AttackProfile3D shape = new() { projectileRadius = 0.1f };
            MagicDefinition magic = VisualTestMagic(null);
            magic.magicType = MagicType.Recover;
            magic.healAmount = 5;
            magic.childBullet = Split();
            magic.childBullet.trigger = ChildBulletTrigger.OnActivate;
            Assert.IsFalse(GameManager.Projectiles3D.Spawn(_room, Vector3.up, Vector3.forward, shape, magic,
                default, VisualTestContext(owner), default));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ChildBullet_DestructionUsesWallContactAndSkipsCleanup()
        {
            CharacterActor3D owner = CreateActor(_room, "Owner", Vector3.zero);
            CreateSurface("Wall", new Vector3(0f, 1f, 2f), new Vector3(3f, 3f, 0.2f));
            yield return null;
            SynchronizeWorld(_room);
            ProjectileManager3D manager = GameManager.Projectiles3D;
            AttackProfile3D shape = new() { projectileRadius = 0.1f, obstructionLayers = LayerMask.GetMask("Ground") };
            MagicDefinition magic = VisualTestMagic(null);
            magic.bulletProfile.lifeTime = 1f;
            magic.childBullet = Split(2, 180f);
            magic.childBullet.trigger = ChildBulletTrigger.OnDestroy;
            bool Fire() => manager.Spawn(_room, Vector3.up, Vector3.forward, shape, magic, default,
                VisualTestContext(owner), default);
            Assert.IsTrue(Fire());
            Step(0.6f);
            Assert.AreEqual(2, manager.ActiveCount);
            foreach (GameObject child in VisualRoots(_room).Where(v => v.activeSelf))
            {
                Assert.AreEqual(1.8f, child.transform.position.z, 0.02f);
            }
            Assert.IsTrue(Fire());
            manager.ClearAll();
            Assert.AreEqual(0, manager.ActiveCount);
        }

        private static readonly ChildBulletTrigger[] s_ContactTriggers =
        {
            ChildBulletTrigger.OnHit, ChildBulletTrigger.OnFinalHit, ChildBulletTrigger.OnDestroy,
        };

        [UnityTest]
        public IEnumerator ChildBullet_PiercingMatchesOnlyTheSelectedTrigger(
            [ValueSource(nameof(s_ContactTriggers))] ChildBulletTrigger trigger)
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CreateActor(_room, "First", Vector3.forward * 2f);
            CreateActor(_room, "Second", Vector3.forward * 4f);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
            attack.projectileInfo.pierceCount = 1;
            attack.projectileInfo.childBullet = Split(2, 90f);
            attack.projectileInfo.childBullet.trigger = trigger;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, out _));
            Step(0.19f);
            Step(0.02f);
            Step(0.5f);
            Assert.AreEqual(2, _hits.Count);
            Assert.AreEqual(trigger == ChildBulletTrigger.OnHit ? 4 : 2, GameManager.Projectiles3D.ActiveCount);
        }

        private static readonly string[] s_ChildContacts = { "wall", "range", "dodge", "guard", "reused", "clear" };

        [UnityTest]
        public IEnumerator ChildBullet_RequiresAResolvedHitAndCurrentShooter(
            [ValueSource(nameof(s_ChildContacts))] string contact)
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Target", Vector3.forward * 3f);
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            if (contact == "wall") { CreateSurface("Wall", new Vector3(0f, 1f, 1.5f), new Vector3(2f, 2f, 0.1f)); }
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
            attack.projectileInfo.childBullet = Split();
            if (contact == "range") { attack.projectileInfo.lifetime = 0.1f; }
            if (contact == "guard")
            {
                CombatStats defense = GameManager.Data.GetCombatStats(target.Actor.Hash);
                defense.guardStats.guardDirection = GuardDirection.Both;
                GameManager.Data.SetCombatStats(target.Actor.Hash, defense);
                attack.feature = AttackFeature.JustGuardImmune;
                GameManager.Actions.SetActionEffects(target.Actor.Hash, new[]
                {
                    new ActionEffect { type = ActionEffectType.GuardPoint, duration = 2f },
                });
            }
            _events.OnDamageDealtEvent += ChangeDuringHit;
            try
            {
                Assert.IsTrue(GameManager.Actions.Execute3D(caster, attack, out _));
                Step(0.19f);
                Step(0.02f);
                Step(0.15f);
                if (contact == "dodge")
                {
                    int hash = target.Actor.Hash;
                    GameManager.Data.GetMoveParams(hash).dodgeDuration = 0.3f;
                    GameManager.Data.GetMoveParams(hash).dashSpeed = 9f;
                    GameManager.Data.GetResources(hash).currentStamina = 100;
                    Assert.IsTrue(GameManager.Actions.TryDodge(hash, Vector2.right, out _));
                }
                AdvanceProjectileFlight(8);
            }
            finally { _events.OnDamageDealtEvent -= ChangeDuringHit; }
            Assert.AreEqual(contact == "guard" ? 1 : 0, GameManager.Projectiles3D.ActiveCount);
            if (contact == "guard") { Assert.AreEqual(GuardResult.Guarded, _hits[0].result.guardResult); }
            Assert.AreEqual(contact == "wall" || contact == "range" || contact == "dodge" ? 0 : 1, _hits.Count);

            void ChangeDuringHit(DamageResult hit, int attacker, int defender)
            {
                if (contact == "clear") { GameManager.Projectiles3D.ClearAll(); }
                if (contact != "reused") { return; }
                caster.gameObject.SetActive(false);
                caster.gameObject.SetActive(true);
                Assert.AreNotEqual(hit.attackerRef, caster.Actor);
            }
        }

        [UnityTest]
        public IEnumerator ChildBullet_ReflectionKeepsTheNewOwnerAndTargetLayers()
        {
            (CharacterActor3D knight, CharacterActor3D sister) = CreateShieldPair();
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.1f, 4.5f));
            CharacterActor3D other = CreateActor(_room, "Other", new Vector3(0f, 0.1f, 7f));
            yield return null;
            Assert.IsTrue(ProjectileReflectionShield3D.TryActivate(sister, knight, 2f, 0.75f));
            LaunchAtShieldBearer(caster, knight, child: Split());
            Step(0.22f);
            AssertSingleHit(sister, caster, instanceId: 0);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Step(0.4f);
            AssertHit(sister.Actor, other, 0);
            Assert.AreEqual(2, _hits.Count);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator ProjectileContact3D_HeavyBoltPiercesOneBodyEvenWithTwoCollidersAndStopsAtTheSecond()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D first = CreateActor(_room, "First", Vector3.forward * 2f);
            CharacterActor3D second = CreateActor(_room, "Second", Vector3.forward * 4f);
            CharacterActor3D third = CreateActor(_room, "Third", Vector3.forward * 6f);
            GameObject extra = new GameObject("Additional hitbox");
            extra.transform.SetParent(first.transform, false);
            extra.transform.localPosition = Vector3.up;
            extra.layer = first.gameObject.layer;
            extra.AddComponent<BoxCollider>();
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo heavy = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(
                "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionHeavyBolt3D.asset");
            Assert.AreEqual(1, heavy.projectileInfo.pierceCount);
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, heavy, out long id));
            Step(heavy.GetMotion().preMotionDuration - 0.01f);
            Step(0.65f);
            Assert.AreEqual(2, _hits.Count);
            AssertHit(caster.Actor, first, id);
            AssertHit(caster.Actor, second, id);
            AssertHealthy(third);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ProjectileContact3D_CinderVolleyBurstsOnlyOnFirstArrowAndRespectsCoverAllegianceAndWorld()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D direct = CreateActor(_room, "Direct", Vector3.forward * 4f);
            CharacterActor3D nearby = CreateActor(_room, "Nearby", new Vector3(1f, 0f, 4f));
            CharacterActor3D protectedEnemy = CreateActor(_room, "Covered", new Vector3(-1f, 0f, 4f));
            CharacterActor3D distant = CreateActor(_room, "Distant", Vector3.forward * 6f);
            CharacterActor3D friendly = CreateActor(_room, "Friendly", new Vector3(0.7f, 0f, 3f), CharacterBelong.Ally);
            CharacterActor3D other = CreateActor(_otherRoom, "Other world", new Vector3(0.6f, 0f, 4f));
            CreateSurface("Cover", new Vector3(-0.55f, 1f, 3.8f), new Vector3(0.08f, 2f, 1.2f));
            yield return null;
            SynchronizeWorld(_room);
            SynchronizeWorld(_otherRoom);

            AttackInfo volley = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(
                "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionCinderVolley.asset");
            Assert.AreEqual(1.4f, volley.projectileInfo.aoeRadius);
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, volley, out long id));
            AdvanceProjectileFlight(85);
            Assert.AreEqual(4, _hits.Count);
            Assert.AreEqual(3, _hits.FindAll(item => item.defender == direct.Actor.Hash).Count);
            AssertHit(caster.Actor, nearby, id);
            AssertHealthy(caster, protectedEnemy, friendly, other, distant);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }
#endif

        [UnityTest]
        public IEnumerator ProjectileContact3D_PiercingBurstNeverRehitsSplashVictimsAndCannotCrossAWall()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D first = CreateActor(_room, "First", Vector3.forward * 2f);
            CharacterActor3D splash = CreateActor(_room, "Splash", Vector3.forward * 2.85f);
            CharacterActor3D second = CreateActor(_room, "Second", Vector3.forward * 5f);
            CharacterActor3D protectedEnemy = CreateActor(_room, "Protected", Vector3.forward * 8f);
            CreateSurface("Wall", new Vector3(0f, 1f, 6.6f), new Vector3(2f, 2f, 0.2f));
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo spell = CreateProjectile(BulletMoveType.Straight);
            spell.projectileInfo.pierceCount = 3;
            spell.projectileInfo.aoeRadius = 1.4f;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, spell, out long id));
            Step(0.22f);
            Assert.AreEqual(2, _hits.Count);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            Step(0.8f);
            Assert.AreEqual(3, _hits.Count);
            AssertHit(caster.Actor, first, id);
            AssertHit(caster.Actor, splash, id);
            AssertHit(caster.Actor, second, id);
            AssertHealthy(protectedEnemy);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ProjectileContact3D_ExplicitSelfRecoveryCanHitCasterWithoutHealingOtherAllies()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D ally = CreateActor(_room, "Ally", Vector3.forward * 2f, CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);
            GameManager.Data.GetResources(caster.ObjectHash).currentHp = 60;
            GameManager.Data.GetResources(ally.ObjectHash).currentHp = 40;
            AttackInfo recovery = CreateProjectile(BulletMoveType.Straight);
            recovery.magicType = MagicType.Recover;
            recovery.category = AttackCategory.Magic;
            recovery.healAmount = 25;
            recovery.targetPolicy = new AttackTargetPolicy { overrideTargets = true, targets = AttackTargetRelation.Self };
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, recovery, out _));
            Step(0.22f);
            Assert.AreEqual(85, Hp(caster));
            Assert.AreEqual(40, Hp(ally));
            Assert.IsEmpty(_hits);
        }
    }
}
