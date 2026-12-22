using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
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
