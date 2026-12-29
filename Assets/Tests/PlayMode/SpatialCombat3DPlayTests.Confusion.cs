using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        private static readonly bool[] s_KnightInCastingRange = { true, false };

        [UnityTest]
        public IEnumerator SpellAllegiance_StationaryCaster_UsesTheCurrentHostileForRangeAndLock(
            [ValueSource(nameof(s_KnightInCastingRange))] bool knightNear)
        {
            CreateSurface("Floor", new Vector3(0f, -.25f, 0f), new Vector3(8f, .5f, 26f));
            var caster = CreateActor(_room, "Stationary caster", Vector3.up * .04f);
            var knight = CreateActor(_room, "Knight", new Vector3(0f, .04f, knightNear ? 3f : 10f),
                CharacterBelong.Ally, CharacterFeature.Player);
            var partner = CreateActor(_room, "Former ally", new Vector3(0f, .04f, knightNear ? -10f : -3f));
            yield return null;
            Settle(caster, knight, partner);
            Step(k_PhysicsStep);

            var trigger = caster.gameObject.AddComponent<ProximityAttack3D>();
            trigger.enabled = false;
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            AttackInfo bolt = CreateProjectile(BulletMoveType.Homing);
            bolt.multiLockRange = 12f;
            typeof(ProximityAttack3D).GetField("attack", flags).SetValue(trigger, bolt);
            typeof(ProximityAttack3D).GetField("activationDistance", flags).SetValue(trigger, 7.5f);
            var execution = GameManager.Actions.Execution;
            var warnings = new List<ProjectileLockWarning>();

            CheckCast(knightNear ? knight : null);
            ApplyMovementStatus(caster, StatusEffectId.Confusion);
            CheckCast(knightNear ? null : partner);
            Assert.IsTrue(GameManager.StatusEffects.Remove(caster.Actor.Hash, StatusEffectId.Confusion));
            CheckCast(knightNear ? knight : null);

            void CheckCast(CharacterActor3D expected)
            {
                trigger.BindOrdinaryEnemyTarget(knight);
                typeof(ProximityAttack3D).GetMethod("FixedUpdate", flags).Invoke(trigger, null);
                bool started = execution.GetPrimary(caster.Actor.Hash, out ActionExecution current);
                Assert.AreEqual(expected != null, started);
                if (!started) { return; }
                Assert.AreEqual(expected.Actor, current.targetRef);
                Step(.19f);
                Step(k_PhysicsStep);
                Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
                warnings.Clear();
                GameManager.Projectiles3D.CollectLockWarnings(expected.Actor, warnings);
                Assert.That(warnings, Has.Count.EqualTo(1));
                GameManager.Projectiles3D.ClearAll();
                Assert.IsTrue(execution.Cancel(current.instanceId, force: true));
            }
        }

        [UnityTest]
        public IEnumerator Confusion3D_DelayedVolleyKeepsTheSideCapturedBeforeItsOwnerChanged()
        {
            CharacterActor3D archer = CreateActor(_room, "Archer", Vector3.zero);
            CharacterActor3D knight = CreateActor(_room, "Knight", Vector3.forward * 3f, CharacterBelong.Ally, CharacterFeature.Player);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo bow = CreateProjectile(BulletMoveType.Straight);
            bow.projectileInfo.moveStartDelay = 1f;
            bow.projectileInfo.additionalShots = new[]
            {
                new BulletProfile { speed = 10f, lifeTime = 2f, appearDelay = 0.25f },
            };
            Assert.IsTrue(GameManager.Actions.Execute3D(archer, bow, knight.Actor, out long attack));
            Step(0.19f);
            Step(k_PhysicsStep);
            Assert.AreEqual(2, GameManager.Projectiles3D.ActiveCount);
            ApplyMovementStatus(archer, StatusEffectId.Confusion);
            Assert.IsFalse(GameManager.Actions.Execution.TryGetInstance(attack, out _));
            Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(archer.Actor.Hash).Belong);
            GameManager.Projectiles3D.SimulationTick(0.2f);
            AssertHealthy(knight);
            int hp = Hp(knight);
            GameManager.Projectiles3D.SimulationTick(0.4f);
            Assert.Less(Hp(knight), hp);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator Confusion3D_LimitCountsActorsAndReturnsOneSlotOnCureOrRespawn()
        {
            CharacterActor3D[] guards = new CharacterActor3D[PartyManager.k_MaxConfusedEnemies + 1];
            for (int i = 0; i < guards.Length; i++) { guards[i] = CreateActor(_room, $"Guard {i}", Vector3.right * i); }
            yield return null;
            StatusEffectSystem statuses = GameManager.StatusEffects;
            StatusEffectInfo effect = new StatusEffectInfo { effect = StatusEffectId.Confusion, duration = 2f };
            for (int i = 0; i < guards.Length - 1; i++) { Assert.IsTrue(statuses.Apply(guards[i].Actor.Hash, effect)); }
            int old = guards[0].Actor.Hash;
            int extra = guards[guards.Length - 1].Actor.Hash;
            Assert.IsTrue(statuses.Apply(old, effect), "同一対象の延長は枠を増やさない");
            Assert.IsFalse(statuses.Apply(extra, effect));
            Assert.IsTrue(statuses.Remove(old, effect.effect));
            Assert.IsTrue(statuses.Apply(extra, effect));
            guards[1].gameObject.SetActive(false);
            guards[1].gameObject.SetActive(true);
            yield return null;
            Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(guards[1].Actor.Hash).Belong);
            Assert.IsTrue(statuses.Apply(old, effect));
            GameManager.Data.GetFlags(old).Belong = CharacterBelong.Neutral;
            Assert.AreEqual(CharacterBelong.Neutral, GameManager.Data.GetFlags(old).Belong);
            statuses.Tick(2.1f);
            Assert.AreEqual(CharacterBelong.Neutral, GameManager.Data.GetFlags(old).Belong);
        }

        [UnityTest]
        public IEnumerator Confusion3D_FriendlyHitsOnlyBreakAtAuthoredDamageAndResetOnReapplication()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D guard = CreateActor(_room, "Guard", Vector3.forward * 1.7f);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo normal = CreateAttack(AttackShape3D.Melee);
            int damage = StrikeWithStatus(knight, guard, normal);
            guard.Definition.confusionBreakDamage = damage * 2;
            AttackInfo friendly = CreateAttack(AttackShape3D.Melee);
            friendly.targetPolicy = new AttackTargetPolicy { overrideTargets = true, targets = AttackTargetRelation.Friendly };
            int hash = guard.Actor.Hash;
            for (int i = 0; i < 2; i++)
            {
                ApplyMovementStatus(guard, StatusEffectId.Confusion);
                Assert.AreEqual(damage, StrikeWithStatus(knight, guard, friendly));
                Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(hash).Belong);
                Assert.AreEqual(damage, StrikeWithStatus(knight, guard, friendly));
                Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(hash).Belong);
                Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(hash, StatusEffectId.Confusion));
            }
        }

        [UnityTest]
        public IEnumerator Confusion3D_OnlyOrdinaryEnemyChangesSideUntilLastSourceExpires()
        {
            CharacterActor3D minion = CreateActor(_room, "Scout", Vector3.zero);
            CharacterActor3D ally = CreateActor(_room, "Knight", Vector3.back, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D boss = CreateActor(_room, "Chief", Vector3.right, CharacterBelong.Enemy, CharacterFeature.Boss);
            CharacterActor3D elite = CreateActor(_room, "Captain", Vector3.left, CharacterBelong.Enemy,
                CharacterFeature.Minion | CharacterFeature.MiniBoss);
            yield return null;
            int hash = minion.Actor.Hash;
            StatusEffectSystem statuses = GameManager.StatusEffects;
            StatusEffectInfo effect = new StatusEffectInfo { effect = StatusEffectId.Confusion, duration = 0.4f, accumulateValue = 50f };
            Assert.IsFalse(statuses.Accumulate(hash, effect, 0f, ally.Actor.Hash));
            Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(hash).Belong);
            Assert.IsTrue(statuses.Accumulate(hash, effect, 0f, ally.Actor.Hash));
            Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(hash).Belong);
            Assert.AreEqual(CharacterFeature.Minion, GameManager.Data.GetFlags(hash).Feature);
            Assert.AreEqual(CharacterBelong.Enemy, minion.Definition.belong);
            Assert.IsFalse(statuses.Apply(boss.Actor.Hash, effect));
            Assert.IsFalse(statuses.Apply(elite.Actor.Hash, effect));
            Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(boss.Actor.Hash).Belong);
            effect.duration = 1f;
            Assert.IsTrue(statuses.Apply(hash, effect, boss.Actor.Hash));
            statuses.Tick(0.5f);
            Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(hash).Belong);
            statuses.Tick(0.6f);
            Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(hash).Belong);
            Assert.IsFalse(statuses.Store.IsActive(hash, effect.effect));
        }

        [UnityTest]
        public IEnumerator Confusion3D_ExistingFriendlyFirePolicyAndCapturedProjectileRemainAuthoritative()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D scout = CreateActor(_room, "Scout", Vector3.forward * 1.7f);
            yield return null;
            SynchronizeWorld(_room);
            int hash = scout.Actor.Hash;
            AttackInfo normal = CreateAttack(AttackShape3D.Melee);
            AttackInfo friendly = CreateAttack(AttackShape3D.Melee);
            friendly.targetPolicy = new AttackTargetPolicy { overrideTargets = true, targets = AttackTargetRelation.Friendly };
            AttackContext released = AttackContext.Capture(scout.Actor,
                GameManager.Data.GetCombatStats(hash).attack, 1f, GameManager.Data.GetFlags(hash).Belong, null, null);
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, normal, out _));
            ApplyMovementStatus(scout, StatusEffectId.Confusion);
            Assert.IsTrue(AttackTargetRules.CanAffect(released, knight.Actor, GameManager.Data.GetFlags(knight.Actor.Hash).Belong));
            int before = Hp(scout);
            Step(0.65f);
            Assert.AreEqual(before, Hp(scout));
            StrikeWithStatus(knight, scout, friendly);
            Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(hash).Belong);
            Assert.IsTrue(GameManager.StatusEffects.Remove(hash, StatusEffectId.Confusion));
            StrikeWithStatus(knight, scout, normal);
        }

        [UnityTest]
        public IEnumerator Confusion3D_LoadClearsActiveAndPartialOnly_DeathRestoresFaction()
        {
            CharacterActor3D affected = CreateActor(_room, "Affected", Vector3.zero);
            CharacterActor3D other = CreateActor(_room, "Partial", Vector3.forward);
            yield return null;
            int first = affected.Actor.Hash;
            int second = other.Actor.Hash;
            StatusEffectSystem statuses = GameManager.StatusEffects;
            StatusEffectInfo effect = new StatusEffectInfo { effect = StatusEffectId.Confusion, duration = 5f, accumulateValue = 50f };
            Assert.IsTrue(statuses.Apply(first, effect));
            Assert.IsFalse(statuses.Accumulate(second, effect, 0f));
            ApplyMovementStatus(affected, StatusEffectId.Slow);
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(first).Belong);
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(first).Belong);
            Assert.IsFalse(statuses.Store.IsActive(first, effect.effect));
            Assert.AreEqual(0f, statuses.Store.GetAccumulation(second, effect.effect));
            Assert.IsTrue(statuses.Store.IsActive(first, StatusEffectId.Slow));
            Assert.IsTrue(statuses.Apply(first, effect));
            GameManager.Events.FireCharacterDeath(affected.Actor, other.Actor);
            Assert.IsFalse(statuses.Store.IsActive(first, effect.effect));
            Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(first).Belong);
        }
    }
}
