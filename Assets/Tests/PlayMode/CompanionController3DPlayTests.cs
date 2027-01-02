using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using CharacterInfo = Game.Core.CharacterInfo;
using Is = NUnit.Framework.Is;

namespace Game.Tests.PlayMode
{
    public sealed partial class CompanionController3DPlayTests
    {
        private readonly List<ScriptableObject> _assets = new List<ScriptableObject>();
        private Scene _previous;
        private Scene _room;
        private Scene _foreignSightRoom;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            GameObject world = new GameObject("Companion tactics world");
            world.SetActive(false);
            world.AddComponent<ProjectileManager3D>();
            world.AddComponent<GameManager>();
            world.SetActive(true);
            _previous = SceneManager.GetActiveScene();
            _room = SceneManager.CreateScene(nameof(CompanionController3DPlayTests), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_room);
            GameObject floor = new GameObject("Floor");
            floor.transform.position = Vector3.down * 0.5f;
            floor.AddComponent<BoxCollider>().size = new Vector3(32f, 1f, 32f);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_previous.isLoaded) { SceneManager.SetActiveScene(_previous); }
            if (_foreignSightRoom.isLoaded) { yield return SceneManager.UnloadSceneAsync(_foreignSightRoom); }
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator Follow_WhenKnightTurnsBackBesideWall_LeavesRoomOnOpenSide()
        {
            GameObject wall = new GameObject("Wall");
            wall.transform.position = new Vector3(-0.8f, 1f, 0f);
            wall.AddComponent<BoxCollider>().size = new Vector3(0.3f, 2f, 6f);
            yield return WalkPastSister(Vector3.zero);
        }

        [UnityTest]
        public IEnumerator Follow_WhenKnightTurnsBackNearLedge_StaysOnFloor()
        {
            // 床の西端は X=-16。左へ一人分よける足場はない。
            yield return WalkPastSister(Vector3.left * 15.5f);
        }

        private IEnumerator WalkPastSister(Vector3 start)
        {
            CharacterActor3D knight = Actor("Knight", start + Vector3.forward * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", start, CharacterBelong.Ally, CharacterFeature.Companion);
            sister.gameObject.AddComponent<CompanionController3D>().ConfigureForTest(knight);
            for (int i = 0; i < 5; i++)
            {
                knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(sister.Motor.FeetPosition.x, Is.EqualTo(start.x).Within(0.01f));
            for (int i = 0; i < 100 && knight.Motor.FeetPosition.z > -0.5f; i++)
            {
                knight.Motor.Simulate(Vector3.back, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(sister.Motor.IsGrounded);
            }
            Assert.That(knight.Motor.FeetPosition.z, Is.LessThanOrEqualTo(-0.5f));
            Assert.That(knight.Motor.FeetPosition.x, Is.EqualTo(start.x).Within(0.1f));
            Assert.That(sister.Motor.FeetPosition.x - start.x, Is.GreaterThan(0.5f));
        }

        [UnityTest]
        public IEnumerator Cooperation_AppliesWard_ChargesRepeats_AndReturnsToFollowing()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.back * 5f, CharacterBelong.Ally, CharacterFeature.Companion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            for (int i = 0; i < 70 && sister.transform.position.z < -3f; i++) { yield return new WaitForFixedUpdate(); }
            Assert.GreaterOrEqual(sister.transform.position.z, -3f);

            float startMp = GameManager.Data.GetVitals(sister.Actor.Hash).currentMp;
            Assert.IsTrue(companion.TryCooperate(knight));
            Assert.AreEqual(startMp, GameManager.Data.GetVitals(sister.Actor.Hash).currentMp);
            Assert.IsTrue(companion.IsCooperating);
            Assert.IsFalse(companion.TryCooperate(knight), "The same cast cannot overlap itself.");
            Assert.That(GameManager.Data.GetStatusEffects(knight.Actor.Hash).DefenseMultiplier, Is.GreaterThan(1f));
            Assert.That(companion.CooperationCooldownRemaining, Is.GreaterThan(0f));

            Move(knight, Vector3.forward * 2f);
            float beforeResume = sister.transform.position.z;
            for (int i = 0; i < 60 && companion.IsCooperating; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(companion.IsCooperating);
            for (int i = 0; i < 60 && sister.transform.position.z < beforeResume + 0.4f; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(sister.transform.position.z, Is.GreaterThanOrEqualTo(beforeResume + 0.4f));

            float beforeRepeat = GameManager.Data.GetVitals(sister.Actor.Hash).currentMp;
            Assert.IsTrue(companion.TryCooperate(knight));
            Assert.AreEqual(beforeRepeat - 12f, GameManager.Data.GetVitals(sister.Actor.Hash).currentMp, 0.001f);

            for (int i = 0; i < 60 && companion.IsCooperating; i++) { yield return new WaitForFixedUpdate(); }
            int hash = sister.Actor.Hash;
            GameManager.Data.GetResources(hash).currentMp = 12f;
            Assert.IsTrue(companion.TryCooperate(knight));
            Assert.AreEqual(0f, GameManager.Data.GetVitals(hash).currentMp);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetFlags(hash).IsVanished);
            Assert.IsTrue(companion.IsCooperating, "The final paid cast was already accepted when Sister vanished.");
            Assert.IsFalse(companion.TryCooperate(knight));
            for (int i = 0; i < 60 && companion.IsCooperating; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(companion.IsCooperating);
            Assert.IsTrue(GameManager.Data.GetFlags(hash).IsVanished);
        }

        [UnityTest]
        public IEnumerator SisterBarrier_NoGuardOrder_ProtectsWithoutUsingStamina()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 3f, CharacterBelong.Enemy, CharacterFeature.Minion);
            var companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            yield return new WaitForFixedUpdate();
            GameManager.Instance.enabled = false;

            int hash = sister.Actor.Hash;
            CombatStats combat = GameManager.Data.GetCombatStats(hash);
            combat.guardStats = new GuardStats
            {
                guardDirection = GuardDirection.Front, slashCut = 0.5f, guardStrength = 0.7f,
            };
            GameManager.Data.SetCombatStats(hash, combat);
            GameManager.Data.GetResources(hash).currentStamina = 1f;
            var receiver = sister.GetComponent<DamageReceiver>();
            var context = AttackContext.Capture(enemy.Actor, new ElementalStatus { slash = 20 }, 1f,
                CharacterBelong.Enemy, null);
            var incoming = new DamageData { motionValue = 1f, attackElement = Element.Slash, guardDamage = 10f };
            context.ApplyTo(ref incoming, sister.Actor);
            CharacterVitals before = GameManager.Data.GetVitals(hash);
            Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);
            var hit = receiver.ReceiveDamage3D(incoming, sister.Body.bounds.center + sister.Motor.Facing);
            Assert.AreEqual(GuardResult.Guarded, hit.guardResult);
            Assert.AreEqual(HitReaction.None, hit.hitReaction);
            CharacterVitals after = GameManager.Data.GetVitals(hash);
            Assert.AreEqual(before.currentStamina, after.currentStamina);
            Assert.AreEqual(before.currentHp, after.currentHp);
            Assert.AreEqual(3f, hit.guardDamage);
            Assert.AreEqual(3f, hit.mpLost);
            Assert.AreEqual(3, hit.totalDamage);
            Assert.AreEqual(before.currentMp - 3f, after.currentMp);
            Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);

            Vector3 behind = sister.Body.bounds.center - sister.Motor.Facing;
            incoming.guardDamage = 2.5f;
            var rear = receiver.ReceiveDamage3D(incoming, behind);
            Assert.AreEqual(GuardResult.Guarded, rear.guardResult);
            Assert.AreEqual(0.75f, rear.guardDamage);
            Assert.AreEqual(0.75f, rear.mpLost);
            Assert.AreEqual(0, rear.hpLost);
            Assert.AreEqual(before.currentMp - 3.75f, GameManager.Data.GetVitals(hash).currentMp);
            incoming.guardDamage = 0f;
            var free = receiver.ReceiveDamage3D(incoming, behind);
            Assert.AreEqual(GuardResult.Guarded, free.guardResult);
            Assert.AreEqual(0, free.totalDamage);
            Assert.AreEqual(before.currentMp - 3.75f, GameManager.Data.GetVitals(hash).currentMp);

            incoming.feature = AttackFeature.Unguardable;
            DamageResult bypass = receiver.ReceiveDamage3D(incoming, behind);
            Assert.AreEqual(GuardResult.NoGuard, bypass.guardResult);
            Assert.Greater(bypass.totalDamage, 0);
            Assert.AreEqual(before.currentMp - 3.75f - bypass.totalDamage, GameManager.Data.GetVitals(hash).currentMp);
            Assert.AreEqual(before.currentHp, GameManager.Data.GetVitals(hash).currentHp);
            Assert.AreEqual(1f, GameManager.Data.GetVitals(hash).currentStamina);
        }

        [UnityTest]
        public IEnumerator SisterBarrier_ActiveGuardUsesMpAndReturnsAtTheSamePosition()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 3f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D ally = Actor("Ordinary ally", Vector3.right * 3f, CharacterBelong.Ally, CharacterFeature.Companion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            typeof(CompanionController3D).GetField("mpSettings", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(companion, new CompanionMpSettings
                {
                    baseRecoveryRate = 75f, vanishRecoveryMultiplier = 2f, maxReserveMp = 60,
                });
            yield return new WaitForFixedUpdate();

            int hash = sister.Actor.Hash;
            int hp = GameManager.Data.GetVitals(hash).currentHp;
            float mp = GameManager.Data.GetVitals(hash).currentMp;
            CombatStats combat = GameManager.Data.GetCombatStats(hash);
            combat.guardStats = new GuardStats
            {
                guardDirection = GuardDirection.Front, slashCut = 0.5f,
            };
            GameManager.Data.SetCombatStats(hash, combat);
            DamageReceiver receiver = sister.GetComponent<DamageReceiver>();
            AttackContext context = AttackContext.Capture(enemy.Actor, new ElementalStatus { slash = 20 },
                1f, CharacterBelong.Enemy, null);
            DamageData incoming = new DamageData { motionValue = 1f, attackElement = Element.Slash };
            context.ApplyTo(ref incoming, sister.Actor);
            incoming.guardDamage = 6f;
            receiver.SetGuarding(true);
            Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(incoming, enemy.transform.position).guardResult);
            Assert.AreEqual(mp, GameManager.Data.GetVitals(hash).currentMp);

            GameManager.Actions.Execution.Tick(GuardJudgmentLogic.k_JustGuardWindow + 0.1f);
            GameManager.Data.GetDefenseState(hash).continuousJustGuardUntil = -1f;
            DamageResult guarded = receiver.ReceiveDamage3D(incoming, enemy.transform.position);
            Assert.AreEqual(GuardResult.Guarded, guarded.guardResult);
            Assert.AreEqual(6, guarded.totalDamage);
            Assert.AreEqual(mp - 6f, GameManager.Data.GetVitals(hash).currentMp);
            Assert.AreEqual(hp, GameManager.Data.GetVitals(hash).currentHp);

            int allyHash = ally.Actor.Hash;
            CharacterVitals allyVitals = GameManager.Data.GetVitals(allyHash);
            context.ApplyTo(ref incoming, ally.Actor);
            DamageResult ordinary = ally.GetComponent<DamageReceiver>().ReceiveDamage3D(incoming, enemy.transform.position);
            Assert.Greater(ordinary.totalDamage, guarded.totalDamage);
            Assert.AreEqual(allyVitals.currentHp - ordinary.totalDamage, GameManager.Data.GetVitals(allyHash).currentHp);
            Assert.AreEqual(allyVitals.currentMp, GameManager.Data.GetVitals(allyHash).currentMp);

            receiver.SetGuarding(false);
            context.ApplyTo(ref incoming, sister.Actor);
            incoming.guardDamage = mp - 6f;
            Vector3 beforeVanish = sister.transform.position;
            int deaths = 0;
            void CountDeath(int defender, int _) { if (defender == hash) { deaths++; } }
            GameManager.Events.OnCharacterDeathEvent += CountDeath;
            DamageResult depleted = receiver.ReceiveDamage3D(incoming, enemy.transform.position);
            GameManager.Events.OnCharacterDeathEvent -= CountDeath;
            Assert.AreEqual(GuardResult.Guarded, depleted.guardResult, "残りMPと同額なら防御が成立する");
            Assert.AreEqual(mp - 6f, depleted.guardDamage);
            Assert.IsFalse(depleted.isKill);
            Assert.AreEqual(0, deaths);
            Assert.AreEqual(hp, GameManager.Data.GetVitals(hash).currentHp);
            Assert.AreEqual(0f, GameManager.Data.GetVitals(hash).currentMp);
            Assert.IsTrue(GameManager.Data.GetFlags(hash).IsVanished);
            Assert.IsFalse(sister.Body.enabled);
            Assert.AreEqual(0, receiver.ReceiveDamage3D(incoming, enemy.transform.position).totalDamage);

            for (int i = 0; i < 30 && GameManager.Data.GetFlags(hash).IsVanished; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsFalse(GameManager.Data.GetFlags(hash).IsVanished);
            Assert.IsTrue(sister.Body.enabled);
            Assert.GreaterOrEqual(GameManager.Data.GetVitals(hash).currentMp, mp * 0.5f);
            Assert.Less(Vector3.Distance(beforeVanish, sister.transform.position), 0.07f);
        }

        [UnityTest]
        public IEnumerator SisterBarrier_PeriodicDamageConsumesMpAndExpiresWhileVanished()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 3f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            typeof(CompanionController3D).GetField("mpSettings", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(companion, new CompanionMpSettings
                {
                    baseRecoveryRate = 75f, vanishRecoveryMultiplier = 2f, maxReserveMp = 60,
                });
            yield return new WaitForFixedUpdate();

            // AIを止めてMP回復を固定し、通常の共有シミュレーションから各周期を進める。
            companion.enabled = false;
            int hash = sister.Actor.Hash;
            int hp = GameManager.Data.GetVitals(hash).currentHp;
            GameManager.Data.GetResources(hash).currentMp = 8f;
            int hits = 0;
            int deaths = 0;
            void CountDamage(DamageResult damage, int source, int target)
            {
                if (target != hash) { return; }
                Assert.AreEqual(enemy.Actor.Hash, source);
                Assert.AreEqual(StatusEffectId.Poison, damage.appliedEffect);
                Assert.IsFalse(damage.isKill);
                hits++;
            }
            void CountDeath(int target, int _) { if (target == hash) { deaths++; } }
            GameManager.Events.OnDamageDealtEvent += CountDamage;
            GameManager.Events.OnCharacterDeathEvent += CountDeath;
            try
            {
                Assert.IsTrue(GameManager.StatusEffects.Apply(hash, new StatusEffectInfo
                {
                    effect = StatusEffectId.Poison, duration = 0.5f, tickInterval = 0.125f, tickDamage = 5f,
                }, enemy.Actor.Hash));

                GameManager.Instance.SimulationTick(0.125f, Time.time);
                Assert.AreEqual(3f, GameManager.Data.GetVitals(hash).currentMp);
                Assert.AreEqual(hp, GameManager.Data.GetVitals(hash).currentHp);
                Assert.AreEqual(1, hits);

                GameManager.Instance.SimulationTick(0.125f, Time.time);
                Assert.AreEqual(0f, GameManager.Data.GetVitals(hash).currentMp);
                Assert.AreEqual(hp, GameManager.Data.GetVitals(hash).currentHp);
                Assert.IsTrue(GameManager.Data.GetFlags(hash).IsVanished);
                Assert.IsFalse(sister.Body.enabled);
                Assert.AreEqual(2, hits);
                Assert.AreEqual(0, deaths);
                Assert.IsTrue(GameManager.StatusEffects.Store.IsActive(hash, StatusEffectId.Poison));

                GameManager.Instance.SimulationTick(0.25f, Time.time);
                Assert.AreEqual(0f, GameManager.Data.GetVitals(hash).currentMp);
                Assert.AreEqual(hp, GameManager.Data.GetVitals(hash).currentHp);
                Assert.AreEqual(2, hits);
                Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(hash, StatusEffectId.Poison));

                companion.enabled = true;
                for (int i = 0; i < 30 && GameManager.Data.GetFlags(hash).IsVanished; i++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsFalse(GameManager.Data.GetFlags(hash).IsVanished);
                Assert.IsTrue(sister.Body.enabled);
                Assert.AreEqual(hp, GameManager.Data.GetVitals(hash).currentHp);
                Assert.AreEqual(2, hits);
                Assert.AreEqual(0, deaths);
            }
            finally
            {
                GameManager.Events.OnDamageDealtEvent -= CountDamage;
                GameManager.Events.OnCharacterDeathEvent -= CountDeath;
            }
        }

        [UnityTest]
        public IEnumerator PeriodicDamage_Ordinary3DEnemyDiesAndNotifiesOnce()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 3f, CharacterBelong.Enemy, CharacterFeature.Minion);
            yield return new WaitForFixedUpdate();

