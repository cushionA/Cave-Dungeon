using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class DamageReceiver3DPlayTests
    {
        private readonly List<Object> _assets = new List<Object>();
        private Scene _room;
        private Scene _separateRoom;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;

            TestSceneHelper.CreateGameManager().GetComponent<GameManager>().enabled = false;
            CreateSceneParameters physics = new CreateSceneParameters(LocalPhysicsMode.Physics3D);
            _room = SceneManager.CreateScene("DamageReceiver3D", physics);
            _separateRoom = SceneManager.CreateScene("DamageReceiver3DSeparate", physics);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            if (_separateRoom.isLoaded) { yield return SceneManager.UnloadSceneAsync(_separateRoom); }
            foreach (Object asset in _assets)
            {
                Object.Destroy(asset);
            }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator GuardBreak_FollowUpProjectileNeitherReplacesNorRestartsOneSecondLock()
        {
            CharacterActor3D defender = CreateArmoredDefender(0f, 1f);
            CharacterActor3D first = CreateActor(_room, CharacterBelong.Enemy, 2f * Vector3.forward);
            CharacterActor3D second = CreateActor(_room, CharacterBelong.Enemy, 3f * Vector3.forward);
            yield return null;

            int hash = defender.Actor.Hash;
            CombatStats combat = GameManager.Data.GetCombatStats(hash);
            combat.guardStats.guardDirection = GuardDirection.Front;
            combat.guardStats.guardStrength = 0f;
            GameManager.Data.SetCombatStats(hash, combat);
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(hash, true, out _));
            GameManager.Instance.SimulationTick(0.25f, 0.25f);
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            GameManager.Data.GetResources(hash).currentStamina = 3f;
            Assert.AreEqual(HitReaction.GuardBreak, Shoot(first).hitReaction);
            Assert.IsTrue(GameManager.Actions.Execution.GetPrimary(hash, out ActionExecution reaction));
            GameManager.Instance.SimulationTick(0.1f, 0.35f);
            int hp = GameManager.Data.GetVitals(hash).currentHp;
            DamageResult follow = Shoot(second);
            Assert.AreEqual(HitReaction.None, follow.hitReaction);
            Assert.Greater(follow.totalDamage, 0);
            Assert.AreEqual(hp - follow.totalDamage, GameManager.Data.GetVitals(hash).currentHp);
            GameManager.Instance.SimulationTick(0.875f, 1.225f);
            Assert.AreEqual(ActState.GuardBroken, GameManager.Data.GetFlags(hash).ActState);
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(reaction.instanceId, out _));
            Assert.IsFalse(GameManager.Actions.TrySetGuarding(hash, true, out _));
            GameManager.Instance.SimulationTick(0.05f, 1.275f);
            Assert.AreEqual(ActState.Neutral, GameManager.Data.GetFlags(hash).ActState);
            Assert.AreEqual(40f, GameManager.Data.GetVitals(hash).currentArmor);
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(hash, true, out _));

            DamageResult Shoot(CharacterActor3D source)
            {
                DamageData shot = Capture(source, defender);
                shot.isProjectile = true;
                shot.guardDamage = 4f;
                return receiver.ReceiveProjectileDamage3D(shot, source.transform.position, _room.GetPhysicsScene());
            }
        }

        private static readonly float[] s_StunDurations = { 0.01f, 0.125f, 0.5f };

        [UnityTest]
        public IEnumerator ArmorRecovery3D_StunAndFlinchRestoreOnlyOnLastExit(
            [ValueSource(nameof(s_StunDurations))] float duration)
        {
            CharacterActor3D defender = CreateArmoredDefender(0f, 1f);
            CharacterActor3D attacker = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            int hash = defender.Actor.Hash;
            GameManager.Data.GetResources(hash).currentArmor = 20f;
            Assert.IsTrue(GameManager.StatusEffects.Apply(hash,
                new StatusEffectInfo { effect = StatusEffectId.Stun, duration = duration }));
            GameManager.Instance.SimulationTick(duration, duration);
            Assert.AreEqual(40f, GameManager.Data.GetVitals(hash).currentArmor);

            GameManager.Data.GetResources(hash).currentArmor = 0f;
            Assert.AreEqual(HitReaction.Flinch, defender.GetComponent<DamageReceiver>()
                .ReceiveDamage3D(Capture(attacker, defender), attacker.transform.position).hitReaction);
            Assert.IsTrue(GameManager.StatusEffects.Apply(hash,
                new StatusEffectInfo { effect = StatusEffectId.Stun, duration = duration }));
            GameManager.Instance.SimulationTick(0.125f, duration + 0.125f);
            Assert.AreEqual(ActState.Flinch, GameManager.Data.GetFlags(hash).ActState);
            Assert.AreEqual(0f, GameManager.Data.GetVitals(hash).currentArmor);
            GameManager.Instance.SimulationTick(0.25f, duration + 0.375f);
            Assert.AreEqual(ActState.Neutral, GameManager.Data.GetFlags(hash).ActState);
            Assert.AreEqual(duration > 0.375f ? 0f : 40f, GameManager.Data.GetVitals(hash).currentArmor);
            GameManager.Instance.SimulationTick(0.125f, duration + 0.5f);
            Assert.AreEqual(40f, GameManager.Data.GetVitals(hash).currentArmor);
        }

        [UnityTest]
        public IEnumerator Damage3D_FrontOnlyGuard_UsesFacingOnTheWorldFloorPlane()
        {
            CharacterActor3D defender = CreateActor(_room, CharacterBelong.Ally, Vector3.zero, 90f);
            CharacterActor3D front = CreateActor(_room, CharacterBelong.Enemy, new Vector3(2f, 2f, 0f));
            CharacterActor3D rear = CreateActor(_room, CharacterBelong.Enemy, new Vector3(-2f, 0f, 0f));
            yield return null;

            int hp = GameManager.Data.GetVitals(defender.ObjectHash).currentHp;
            CombatStats combat = GameManager.Data.GetCombatStats(defender.ObjectHash);
            combat.guardStats.guardDirection = GuardDirection.Front;
            GameManager.Data.SetCombatStats(defender.ObjectHash, combat);
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            Assert.IsTrue(receiver.IsAlive);
            receiver.SetGuarding(true);

            DamageResult frontHit = receiver.ReceiveDamage3D(Capture(front, defender), front.transform.position);
            Assert.AreEqual(GuardResult.JustGuard, frontHit.guardResult);
            Assert.AreEqual(hp, GameManager.Data.GetVitals(defender.ObjectHash).currentHp);

            DamageResult rearHit = receiver.ReceiveDamage3D(Capture(rear, defender), rear.transform.position);
            Assert.AreEqual(GuardResult.NoGuard, rearHit.guardResult);
            Assert.That(rearHit.totalDamage, Is.Positive);
            Assert.AreEqual(hp - rearHit.totalDamage, GameManager.Data.GetVitals(defender.ObjectHash).currentHp);
        }

        [UnityTest]
        public IEnumerator Damage3D_ReregisterDuringDamageNotification_GuardOnlyReportsCurrentActors()
        {
            CharacterActor3D defender = CreateActor(_room, CharacterBelong.Ally, Vector3.zero);
            CharacterActor3D attacker = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            receiver.SetGuarding(true);
            var guards = new List<(int defenderHash, int attackerHash, GuardResult result)>();
            using System.IDisposable guard = GameManager.Events.OnGuardEvent.Subscribe(guards.Add);
            CharacterActor3D replaced = attacker;
            using System.IDisposable damage = GameManager.Events.OnDamageDealt.Subscribe(_ =>
            {
                replaced.gameObject.SetActive(false);
                replaced.gameObject.SetActive(true);
            });

            DamageData first = Capture(attacker, defender);
            Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(first, attacker.transform.position).guardResult);
            Assert.AreEqual(first.attackerRef.Hash, attacker.Actor.Hash);
            Assert.AreNotEqual(first.attackerRef, attacker.Actor);
            Assert.That(guards, Has.Count.EqualTo(1));
            Assert.AreEqual((defender.Actor.Hash, 0, GuardResult.JustGuard), guards[0]);

            replaced = defender;
            DamageData second = Capture(attacker, defender);
            Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(second, attacker.transform.position).guardResult);
            Assert.AreEqual(second.defenderRef.Hash, defender.Actor.Hash);
            Assert.AreNotEqual(second.defenderRef, defender.Actor);
            Assert.That(guards, Has.Count.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Damage3D_ShieldGuardAngle_AppliesToMeleeProjectilesAndExplosions()
        {
            CharacterActor3D defender = CreateActor(_room, CharacterBelong.Ally, Vector3.zero, 90f);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.right * 4f);
            yield return null;

            int hash = defender.Actor.Hash;
            EquipmentDefinition shield = ScriptableObject.CreateInstance<EquipmentDefinition>();
            _assets.Add(shield);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(EquipmentDefinition).GetField("_slot", fields).SetValue(shield, EquipSlot.Shield);
            typeof(EquipmentDefinition).GetField("_statModifiers", fields).SetValue(shield, new EquipmentStatModifiers
            {
                overridesGuard = true,
                bonusArmor = 50f,
                guardStats = new GuardStats
                {
                    guardDirection = GuardDirection.Front, horizontalGuardAngle3D = 90f,
                    guardStrength = 0.25f, slashCut = 0.5f,
                },
            });
            GameManager.Equipment.Equip(hash, shield);
            Assert.AreEqual(90f, GameManager.Data.GetCombatStats(hash).guardStats.horizontalGuardAngle3D);
            GameManager.Data.GetResources(hash).currentArmor = 50f;

            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            receiver.SetGuarding(true);
            Vector3 boundary = defender.Body.bounds.center + new Vector3(1f, 3f, 1f);
            Vector3 outside = defender.Body.bounds.center + new Vector3(1f, 3f, 2f);
            DamageData melee = Capture(source, defender);
            Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(melee, source.transform.position).guardResult);
            Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(melee, boundary).guardResult);

            melee.feature |= AttackFeature.JustGuardImmune;
            melee.guardDamage = 12f;
            DamageData projectile = melee;
            projectile.isProjectile = true;
            PhysicsScene world = _room.GetPhysicsScene();
            DamageResult projectileHit = receiver.ReceiveProjectileDamage3D(projectile, boundary, world);
            DamageResult explosionHit = receiver.ReceiveExplosionDamage3D(melee, boundary, world);
            Assert.AreEqual(GuardResult.Guarded, projectileHit.guardResult);
            Assert.AreEqual(9f, projectileHit.guardDamage);
            Assert.AreEqual(GuardResult.Guarded, explosionHit.guardResult);
            Assert.AreEqual(9f, explosionHit.guardDamage);

            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveDamage3D(Capture(source, defender), outside).guardResult);
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveProjectileDamage3D(projectile, outside, world).guardResult);
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveExplosionDamage3D(melee, outside, world).guardResult);

            Assert.AreSame(shield, GameManager.Equipment.Unequip(hash, EquipSlot.Shield));
            Assert.AreEqual(0f, GameManager.Data.GetCombatStats(hash).guardStats.horizontalGuardAngle3D);
            receiver.SetGuarding(true);
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(melee, outside).guardResult);
        }

        [UnityTest]
        public IEnumerator Damage3D_BuffsAndActionCut_ResolveAtReleaseAndImpact()
        {
            CharacterActor3D target = CreateActor(_room, CharacterBelong.Ally, Vector3.zero);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            int attacker = source.Actor.Hash;
            int defender = target.Actor.Hash;
            CombatStats offense = GameManager.Data.GetCombatStats(attacker);
            offense.attack = new ElementalStatus { slash = 10 };
            GameManager.Data.SetCombatStats(attacker, offense);
            CombatStats defense = GameManager.Data.GetCombatStats(defender);
            defense.defense = new ElementalStatus { slash = 10 };
            GameManager.Data.SetCombatStats(defender, defense);
            Assert.IsTrue(GameManager.StatusEffects.Apply(attacker,
                new StatusEffectInfo { effect = StatusEffectId.AttackUp, modifier = 1f, duration = 5f }, attacker));
            DamageData attack = Capture(source, target);
            Assert.IsTrue(GameManager.StatusEffects.Remove(attacker, StatusEffectId.AttackUp));
            Assert.IsTrue(GameManager.StatusEffects.Apply(defender,
                new StatusEffectInfo { effect = StatusEffectId.DefenseUp, modifier = 1f, duration = 5f }, defender));
            AttackInfo windup = CreateWindupAttack(new ActionEffect
            {
                type = ActionEffectType.DamageReduction, duration = 0.5f, value = 0.6f,
            });
            Assert.IsTrue(GameManager.Actions.Execute3D(target, windup, out _));
            GameManager.Actions.Execution.Tick(0.125f);
            DamageReceiver receiver = target.GetComponent<DamageReceiver>();
            receiver.SetBonusConfig(default);
            int before = GameManager.Data.GetResources(defender).currentHp;
            DamageResult result = receiver.ReceiveDamage3D(attack, source.transform.position);
            // 発動時の攻撃20、命中時の防御20で10。構え中の60%軽減後は4。
            Assert.AreEqual(GuardResult.NoGuard, result.guardResult);
            Assert.AreEqual(4, result.totalDamage);
            Assert.AreEqual(4, result.hpLost);
            Assert.AreEqual(before - 4, GameManager.Data.GetResources(defender).currentHp);
        }

        [UnityTest]
        public IEnumerator Damage3D_GuardPoint_OnAnAuthoredAttackUsesTheConfiguredArcAndExpires()
        {
            CharacterActor3D defender = CreateActor(_room, CharacterBelong.Ally, Vector3.zero, 90f);
            CharacterActor3D front = CreateActor(_room, CharacterBelong.Enemy, Vector3.right * 2f);
            CharacterActor3D rear = CreateActor(_room, CharacterBelong.Enemy, Vector3.left * 2f);
            yield return null;

            int hash = defender.Actor.Hash;
            GameManager.Data.GetResources(hash).currentArmor = 50f;
            CombatStats combat = GameManager.Data.GetCombatStats(hash);
            combat.guardStats = new GuardStats
            {
                guardDirection = GuardDirection.Front, horizontalGuardAngle3D = 90f,
                guardStrength = 0.25f, slashCut = 0.5f,
            };
            GameManager.Data.SetCombatStats(hash, combat);
            AttackInfo guardPointAttack = CreateWindupAttack(
                new ActionEffect { type = ActionEffectType.GuardPoint, startTime = 0.125f, duration = 0.125f });

            Assert.IsTrue(GameManager.Actions.Execute3D(defender, guardPointAttack, out long execution));
            GameManager.Actions.Execution.Tick(0.125f);
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            DamageData incoming = Capture(front, defender);
            incoming.guardDamage = 12f;
            DamageResult frontHit = receiver.ReceiveDamage3D(incoming, front.transform.position);
            Assert.AreEqual(GuardResult.Guarded, frontHit.guardResult);
            Assert.AreEqual(9f, frontHit.guardDamage);
            Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);

            Vector3 outside = defender.Body.bounds.center + new Vector3(1f, 0f, 2f);
            DamageResult outsideHit = receiver.ReceiveDamage3D(incoming, outside);
            Assert.AreEqual(GuardResult.NoGuard, outsideHit.guardResult);
            Assert.Greater(outsideHit.totalDamage, frontHit.totalDamage);

            DamageResult rearHit = receiver.ReceiveDamage3D(Capture(rear, defender), rear.transform.position);
            Assert.AreEqual(GuardResult.NoGuard, rearHit.guardResult);
            Assert.Greater(rearHit.totalDamage, frontHit.totalDamage);

            GameManager.Actions.Execution.Tick(0.125f);
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(execution, out ActionExecution windup));
            Assert.AreEqual(AnimationPhase.Anticipation, windup.phase);
            DamageResult expired = receiver.ReceiveDamage3D(incoming, front.transform.position);
            Assert.AreEqual(GuardResult.NoGuard, expired.guardResult);
            Assert.Greater(expired.totalDamage, frontHit.totalDamage);
        }

        [UnityTest]
        public IEnumerator Damage3D_GuardPointDirection_AppliesOnlyDuringTheAttackAndEndsOnInterruption()
        {
            CharacterActor3D defender = CreateArmoredDefender(recoveryRate: 0f, recoveryDelay: 1f);
            CharacterActor3D front = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            CharacterActor3D rear = CreateActor(_room, CharacterBelong.Enemy, Vector3.back * 2f);
            yield return null;

            int hash = defender.Actor.Hash;
            CombatStats combat = GameManager.Data.GetCombatStats(hash);
            combat.guardStats = new GuardStats { guardDirection = GuardDirection.Front, horizontalGuardAngle3D = 90f };
            GameManager.Data.SetCombatStats(hash, combat);
            var guard = new ActionEffect
            {
                type = ActionEffectType.GuardPoint, guardPointDirection = GuardPointDirection.Back,
                startTime = 0.125f, duration = 0.25f,
            };
            Assert.IsTrue(GameManager.Actions.Execute3D(defender, CreateWindupAttack(guard), out long id));
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            DamageData hit = Capture(rear, defender);
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveDamage3D(hit, rear.transform.position).guardResult);
            GameManager.Actions.Execution.Tick(0.125f);
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(hit, rear.transform.position).guardResult);
            Vector3 outside = defender.Body.bounds.center + new Vector3(2f, 0f, -1f);
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveDamage3D(hit, outside).guardResult);
            DamageData unblockable = hit;
            unblockable.feature |= AttackFeature.Unguardable;
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveDamage3D(unblockable, rear.transform.position).guardResult);

            GameManager.Data.GetResources(hash).currentArmor = 0f;
            DamageResult interrupt = receiver.ReceiveDamage3D(Capture(front, defender), front.transform.position);
            Assert.AreEqual(GuardResult.NoGuard, interrupt.guardResult);
            Assert.AreEqual(HitReaction.Flinch, interrupt.hitReaction);
            Assert.IsFalse(GameManager.Actions.Execution.TryGetInstance(id, out _));
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveDamage3D(hit, rear.transform.position).guardResult);
        }

        [UnityTest]
        public IEnumerator Damage3D_GuardPointDirection_OnlyTheHeldGuardArcCanJustGuard()
        {
            CharacterActor3D defender = CreateArmoredDefender(recoveryRate: 0f, recoveryDelay: 1f);
            CharacterActor3D front = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            CharacterActor3D rear = CreateActor(_room, CharacterBelong.Enemy, Vector3.back * 2f);
            yield return null;

            int hash = defender.Actor.Hash;
            CombatStats combat = GameManager.Data.GetCombatStats(hash);
            combat.guardStats.guardDirection = GuardDirection.Front;
            GameManager.Data.SetCombatStats(hash, combat);
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            receiver.SetGuarding(true);
            receiver.SetActionEffects(new[]
            {
                new ActionEffect
                {
                    type = ActionEffectType.GuardPoint, guardPointDirection = GuardPointDirection.Back, duration = 0.125f,
                },
            });
            DamageData rearHit = Capture(rear, defender);
            Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(Capture(front, defender), front.transform.position).guardResult);
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(rearHit, rear.transform.position).guardResult);
            receiver.SetGuarding(false);
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(rearHit, rear.transform.position).guardResult);
            GameManager.Actions.Execution.Tick(0.125f);
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveDamage3D(rearHit, rear.transform.position).guardResult);
        }

        [UnityTest]
        public IEnumerator Damage3D_GuardPointDirection_ReplacingTheSameEffectChangesWhichHitsAreGuarded()
        {
            CharacterActor3D defender = CreateArmoredDefender(recoveryRate: 0f, recoveryDelay: 1f);
            CharacterActor3D front = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            CharacterActor3D rear = CreateActor(_room, CharacterBelong.Enemy, Vector3.back * 2f);
            yield return null;

            var receiver = defender.GetComponent<DamageReceiver>();
            var effects = new[]
            {
                new ActionEffect { type = ActionEffectType.GuardPoint, duration = 1f, guardPointDirection = GuardPointDirection.Front },
            };
            DamageData frontHit = Capture(front, defender);
            DamageData rearHit = Capture(rear, defender);
            receiver.SetActionEffects(effects);
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(frontHit, front.transform.position).guardResult);
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveDamage3D(rearHit, rear.transform.position).guardResult);
            effects[0].guardPointDirection = GuardPointDirection.Back;
            receiver.SetActionEffects(effects);
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(rearHit, rear.transform.position).guardResult);
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveDamage3D(frontHit, front.transform.position).guardResult);
        }

        [UnityTest]
        public IEnumerator Damage3D_EnemiesKeepIndependentGuardAndReactionEffectsAgainstTheSameStrike()
        {
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Ally, Vector3.forward * 2f);
            CharacterActor3D exposed = CreateActor(_room, CharacterBelong.Enemy, Vector3.left * 2f);
            CharacterActor3D resistant = CreateActor(_room, CharacterBelong.Enemy, Vector3.zero);
            CharacterActor3D armored = CreateActor(_room, CharacterBelong.Enemy, Vector3.right * 2f);
            yield return null;

            DamageResult Strike(CharacterActor3D target, ActionEffectType effect)
            {
                GameManager.Data.GetResources(target.Actor.Hash).currentArmor = 0f;
                var receiver = target.GetComponent<DamageReceiver>();
                receiver.SetActionEffects(new[] { new ActionEffect { type = effect, duration = 0.25f } });
                DamageData attack = Capture(source, target);
                attack.guardDamage = 30f;
                attack.knockbackForce = new Vector2(3f, 4f);
                return receiver.ReceiveDamage3D(attack, source.transform.position);
            }

            DamageResult normal = Strike(exposed, ActionEffectType.GuardAttack);
            DamageResult immuneToLaunch = Strike(resistant, ActionEffectType.KnockbackImmunity);
            DamageResult immuneToReactions = Strike(armored, ActionEffectType.SuperArmor);
            Assert.AreEqual(GuardResult.NoGuard, normal.guardResult);
            Assert.AreEqual(0f, normal.guardDamage);
            Assert.AreEqual(HitReaction.Knockback, normal.hitReaction);
            Assert.AreEqual(HitReaction.Flinch, immuneToLaunch.hitReaction);
            Assert.AreEqual(HitReaction.None, immuneToReactions.hitReaction);
            Assert.Greater(normal.totalDamage, 0);
            Assert.AreEqual(normal.totalDamage, immuneToLaunch.totalDamage);
            Assert.AreEqual(normal.totalDamage, immuneToReactions.totalDamage);
        }

        [UnityTest]
        public IEnumerator Damage3D_TwoHitsInOneFrame_BreakArmorOnceAndApplyTheSecondHitDuringFlinch()
        {
            CharacterActor3D defender = CreateArmoredDefender(recoveryRate: 0f, recoveryDelay: 1f);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            ActorRef owner = defender.Actor;
            int initialHp = GameManager.Data.GetVitals(owner.Hash).currentHp;
            GameManager.Data.GetResources(owner.Hash).currentArmor = 5f;
            AttackInfo armoredAttack = CreateWindupAttack(
                new ActionEffect { type = ActionEffectType.Armor, value = 10f, duration = 0.5f });

            GameActionRuntime actions = GameManager.Actions;
            Assert.IsTrue(actions.Execute3D(defender, armoredAttack, out long attackId));
            Assert.AreEqual(ActState.AttackPrep, GameManager.Data.GetFlags(owner.Hash).ActState);
            Assert.AreEqual(10f, actions.Execution.EvaluateEffects(owner.Hash).actionArmorValue);

            List<(ActionSignalKind kind, long id)> reactions = new List<(ActionSignalKind kind, long id)>(2);
            using System.IDisposable subscription = GameManager.Events.OnActionExecution.Subscribe(change =>
            {
                if (change.execution.ownerRef == owner
                    && (change.kind == ActionSignalKind.Interrupted || change.kind == ActionSignalKind.Started))
                {
                    reactions.Add((change.kind, change.execution.instanceId));
                }
            });

            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            DamageData hit = Capture(source, defender);
            hit.armorBreakValue = 15f;
            int baseDamage = DamageCalculator.CalculateTotalDamage(hit.damage, hit.motionValue,
                GameManager.Data.GetCombatStats(owner.Hash).defense);
            SituationalBonusConfig bonus = SituationalBonusConfig.Default;
            int counterDamage = Mathf.FloorToInt(baseDamage * bonus.counterMultiplier);
            int breakingDamage = Mathf.FloorToInt(counterDamage * HpArmorLogic.k_ArmorBreakBonusMult);
            int staggerDamage = Mathf.FloorToInt(baseDamage * bonus.staggerHitMultiplier);

            DamageResult first = receiver.ReceiveDamage3D(hit, source.transform.position);
            Assert.AreEqual(HitReaction.Flinch, first.hitReaction);
            Assert.AreEqual(SituationalBonus.Counter, first.situationalBonus);
            Assert.AreEqual(10f, first.actionArmorDamage);
            Assert.AreEqual(5f, first.armorDamage);
            Assert.AreEqual(breakingDamage, first.totalDamage);
            Assert.AreEqual(initialHp - breakingDamage, GameManager.Data.GetVitals(owner.Hash).currentHp);
            Assert.AreEqual(ActState.Flinch, GameManager.Data.GetFlags(owner.Hash).ActState);
            Assert.IsFalse(actions.Execution.TryGetInstance(attackId, out _));
            Assert.IsTrue(actions.Execution.GetPrimary(owner.Hash, out ActionExecution flinch));
            Assert.AreEqual(ActState.Flinch, flinch.definition.actState);

            DamageResult second = receiver.ReceiveDamage3D(hit, source.transform.position);
            Assert.AreEqual(SituationalBonus.StaggerHit, second.situationalBonus);
            Assert.AreEqual(0f, second.actionArmorDamage);
            Assert.AreEqual(staggerDamage, second.totalDamage);
            Assert.AreEqual(initialHp - breakingDamage - staggerDamage,
                GameManager.Data.GetVitals(owner.Hash).currentHp);
            Assert.AreEqual(ActState.Flinch, GameManager.Data.GetFlags(owner.Hash).ActState);
            Assert.IsTrue(actions.Execution.GetPrimary(owner.Hash, out ActionExecution sameFlinch));
            Assert.AreEqual(flinch.instanceId, sameFlinch.instanceId);
            Assert.That(reactions, Is.EqualTo(new[]
            {
                (ActionSignalKind.Interrupted, attackId),
                (ActionSignalKind.Started, flinch.instanceId),
            }));
        }

        [UnityTest]
        public IEnumerator Damage3D_KnockbackWakesUpWhenLandingOnTheTimeoutStep()
        {
            GameObject floor = new GameObject("Knockback floor");
            SceneManager.MoveGameObjectToScene(floor, _room);
            floor.transform.position = Vector3.down * 0.5f;
            floor.AddComponent<BoxCollider>().size = new Vector3(16f, 1f, 16f);
            CharacterActor3D defender = CreateActor(_room, CharacterBelong.Ally, Vector3.up * 0.04f);
            defender.Body.center = Vector3.up * 0.8f;
            defender.Body.height = 1.6f;
            defender.Body.radius = 0.3f;
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, new Vector3(3f, 1f, 4f));
            yield return null;
            Physics.SyncTransforms();
            const float step = 0.02f;
            PhysicsScene physics = _room.GetPhysicsScene();
            for (int i = 0; i < 16 && !defender.Motor.IsGrounded; i++)
            {
                defender.Motor.Simulate(Vector3.zero, false, step);
                physics.Simulate(step);
            }
            Assert.IsTrue(defender.Motor.IsGrounded);

            int hash = defender.Actor.Hash;
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            CombatStats combat = GameManager.Data.GetCombatStats(hash);
            combat.knockbackResistance = 0.25f;
            GameManager.Data.SetCombatStats(hash, combat);
            Vector3 start = defender.transform.position;
            Quaternion facing = defender.transform.rotation;
            DamageData attack = Capture(source, defender);
            Assert.AreEqual(HitReaction.Flinch,
                defender.GetComponent<DamageReceiver>().ReceiveDamage3D(attack, source.transform.position).hitReaction);
            attack.knockbackForce = new Vector2(6f, 5f);
            Assert.AreEqual(HitReaction.Knockback,
                defender.GetComponent<DamageReceiver>().ReceiveDamage3D(attack, source.transform.position).hitReaction);
            GameActionRuntime actions = GameManager.Actions;
            Assert.IsTrue(HasKnockbackControl(actions, hash));
            Assert.AreEqual(ActState.Knockbacked, GameManager.Data.GetFlags(hash).ActState);

            yield return new WaitForFixedUpdate();
            actions.Execution.Tick(step);
            actions.Tick();
            Vector3 offset = defender.transform.position - start;
            Assert.That(offset.y, Is.GreaterThan(0f));
            Assert.That(Vector3.Dot(offset, new Vector3(-0.6f, 0f, -0.8f)), Is.GreaterThan(0f));
            Assert.That(Quaternion.Angle(facing, defender.transform.rotation), Is.LessThan(0.01f));
            Assert.IsFalse(defender.Motor.IsGrounded);

            actions.Execution.Tick(3.99f - step);
            Assert.IsTrue(HasKnockbackControl(actions, hash));
            for (int i = 0; i < 80 && !defender.Motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
                physics.Simulate(step);
            }
            Assert.IsTrue(defender.Motor.IsGrounded);
            actions.Execution.Tick(step);
            actions.Tick();
            Assert.AreEqual(ActState.WakeUp, GameManager.Data.GetFlags(hash).ActState);
            Assert.IsFalse(HasKnockbackControl(actions, hash));
            Assert.IsTrue(actions.IsMovementBlocked(hash));

            actions.Execution.Tick(WakeUpLogic.k_DefaultWakeUpDuration + step);
            actions.Tick();
            Assert.IsFalse(actions.IsMovementBlocked(hash));
            Assert.AreEqual(ActState.Neutral, GameManager.Data.GetFlags(hash).ActState);
            Assert.IsTrue(actions.TrySetGuarding(hash, true, out _));
        }

        [UnityTest]
        public IEnumerator Damage3D_SecondAirborneKnockbackDoesNotStackUpwardSpeed()
        {
            CharacterActor3D defender = CreateActor(_room, CharacterBelong.Ally, Vector3.zero);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 3f);
            yield return null;

            int hash = defender.Actor.Hash;
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            ActionExecutionSystem executions = GameManager.Actions.Execution;
            DamageData hit = Capture(source, defender);
            hit.knockbackForce = new Vector2(4f, 8f);
            Assert.AreEqual(HitReaction.Knockback, receiver.ReceiveDamage3D(hit, source.transform.position).hitReaction);
            Assert.IsTrue(executions.GetPrimary(hash, out ActionExecution first));
            yield return new WaitForFixedUpdate();
            float risingSpeed = defender.Motor.Velocity.y;
            Assert.Greater(risingSpeed, 3f);

            hit.knockbackForce = new Vector2(4f, 2f);
            Assert.AreEqual(HitReaction.Knockback, receiver.ReceiveDamage3D(hit, source.transform.position).hitReaction);
            Assert.IsTrue(executions.GetPrimary(hash, out ActionExecution second));
            Assert.AreNotEqual(first.instanceId, second.instanceId);
            Assert.IsFalse(executions.TryGetInstance(first.instanceId, out _));
            yield return new WaitForFixedUpdate();
            Assert.That(defender.Motor.Velocity.y, Is.GreaterThan(2f).And.LessThan(risingSpeed));
        }

        [UnityTest]
        public IEnumerator Damage3D_KnockbackWithoutAFloorExpiresAndCannotSurviveReregistration()
        {
            CharacterActor3D defender = CreateActor(_room, CharacterBelong.Ally, Vector3.zero);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 3f);
            yield return null;
            ActorRef owner = defender.Actor;
            GameManager.Data.GetResources(owner.Hash).currentArmor = 0f;
            GameActionRuntime actions = GameManager.Actions;
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            DamageData hit = Capture(source, defender);
            hit.knockbackForce = new Vector2(4f, -6f);

            Assert.AreEqual(HitReaction.Knockback, receiver.ReceiveDamage3D(hit, source.transform.position).hitReaction);
            yield return new WaitForFixedUpdate();
            float fallingSpeed = defender.Motor.Velocity.y;
            Assert.Less(fallingSpeed, -5f);
            actions.Execution.Tick(4.1f);
            actions.Tick();
            Assert.IsFalse(HasKnockbackControl(actions, owner.Hash));
            Assert.AreEqual(ActState.Neutral, GameManager.Data.GetFlags(owner.Hash).ActState);
            defender.Motor.Simulate(Vector3.zero, false, 0.02f);
            Assert.Less(defender.Motor.Velocity.y, fallingSpeed);

            defender.enabled = false;
            defender.enabled = true;
            Assert.AreNotEqual(owner, defender.Actor);
            defender.Motor.Simulate(Vector3.zero, false, 0.02f);
            Assert.That(defender.Motor.Velocity.y, Is.LessThanOrEqualTo(0f));

            owner = defender.Actor;
            GameManager.Data.GetResources(owner.Hash).currentArmor = 0f;
            hit = Capture(source, defender);
            hit.knockbackForce = new Vector2(4f, 6f);
            Assert.AreEqual(HitReaction.Knockback, receiver.ReceiveDamage3D(hit, source.transform.position).hitReaction);
            defender.enabled = false;
            defender.enabled = true;
            Assert.AreNotEqual(owner, defender.Actor);
            defender.Motor.Simulate(Vector3.zero, false, 0.02f);
            Assert.That(defender.Motor.Velocity.y, Is.LessThanOrEqualTo(0f));
            Assert.IsFalse(actions.IsMovementBlocked(defender.Actor.Hash));
        }

        [UnityTest]
        public IEnumerator Damage3D_ForeignSceneFriendlyActorOrReusedGeneration_RejectsTheHit()
        {
            CharacterActor3D defender = CreateActor(_room, CharacterBelong.Ally, Vector3.zero);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            CharacterActor3D friend = CreateActor(_room, CharacterBelong.Ally, Vector3.back * 2f);
            CharacterActor3D foreign = CreateActor(_separateRoom, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            int hp = GameManager.Data.GetVitals(defender.ObjectHash).currentHp;
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            Assert.That(receiver.ReceiveDamage3D(Capture(friend, defender), friend.transform.position).totalDamage, Is.Zero);
            Assert.That(receiver.ReceiveDamage3D(Capture(foreign, defender), foreign.transform.position).totalDamage, Is.Zero);

            DamageData stale = Capture(source, defender);
            source.gameObject.SetActive(false);
            source.gameObject.SetActive(true);
            yield return null;

            Assert.AreNotEqual(stale.attackerRef, source.Actor);
            Assert.That(receiver.ReceiveDamage3D(stale, source.transform.position).totalDamage, Is.Zero);

            DamageData oldTarget = Capture(source, defender);
            defender.gameObject.SetActive(false);
            defender.gameObject.SetActive(true);
            yield return null;

            Assert.AreNotEqual(oldTarget.defenderRef, defender.Actor);
            Assert.That(receiver.ReceiveDamage3D(oldTarget, source.transform.position).totalDamage, Is.Zero);
            DamageData withoutContext = Capture(source, defender);
            withoutContext.attackContext = default;
            Assert.That(receiver.ReceiveDamage3D(withoutContext, source.transform.position).totalDamage, Is.Zero);
            Assert.AreEqual(hp, GameManager.Data.GetVitals(defender.ObjectHash).currentHp);
            Assert.That(receiver.ReceiveDamage3D(Capture(source, defender), source.transform.position).totalDamage, Is.Positive);
        }

        [UnityTest]
        public IEnumerator ArmorRecovery3D_RegistrationCapturesSettingsAndReregistrationUsesNewValues()
        {
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Ally, CharacterFeature.Minion);
            info.maxArmor = 40f;
            info.armorRecoveryRate = 8f;
            info.armorRecoveryDelay = 0.125f;
            CharacterActor3D defender = CreateActor(_room, CharacterBelong.Ally, Vector3.zero, info: info);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            ActorRef first = defender.Actor;
            info.armorRecoveryRate = 16f;
            info.armorRecoveryDelay = 0.25f;
            CharacterDefenseState initial = GameManager.Data.GetDefenseState(first.Hash);
            Assert.AreEqual(8f, initial.armorRecoveryRate);
            Assert.AreEqual(0.125f, initial.armorRecoveryDelay);

            defender.enabled = false;
            defender.enabled = true;
            ActorRef replacement = defender.Actor;
            Assert.IsTrue(replacement.IsValid);
            Assert.AreNotEqual(first, replacement);
            CharacterDefenseState next = GameManager.Data.GetDefenseState(replacement.Hash);
            Assert.AreEqual(16f, next.armorRecoveryRate);
            Assert.AreEqual(0.25f, next.armorRecoveryDelay);

            DamageData hit = Capture(source, defender);
            hit.armorBreakValue = 10f;
            Assert.That(defender.GetComponent<DamageReceiver>()
                .ReceiveDamage3D(hit, source.transform.position).totalDamage, Is.Positive);
            GameManager.Instance.SimulationTick(0.25f, 0.25f);
            Assert.AreEqual(30f, GameManager.Data.GetResources(replacement.Hash).currentArmor);
            GameManager.Instance.SimulationTick(0.125f, 0.375f);
            Assert.AreEqual(32f, GameManager.Data.GetResources(replacement.Hash).currentArmor);
        }

        [UnityTest]
        public IEnumerator ArmorRecovery3D_AuthoredValuesAreCapturedOncePerRegistration()
        {
            CharacterActor3D defender = CreateArmoredDefender(recoveryRate: 8f, recoveryDelay: 0.125f);
            ActorRef first = defender.Actor;

            // OnEnable で登録済みの個体は、Start で設定を読み直さない。
            defender.Definition.armorRecoveryRate = 3f;
            defender.Definition.armorRecoveryDelay = 0.5f;
            yield return null;
            Assert.IsTrue(GameManager.Actors.IsCurrent(first));
            CharacterDefenseState original = GameManager.Data.GetDefenseState(first.Hash);
            Assert.AreEqual(8f, original.armorRecoveryRate);
            Assert.AreEqual(0.125f, original.armorRecoveryDelay);

            defender.gameObject.SetActive(false);
            defender.gameObject.SetActive(true);
            Assert.IsFalse(GameManager.Actors.IsCurrent(first));
            Assert.IsTrue(GameManager.Actors.IsCurrent(defender.Actor));
            CharacterDefenseState current = GameManager.Data.GetDefenseState(defender.Actor.Hash);
            Assert.AreEqual(3f, current.armorRecoveryRate);
            Assert.AreEqual(0.5f, current.armorRecoveryDelay);
        }

        [UnityTest]
        public IEnumerator ArmorRecovery3D_AfterAHit_WaitsForAuthoredDelayThenRecoversAtAuthoredRate()
        {
            CharacterActor3D defender = CreateArmoredDefender(recoveryRate: 8f, recoveryDelay: 0.125f);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            int hash = defender.Actor.Hash;
            Assert.AreEqual(40f, GameManager.Data.GetVitals(hash).currentArmor);
            DamageData hit = Capture(source, defender);
            hit.armorBreakValue = 10f;
            Assert.That(defender.GetComponent<DamageReceiver>()
                .ReceiveDamage3D(hit, source.transform.position).totalDamage, Is.Positive);

            GameManager.Instance.SimulationTick(0.0625f, 0.0625f);
            Assert.AreEqual(30f, GameManager.Data.GetVitals(hash).currentArmor);
            GameManager.Instance.SimulationTick(0.0625f, 0.125f);
            Assert.AreEqual(30f, GameManager.Data.GetVitals(hash).currentArmor);
            GameManager.Instance.SimulationTick(0.125f, 0.25f);
            Assert.AreEqual(31f, GameManager.Data.GetVitals(hash).currentArmor);
            GameManager.Instance.SimulationTick(1.25f, 1.5f);
            Assert.AreEqual(40f, GameManager.Data.GetVitals(hash).currentArmor);
        }

        [UnityTest]
        public IEnumerator ArmorRecovery3D_WhenFlinchEnds_RestoresArmorEvenWithNoNaturalRecovery()
        {
            CharacterActor3D defender = CreateArmoredDefender(recoveryRate: 0f, recoveryDelay: 1f);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            int hash = defender.Actor.Hash;
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            Assert.AreEqual(HitReaction.Flinch,
                receiver.ReceiveDamage3D(Capture(source, defender), source.transform.position).hitReaction);

            GameManager.Instance.SimulationTick(0.125f, 0.125f);
            Assert.AreEqual(ActState.Flinch, GameManager.Data.GetFlags(hash).ActState);
            Assert.AreEqual(0f, GameManager.Data.GetVitals(hash).currentArmor);
            GameManager.Instance.SimulationTick(0.25f, 0.375f);
            Assert.AreEqual(ActState.Neutral, GameManager.Data.GetFlags(hash).ActState);
            Assert.AreEqual(40f, GameManager.Data.GetVitals(hash).currentArmor);
        }

        [UnityTest]
        public IEnumerator ArmorRecovery3D_WhenFlinchingActorDies_LeavesArmorAndRecoveryTimerUntouched()
        {
            CharacterActor3D defender = CreateArmoredDefender(recoveryRate: 8f, recoveryDelay: 1f);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            int hash = defender.Actor.Hash;
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
            DamageData hit = Capture(source, defender);
            Assert.AreEqual(HitReaction.Flinch, receiver.ReceiveDamage3D(hit, source.transform.position).hitReaction);
            GameManager.Instance.SimulationTick(0.125f, 0.125f);
            Assert.AreEqual(ActState.Flinch, GameManager.Data.GetDefenseState(hash).previousActState);

            hit.motionValue = 100f;
            Assert.IsTrue(receiver.ReceiveDamage3D(hit, source.transform.position).isKill);
            float recoveryTimer = GameManager.Data.GetDefenseState(hash).armorRecoveryTimer;
            GameManager.Instance.SimulationTick(1f, 1.125f);

            Assert.AreEqual(0f, GameManager.Data.GetVitals(hash).currentArmor);
            Assert.AreEqual(recoveryTimer, GameManager.Data.GetDefenseState(hash).armorRecoveryTimer);
        }

        [UnityTest]
        public IEnumerator ArmorRecovery3D_WhenActorReregistersDuringTick_DefersNewGenerationUntilNextTick()
        {
            CharacterActor3D defender = CreateArmoredDefender(recoveryRate: 8f, recoveryDelay: 0f);
            CharacterActor3D source = CreateActor(_room, CharacterBelong.Enemy, Vector3.forward * 2f);
            yield return null;

            ActorRef previous = defender.Actor;
            ActorRef trigger = source.Actor;
            GameManager.Actions.React(trigger.Hash, HitReaction.Flinch);
            using System.IDisposable subscription = GameManager.Events.OnActionExecution.Subscribe(change =>
            {
                if (change.kind == ActionSignalKind.Completed && change.execution.ownerRef == trigger)
                {
                    defender.enabled = false;
                    defender.enabled = true;
                    GameManager.Data.GetResources(defender.Actor.Hash).currentArmor = 30f;
                }
            });
            GameManager.Instance.SimulationTick(0.5f, 0.5f);

            ActorRef replacement = defender.Actor;
            Assert.AreEqual(previous.Hash, replacement.Hash);
            Assert.IsFalse(GameManager.Actors.IsCurrent(previous));
            Assert.IsTrue(GameManager.Actors.IsCurrent(replacement));
            Assert.AreEqual(30f, GameManager.Data.GetVitals(replacement.Hash).currentArmor);
            GameManager.Instance.SimulationTick(0.125f, 0.625f);
            Assert.AreEqual(31f, GameManager.Data.GetVitals(replacement.Hash).currentArmor);
        }

        private AttackInfo CreateWindupAttack(ActionEffect effect)
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { preMotionDuration = 0.5f, activeMotionDuration = 0.25f };
            _assets.Add(motion);
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            _assets.Add(attack);
            attack.motion = motion;
            attack.attackElement = Element.Slash;
            attack.actionEffects = new[] { effect };
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee, localCenter = Vector3.forward, halfExtents = Vector3.one,
                targetLayers = LayerMask.GetMask("Enemy"),
            };
            return attack;
        }

        private CharacterActor3D CreateArmoredDefender(float recoveryRate, float recoveryDelay)
        {
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Ally, CharacterFeature.Minion);
            info.maxArmor = 40f;
            info.armorRecoveryRate = recoveryRate;
            info.armorRecoveryDelay = recoveryDelay;
            return CreateActor(_room, CharacterBelong.Ally, Vector3.zero, info: info);
        }

        private CharacterActor3D CreateActor(Scene scene, CharacterBelong belong, Vector3 position, float yaw = 0f,
            Game.Core.CharacterInfo info = null)
        {
            if (info == null) { info = TestSceneHelper.CreateTestCharacterInfo(belong, CharacterFeature.Minion); }
            _assets.Add(info);
            GameObject body = new GameObject("Damage3D Actor");
            body.SetActive(false);
            SceneManager.MoveGameObjectToScene(body, scene);
            body.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(info);
            body.SetActive(true);
            return actor;
        }

        private static DamageData Capture(CharacterActor3D source, CharacterActor3D defender)
        {
            AttackMotionData motion = new AttackMotionData { motionValue = 1f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(source.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData attack = CombatDataHelper.BuildDamageData(
                source.ObjectHash, defender.ObjectHash, motion, context.AttackStats);
            context.ApplyTo(ref attack, defender.Actor);
            return attack;
        }
        private static bool HasKnockbackControl(GameActionRuntime actions, int hash)
            => actions.Execution.GetPrimary(hash, out ActionExecution current)
                && (current.definition.gameplay & ActionGameplayFlags.PreserveVelocity) != 0;
    }
}
