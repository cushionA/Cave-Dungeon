using System.Collections;
using System.Collections.Generic;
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
        public IEnumerator Restoration3D_PrototypeArrowSeeksInjuredAllyPastEnemyAndHealthyFriend()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D enemy = CreateActor(_room, "Enemy", Vector3.forward * 2f);
            CharacterActor3D full = CreateActor(_room, "Healthy ally", Vector3.forward * 3.5f, CharacterBelong.Ally);
            CharacterActor3D wounded = CreateActor(_room, "Wounded ally", new Vector3(1.1f, 0f, 6f), CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);
            GameManager.Data.GetResources(enemy.ObjectHash).currentHp = 13;
            GameManager.Data.GetResources(wounded.ObjectHash).currentHp = 50;
            AttackInfo arrow = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(
                "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionHealingArrow3D.asset");
            Assert.AreEqual(MagicType.Recover, arrow.magicType);
            Assert.AreEqual(8, arrow.mpCost);
            float mp = GameManager.Data.GetResources(caster.ObjectHash).currentMp;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, arrow, out _));
            AdvanceProjectileFlight(90);
            Assert.AreEqual(74, Hp(wounded));
            Assert.AreEqual(13, Hp(enemy));
            AssertHealthy(full, caster);
            Assert.AreEqual(mp - 8, GameManager.Data.GetResources(caster.ObjectHash).currentMp);
            Assert.IsEmpty(_hits);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }
#endif

        [UnityTest]
        public IEnumerator Restoration3D_InterruptedCastSpendsOnceAndReleasedArrowCapsHealingAfterCasterLeaves()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D ally = CreateActor(_room, "Ally", Vector3.forward * 6f, CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);
            int hash = caster.ObjectHash;
            AttackInfo spell = CreateProjectile(BulletMoveType.Straight);
            spell.category = AttackCategory.Magic;
            spell.magicType = MagicType.Recover;
            spell.healAmount = int.MaxValue;
            spell.mpCost = 8;
            GameManager.Data.GetResources(ally.ObjectHash).currentHp = 80;
            GameManager.Data.GetResources(hash).currentMp = 15f;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, spell, ally.Actor, out long canceled));
            Step(0.1f);
            Assert.IsTrue(GameManager.Actions.Execution.Cancel(canceled, force: true));
            Step(0.4f);
            Assert.AreEqual(7f, GameManager.Data.GetResources(hash).currentMp);
            Assert.IsFalse(GameManager.Actions.Execute3D(caster, spell, ally.Actor, out _));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            Assert.AreEqual(80, Hp(ally));

            GameManager.Data.GetResources(hash).currentMp = 8f;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, spell, ally.Actor, out long released));
            Step(0.21f);
            Assert.AreEqual(0f, GameManager.Data.GetResources(hash).currentMp);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(ally.Actor, warnings);
            Assert.IsEmpty(warnings);
            Assert.IsTrue(GameManager.Actions.Execution.Cancel(released, force: true));
            caster.enabled = false;
            Step(0.6f);
            AssertHealthy(ally);
            Assert.IsEmpty(_hits);
        }

        [UnityTest]
        public IEnumerator Restoration3D_DeadAllyAndReusedTargetGenerationCannotBeHealed()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D dead = CreateActor(_room, "Dead", Vector3.forward * 3f, CharacterBelong.Ally);
            CharacterActor3D ally = CreateActor(_room, "Previous ally", Vector3.forward * 6f, CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo spell = CreateProjectile(BulletMoveType.Straight);
            spell.category = AttackCategory.Magic;
            spell.magicType = MagicType.Recover;
            spell.healAmount = 20;
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, spell, ally.Actor, out _));
            Step(0.19f);
            Step(k_PhysicsStep);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            GameManager.Data.GetResources(dead.ObjectHash).currentHp = 0;
            ActorRef previous = ally.Actor;
            ally.enabled = false;
            ally.enabled = true;
            Assert.AreNotEqual(previous, ally.Actor);
            GameManager.Data.GetResources(ally.ObjectHash).currentHp = 20;
            GameManager.Projectiles3D.SimulationTick(1f);
            Assert.AreEqual(0, Hp(dead));
            Assert.AreEqual(20, Hp(ally));
            Assert.IsEmpty(_hits);
        }

        [UnityTest]
        public IEnumerator Restoration3D_SupportAppliesAuthoredEffectOnlyToEligibleAllyWithoutDamage()
        {
            CharacterActor3D caster = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D enemy = CreateActor(_room, "Bystander", Vector3.forward * 2f);
            CharacterActor3D ally = CreateActor(_room, "Ally", Vector3.forward * 5f, CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo support = CreateProjectile(BulletMoveType.Straight);
            support.category = AttackCategory.Magic;
            support.magicType = MagicType.Support;
            support.targetPolicy = new AttackTargetPolicy { overrideTargets = true, targets = AttackTargetRelation.Friendly };
            StatusEffectDefinition ward = ScriptableObject.CreateInstance<StatusEffectDefinition>();
            _assets.Add(ward);
            ward.effect = StatusEffectId.DefenseUp;
            ward.modifier = 0.2f;
            ward.duration = 2f;
            support.statusEffects = new[]
            {
                new StatusEffectApplication { definition = ward, mode = StatusEffectApplicationMode.Immediate },
            };
            Assert.IsTrue(GameManager.Actions.Execute3D(caster, support, ally.Actor, out _));
            Step(0.22f);
            Step(0.4f);
            Assert.IsTrue(GameManager.StatusEffects.Store.IsActive(ally.ObjectHash, ward.effect));
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(enemy.ObjectHash, ward.effect));
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(caster.ObjectHash, ward.effect));
            AssertHealthy(ally, enemy, caster);
            Assert.IsEmpty(_hits);
        }
    }
}