            int hash = enemy.Actor.Hash;
            float mp = GameManager.Data.GetVitals(hash).currentMp;
            GameManager.Data.GetResources(hash).currentHp = 7;
            int deaths = 0;
            void CountDeath(int target, int source)
            {
                if (target != hash) { return; }
                Assert.AreEqual(knight.Actor.Hash, source);
                deaths++;
            }
            GameManager.Events.OnCharacterDeathEvent += CountDeath;
            try
            {
                Assert.IsTrue(GameManager.StatusEffects.Apply(hash, new StatusEffectInfo
                {
                    effect = StatusEffectId.Poison, duration = 0.5f, tickInterval = 0.125f, tickDamage = 5f,
                }, knight.Actor.Hash));

                GameManager.Instance.SimulationTick(0.5f, Time.time);
                Assert.AreEqual(0, GameManager.Data.GetVitals(hash).currentHp);
                Assert.AreEqual(mp, GameManager.Data.GetVitals(hash).currentMp);
                Assert.AreEqual(ActState.Dead, GameManager.Data.GetFlags(hash).ActState);
                Assert.AreEqual(1, deaths);
                Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(hash, StatusEffectId.Poison));
            }
            finally { GameManager.Events.OnCharacterDeathEvent -= CountDeath; }
        }

        [UnityTest]
        public IEnumerator SisterBarrier_DepletingHitKeepsTheAcceptedGroupCastAndItsSlot()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 3f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            yield return null;
            GameManager.Instance.enabled = false;
            Physics.SyncTransforms();

            int hash = sister.Actor.Hash;
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            DamageReceiver receiver = sister.GetComponent<DamageReceiver>();
            AttackContext context = AttackContext.Capture(enemy.Actor, new ElementalStatus { slash = 20 },
                1f, CharacterBelong.Enemy, null);
            DamageData hit = new DamageData { motionValue = 1f, attackElement = Element.Slash };
            context.ApplyTo(ref hit, sister.Actor);
            DamageResult ordinary = receiver.ReceiveDamage3D(hit, enemy.transform.position);
            Assert.AreEqual(GuardResult.Guarded, ordinary.guardResult);
            Assert.AreEqual(HitReaction.None, ordinary.hitReaction);
            Assert.Greater(GameManager.Data.GetVitals(hash).currentMp, 0f);

            GameActionRuntime actions = GameManager.Actions;
            actions.Execution.Tick(1f);
            AttackInfo spell = MakeAttack();
            spell.category = AttackCategory.Magic;
            spell.attack3D.shape = AttackShape3D.Projectile;
            spell.attack3D.projectileRadius = 0.08f;
            spell.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true, trajectory = BulletMoveType.Straight, speed = 10f, lifetime = 1f,
            };
            GameManager.Data.GetResources(hash).currentMp = 5f;
            using var slots = new MissionAttackSlots3D(actions, GameManager.Events);
            Assert.IsTrue(slots.TryExecute(sister, enemy.Actor, spell, out long cast));
            Assert.IsTrue(actions.Execution.TryGetInstance(cast, out ActionExecution windup));
            Assert.AreEqual(AnimationPhase.Anticipation, windup.phase);

            hit.guardDamage = 6f;
            DamageResult depleted = receiver.ReceiveDamage3D(hit, enemy.transform.position);
            Assert.AreEqual(GuardResult.GuardBreak, depleted.guardResult);
            Assert.AreEqual(5f, depleted.guardDamage);
            Assert.AreEqual(6, depleted.totalDamage);
            Assert.AreEqual(5f, depleted.mpLost);
            Assert.AreEqual(0, depleted.hpLost);
            Assert.AreEqual(HitReaction.None, depleted.hitReaction);
            Assert.IsTrue(GameManager.Data.GetFlags(hash).IsVanished);
            Assert.AreEqual(ActState.AttackPrep, GameManager.Data.GetFlags(hash).ActState);
            Assert.IsTrue(actions.Execution.IsGroupActive(windup.groupId));
            slots.Refresh();
            Assert.AreEqual(1, slots.ActiveCount);
            Assert.IsFalse(slots.TryExecute(knight, enemy.Actor, spell, out _));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);

            actions.Execution.Tick(spell.GetMotion().preMotionDuration);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount, "The accepted spell fires after the barrier vanishes.");
            actions.Execution.Tick(1f);
            Assert.AreEqual(0, slots.ActiveCount);
            Assert.IsFalse(slots.TryExecute(sister, enemy.Actor, spell, out _), "A vanished actor cannot reserve a new cast.");
            Assert.IsTrue(slots.TryExecute(knight, enemy.Actor, spell, out _));
        }

        [UnityTest]
        public IEnumerator SisterBarrier_ControllerToggleRetainsTheVanishedBodyUntilRecoveryOrActorRemoval()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            GameObject visual = new GameObject("Sister presentation");
            visual.transform.SetParent(sister.transform, false);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(CompanionController3D).GetField("presentation", fields).SetValue(companion, visual);
            typeof(CompanionController3D).GetField("mpSettings", fields).SetValue(companion, new CompanionMpSettings
            {
                baseRecoveryRate = 75f, vanishRecoveryMultiplier = 2f, maxReserveMp = 60,
            });
            yield return new WaitForFixedUpdate();

            ActorRef owner = sister.Actor;
            CompanionMpManager barrier = companion.GetDamageBarrier(owner);
            float reserve = barrier.ReserveMp;
            barrier.ApplyBarrierDamage(barrier.CurrentMp);
            companion.enabled = false;
            yield return new WaitForFixedUpdate();

            Assert.AreEqual(owner, sister.Actor);
            Assert.AreSame(barrier, companion.GetDamageBarrier(owner));
            Assert.AreEqual(0f, barrier.CurrentMp);
            Assert.AreEqual(reserve, barrier.ReserveMp);
            Assert.IsFalse(sister.Body.enabled);
            Assert.IsFalse(visual.activeSelf);

            companion.enabled = true;
            Assert.IsFalse(sister.Body.enabled);
            for (int i = 0; i < 30 && barrier.IsVanished; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(barrier.IsVanished);
            Assert.IsTrue(sister.Body.enabled);
            Assert.IsTrue(visual.activeSelf);
            Assert.Less(barrier.ReserveMp, reserve);

            barrier.ApplyBarrierDamage(barrier.CurrentMp);
            companion.enabled = false;
            sister.enabled = false;
            Assert.IsTrue(sister.Body.enabled, "Removing an actor releases the old generation's body suspension.");
            Assert.IsTrue(visual.activeSelf);
            sister.enabled = true;
            Assert.AreNotEqual(owner, sister.Actor);
            Assert.IsNull(companion.GetDamageBarrier(owner));
            Assert.AreNotSame(barrier, companion.GetDamageBarrier(sister.Actor));
        }

        [UnityTest]
        public IEnumerator AppliedTactic_LowHpChangesMode_AndNativeAttackHitsObservedEnemy()
            => CheckLowHpTransition(false);

        [UnityTest]
        public IEnumerator DecisionTable_LowHpWaitsForManualLockThenAttacks()
            => CheckLowHpTransition(true);

        [UnityTest]
        public IEnumerator DecisionTable_GroupCooperationExpiresPendingLowHpTransition()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 12f, CharacterBelong.Enemy, CharacterFeature.Minion);
            EncounterCombat3D encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            SetExplosiveField(encounter, "knight", knight);
            Assert.IsTrue(encounter.Register(sister.gameObject.AddComponent<EncounterCombatant3D>()));
            Assert.IsTrue(encounter.Register(enemy.gameObject.AddComponent<EncounterCombatant3D>()));
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            SetExplosiveField(companion, "groupCombat", encounter);
            SetExplosiveField(companion, "useDecisionTable", true);
            CompanionAIConfig config = new CompanionAIConfig
            {
                modes = new[] { new AIMode { defaultActionIndex = -1 }, new AIMode { defaultActionIndex = -1 } },
                modeTransitionRules = new[] { new ModeTransitionRule
                {
                    sourceModeIndex = 0,
                    targetModeIndex = 1,
                    conditions = new[] { new AICondition
                    {
                        conditionType = AIConditionType.HpRatio, compareOp = CompareOp.Less, operandA = 60,
                        filter = new TargetFilter { includeSelf = true },
                    } },
                } },
            };
            companion.SetAIConfig(config);
            for (int i = 0; i < 16; i++) { yield return new WaitForFixedUpdate(); }
            int owner = sister.Actor.Hash;
            int hp = GameManager.Data.GetVitals(owner).maxHp;
            GameManager.Data.GetResources(owner).currentHp = hp / 2;
            // 設定変更を境に最小滞在時間を数える。JIT 等で時間切れになった入力は試験の起点にしない。
            ModeDecisionInput first = null;
            for (int i = 0; i < 5 && first == null; i++)
            {
                companion.SetAIConfig(config);
                yield return new WaitForFixedUpdate();
                if (!companion.ModeDecisionTimedOut) { first = companion.SaveLastModeInput(); }
            }
            Assert.IsNotNull(first, "Expected the group controller to evaluate the updated tactics.");
            Assert.IsTrue(first.TryReplay(out _, out _));
            Assert.AreEqual(0, companion.ActiveModeIndex, "The minimum dwell time keeps this proposal pending.");
            Assert.IsTrue(companion.TryCooperate(knight));
            GameManager.Data.GetResources(owner).currentHp = hp;
            for (int i = 0; i < 40; i++)
            {
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(0, companion.ActiveModeIndex, "The low-HP proposal expired during the group cast.");
            }
            Assert.IsFalse(companion.IsCooperating);
            ModeDecisionInput after = companion.SaveLastModeInput();
            Assert.Greater(after.Tick, first.ValidUntilTick);
            Assert.IsFalse(after.TryReplay(out _, out _));
        }

        private IEnumerator CheckLowHpTransition(bool decisionTable)
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left * 3f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 1.35f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            if (decisionTable)
            {
                FieldInfo setting = typeof(CompanionController3D).GetField("useDecisionTable", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(setting);
                setting.SetValue(companion, true);
            }
            AttackInfo sword = MakeAttack();
            typeof(CompanionController3D).GetField("attacks", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(companion, new[] { sword });
            AIMode idle = new AIMode
            {
                modeName = "Hold",
                actions = new[] { new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Idle } },
                actionRules = System.Array.Empty<AIRule>(),
            };
            AIMode fight = new AIMode
            {
                modeName = "Fight",
                targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.Distance, filter = new TargetFilter { belong = CharacterBelong.Enemy } } },
                actions = new[] { new ActionSlot { execType = ActionExecType.Attack, actionDefinitionId = sword.PersistentId } },
                actionRules = System.Array.Empty<AIRule>(),
            };
            companion.SetAIConfig(new CompanionAIConfig
            {
                modes = new[] { idle, fight },
                shortcutModeBindings = new[] { 0 },
                manualOverrideTimeoutSeconds = 0.4f,
                modeTransitionRules = new[] { new ModeTransitionRule
                {
                    sourceModeIndex = 0,
                    targetModeIndex = 1,
                    conditions = new[] { new AICondition
                    {
                        conditionType = AIConditionType.HpRatio, compareOp = CompareOp.Less, operandA = 60,
                        filter = new TargetFilter { includeSelf = true },
                    } },
                } },
            });
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, companion.ActiveModeIndex);
            int health = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            GameManager.Data.GetResources(sister.Actor.Hash).currentHp = GameManager.Data.GetVitals(sister.Actor.Hash).maxHp / 2;
            Assert.IsTrue(companion.TryActivateTacticShortcut(knight, 0));
            for (int step = 0; step < 14; step++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(0, companion.ActiveModeIndex);
            for (int i = 0; i < 60 && GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp == health; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(1, companion.ActiveModeIndex);
            Assert.Less(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, health);
            if (decisionTable) { Assert.AreEqual(sister.Actor, companion.SaveLastModeInput().Owner); }
            else { Assert.IsNull(companion.SaveLastModeInput()); }
        }

        [UnityTest]
        public IEnumerator AppliedTactic_RequiredSightSelectsGuardBehindCoverAndHitsWhenClear()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 1.35f, CharacterBelong.Enemy, CharacterFeature.Minion);
            GameObject cover = new GameObject("Sight cover");
            cover.transform.position = new Vector3(0f, 0.8f, 0.67f);
            BoxCollider wall = cover.AddComponent<BoxCollider>();
            wall.size = new Vector3(2f, 2f, 0.15f);

            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            AttackInfo sword = MakeAttack();
            typeof(CompanionController3D).GetField("attacks", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(companion, new[] { sword });
            companion.SetAIConfig(new CompanionAIConfig
            {
                modes = new[]
                {
                    new AIMode
                    {
                        targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                        targetSelects = new[]
                        {
                            new AITargetSelect
                            {
                                sortKey = TargetSortKey.Distance,
                                filter = new TargetFilter { belong = CharacterBelong.Enemy },
                            },
                        },
                        actions = new[]
                        {
                            new ActionSlot { execType = ActionExecType.Attack, actionDefinitionId = sword.PersistentId },
                            new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard, paramValue = 0.1f },
                        },
                        actionRules = new[]
                        {
                            new AIRule
                            {
                                conditions = new[] { new AICondition
                                {
                                    conditionType = AIConditionType.TargetLineOfSight, compareOp = CompareOp.Equal, operandA = 1,
                                } },
                                actionIndex = 0, probability = 100,
                            },
                        },
                        defaultActionIndex = 1,
                    },
                },
            });
            ActorRef target = enemy.Actor;
            int hp = GameManager.Data.GetVitals(target.Hash).currentHp;
            int owner = sister.Actor.Hash;
            for (int i = 0; i < 30 && !GameManager.Data.GetDefenseState(owner).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            Assert.AreEqual(hp, GameManager.Data.GetVitals(target.Hash).currentHp);

            wall.enabled = false;
            for (int i = 0; i < 60 && GameManager.Data.GetVitals(target.Hash).currentHp == hp; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(target, enemy.Actor);
            int injuredHp = GameManager.Data.GetVitals(target.Hash).currentHp;
            Assert.Less(injuredHp, hp);

            wall.enabled = true;
            for (int i = 0; i < 60 && !GameManager.Data.GetDefenseState(owner).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            Assert.AreEqual(injuredHp, GameManager.Data.GetVitals(target.Hash).currentHp);
        }

        [UnityTest]
        public IEnumerator AppliedTactic_ShootExplosive_DetonatesSafeBarrelBesideObservedEnemy()
            => CheckExplosiveTactic(allyInBlast: false);

        [UnityTest]
        public IEnumerator AppliedTactic_ShootExplosive_WithAllyInBlast_FallsBackToGuard()
            => CheckExplosiveTactic(allyInBlast: true);

        [UnityTest]
        public IEnumerator AppliedTactic_ShootExplosive_WithInsufficientStamina_FallsBackToGuard()
            => CheckExplosiveTactic(allyInBlast: false, shotStaminaCost: 1000f);

        [UnityTest]
        public IEnumerator AppliedTactic_ShootExplosiveAsDefault_WithAllyInBlast_StartsNoTacticAction()
            => CheckExplosiveTactic(allyInBlast: true, explosiveIsDefault: true);

        private IEnumerator CheckExplosiveTactic(bool allyInBlast, float shotStaminaCost = 0f,
            bool explosiveIsDefault = false)
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Observed enemy", Vector3.forward * 4.5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D ally = Actor("Nearby ally", new Vector3(allyInBlast ? 2.6f : 4.5f, 0f, 4.5f),
                CharacterBelong.Ally, CharacterFeature.Summon);
            GameObject barrel = new GameObject("Barrel beside enemy");
            barrel.transform.position = new Vector3(1.4f, 0.95f, 4.5f);
            BoxCollider hit = barrel.AddComponent<BoxCollider>();
            hit.size = new Vector3(0.45f, 1.1f, 0.5f);
            ExplosiveProp3D prop = barrel.AddComponent<ExplosiveProp3D>();
            SetExplosiveField(prop, "hitCollider", hit);
            SetExplosiveField(prop, "blastRadius", 1.8f);
            SetExplosiveField(prop, "blastDamage", 60);

            AttackInfo shot = MakeAttack();
            shot.staminaCost = shotStaminaCost;
            shot.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile,
                localCenter = new Vector3(0f, 0.95f, 0.1f),
                projectileRadius = 0.15f,
                targetLayers = LayerMask.GetMask("Enemy", "Default"),
                obstructionLayers = LayerMask.GetMask("Ground"),
            };
            shot.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true, trajectory = BulletMoveType.Straight, speed = 18f, lifetime = 1f, projectileCount = 1,
            };
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            SetExplosiveField(companion, "explosiveShot", shot);
            SetExplosiveField(companion, "explosiveProps", new[] { prop });
            Physics.SyncTransforms();
            Assert.IsTrue(CompanionTactics3D.CanSee(sister, enemy, 15f, LayerMask.GetMask("Default")));
            CompanionAIConfig config = new CompanionAIConfig
            {
                modes = new[] { new AIMode
                {
                    targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                    targetSelects = new[] { new AITargetSelect
                    {
                        sortKey = TargetSortKey.Distance,
                        filter = new TargetFilter { belong = CharacterBelong.Enemy },
                    } },
                    actions = new[]
                    {
                        new ActionSlot { execType = ActionExecType.Instant, paramId = (int)InstantAction.ShootExplosive },
                        new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard, paramValue = 1f },
                    },
                    actionRules = explosiveIsDefault ? System.Array.Empty<AIRule>() : new[]
                    {
                        new AIRule { actionIndex = 0, probability = 100, conditions = new[]
                        {
                            new AICondition { conditionType = AIConditionType.HpRatio, compareOp = CompareOp.Less,
                                operandA = 0, filter = new TargetFilter { includeSelf = true } },
                        } },
                        new AIRule { actionIndex = 0, probability = 100 },
                    },
                    defaultActionIndex = explosiveIsDefault ? 0 : 1,
                } },
            };
            companion.SetAIConfig(config);

            int enemyHp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            int allyHp = GameManager.Data.GetVitals(ally.Actor.Hash).currentHp;
            int owner = sister.Actor.Hash;
            float deadline = Time.fixedTime + 2f;
            while (Time.fixedTime < deadline && !prop.HasDetonated && !GameManager.Data.GetDefenseState(owner).isGuarding)
            {
                yield return new WaitForFixedUpdate();
            }

            bool expectsShot = !allyInBlast && shotStaminaCost == 0f;
            Assert.That(prop.HasDetonated, Is.EqualTo(expectsShot));
            Assert.That(GameManager.Data.GetDefenseState(owner).isGuarding, Is.EqualTo(!expectsShot && !explosiveIsDefault));
            if (explosiveIsDefault) { Assert.IsFalse(GameManager.Actions.Execution.GetPrimary(owner, out _)); }
            int remainingEnemyHp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            if (expectsShot) { Assert.That(remainingEnemyHp, Is.LessThan(enemyHp)); }
            else { Assert.That(remainingEnemyHp, Is.EqualTo(enemyHp)); }
            Assert.That(GameManager.Data.GetVitals(ally.Actor.Hash).currentHp, Is.EqualTo(allyHp));
        }

        private static void SetExplosiveField(Object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, fieldName);
            field.SetValue(target, value);
        }

        [UnityTest]
        public IEnumerator ConfirmedTactic_OutsideLockRangeLeavesAttackSlotFreeAndInRangeFires()
            => CheckEncounterShot(unsafeBarrel: false);

        [UnityTest]
        public IEnumerator ConfirmedTactic_NormalShotCannotDetonateUnsafeBarrel()
            => CheckEncounterShot(unsafeBarrel: true);

        private IEnumerator CheckEncounterShot(bool unsafeBarrel)
        {
            var knight = Actor("Knight", Vector3.left, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var enemy = Actor("Enemy", Vector3.forward * 12f, CharacterBelong.Enemy, CharacterFeature.Minion);
            var encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            ExplosiveProp3D prop = null;
            if (unsafeBarrel)
            {
                Actor("Ally near barrel", new Vector3(-1.2f, 0f, 4f), CharacterBelong.Ally, CharacterFeature.Summon);
                var barrel = new GameObject("Barrel in the line of fire");
                barrel.transform.position = new Vector3(0f, 0.9f, 4f);
                var hit = barrel.AddComponent<BoxCollider>();
                hit.size = new Vector3(0.5f, 1f, 0.5f);
                prop = barrel.AddComponent<ExplosiveProp3D>();
                SetExplosiveField(prop, "hitCollider", hit);
                SetExplosiveField(prop, "blastRadius", 1.8f);
                SetExplosiveField(prop, "blastDamage", 60);
                SetExplosiveField(encounter, "explosiveProps", new[] { prop });
            }
            SetExplosiveField(encounter, "knight", knight);
            SetExplosiveField(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            Assert.IsTrue(encounter.Register(sister.gameObject.AddComponent<EncounterCombatant3D>()));
            Assert.IsTrue(encounter.Register(enemy.gameObject.AddComponent<EncounterCombatant3D>()));
            AttackInfo shot = MakeAttack();
            shot.multiLockRange = 10f;
            shot.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile, localCenter = new Vector3(0f, 0.95f, 0.45f),
                projectileRadius = 0.15f, targetLayers = LayerMask.GetMask("Enemy", "Default"),
                obstructionLayers = LayerMask.GetMask("Ground"),
            };
            shot.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true, trajectory = BulletMoveType.Homing, speed = 18f, lifetime = 1f, projectileCount = 1,
            };
            var controller = sister.gameObject.AddComponent<CompanionController3D>();
            controller.ConfigureForTest(knight);
            SetExplosiveField(controller, "groupCombat", encounter);
            SetExplosiveField(controller, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            SetExplosiveField(controller, "attacks", new[] { shot });
            controller.SetAIConfig(new CompanionAIConfig
            {
                modes = new[] { new AIMode
                {
                    targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                    targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.Distance,
                        filter = new TargetFilter { belong = CharacterBelong.Enemy } } },
                    actions = new[] { new ActionSlot { execType = ActionExecType.Attack, actionDefinitionId = shot.PersistentId } },
                    actionRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                    defaultActionIndex = -1, judgeInterval = new Vector2(0.1f, 0.1f),
                } },
            });
            for (int i = 0; i < 12; i++)
            {
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(GameManager.Actions.Execution.GetPrimary(sister.Actor.Hash, out _));
                var slots = (MissionAttackSlots3D)typeof(EncounterCombat3D).GetField("_attackSlots",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(encounter);
                Assert.AreEqual(0, slots.ActiveCount);
            }
            Move(enemy, Vector3.forward * 5f);
            for (int i = 0; i < 30 && GameManager.Projectiles3D.ActiveCount == 0; i++) { yield return new WaitForFixedUpdate(); }
            Assert.Greater(GameManager.Projectiles3D.ActiveCount, 0);
            if (unsafeBarrel)
            {
                int hp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
                for (int i = 0; i < 20 && GameManager.Projectiles3D.ActiveCount != 0; i++) { yield return new WaitForFixedUpdate(); }
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                Assert.IsFalse(prop.HasDetonated);
                Assert.AreEqual(hp, GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp);
            }
        }

        private static readonly SustainedAction[] s_PrayerSlots = { SustainedAction.Idle, SustainedAction.MpRecover };

        [UnityTest]
        public IEnumerator SisterRecovery_ExistingWaitSlotOnlyPraysAfterTheFirstAltar(
            [ValueSource(nameof(s_PrayerSlots))] SustainedAction slot)
        {
            CharacterActor3D knight = Actor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.back * 4f, CharacterBelong.Ally, CharacterFeature.Companion);
            CompanionController3D controller = sister.gameObject.AddComponent<CompanionController3D>();
            controller.ConfigureForTest(knight);
            yield return new WaitForFixedUpdate();
            AIMode wait = CompanionAISettingsLogic.CreateDefaultMode();
            wait.actions[0].paramId = (int)slot;
            wait.judgeInterval = Vector2.zero;
            controller.SetAIConfig(new CompanionAIConfig { modes = new[] { wait } });
            CompanionMpManager mp = controller.GetDamageBarrier(sister.Actor);
            GameManager.Data.GetResources(sister.Actor.Hash).currentMp = 10f;
            GameManager.SisterProgression.RecordDefeat("captain");
            for (int i = 0; i < 5; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(mp.IsRecovering, "討伐だけでは旧専念も通常の待機になる");
            Assert.That(mp.CurrentMp, Is.EqualTo(10f + 2f * Time.fixedDeltaTime * 5).Within(.002f));

            GameManager.SisterProgression.AdvanceAtAltar();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(mp.IsRecovering, "戦術の再設定なしで祈りを始める");
            float before = mp.CurrentMp;
            float reserve = mp.ReserveMp;
            for (int i = 0; i < 5; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(mp.CurrentMp - before, Is.EqualTo(6f * Time.fixedDeltaTime * 5).Within(.002f));
            Assert.That(reserve - mp.ReserveMp, Is.EqualTo(mp.CurrentMp - before).Within(.002f));
            Assert.AreEqual((int)slot, controller.GetAIConfig().modes[0].actions[0].paramId);
        }

        private static CompanionAIConfig FocusTactic(float timeout = 0f)
        {
            GameManager.SisterProgression.RecordDefeat("captain");
            GameManager.SisterProgression.AdvanceAtAltar();
            var legacy = new ActionSlot { execType = ActionExecType.Instant, paramId = (int)InstantAction.UseItem, paramValue = 4103f };
            var focus = new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.MpRecover, paramValue = timeout };
            Assert.IsFalse(CompanionController3D.SupportsAIAction(legacy));
            return new CompanionAIConfig
            {
                modes = new[] { new AIMode
                {
                    actions = new[] { legacy, focus },
                    actionRules = new[]
                    {
                        new AIRule { probability = 100, actionIndex = 0 },
                        new AIRule { probability = 100, actionIndex = 1, conditions = new[] { new AICondition
                        {
                            conditionType = AIConditionType.MpRatio, filter = new TargetFilter { includeSelf = true },
                            compareOp = CompareOp.Less, operandA = 50,
                        } } },
                    },
                    defaultActionIndex = -1,
                    judgeInterval = new Vector2(.1f, .04f),
                } },
            };
        }

        private static readonly string[] s_FocusTargets =
            { "slow-expire", "slow-clear", "slow-keep", "fast-expire", "fast-clear", "fast-keep" };

        [UnityTest]
        public IEnumerator SisterRecovery_ElapsedTargetIntervalRechecksStunBeforeAttacking(
            [ValueSource(nameof(s_FocusTargets))] string scenario)
        {
            bool expires = scenario.EndsWith("expire");
            bool keep = scenario.EndsWith("keep");
            CharacterActor3D knight = Actor("Knight", Vector3.left * 3f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 1.35f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CompanionController3D controller = sister.gameObject.AddComponent<CompanionController3D>();
            controller.ConfigureForTest(knight);
            AttackInfo sword = MakeAttack();
            typeof(CompanionController3D).GetField("attacks", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(controller, new[] { sword });
            yield return new WaitForFixedUpdate();

            CompanionAIConfig config = FocusTactic(expires ? 1.5f : .6f);
            AIMode mode = config.modes[0];
            mode.judgeInterval = new Vector2(scenario.StartsWith("fast") ? .02f : .2f, .04f);
            mode.targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } };
            mode.targetSelects = new[] { new AITargetSelect
            {
                sortKey = TargetSortKey.Distance,
                filter = new TargetFilter { belong = CharacterBelong.Enemy, stunMustLastBeyondSeconds = 1f },
            } };
            mode.actions[0] = new ActionSlot { execType = ActionExecType.Attack, actionDefinitionId = sword.PersistentId };
            mode.actionRules = new[] { mode.actionRules[1] };
            mode.defaultActionIndex = 0;
            config.modes[0] = mode;
            controller.SetAIConfig(config);
            int target = enemy.Actor.Hash;
            int hp = GameManager.Data.GetVitals(target).currentHp;
            Assert.IsTrue(GameManager.StatusEffects.Apply(target, new StatusEffectInfo
            {
                effect = StatusEffectId.Stun, duration = expires ? 1.15f : 8f,
            }));
            CompanionMpManager mp = controller.GetDamageBarrier(sister.Actor);
            GameManager.Data.GetResources(sister.Actor.Hash).currentMp = mp.MaxMp * .5f - .25f;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(mp.IsRecovering);
            if (scenario.EndsWith("clear")) { Assert.IsTrue(GameManager.StatusEffects.Remove(target, StatusEffectId.Stun)); }
            for (int i = 0; i < 100 && mp.IsRecovering; i++)
            {
                Assert.IsFalse(GameManager.Actions.Execution.GetPrimary(sister.Actor.Hash, out _));
                Assert.AreEqual(hp, GameManager.Data.GetVitals(target).currentHp);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsFalse(mp.IsRecovering);
            bool attacked = false;
            for (int i = 0; i < 25; i++)
            {
                attacked |= GameManager.Actions.Execution.GetPrimary(sister.Actor.Hash, out _);
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(keep, attacked, "専念終了後の攻撃開始");
            Assert.AreEqual(keep, GameManager.Data.GetVitals(target).currentHp < hp, "専念終了後の被害");
        }

        [UnityTest]
        public IEnumerator SisterRecovery_LegacyItemFallsThroughAndFocusStopsToTransferOnlyReserve()
        {
            var knight = Actor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.back * 5f, CharacterBelong.Ally, CharacterFeature.Companion);
            var controller = sister.gameObject.AddComponent<CompanionController3D>();
            controller.ConfigureForTest(knight);
            yield return new WaitForFixedUpdate();
            controller.SetAIConfig(FocusTactic());
            Assert.AreEqual(1, GameManager.Inventory.Add(4103, ItemCategory.Consumable, 1, 99));
            CompanionMpManager mp = controller.GetDamageBarrier(sister.Actor);
            GameManager.Data.GetResources(sister.Actor.Hash).currentMp = mp.MaxMp * .5f - .25f;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(mp.IsRecovering);
            float before = mp.CurrentMp;
            float reserve = mp.ReserveMp;
            float position = sister.transform.position.z;
            for (int i = 0; i < 10; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(mp.IsRecovering, "開始条件を外れても自然終了まで専念する");
            Assert.That(mp.CurrentMp - before, Is.EqualTo(6f * Time.fixedDeltaTime * 10).Within(.002f));
            Assert.That(reserve - mp.ReserveMp, Is.EqualTo(mp.CurrentMp - before).Within(.002f));
            Assert.That(sister.transform.position.z, Is.EqualTo(position).Within(.02f));
            Assert.AreEqual(1, GameManager.Inventory.GetConsumableCount(4103));
            controller.SetAIConfig(default);
            Assert.IsFalse(mp.IsRecovering);
            for (int i = 0; i < 10; i++) { yield return new WaitForFixedUpdate(); }
            Assert.Greater(sister.transform.position.z, position);
        }

        [UnityTest]
        public IEnumerator SisterRecovery_HitCooperationAndDisableInterruptFocus()
        {
            var knight = Actor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Companion);
            var enemy = Actor("Enemy", Vector3.right * 2f, CharacterBelong.Enemy, CharacterFeature.Minion);
            var controller = sister.gameObject.AddComponent<CompanionController3D>();
            controller.ConfigureForTest(knight);
            yield return new WaitForFixedUpdate();
            controller.SetAIConfig(FocusTactic());
            CompanionMpManager mp = controller.GetDamageBarrier(sister.Actor);
            GameManager.Data.GetResources(sister.Actor.Hash).currentMp = 22f;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(mp.IsRecovering);
            LandHitOnSister(enemy, sister);
            Assert.IsFalse(mp.IsRecovering);
            Assert.IsFalse(mp.IsVanished);
            for (int i = 0; !mp.IsRecovering && i < 50; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(mp.IsRecovering);
            Assert.IsTrue(controller.TryCooperate(knight));
            Assert.IsFalse(mp.IsRecovering);
            for (int i = 0; !mp.IsRecovering && i < 50; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(controller.IsCooperating);
            Assert.IsTrue(mp.IsRecovering);
            controller.enabled = false;
            Assert.IsFalse(mp.IsRecovering);
        }

        [UnityTest]
        public IEnumerator SisterRecovery_TimeoutDoesNotSlideAndVanishClearsTheAction()
        {
            var knight = Actor("Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.back * 3f, CharacterBelong.Ally, CharacterFeature.Companion);
            var controller = sister.gameObject.AddComponent<CompanionController3D>();
            controller.ConfigureForTest(knight);
            yield return new WaitForFixedUpdate();
            controller.SetAIConfig(FocusTactic(.12f));
            CompanionMpManager mp = controller.GetDamageBarrier(sister.Actor);
            GameManager.Data.GetResources(sister.Actor.Hash).currentMp = 10f;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(mp.IsRecovering);
            for (int i = 0; mp.IsRecovering && i < 10; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(mp.IsRecovering);
            for (int i = 0; !mp.IsRecovering && i < 10; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(mp.IsRecovering);
            mp.ApplyBarrierDamage(mp.CurrentMp);
            Assert.IsTrue(mp.IsVanished);
            Assert.IsFalse(mp.IsRecovering);
            float position = sister.transform.position.z;
            mp.Tick(mp.ReturnSecondsRemaining + .01f);
            Assert.IsFalse(mp.IsVanished);
            Assert.IsFalse(mp.IsRecovering);
            for (int i = 0; i < 5; i++) { yield return new WaitForFixedUpdate(); }
            Assert.Greater(sister.transform.position.z, position);
        }

        internal static CompanionAIConfig DodgeTactic(bool fallbackGuard = false)
        {
            var dodge = new ActionSlot { execType = ActionExecType.Instant, paramId = (int)InstantAction.Dodge };
            Assert.IsTrue(CompanionController3D.SupportsAIAction(dodge));
            return new CompanionAIConfig
            {
                modes = new[]
                {
                    new AIMode
                    {
                        targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.Distance,
                            filter = new TargetFilter { belong = CharacterBelong.Enemy, distanceRange = new Vector2(0, 6) } } },
                        targetRules = new[] { new AIRule { probability = 100, actionIndex = 0 } },
                        actions = new[] { dodge, new ActionSlot { execType = ActionExecType.Sustained,
                            paramId = (int)SustainedAction.Guard, paramValue = 0.1f } },
                        actionRules = new[] { new AIRule { probability = 100, actionIndex = 0, conditions = new[]
                        {
                            new AICondition { conditionType = AIConditionType.Distance, compareOp = CompareOp.Less, operandA = 6 },
                        } } },
                        defaultActionIndex = fallbackGuard ? 1 : -1,
                        judgeInterval = new Vector2(0.1f, 0.1f),
                    },
                },
            };
        }

        [UnityTest]
        public IEnumerator TacticDodge_InsufficientStaminaFallsBackToGuardAndRecovers()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            Actor("Enemy", Vector3.forward * 3f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            for (int i = 0; i < 16 && !sister.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(sister.Motor.IsGrounded);
            int owner = sister.Actor.Hash;
            GameManager.Data.GetMoveParams(owner).dodgeStaminaCost = 15f;
            GameManager.Data.GetResources(owner).currentStamina = 14f;
            companion.SetAIConfig(DodgeTactic(fallbackGuard: true));
            for (int i = 0; i < 12 && !GameManager.Data.GetDefenseState(owner).isGuarding; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            Assert.AreEqual(14f, GameManager.Data.GetResources(owner).currentStamina);
            for (int i = 0; i < 100 && !GameManager.Actions.IsDodging(owner); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.Less(GameManager.Data.GetResources(owner).currentStamina, 14f);
        }

        [UnityTest]
        public IEnumerator TacticDodge_UsesSharedStaminaAndMovesAwayFromObservedEnemy()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            Actor("Enemy", Vector3.forward * 3f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            for (int i = 0; i < 16 && !sister.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(sister.Motor.IsGrounded);

            int owner = sister.Actor.Hash;
            GameManager.Data.GetMoveParams(owner).dashSpeed = 6f;
            GameManager.Data.GetMoveParams(owner).dodgeDuration = 0.25f;
            GameManager.Data.GetMoveParams(owner).dodgeStaminaCost = 15f;
            GameManager.Data.GetResources(owner).currentStamina = 100f;
            companion.SetAIConfig(DodgeTactic());
            float before = sister.transform.position.z;
            for (int i = 0; i < 25 && !GameManager.Actions.IsDodging(owner); ++i) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(GameManager.Actions.IsDodging(owner));
            Assert.AreEqual(85f, GameManager.Data.GetResources(owner).currentStamina);
            yield return new WaitForFixedUpdate();
            Assert.Less(sister.transform.position.z, before - 0.05f);
            Assert.AreEqual(85f, GameManager.Data.GetResources(owner).currentStamina);
            Assert.IsTrue(GameManager.Actions.Execution.EvaluateEffects(owner).isInvincible);
            GameManager.Data.GetResources(owner).currentStamina = 0f;
            for (int i = 0; i < 22; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(GameManager.Actions.IsDodging(owner));
            Assert.IsFalse(GameManager.Actions.Execution.EvaluateEffects(owner).isInvincible);
        }

        [UnityTest]
        public IEnumerator AppliedTactic_NearbyHostileProjectileStartsGuard_AndClearLetsGuardExpire()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            companion.SetAIConfig(new CompanionAIConfig
            {
                modes = new[]
                {
                    new AIMode
                    {
                        actions = new[] { new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard, paramValue = 0.15f } },
                        actionRules = new[]
                        {
                            new AIRule
                            {
                                probability = 100,
                                actionIndex = 0,
                                conditions = new[] { new AICondition { conditionType = AIConditionType.NearbyHostileProjectileCount, compareOp = CompareOp.GreaterEqual, operandA = 1 } },
                            },
                        },
                        defaultActionIndex = -1,
                    },
                },
            });

            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            Assert.IsNotNull(projectiles);
            Assert.IsTrue(Spawn(knight, knight.Body.bounds.center + Vector3.forward * 4f, AttackTargetRelation.Friendly));
            for (int i = 0; i < 5; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding);

            Assert.IsTrue(Spawn(enemy, enemy.Body.bounds.center, AttackTargetRelation.Hostile));
            for (int i = 0; i < 15 && !GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding);

            projectiles.ClearAll();
            for (int i = 0; i < 20 && GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsFalse(GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding);

            bool Spawn(CharacterActor3D source, Vector3 position, AttackTargetRelation targets)
            {
                AttackProfile3D shape = new AttackProfile3D { shape = AttackShape3D.Projectile, projectileRadius = 0.1f,
                    targetLayers = LayerMask.GetMask("Player") };
                MagicDefinition magic = new MagicDefinition
                {
                    magicType = MagicType.Attack,
                    bulletProfile = new BulletProfile { moveType = BulletMoveType.Straight, speed = 1f, lifeTime = 5f },
                };
                AttackContext context = AttackContext.Capture(source.Actor, default, 1f, GameManager.Data.GetFlags(source.Actor.Hash).Belong,
                    null, targetRelations: targets);
                return projectiles.Spawn(_room, position, Vector3.back, shape, magic, default, context, default);
            }
        }

        [UnityTest]
        public IEnumerator AppliedTactic_LineOfSightGuardRequiresAnAdmittedHostile()
            => LineOfSightGuardRequiresAnAdmittedActor(targetKnight: false);

        [UnityTest]
        public IEnumerator AppliedTactic_LineOfSightGuardRequiresAnAdmittedKnight()
            => LineOfSightGuardRequiresAnAdmittedActor(targetKnight: true);

        private IEnumerator LineOfSightGuardRequiresAnAdmittedActor(bool targetKnight)
        {
            CharacterBelong faction = targetKnight ? CharacterBelong.Ally : CharacterBelong.Enemy;
            CharacterFeature feature = targetKnight ? CharacterFeature.Player : CharacterFeature.Minion;
            CharacterActor3D knight = Actor("Knight", targetKnight ? Vector3.forward : Vector3.left,
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D target = targetKnight ? knight : Actor("Enemy", Vector3.forward, faction, feature);
            _foreignSightRoom = SceneManager.CreateScene("Foreign sight room", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            Assert.IsTrue(SceneManager.SetActiveScene(_foreignSightRoom));
            CharacterActor3D foreign = Actor("Foreign candidate", Vector3.forward * 0.7f, faction, feature);
            Assert.IsTrue(SceneManager.SetActiveScene(_room));
            Assert.AreNotEqual(_room.GetPhysicsScene(), foreign.gameObject.scene.GetPhysicsScene());

            var screen = new GameObject("Sight screen");
            screen.transform.position = new Vector3(0f, 0.8f, 0.5f);
            BoxCollider occluder = screen.AddComponent<BoxCollider>();
            occluder.size = new Vector3(0.6f, 1.6f, 0.12f);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            companion.SetAIConfig(new CompanionAIConfig
            {
                modes = new[] { new AIMode
                {
                    targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                    targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.Distance,
                        filter = new TargetFilter { belong = faction, feature = feature } } },
                    actions = new[] { new ActionSlot { execType = ActionExecType.Sustained,
                        paramId = (int)SustainedAction.Guard, paramValue = 0.15f } },
                    actionRules = new[] { new AIRule
                    {
                        actionIndex = 0,
                        probability = 100,
                        conditions = new[] { new AICondition { conditionType = AIConditionType.TargetLineOfSight,
                            compareOp = CompareOp.Equal, operandA = 1 } },
                    } },
                    defaultActionIndex = -1,
                } },
            });

            for (int i = 0; i < 8; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(Guarding(), "Neither an occluded candidate nor one in another physics world is observed.");
            occluder.enabled = false;
            Physics.SyncTransforms();
            Assert.IsTrue(CompanionTactics3D.CanSee(sister, target, 8f, Physics.DefaultRaycastLayers));
            for (int i = 0; i < 25 && !Guarding(); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(Guarding(), "The existing positive line-of-sight rule should use the same native sight as target admission.");

            occluder.enabled = true;
            ActorRef oldTarget = target.Actor;
            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            Assert.AreNotEqual(oldTarget, target.Actor);
            for (int i = 0; i < 16; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(Guarding(), "An old visible generation cannot satisfy the rule for its occluded replacement.");
            occluder.enabled = false;
            for (int i = 0; i < 25 && !Guarding(); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(Guarding(), "The new generation may qualify with its own current native sight.");

            bool Guarding() => GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding;
        }

        private static readonly SustainedAction[] s_ObservationWorkloads =
        {
            SustainedAction.Idle, SustainedAction.MoveToTarget, SustainedAction.Follow,
        };

        [UnityTest, Performance, Category("AIObservationProfile")]
        public IEnumerator TacticsEvaluate_ProfilesSnapshotRowsAndDecisionsFor16AlliesAnd32Enemies(
            [ValueSource(nameof(s_ObservationWorkloads))] SustainedAction action)
        {
            const int enemies = 32;
            const int measurements = 12;
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D secondObserver = Actor("Second observer", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Companion);
            for (int i = 0; i < 13; i++)
            {
                Actor($"Ally {i}", new Vector3(i % 7 - 3f, 0f, -4f - i / 7), CharacterBelong.Ally, CharacterFeature.Summon);
            }
            ActorRef lowestHp = default;
            for (int i = 0; i < enemies; i++)
            {
                var enemy = Actor($"Enemy {i}", new Vector3(i % 8 - 3.5f, 0f, 4f + i / 8), CharacterBelong.Enemy, CharacterFeature.Minion);
                if (i != 0) { continue; }
                GameManager.Data.GetResources(enemy.Actor.Hash).currentHp = 1;
                lowestHp = enemy.Actor;
            }
            Physics.SyncTransforms();
            var hostile = new TargetFilter { belong = CharacterBelong.Enemy };
            var healthy = new AICondition { conditionType = AIConditionType.HpRatio, filter = new TargetFilter { includeSelf = true },
                compareOp = CompareOp.Greater, operandA = 0 };
            var countEnemies = new AICondition { conditionType = AIConditionType.Count, filter = hostile,
                compareOp = CompareOp.Equal, operandA = enemies };
            (string scenario, ActionCommandKind expectedAction, AICondition[] conditions, ActorRef expectedTarget,
                int expectedRows, int expectedSecondRows, int expectedRays) = action switch
            {
                SustainedAction.Idle => ("Self", ActionCommandKind.Idle, new[] { healthy }, default(ActorRef), 1, 1, 0),
                SustainedAction.MoveToTarget => ("SelectEnemy", ActionCommandKind.MoveToTarget, System.Array.Empty<AICondition>(), lowestHp, 48, 0, 1),
                _ => ("CountEnemies", ActionCommandKind.Follow, new[] { countEnemies }, default(ActorRef), 48, 0, enemies),
            };
            string name = $"Companion.16v32.{scenario}.";
            int rowBytes = AIObservationContext.SharedActorRowPayloadBytes;
            Measure.Custom(new SampleGroup("Companion.SharedActorRowSize", SampleUnit.Byte), rowBytes);
            var mode = new AIMode
            {
                judgeInterval = Vector2.zero,
                actions = new[] { new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)action } },
                actionRules = new[] { new AIRule { actionIndex = 0, probability = 100, conditions = conditions } },
                defaultActionIndex = -1,
            };
            if (expectedTarget.IsValid)
            {
                mode.targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } };
                mode.targetSelects = new[] { new AITargetSelect { filter = hostile, sortKey = TargetSortKey.HpValue } };
            }
            var config = new CompanionAIConfig { modes = new[] { mode } };
            int cover = LayerMask.GetMask("Ground");
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 20f, cover, 1f);
            using CompanionTactics3D second = new CompanionTactics3D(secondObserver, knight, GameManager.Actions, null, 20f, cover, 1f);
            tactics.SetConfig(config);
            second.SetConfig(config);
            float dt = Time.fixedDeltaTime;

            yield return new WaitForFixedUpdate();
            EvaluateAndAssert(tactics, checkGc: false);
            Assert.That(tactics.BuiltActorRows, Is.EqualTo(expectedRows));
            Record("ScannedActors", tactics.ScannedActorCount);
            Record("HostileCandidates", AssertHostileCandidates(tactics));
            Record("RowsBuilt", tactics.BuiltActorRows);
            Record("RowPayload", (long)tactics.BuiltActorRows * rowBytes, SampleUnit.Byte);
            Record("Raycasts", expectedRays);
            Record("AcceptedCommands", tactics.AcceptedCommandCount);
            string target = expectedTarget.IsValid ? $"Enemy 0 ({expectedTarget.Hash}, generation {expectedTarget.Generation})" : "none";
            TestContext.WriteLine($"{scenario} action={tactics.CurrentMotion}, target={target}, accepted={tactics.AcceptedCommandCount}");
            EvaluateAndAssert(second, checkGc: false);
            Assert.That(second.BuiltActorRows, Is.EqualTo(expectedSecondRows));
            AssertHostileCandidates(second);
            Record("RowsBuiltForTwoObservers", tactics.BuiltActorRows + second.BuiltActorRows);

            Measure.Method(() => tactics.Evaluate(dt)).SampleGroup(new SampleGroup(name + "Evaluate", SampleUnit.Microsecond))
                .WarmupCount(3).MeasurementCount(measurements).IterationsPerMeasurement(32).GC()
                .ProfilerMarkers("CompanionTactics3D.Capture").Run();
            var freshTick = new SampleGroup(name + "FreshTickEvaluate", SampleUnit.Microsecond);
            for (int sample = 0; sample < measurements; sample++)
            {
                yield return new WaitForFixedUpdate();
                using (Measure.Scope(freshTick)) { tactics.Evaluate(dt); }
            }

            yield return new WaitForFixedUpdate();
            EvaluateAndAssert(tactics, checkGc: true);
            EvaluateAndAssert(second, checkGc: true);

            void EvaluateAndAssert(CompanionTactics3D observer, bool checkGc)
            {
                long rays = CompanionTactics3D.SightRaycastCount;
                long dispatches = observer.AcceptedCommandCount;
                if (checkGc)
                {
                    Assert.That(() => observer.Evaluate(dt), Is.Not.AllocatingGCMemory());
                }
                else
                {
                    observer.Evaluate(dt);
                }
                Assert.That(observer.CurrentMotion, Is.EqualTo(expectedAction));
                Assert.That(observer.CurrentMotionTarget, Is.EqualTo(expectedTarget));
                Assert.That(observer.AcceptedCommandCount - dispatches, Is.EqualTo(1));
                Assert.That(CompanionTactics3D.SightRaycastCount - rays, Is.EqualTo(expectedRays));
                Assert.That(observer.ScannedActorCount, Is.EqualTo(expectedRows));
            }

            int AssertHostileCandidates(CompanionTactics3D observer)
            {
                int hostileCandidates = 0;
                foreach (ActorRef candidate in observer.CapturedActors)
                {
                    if ((GameManager.Data.GetFlags(candidate.Hash).Belong & CharacterBelong.Enemy) != 0) { hostileCandidates++; }
                }
                Assert.That(hostileCandidates, Is.EqualTo(expectedRows == 1 ? 0 : enemies));
                return hostileCandidates;
            }

            void Record(string metric, long value, SampleUnit unit = SampleUnit.Undefined)
                => Measure.Custom(new SampleGroup(name + metric, unit), value);
        }

        [Test]
        public void TacticsCapture_WhenActorsChangeBetweenObservers_UsesCurrentHpPositionAndMembership()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D firstSister = Actor("First sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D secondSister = Actor("Second sister", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D enemyBehindCover = Actor("Enemy behind cover", new Vector3(-4f, 0f, 4f), CharacterBelong.Enemy, CharacterFeature.Minion);
            GameObject cover = new GameObject("Cover for second observer");
            cover.layer = LayerMask.NameToLayer("Ground");
            cover.transform.position = new Vector3(-3f, 1f, 2f);
            cover.AddComponent<BoxCollider>().size = new Vector3(0.6f, 2f, 0.6f);
            int obstructionLayers = LayerMask.GetMask("Ground");
            using CompanionTactics3D first = new CompanionTactics3D(firstSister, knight, GameManager.Actions, null, 8f, obstructionLayers, 1f);
            using CompanionTactics3D second = new CompanionTactics3D(secondSister, knight, GameManager.Actions, null, 8f, obstructionLayers, 1f);
            int enemyHash = enemy.Actor.Hash;
            GameManager.Data.GetResources(enemyHash).currentHp = 9;
            AIObservationContext original = first.Capture();

            GameManager.Data.GetResources(enemyHash).currentHp = 3;
            AIObservationContext secondSnapshot = second.Capture();
            Assert.That(original.Contains(enemyBehindCover.Actor), Is.True);
            Assert.That(secondSnapshot.Contains(enemyBehindCover.Actor), Is.False);
            Assert.That(secondSnapshot.TryGetActor(enemyHash, out AIActorObservation afterDamage), Is.True);
            Assert.That(afterDamage.currentHp, Is.EqualTo(3));

            Move(enemy, new Vector3(2f, 0f, 3f));
            Assert.That(second.Capture().TryGetActor(enemyHash, out AIActorObservation afterMove), Is.True);
            Assert.That(afterMove.position, Is.EqualTo(new Vector2(2f, 3f)));

            CharacterActor3D spawned = Actor("Spawned", Vector3.right * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            Assert.That(second.Capture().Contains(spawned.Actor), Is.True);
            Assert.That(original.Contains(spawned.Actor), Is.False);
            Assert.That(original.TryGetActor(enemyHash, out AIActorObservation beforeChanges), Is.True);
            Assert.That(beforeChanges.currentHp, Is.EqualTo(9));
            Assert.That(beforeChanges.position, Is.EqualTo(new Vector2(0f, 4f)));
        }

        [Test]
        public void TacticsCapture_ActorGroundFollowsSightAndRefreshesAfterLeavingFloor()
        {
            var knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var enemy = Actor("Raider", Vector3.forward * 3f, CharacterBelong.Enemy, CharacterFeature.Minion);
            sister.Definition.perception = new PerceptionProfile(8f, 90f, 0f);
            using var tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            Physics.SyncTransforms();
            enemy.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            GameManager.SampleCharacterSpatial();
            var frame = tactics.Capture();
            Assert.IsTrue(frame.TryGetActorGround(enemy.Actor, out var standing));
            Assert.IsTrue(standing.IsGrounded);
            Assert.AreNotEqual(0, standing.GroundSurfaceId);
            Assert.AreEqual(enemy.Motor.FeetPosition, standing.Feet);

            Move(enemy, Vector3.back * 3f);
            Assert.IsFalse(tactics.Capture().TryGetActorGround(enemy.Actor, out _));
            Move(enemy, new Vector3(0f, 2f, 3f));
            enemy.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            GameManager.SampleCharacterSpatial();
            Assert.IsTrue(tactics.Capture().TryGetActorGround(enemy.Actor, out var airborne));
            Assert.IsFalse(airborne.IsGrounded);
            Assert.AreEqual(0, airborne.GroundSurfaceId);
            Assert.AreEqual(standing.SceneSlot, airborne.SceneSlot);
            Assert.Greater(airborne.Feet.y, 1f);
        }

        [Test]
        public void TacticsCapture_StatusHistoryDistinguishesUnknownZeroAndReceived()
        {
            var knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            using var tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            var none = new AICondition
            {
                conditionType = AIConditionType.EventFired, compareOp = CompareOp.Equal, operandA = 0,
                eventQuery = new AIEventQuery { kind = AIEventKind.StatusReceived, windowSeconds = 5f },
            };
            int owner = sister.Actor.Hash;
            Assert.IsFalse(ConditionEvaluator.Evaluate(none, owner, 0, tactics.Capture()));
            tactics.SetConfig(new CompanionAIConfig
            {
                modes = new[] { new AIMode { actionRules = new[] { new AIRule { conditions = new[] { none } } } } },
            });
            Assert.IsTrue(ConditionEvaluator.Evaluate(none, owner, 0, tactics.Capture()));
            Assert.IsTrue(GameManager.StatusEffects.Apply(owner, new StatusEffectInfo
            {
                effect = StatusEffectId.Freeze, duration = 1f,
            }, knight.Actor.Hash));
            var frame = tactics.Capture();
            Assert.IsFalse(ConditionEvaluator.Evaluate(none, owner, 0, frame));
            var once = none;
            once.operandA = 1;
            Assert.IsTrue(ConditionEvaluator.Evaluate(once, owner, 0, frame));
            Assert.IsFalse(ConditionEvaluator.Evaluate(once, knight.Actor.Hash, 0, frame));
        }

        [Test]
        public void TacticsCapture_WhenOwnerHasPerception_UsesItsSightDistanceAndViewAngle()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D ahead = Actor("Enemy ahead", Vector3.forward * 5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D behind = Actor("Enemy behind", Vector3.back * 5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            MethodInfo checkSight = typeof(CompanionTactics3D).GetMethod("CheckCandidateSight", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(checkSight, Is.Not.Null);

            Assert.That(tactics.Capture().Contains(ahead.Actor), Is.True, "個体の設定がなければ共通の視野距離で見る");
            Assert.That((bool)checkSight.Invoke(tactics, new object[] { behind.Actor }), Is.True, "視野角がなければ背後も見える");

            sister.Definition.perception = new PerceptionProfile(4f, 90f, 0f);
            Assert.That(tactics.Capture().Contains(ahead.Actor), Is.False, "個体の視野距離が共通の設定より優先される");
            Assert.That((bool)checkSight.Invoke(tactics, new object[] { behind.Actor }), Is.False, "視野角の外にいる候補は見えない");

            Move(ahead, Vector3.forward * 3f);
            Assert.That(tactics.Capture().Contains(ahead.Actor), Is.True);
            Assert.That((bool)checkSight.Invoke(tactics, new object[] { ahead.Actor }), Is.True, "視野角の中にいる候補は見える");

            sister.Definition.perception = default;
            Assert.That(tactics.Capture().Contains(behind.Actor), Is.True, "判定のたびに定義を読み直す");
            Assert.That((bool)checkSight.Invoke(tactics, new object[] { behind.Actor }), Is.True);
        }

        [Test]
        public void TacticsEvaluate_LowestHpEnemy_TriesOnlyRankedCandidatesUntilOneIsVisible()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.back * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D hidden = Actor("Low HP behind wall", Vector3.forward * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D fallback = Actor("Second lowest HP", Vector3.right * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D other = Actor("Higher HP", Vector3.left * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            GameManager.Data.GetResources(hidden.Actor.Hash).currentHp = 1;
            GameManager.Data.GetResources(fallback.Actor.Hash).currentHp = 2;
            GameManager.Data.GetResources(other.Actor.Hash).currentHp = 3;
            GameObject cover = new GameObject("Cover for first candidate");
            cover.layer = LayerMask.NameToLayer("Ground");
            cover.transform.position = new Vector3(0f, 0.8f, 2f);
            cover.AddComponent<BoxCollider>().size = new Vector3(2f, 2f, 0.2f);
            try
            {
                using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f,
                    LayerMask.GetMask("Ground"), 1f);
                tactics.SetConfig(new CompanionAIConfig
                {
                    modes = new[]
                    {
                        new AIMode
                        {
                            judgeInterval = Vector2.one,
                            targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 }, new AIRule { actionIndex = 1, probability = 100 } },
                            targetSelects = new[]
                            {
                                // スタンしていない候補には、この条件だけで射線を調べない。
                                new AITargetSelect { continueIfEmpty = true, sortKey = TargetSortKey.HpValue,
                                    filter = new TargetFilter { belong = CharacterBelong.Enemy, stunMustLastBeyondSeconds = 1f } },
                                new AITargetSelect { sortKey = TargetSortKey.HpValue, filter = new TargetFilter { belong = CharacterBelong.Enemy } },
                            },
                            actions = new[] { new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.MoveToTarget, paramValue = 1f } },
                            actionRules = new[] { new AIRule { actionIndex = 0, probability = 100, conditions = new[] { new AICondition
                                { conditionType = AIConditionType.TargetLineOfSight, compareOp = CompareOp.Equal, operandA = 1 } } } },
                            defaultActionIndex = -1,
                        },
                    },
                });
                long before = CompanionTactics3D.SightRaycastCount;
                tactics.Evaluate(Time.fixedDeltaTime);
                Assert.That(CompanionTactics3D.SightRaycastCount - before, Is.EqualTo(2));
                Assert.That(tactics.TryGetMovement(out Vector3 direction), Is.True);
                Assert.That(direction, Is.EqualTo(Vector3.right));
                tactics.Evaluate(Time.fixedDeltaTime);
                Assert.That(CompanionTactics3D.SightRaycastCount - before, Is.EqualTo(2), "次の判断までは同じ標的への射線を繰り返さない");
            }
            finally { Object.DestroyImmediate(cover); }
        }

        [UnityTest]
        public IEnumerator TacticsEvaluate_FollowAndSelfRules_OnlyObserveTheOwner()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            ActionSlot follow = new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Follow };
            AIMode followMode = new AIMode { actions = new[] { follow }, actionRules = System.Array.Empty<AIRule>() };
            AICondition healthy = new AICondition
            {
                conditionType = AIConditionType.HpRatio, filter = new TargetFilter { includeSelf = true },
                compareOp = CompareOp.Greater, operandA = 0,
            };
            tactics.SetConfig(new CompanionAIConfig
            {
                modes = new[] { followMode, followMode },
                modeTransitionRules = new[] { new ModeTransitionRule { sourceModeIndex = 0, targetModeIndex = 1, conditions = new[] { healthy } } },
            });

            AIObservationContext observation = tactics.Capture();
            Assert.IsTrue(observation.Contains(enemy.Actor));
            long before = CompanionTactics3D.SightRaycastCount;
            tactics.Evaluate(Time.fixedDeltaTime);

            Assert.That(CompanionTactics3D.SightRaycastCount, Is.EqualTo(before));
            Assert.AreEqual(0, tactics.ActiveModeIndex);
            for (int i = 0; i < 35 && tactics.ActiveModeIndex == 0; i++)
            {
                yield return new WaitForFixedUpdate();
                tactics.Evaluate(Time.fixedDeltaTime);
            }
            Assert.That(CompanionTactics3D.SightRaycastCount, Is.EqualTo(before));
            Assert.AreEqual(1, tactics.ActiveModeIndex);
            CollectionAssert.AreEqual(new[] { sister.Actor.Hash }, observation.ActorHashes);
            Assert.IsTrue(tactics.Capture().Contains(enemy.Actor));
        }

        [Test]
        public void TacticsEvaluate_EditedModeWithEnemyCountTransition_ObservesVisibleActors()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            AIObservationContext observation = tactics.Capture();
            AIMode[] modes = { default, default };
            tactics.SetConfig(new CompanionAIConfig { modes = modes });
            tactics.Evaluate(Time.fixedDeltaTime);
            Assert.IsFalse(observation.Contains(enemy.Actor));

            AICondition seesEnemy = new AICondition
            {
                conditionType = AIConditionType.Count, filter = new TargetFilter { belong = CharacterBelong.Enemy },
                compareOp = CompareOp.Greater, operandA = 0,
            };
            tactics.SetConfig(new CompanionAIConfig
            {
                modes = modes,
                modeTransitionRules = new[] { new ModeTransitionRule { sourceModeIndex = -1, targetModeIndex = 1, conditions = new[] { seesEnemy } } },
            });
            long before = CompanionTactics3D.SightRaycastCount;
            tactics.Evaluate(Time.fixedDeltaTime);

            Assert.That(CompanionTactics3D.SightRaycastCount - before, Is.EqualTo(1), "敵を数える条件は騎士への射線を使わない");
            Assert.IsTrue(observation.Contains(enemy.Actor));
            for (int i = 1; i < Mathf.CeilToInt(0.25f / Time.fixedDeltaTime); i++)
            {
                tactics.Evaluate(Time.fixedDeltaTime);
            }
            Assert.AreEqual(1, tactics.ActiveModeIndex);
        }

        [UnityTest]
        public IEnumerator TacticsEvaluate_ManualModeDuringIdle_WaitsWithoutRestartingTheOldAction()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            const string manualMode = "manual";
            const float idleDuration = 0.2f;
            tactics.SetConfig(new CompanionAIConfig
            {
                modes = new[]
                {
                    new AIMode
                    {
                        defaultActionIndex = 0,
                        actionRules = System.Array.Empty<AIRule>(),
                        actions = new[] { new ActionSlot { execType = ActionExecType.Sustained,
                            paramId = (int)SustainedAction.Idle, paramValue = idleDuration } },
                    },
                    new AIMode { decisionModeId = manualMode, defaultActionIndex = -1 },
                },
            });
            tactics.Evaluate(Time.fixedDeltaTime);
            Assert.AreEqual(1, tactics.AcceptedCommandCount);
            tactics.SetManualMode(manualMode, 1f);
            tactics.Evaluate(Time.fixedDeltaTime);
            Assert.AreEqual(0, tactics.ActiveModeIndex);
            Assert.AreEqual(1, tactics.AcceptedCommandCount);

            for (int i = 0; i < 20 && tactics.ActiveModeIndex == 0; i++)
            {
                yield return new WaitForFixedUpdate();
                tactics.Evaluate(Time.fixedDeltaTime);
            }
            Assert.AreEqual(1, tactics.ActiveModeIndex);
            Assert.AreEqual(1, tactics.AcceptedCommandCount);
        }

        [UnityTest]
        public IEnumerator TacticsEvaluate_ManualModeExpiresWhileWaitingForAnActionBoundary()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            AIMode baseline = new AIMode { decisionModeId = "base", defaultActionIndex = -1 };
            AIMode manual = new AIMode { decisionModeId = "manual", defaultActionIndex = -1 };
            tactics.SetConfig(new CompanionAIConfig { modes = new[] { baseline, manual } });

            const float duration = 0.1f;
            tactics.SetManualMode(manual.decisionModeId, duration);
            tactics.Evaluate(Time.fixedDeltaTime, 0, 0, permitModeChange: false, evaluateActions: false);
            Assert.AreEqual(0, tactics.ActiveModeIndex);

            yield return new WaitForSeconds(duration * 2f);

            tactics.Evaluate(Time.fixedDeltaTime);
            Assert.AreEqual(0, tactics.ActiveModeIndex, "An expired manual proposal cannot apply at the next action boundary.");
        }

        [UnityTest]
        public IEnumerator TacticsEvaluate_ManualModeStopsTakingPriorityAfterElapsedTime()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            AIMode baseline = new AIMode { decisionModeId = "base", defaultActionIndex = -1 };
            AIMode manual = new AIMode { decisionModeId = "manual", defaultActionIndex = -1 };
            AIMode ordered = new AIMode { decisionModeId = "order", defaultActionIndex = -1 };
            tactics.SetConfig(new CompanionAIConfig { modes = new[] { baseline, manual, ordered } });

            const float duration = 0.1f;
            tactics.SetManualMode(manual.decisionModeId, duration);
            Assert.IsFalse(tactics.Evaluate(Time.fixedDeltaTime, 1, 2, permitModeChange: true, evaluateActions: false));
            Assert.AreEqual(1, tactics.ActiveModeIndex, "The manual proposal takes priority before its deadline.");

            yield return new WaitForSeconds(duration * 2f);

            Assert.IsTrue(tactics.Evaluate(Time.fixedDeltaTime, 1, 2, permitModeChange: true, evaluateActions: false));
            Assert.AreEqual(2, tactics.ActiveModeIndex, "The still-active order can apply once manual priority expires.");
        }

        [UnityTest]
        public IEnumerator TacticsEvaluate_OrderEndsDuringManualMode_KeepsManualModeAfterExpiry()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            AIMode baseline = new AIMode { decisionModeId = "base", defaultActionIndex = -1 };
            AIMode manual = new AIMode { decisionModeId = "manual", defaultActionIndex = -1 };
            AIMode ordered = new AIMode { decisionModeId = "order", defaultActionIndex = -1 };
            tactics.SetConfig(new CompanionAIConfig { modes = new[] { baseline, manual, ordered } });
            Assert.IsTrue(tactics.Evaluate(Time.fixedDeltaTime, 1, 2, permitModeChange: true, evaluateActions: false));
            Assert.AreEqual(2, tactics.ActiveModeIndex);

            const float duration = 0.1f;
            tactics.SetManualMode(manual.decisionModeId, duration);
            tactics.Evaluate(Time.fixedDeltaTime, 1, 2, permitModeChange: true, evaluateActions: false);
            Assert.AreEqual(1, tactics.ActiveModeIndex);
            tactics.Evaluate(Time.fixedDeltaTime, 0, 0, permitModeChange: true, evaluateActions: false);
            Assert.AreEqual(1, tactics.ActiveModeIndex, "The order ends while the manual mode still takes priority.");

            yield return new WaitForSeconds(duration * 2f);

            tactics.Evaluate(Time.fixedDeltaTime);
            tactics.Evaluate(Time.fixedDeltaTime);
            Assert.AreEqual(1, tactics.ActiveModeIndex, "Manual expiry keeps the selected mode instead of restoring the pre-order mode.");
        }

        [Test]
        public void TacticsEvaluate_OrderEndsWithoutManualMode_RestoresPreOrderMode()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            AIMode baseline = new AIMode { decisionModeId = "base", defaultActionIndex = -1 };
            AIMode ordered = new AIMode { decisionModeId = "order", defaultActionIndex = -1 };
            tactics.SetConfig(new CompanionAIConfig { modes = new[] { baseline, ordered } });
            Assert.IsTrue(tactics.Evaluate(Time.fixedDeltaTime, 1, 1, permitModeChange: true, evaluateActions: false));
            Assert.AreEqual(1, tactics.ActiveModeIndex);

            tactics.Evaluate(Time.fixedDeltaTime, 0, 0, permitModeChange: true, evaluateActions: false);

            Assert.AreEqual(0, tactics.ActiveModeIndex);
        }

        [UnityTest]
        public IEnumerator TacticsEvaluate_OrderEndsWhileManualIsPending_RestoresPreOrderModeIfManualExpires()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            AIMode baseline = new AIMode { decisionModeId = "base", defaultActionIndex = -1 };
            AIMode manual = new AIMode { decisionModeId = "manual", defaultActionIndex = -1 };
            AIMode ordered = new AIMode { decisionModeId = "order", defaultActionIndex = -1 };
            tactics.SetConfig(new CompanionAIConfig { modes = new[] { baseline, manual, ordered } });
            Assert.IsTrue(tactics.Evaluate(Time.fixedDeltaTime, 1, 2, permitModeChange: true, evaluateActions: false));

            const float duration = 0.1f;
            tactics.SetManualMode(manual.decisionModeId, duration);
            tactics.Evaluate(Time.fixedDeltaTime, 0, 0, permitModeChange: false, evaluateActions: false);
            Assert.AreEqual(2, tactics.ActiveModeIndex, "The current action boundary still prevents the manual switch.");

            yield return new WaitForSeconds(duration * 2f);

            tactics.Evaluate(Time.fixedDeltaTime, 0, 0, permitModeChange: true, evaluateActions: false);
            Assert.AreEqual(0, tactics.ActiveModeIndex, "The expired manual proposal must not discard the order's return mode.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TacticsEvaluate_DeferredConfigRelease_AppliesOnlyTheLatestRequestedMode(bool replaceConfig)
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            AIMode baseline = new AIMode { decisionModeId = "base", defaultActionIndex = -1 };
            AIMode ordered = new AIMode { decisionModeId = "order", defaultActionIndex = -1 };
            AIMode manual = new AIMode { decisionModeId = "manual", defaultActionIndex = -1 };
            tactics.SetConfig(new CompanionAIConfig { modes = new[] { baseline, ordered } });
            Assert.IsTrue(tactics.Evaluate(Time.fixedDeltaTime, 1, 1, permitModeChange: true, evaluateActions: false));
            Assert.AreEqual(1, tactics.ActiveModeIndex);

            CompanionAIConfig deferred = new CompanionAIConfig { modes = new[] { baseline, manual } };
            tactics.SetConfig(deferred);
            tactics.SetManualMode(manual.decisionModeId, 1f);
            if (replaceConfig)
            {
                deferred.configName = "Latest settings";
                tactics.SetConfig(deferred);
            }

            tactics.Evaluate(Time.fixedDeltaTime);
            Assert.AreEqual(0, tactics.ActiveModeIndex, "Release applies the replacement configuration at this boundary.");
            tactics.Evaluate(Time.fixedDeltaTime);
            Assert.AreEqual(replaceConfig ? 0 : 1, tactics.ActiveModeIndex);
        }

        [Test]
        public void TacticsEvaluate_OrderEndsDuringManualMode_AppliesOnlyTheLatestDeferredConfig()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            AIMode baseline = new AIMode { decisionModeId = "base", defaultActionIndex = -1 };
            AIMode manual = new AIMode { decisionModeId = "manual", defaultActionIndex = -1 };
            AIMode ordered = new AIMode { decisionModeId = "order", defaultActionIndex = -1 };
            tactics.SetConfig(new CompanionAIConfig { modes = new[] { baseline, manual, ordered } });
            Assert.IsTrue(tactics.Evaluate(Time.fixedDeltaTime, 1, 2, permitModeChange: true, evaluateActions: false));
            tactics.SetManualMode(manual.decisionModeId, 1f);
            tactics.Evaluate(Time.fixedDeltaTime, 1, 2, permitModeChange: true, evaluateActions: false);
            Assert.AreEqual(1, tactics.ActiveModeIndex);

            tactics.SetConfig(new CompanionAIConfig { modes = new[] { baseline } });
            tactics.Evaluate(Time.fixedDeltaTime, 0, 0, permitModeChange: false, evaluateActions: false);
            tactics.SetConfig(new CompanionAIConfig { modes = new[] { baseline, manual } });
            tactics.SetManualMode(manual.decisionModeId, 1f);

            tactics.Evaluate(Time.fixedDeltaTime, 0, 0, permitModeChange: true, evaluateActions: false);
            tactics.Evaluate(Time.fixedDeltaTime, 0, 0, permitModeChange: true, evaluateActions: false);

            Assert.AreEqual(1, tactics.ActiveModeIndex, "The latest queued configuration still supplies the selected mode.");
        }

        [Test]
        public void TacticsCapture_AfterUnregisteringActor_OnlyScansCurrentActors()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            Assert.IsTrue(tactics.Capture().Contains(enemy.Actor));

            enemy.enabled = false;
            tactics.Capture();

            List<int> candidates = (List<int>)typeof(CompanionTactics3D)
                .GetField("_hashes", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(tactics);
            CollectionAssert.AreEquivalent(new[] { knight.Actor.Hash, sister.Actor.Hash }, candidates);
        }

        [UnityTest]
        public IEnumerator NativeAttackWindup_OnlyCurrentVisibleOpponentIsInTheObserversSnapshot()
        {
            GameManager.Instance.enabled = false;
            CharacterActor3D knight = Actor("Knight", Vector3.right, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            BoxCollider wall = new GameObject("Windup cover").AddComponent<BoxCollider>();
            wall.gameObject.layer = LayerMask.NameToLayer("Ground");
            wall.transform.position = new Vector3(0f, 0.8f, 2f);
            wall.enabled = false;

            AttackInfo attack = MakeAttack();
            attack.attack3D.targetLayers = LayerMask.GetMask("Player", "Enemy");
            GameActionRuntime actions = GameManager.Actions;
            using CompanionTactics3D tactics = new CompanionTactics3D(sister, knight, actions, null, 8f,
                LayerMask.GetMask("Ground"), 1f);
            ActorRef observer = sister.Actor;
            ActorRef source = enemy.Actor;
            Assert.IsTrue(actions.Execute3D(knight, attack, source, out _));
            Assert.IsTrue(actions.Execute3D(enemy, attack, observer, out long first));
            AttackInfo concurrent = MakeAttack();
            concurrent.SetPersistentIdForTest("companion-native-tactic-secondary");
            concurrent.resources = ActionResources.VerticalMovement;
            Assert.IsFalse(actions.Execute3D(enemy, concurrent, observer, out _),
                "Every spatial attack reserves Hands even when its authored resources do not.");
            actions.Execution.Tick(0.025f);
            Assert.IsTrue(actions.Execution.TryGetInstance(first, out ActionExecution started));
            Assert.That(started.phase, Is.EqualTo(AnimationPhase.Anticipation));

            AIObservationContext observation = tactics.Capture();
            Assert.IsTrue(observation.TryGetObservedAttackWindup3D(observer, source, out AIObservedAttackWindup3D windup));
            Assert.That(windup.ExecutionId, Is.EqualTo(first));
            Assert.That(windup.DefinitionId, Is.EqualTo(started.definitionId));
            Assert.That(windup.PhaseElapsed, Is.EqualTo(started.phaseElapsed));
            Assert.IsTrue(observation.Contains(knight.Actor));
            Assert.IsFalse(observation.TryGetObservedAttackWindup3D(observer, knight.Actor, out _));
            Assert.IsFalse(observation.TryGetObservedAttackWindup3D(knight.Actor, source, out _));

            wall.enabled = true;
            Assert.IsTrue(observation.TryGetObservedAttackWindup3D(observer, source, out _));
            observation = tactics.Capture();
            Assert.IsFalse(observation.Contains(source));
            Assert.IsFalse(observation.TryGetObservedAttackWindup3D(observer, source, out _));

            wall.enabled = false;
            actions.Execution.Tick(0.1f);
            Assert.IsTrue(actions.Execution.TryGetInstance(first, out ActionExecution active));
            Assert.That(active.phase, Is.EqualTo(AnimationPhase.Active));
            observation = tactics.Capture();
            Assert.IsTrue(observation.Contains(source));
            Assert.IsFalse(observation.TryGetObservedAttackWindup3D(observer, source, out _));

            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            ActorRef replacement = enemy.Actor;
            Assert.That(replacement.Hash, Is.EqualTo(source.Hash));
            Assert.That(replacement, Is.Not.EqualTo(source));
            Assert.IsTrue(actions.Execute3D(enemy, attack, observer, out long second));
            observation = tactics.Capture();
            Assert.IsFalse(observation.TryGetObservedAttackWindup3D(observer, source, out _));
            Assert.IsTrue(observation.TryGetObservedAttackWindup3D(observer, replacement, out windup));
            Assert.That(windup.ExecutionId, Is.EqualTo(second));
            yield return null;
        }

        [UnityTest]
        public IEnumerator AppliedTactic_ProjectileUsesBarrierWithAndWithoutTheGuardOrder()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 2.5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            typeof(CompanionController3D).GetField("mpSettings", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(companion, new CompanionMpSettings { maxReserveMp = 60 });
            int hash = sister.Actor.Hash;
            CombatStats combat = GameManager.Data.GetCombatStats(hash);
            combat.guardStats = new GuardStats
            {
                guardDirection = GuardDirection.Front, slashCut = 0.5f,
            };
            GameManager.Data.SetCombatStats(hash, combat);
            int hp = GameManager.Data.GetVitals(hash).currentHp;
            float mp = GameManager.Data.GetVitals(hash).currentMp;
            List<DamageResult> hits = new List<DamageResult>();
            void RecordHit(DamageResult result, int _, int target)
            {
                if (target == hash) { hits.Add(result); }
            }

            GameManager.Events.OnDamageDealtEvent += RecordHit;
            try
            {
                yield return new WaitForFixedUpdate();
                Fire();
                for (int i = 0; i < 50 && hits.Count == 0; i++) { yield return new WaitForFixedUpdate(); }
                Assert.That(hits, Has.Count.EqualTo(1));
                Assert.AreEqual(GuardResult.Guarded, hits[0].guardResult);
                Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);
                Assert.AreEqual(6f, hits[0].guardDamage);
                Assert.AreEqual(mp - 6f, GameManager.Data.GetVitals(hash).currentMp);
                for (int i = 0; i < 30 && GameManager.Data.GetFlags(hash).ActState == ActState.Flinch; i++)
                {
                    yield return new WaitForFixedUpdate();
                }

                companion.SetAIConfig(new CompanionAIConfig
                {
                    modes = new[]
                    {
                        new AIMode
                        {
                            actions = new[] { new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard, paramValue = 1f } },
                            actionRules = new[]
                            {
                                new AIRule
                                {
                                    probability = 100,
                                    actionIndex = 0,
                                    conditions = new[] { new AICondition
                                    {
                                        conditionType = AIConditionType.NearbyHostileProjectileCount,
                                        compareOp = CompareOp.GreaterEqual, operandA = 1,
                                    } },
                                },
                            },
                            defaultActionIndex = -1,
                        },
                    },
                });
                Fire();
                for (int i = 0; i < 50 && hits.Count < 2; i++) { yield return new WaitForFixedUpdate(); }
                Assert.That(hits, Has.Count.EqualTo(2));
                Assert.AreEqual(GuardResult.Guarded, hits[1].guardResult);
                Assert.IsTrue(GameManager.Data.GetDefenseState(hash).isGuarding);
                Assert.AreEqual(6f, hits[1].guardDamage);
                Assert.AreEqual(mp - 12f, GameManager.Data.GetVitals(hash).currentMp);
                Assert.AreEqual(hp, GameManager.Data.GetVitals(hash).currentHp);

                for (int i = 0; i < 65 && GameManager.Data.GetDefenseState(hash).isGuarding; i++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);
            }
            finally { GameManager.Events.OnDamageDealtEvent -= RecordHit; }

            void Fire()
            {
                AttackProfile3D shape = new AttackProfile3D
                {
                    shape = AttackShape3D.Projectile, projectileRadius = 0.1f, targetLayers = LayerMask.GetMask("Player"),
                };
                MagicDefinition magic = new MagicDefinition
                {
                    magicType = MagicType.Attack,
                    bulletProfile = new BulletProfile { moveType = BulletMoveType.Straight, speed = 5f, lifeTime = 2f },
                };
                AttackMotionData attack = new AttackMotionData
                {
                    attackElement = Element.Slash, motionValue = 1f, feature = AttackFeature.JustGuardImmune, guardDamage = 6f,
                };
                AttackContext context = AttackContext.Capture(enemy.Actor, new ElementalStatus { slash = 20 },
                    1f, CharacterBelong.Enemy, null);
                Assert.IsTrue(GameManager.Projectiles3D.Spawn(_room, enemy.Body.bounds.center, Vector3.back,
                    shape, magic, attack, context, default));
            }
        }

        [UnityTest]
        public IEnumerator GuardWalk_CompanionFollowsKnightWhileFacingObservedEnemyAndResumesOnExpiry()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.right * 5f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Enemy", Vector3.forward * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            sister.transform.rotation = Quaternion.LookRotation(Vector3.back);
            CharacterMotor3D motor = sister.Motor;
            for (int step = 0; step < 16 && !motor.IsGrounded; step++)
            {
                motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(motor.IsGrounded);

            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            companion.SetAIConfig(new CompanionAIConfig
            {
                modes = new[]
                {
                    new AIMode
                    {
                        targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                        targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.Distance, filter = new TargetFilter { belong = CharacterBelong.Enemy } } },
                        actions = new[] { new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard, paramValue = 0.25f } },
                        actionRules = new[] { new AIRule
                        {
                            probability = 100,
                            actionIndex = 0,
                            conditions = new[] { new AICondition { conditionType = AIConditionType.Distance, compareOp = CompareOp.Less, operandA = 6 } },
                        } },
                        defaultActionIndex = -1,
                    },
                },
            });
            int hash = sister.Actor.Hash;
            for (int step = 0; step < 16 && !IsGuarding(); step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(IsGuarding());
            Assert.IsTrue(motor.IsGrounded);
            Assert.AreEqual(sister.Definition.walkSpeed, motor.Velocity.x, 0.02f);
            Assert.That(Vector3.Dot(motor.Facing, Vector3.forward), Is.GreaterThan(0.99f));

            Move(enemy, Vector3.forward * 20f);
            for (int step = 0; step < 20 && IsGuarding(); step++) { yield return new WaitForFixedUpdate(); }
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(IsGuarding());
            Assert.AreEqual(motor.MoveSpeed, motor.Velocity.x, 0.02f);
            Assert.That(Vector3.Dot(motor.Facing, Vector3.right), Is.GreaterThan(0.99f));

            bool IsGuarding() => GameManager.Data.GetDefenseState(hash).isGuarding;
        }

        [UnityTest]
        public IEnumerator TacticsObservation_UntargetedEnemy_RemainsAttackableWithTargetingCount()
        {
            var knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var enemy = Actor("Enemy", Vector3.forward * 1.5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            int hp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            ConfigureCounterattack(knight, sister, TargetSortKey.TargetingCount);
            for (int i = 0; i < 100 && GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp == hp; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.Less(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, hp);
        }

        [Test]
        public void TacticsObservation_ActiveAttacks_RankByTargetingCountAndForgetReusedTargets()
        {
            var knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var ally = Actor("Ally", Vector3.right * 2f, CharacterBelong.Ally, CharacterFeature.Minion);
            var first = Actor("First", Vector3.forward * 2f, CharacterBelong.Enemy, CharacterFeature.Minion);
            var second = Actor("Second", Vector3.forward * 4f, CharacterBelong.Enemy, CharacterFeature.Minion);
            var actions = GameManager.Actions;
            using var tactics = new CompanionTactics3D(sister, knight, actions, null, 8f, LayerMask.GetMask("Ground"), 1f);
            var attack = MakeAttack();
            ActorRef old = second.Actor;
            Assert.IsTrue(actions.Execute3D(knight, attack, old, out long instance));
            Assert.IsTrue(actions.Execute3D(ally, attack, old, out _));
            AIObservationContext frame = tactics.Capture();
            Assert.IsTrue(frame.TryGetTargetingCount(first.Actor.Hash, out int count));
            Assert.Zero(count);
            Assert.IsTrue(frame.TryGetTargetingCount(old.Hash, out count));
            Assert.AreEqual(2, count);
            var select = new AITargetSelect
            {
                filter = new TargetFilter { belong = CharacterBelong.Enemy },
                sortKey = TargetSortKey.TargetingCount,
            };
            Assert.AreEqual(first.Actor.Hash, TargetSelector.SelectTarget(select, sister.Actor.Hash, frame));
            select.isDescending = true;
            Assert.AreEqual(old.Hash, TargetSelector.SelectTarget(select, sister.Actor.Hash, frame));

            Assert.IsTrue(actions.Execution.Cancel(instance, force: true));
            Assert.IsTrue(frame.TryGetTargetingCount(old.Hash, out count));
            Assert.AreEqual(2, count, "確定した観測は解除後も変わらない");
            Assert.IsTrue(tactics.Capture().TryGetTargetingCount(old.Hash, out count));
            Assert.AreEqual(1, count);
            var cover = new GameObject("Cover for the ally") { layer = LayerMask.NameToLayer("Ground") };
            cover.transform.position = new Vector3(1f, 1f, 0f);
            cover.AddComponent<BoxCollider>().size = new Vector3(.2f, 2f, .5f);
            frame = tactics.Capture();
            Assert.IsFalse(frame.Contains(ally.Actor));
            Assert.IsTrue(frame.TryGetTargetingCount(old.Hash, out count));
            Assert.Zero(count, "見えない味方の攻撃は数えない");
            cover.SetActive(false);
            Assert.IsTrue(tactics.Capture().TryGetTargetingCount(old.Hash, out count));
            Assert.AreEqual(1, count);
            second.gameObject.SetActive(false);
            Assert.IsFalse(tactics.Capture().TryGetTargetingCount(old.Hash, out _));
            second.gameObject.SetActive(true);
            Assert.AreEqual(old.Hash, second.Actor.Hash);
            Assert.AreNotEqual(old.Generation, second.Actor.Generation);
            Assert.IsTrue(tactics.Capture().TryGetTargetingCount(second.Actor.Hash, out count));
            Assert.Zero(count);
        }

        [Test]
        public void TacticsObservation_ProtectedKnight_TracksRetargetReleaseAndAttackerReentry()
        {
            var knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var enemy = Actor("Enemy", Vector3.forward * 2f, CharacterBelong.Enemy, CharacterFeature.Minion);
            var actions = GameManager.Actions;
            using var tactics = new CompanionTactics3D(sister, knight, actions, null, 8f, 0, 1f);
            AttackInfo attack = MakeAttack();
            attack.attack3D.targetLayers = LayerMask.GetMask("Player");
            var select = new AITargetSelect
            {
                filter = new TargetFilter { belong = CharacterBelong.Enemy, targetsProtectedPlayer = true },
                sortKey = TargetSortKey.Distance,
            };
            ActorRef previous = enemy.Actor;
            Assert.IsTrue(actions.Execute3D(enemy, attack, knight.Actor, out long first));
            AIObservationContext frame = tactics.Capture();
            Assert.IsTrue(frame.TryGetTargetOf(previous, out ActorRef target));
            Assert.AreEqual(knight.Actor, target);
            Assert.AreEqual(previous.Hash, TargetSelector.SelectTarget(select, sister.Actor.Hash, frame));

            Assert.IsTrue(actions.Execution.Cancel(first, force: true));
            Assert.IsTrue(actions.Execute3D(enemy, attack, sister.Actor, out long second));
            Assert.AreEqual(previous.Hash, TargetSelector.SelectTarget(select, sister.Actor.Hash, frame));
            frame = tactics.Capture();
            Assert.IsTrue(frame.TryGetTargetOf(previous, out target));
            Assert.AreEqual(sister.Actor, target);
            Assert.Zero(TargetSelector.SelectTarget(select, sister.Actor.Hash, frame));
            Assert.IsTrue(actions.Execution.Cancel(second, force: true));
            Assert.IsTrue(tactics.Capture().TryGetTargetOf(previous, out target));
            Assert.IsFalse(target.IsValid);

            Assert.IsTrue(actions.Execute3D(enemy, attack, knight.Actor, out _));
            Assert.AreEqual(previous.Hash, TargetSelector.SelectTarget(select, sister.Actor.Hash, tactics.Capture()));
            enemy.gameObject.SetActive(false);
            Assert.IsFalse(tactics.Capture().TryGetTargetOf(previous, out _));
            enemy.gameObject.SetActive(true);
            Assert.AreEqual(previous.Hash, enemy.Actor.Hash);
            Assert.AreNotEqual(previous.Generation, enemy.Actor.Generation);
            frame = tactics.Capture();
            Assert.IsFalse(frame.TryGetTargetOf(previous, out _));
            Assert.Zero(TargetSelector.SelectTarget(select, sister.Actor.Hash, frame));
        }

        [Test]
        public void TacticsObservation_StunRemaining_UsesStrictThresholdUntilNextCapture()
        {
            var knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var enemy = Actor("Enemy", Vector3.forward * 2f, CharacterBelong.Enemy, CharacterFeature.Minion);
            using var tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            ActorRef old = enemy.Actor;
            var effects = GameManager.StatusEffects;
            var stun = new StatusEffectInfo { effect = StatusEffectId.Stun, duration = 3f };
            Assert.IsTrue(effects.Apply(old.Hash, stun));
            Assert.AreEqual(3f, effects.Store.GetRemainingTime(old.Hash, StatusEffectId.Stun));
            AIObservationContext frame = tactics.Capture();
            int Select(float seconds) => TargetSelector.SelectTarget(new AITargetSelect
            {
                sortKey = TargetSortKey.Distance,
                filter = new TargetFilter { belong = CharacterBelong.Enemy, stunMustLastBeyondSeconds = seconds },
            }, sister.Actor.Hash, frame);
            Assert.AreEqual(old.Hash, Select(0f));
            Assert.AreEqual(old.Hash, Select(1f));
            Assert.Zero(Select(3f));
            Assert.Zero(Select(4f));
            effects.Tick(2f);
            Assert.AreEqual(old.Hash, Select(1f));
            frame = tactics.Capture();
            Assert.IsTrue(frame.TryGetStunRemaining(old, out float seconds));
            Assert.AreEqual(1f, seconds);
            Assert.Zero(Select(1f));
            Assert.IsTrue(effects.Store.Remove(old.Hash, StatusEffectId.Stun));
            Assert.AreEqual(old.Hash, Select(.5f));
            frame = tactics.Capture();
            Assert.Zero(Select(.5f));
            Assert.IsTrue(effects.Apply(old.Hash, stun));
            frame = tactics.Capture();
            Assert.AreEqual(old.Hash, Select(1f));
            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            Assert.AreEqual(old.Hash, enemy.Actor.Hash);
            Assert.AreNotEqual(old.Generation, enemy.Actor.Generation);
            frame = tactics.Capture();
            Assert.IsFalse(frame.TryGetStunRemaining(old, out _));
            Assert.IsTrue(frame.TryGetStunRemaining(enemy.Actor, out seconds));
            Assert.Zero(seconds);
            Assert.Zero(Select(1f));
        }

        [UnityTest]
        public IEnumerator AppliedTactic_DamageScore_UsesAccumulatedDamageAndForgetsReplacedActorsAndLoads()
        {
            var knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var first = Actor("First", Vector3.forward * 1.5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            var last = Actor("Last", Vector3.right * 1.25f, CharacterBelong.Enemy, CharacterFeature.Minion);
            using var tactics = new CompanionTactics3D(sister, knight, GameManager.Actions, null, 8f, 0, 1f);
            yield return new WaitForFixedUpdate();
            int owner = sister.Actor.Hash;
            void Hit(ActorRef source, int damage) => GameManager.Events.FireDamageDealt(new DamageResult
            {
                attackerRef = source, defenderRef = sister.Actor, totalDamage = damage, hpLost = damage,
            }, source.Hash, owner);
            var select = new AITargetSelect
            {
                filter = new TargetFilter { belong = CharacterBelong.Enemy },
                isDescending = true,
                sortKey = TargetSortKey.DamageScore,
            };
            var condition = new AICondition
            {
                conditionType = AIConditionType.DamageScore, compareOp = CompareOp.GreaterEqual, operandA = 25,
            };
            Assert.IsNotNull(GameManager.Saves.Save(0));
            ActorRef old = first.Actor;
            Hit(old, 15);
            Hit(old, 15);
            Hit(last.Actor, 20);
            AIObservationContext snapshot = tactics.Capture();
            Assert.IsTrue(snapshot.TryGetDamageScore(owner, old.Hash, out float score));
            Assert.AreEqual(30f, score);
            Assert.IsTrue(ConditionEvaluator.Evaluate(condition, owner, old.Hash, snapshot));
            Assert.IsFalse(ConditionEvaluator.Evaluate(condition, owner, last.Actor.Hash, snapshot));
            Assert.AreEqual(old.Hash, TargetSelector.SelectTarget(select, owner, snapshot));
            select.sortKey = TargetSortKey.LastAttacker;
            Assert.AreEqual(last.Actor.Hash, TargetSelector.SelectTarget(select, owner, snapshot));

            yield return new WaitForFixedUpdate();
            Assert.IsTrue(tactics.Capture().TryGetDamageScore(owner, old.Hash, out float decayed));
            Assert.That(decayed, Is.GreaterThan(0f).And.LessThan(score));
            first.gameObject.SetActive(false);
            first.gameObject.SetActive(true);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(old.Hash, first.Actor.Hash);
            Assert.AreNotEqual(old.Generation, first.Actor.Generation);
            Assert.IsTrue(tactics.Capture().TryGetDamageScore(owner, old.Hash, out float reset));
            Assert.Zero(reset);
            Hit(first.Actor, 4);
            Assert.IsTrue(tactics.Capture().TryGetDamageScore(owner, old.Hash, out float fresh));
            Assert.AreEqual(4f, fresh);

            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.IsTrue(tactics.Capture().TryGetDamageScore(owner, last.Actor.Hash, out reset));
            Assert.Zero(reset);
            Hit(last.Actor, 2);
            Assert.IsTrue(tactics.Capture().TryGetDamageScore(owner, last.Actor.Hash, out fresh));
            Assert.AreEqual(2f, fresh);
        }

        [UnityTest]
        public IEnumerator AppliedTactic_DamageScore_CounterattacksTheEnemyThatDealtDamage()
        {
            var knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var attacker = Actor("Attacker", Vector3.forward * 1.5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            var other = Actor("Other", Vector3.right * 1.25f, CharacterBelong.Enemy, CharacterFeature.Minion);
            ConfigureCounterattack(knight, sister, TargetSortKey.DamageScore);
            yield return new WaitForFixedUpdate();
            int Hp(CharacterActor3D actor) => GameManager.Data.GetVitals(actor.Actor.Hash).currentHp;
            int attackerHp = Hp(attacker);
            int otherHp = Hp(other);
            LandHitOnSister(attacker, sister);
            for (int i = 0; i < 60 && Hp(attacker) == attackerHp; i++) { yield return new WaitForFixedUpdate(); }
            Assert.Less(Hp(attacker), attackerHp);
            Assert.AreEqual(otherHp, Hp(other));
        }

        [UnityTest]
        public IEnumerator AppliedTactic_LastAttackerTargetsOnlyTheVisibleActorThatLandedTheHit()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D attacker = Actor("Attacker", Vector3.forward * 1.5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D bystander = Actor("Bystander", Vector3.right * 1.25f, CharacterBelong.Enemy, CharacterFeature.Minion);
            ConfigureCounterattack(knight, sister, TargetSortKey.LastAttacker);
            yield return new WaitForFixedUpdate();
            int attackerHp = GameManager.Data.GetVitals(attacker.Actor.Hash).currentHp;
            int bystanderHp = GameManager.Data.GetVitals(bystander.Actor.Hash).currentHp;

            LandHitOnSister(attacker, sister);

            BoxCollider partition = new GameObject("Opaque partition").AddComponent<BoxCollider>();
            partition.transform.position = new Vector3(0f, 0.85f, 0.75f);
            partition.size = new Vector3(0.9f, 1.7f, 0.05f);
            for (int i = 0; i < 30; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(GameManager.Data.GetVitals(attacker.Actor.Hash).currentHp, Is.EqualTo(attackerHp));
            Assert.That(GameManager.Data.GetVitals(bystander.Actor.Hash).currentHp, Is.EqualTo(bystanderHp));

            partition.enabled = false;
            for (int i = 0; i < 60 && GameManager.Data.GetVitals(attacker.Actor.Hash).currentHp == attackerHp; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(GameManager.Data.GetVitals(attacker.Actor.Hash).currentHp, Is.LessThan(attackerHp));
            Assert.That(GameManager.Data.GetVitals(bystander.Actor.Hash).currentHp, Is.EqualTo(bystanderHp));
        }

        [UnityTest]
        public IEnumerator AppliedTactic_LastAttackerForgetsHitsFromBeforeSlotRestore()
        {
            CharacterActor3D knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D attacker = Actor("Attacker", Vector3.forward * 1.5f, CharacterBelong.Enemy, CharacterFeature.Minion);
            ConfigureCounterattack(knight, sister, TargetSortKey.LastAttacker);
            yield return new WaitForFixedUpdate();

            SaveManager saves = GameManager.Saves;
            ActorRef owner = sister.Actor;
            ActorRef source = attacker.Actor;
            ulong previousRevision = saves.LoadRevision;
            int attackerHp = GameManager.Data.GetVitals(source.Hash).currentHp;
            Assert.IsNotNull(saves.Save(0));
            LandHitOnSister(attacker, sister);
            Assert.IsTrue(saves.Load(0));
            Assert.AreSame(saves, GameManager.Saves);
            Assert.AreEqual(previousRevision + 1, saves.LoadRevision);
            Assert.AreEqual(owner, sister.Actor);
            Assert.AreEqual(source, attacker.Actor);

            for (int i = 0; i < 45; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(GameManager.Data.GetVitals(source.Hash).currentHp, Is.EqualTo(attackerHp));

            LandHitOnSister(attacker, sister);
            for (int i = 0; i < 60 && GameManager.Data.GetVitals(source.Hash).currentHp == attackerHp; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(GameManager.Data.GetVitals(source.Hash).currentHp, Is.LessThan(attackerHp));
        }

        private void ConfigureCounterattack(CharacterActor3D knight, CharacterActor3D sister, TargetSortKey sortKey)
        {
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            AttackInfo sword = MakeAttack();
            typeof(CompanionController3D).GetField("attacks", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(companion, new[] { sword });
            companion.SetAIConfig(new CompanionAIConfig
            {
                modes = new[] { new AIMode
                {
                    targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                    targetSelects = new[] { new AITargetSelect
                    {
                        sortKey = sortKey,
                        isDescending = sortKey != TargetSortKey.TargetingCount,
                        filter = new TargetFilter { belong = CharacterBelong.Enemy },
                    } },
                    actions = new[] { new ActionSlot { execType = ActionExecType.Attack, actionDefinitionId = sword.PersistentId } },
                    defaultActionIndex = sortKey == TargetSortKey.DamageScore ? -1 : 0,
                    actionRules = sortKey == TargetSortKey.DamageScore ? new[] { new AIRule
                    {
                        actionIndex = 0, probability = 100,
                        conditions = new[] { new AICondition
                        {
                            conditionType = AIConditionType.DamageScore, compareOp = CompareOp.Greater, operandA = 0,
                        } },
                    } } : System.Array.Empty<AIRule>(),
                } },
            });
        }

        private static void LandHitOnSister(CharacterActor3D attacker, CharacterActor3D sister)
        {
            DamageData incoming = new DamageData { motionValue = 1f, attackElement = Element.Slash, guardDamage = 6f };
            AttackContext context = AttackContext.Capture(attacker.Actor, new ElementalStatus { slash = 20 },
                1f, CharacterBelong.Enemy, null, targetRelations: AttackTargetRelation.Hostile);
            context.ApplyTo(ref incoming, sister.Actor);
            Assert.That(sister.GetComponent<DamageReceiver>().ReceiveDamage3D(incoming, attacker.transform.position).totalDamage,
                Is.Positive);
        }

        private AttackInfo MakeAttack()
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { preMotionDuration = 0.1f, activeMotionDuration = 0.1f, recoveryDuration = 0.15f };
            _assets.Add(motion);
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            attack.SetPersistentIdForTest("companion-native-tactic");
            attack.motion = motion;
            attack.damageMultiplier = 1f;
            attack.attackElement = Element.Slash;
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee,
                localCenter = new Vector3(0f, 0.8f, 1f),
                halfExtents = new Vector3(0.8f, 0.7f, 0.9f),
                targetLayers = LayerMask.GetMask("Enemy"),
            };
            _assets.Add(attack);
            return attack;
        }

        private CharacterActor3D Actor(string name, Vector3 position, CharacterBelong faction, CharacterFeature feature)
        {
            GameObject body = new GameObject(name);
            body.SetActive(false);
            body.layer = LayerMask.NameToLayer(faction == CharacterBelong.Enemy ? "Enemy" : "Player");
            body.transform.position = position + Vector3.up * 0.04f;
            CharacterController collider = body.AddComponent<CharacterController>();
            collider.height = 1.6f;
            collider.radius = 0.3f;
            collider.center = Vector3.up * 0.8f;
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(faction, feature);
            _assets.Add(info);
            actor.SetCharacterInfoForTest(info);
            body.SetActive(true);
            return actor;
        }

        private static void Move(CharacterActor3D actor, Vector3 position)
        {
            actor.Body.enabled = false;
            actor.transform.position = position + Vector3.up * 0.04f;
            actor.Body.enabled = true;
            Physics.SyncTransforms();
            GameManager.SampleCharacterSpatial(actor);
        }
    }
}
