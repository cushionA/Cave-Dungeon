using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [NoAutoStaticsCleanup]
        private static readonly (float distance, float step, string condition, bool follow)[] s_FlightWindows =
        {
            (4.7f, .01f, "", true), (4.8f, .01f, "", true), (4.95f, .01f, "", false),
            (4.8f, .02f, "", true), (4.8f, .05f, "", true), (7f, .02f, "", false),
            (4.8f, .01f, "cancel", false), (4.8f, .01f, "guard", false),
            (4.8f, .01f, "lowMp", false), (4.8f, .01f, "miss", false),
            (7f, .02f, "switch", false), (4.8f, .01f, "death", false)
        };

        [UnityTest]
        public IEnumerator ProjectileTiming_HitCanChainThroughTheFinalStepOnly(
            [ValueSource(nameof(s_FlightWindows))] (float distance, float step, string condition, bool follow) test)
        {
            var owner = CreateActor(_room, "Shooter", Vector3.up * .1f, CharacterBelong.Ally);
            var target = CreateActor(_room, "Target", new Vector3(0, .1f, test.distance));
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return null;
            SynchronizeWorld(_room);
            int hash = owner.Actor.Hash;
            int initialMp = test.condition == "lowMp" ? 2 : 10;
            GameManager.Data.GetResources(hash).currentMp = initialMp;
            AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
            attack.transitions = HitFollowUp(CreateProjectile(BulletMoveType.Straight));
            if (test.condition == "guard")
            {
                target.GetComponent<DamageReceiver>().SetGuarding(true);
                attack.feature = AttackFeature.JustGuardImmune;
            }
            int starts = 0;
            using var subscription = _events.OnActionExecution.Subscribe(e =>
            {
                if (e.execution.ownerHash == hash && e.kind == ActionSignalKind.Started) { starts++; }
            });
            Assert.IsTrue(GameManager.Actions.Execute3D(owner, attack, target.Actor, out long id));
            while (_time < .35f) { Step(test.step); }
            switch (test.condition)
            {
                case "miss":
                    target.transform.position += 10 * Vector3.right;
                    SynchronizeWorld(_room);
                    break;
                case "cancel":
                    Assert.IsTrue(GameManager.Actions.Execution.Cancel(id, true));
                    break;
                case "death":
                    GameManager.Data.GetResources(hash).currentHp = 1;
                    var hit = new DamageData { motionValue = 1 };
                    AttackContext.Capture(target.Actor, new ElementalStatus { slash = 10 }, 1,
                        CharacterBelong.Enemy, null).ApplyTo(ref hit, owner.Actor);
                    Assert.IsTrue(owner.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, target.transform.position).isKill);
                    break;
                case "switch":
                    while (_time < .66f) { Step(test.step); }
                    AttackInfo replacement = CreateAttack(AttackShape3D.Melee);
                    replacement.transitions = attack.transitions;
                    Assert.IsTrue(GameManager.Actions.Execute3D(owner, replacement, target.Actor, out _));
                    break;
            }
            while (_time < 2f) { Step(test.step); }
            Assert.AreEqual(test.follow || test.condition == "switch" ? 2 : 1, starts);
            Assert.AreEqual(test.follow ? 2 : test.condition == "miss" ? 0 : 1,
                _hits.FindAll(e => e.defender == target.Actor.Hash).Count);
            if (test.condition != "death")
            {
                Assert.AreEqual(initialMp - (test.follow ? 3 : 0), GameManager.Data.GetVitals(hash).currentMp);
            }
        }

        private static ActionTransitionDefinition[] HitFollowUp(AttackInfo next)
        {
            next.mpCost = 3;
            return new[] { new ActionTransitionDefinition { trigger = ActionSignalKind.HitConfirmed,
                requiresHit = true, onCompletion = true, next = next } };
        }

        private static readonly (bool nearFirst, float step, bool lethal)[] s_FlightPairs =
        {
            (false, .02f, false), (true, .02f, false), (false, .001f, false), (true, .001f, false),
            (false, .02f, true), (true, .02f, true), (false, .001f, true)
        };

        [UnityTest]
        public IEnumerator ProjectileTiming_EarlierContactOwnsGuardStatusKillAndFollowUp(
            [ValueSource(nameof(s_FlightPairs))] (bool nearFirst, float step, bool lethal) test)
        {
            var near = CreateActor(_room, "Near", new Vector3(0, .1f, .96f), CharacterBelong.Ally);
            var far = CreateActor(_room, "Far", Vector3.up * .1f, CharacterBelong.Ally);
            var target = CreateActor(_room, "Target", new Vector3(0, .1f, 3.9f));
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return null;
            SynchronizeWorld(_room);
            int hash = target.Actor.Hash;
            var data = GameManager.Data;
            var stats = data.GetCombatStats(hash);
            stats.guardStats = new GuardStats { guardDirection = GuardDirection.Front, slashCut = 1 };
            data.SetCombatStats(hash, stats);
            data.GetResources(hash).currentStamina = 8;
            data.GetResources(hash).currentArmor = 0;
            if (test.lethal) { data.GetResources(hash).currentHp = 1; }
            else { target.GetComponent<DamageReceiver>().SetGuarding(true); }

            void Shoot(CharacterActor3D owner)
            {
                AttackInfo attack = CreateProjectile(BulletMoveType.Straight);
                attack.projectileInfo.speed = 100;
                attack.feature = AttackFeature.JustGuardImmune;
                attack.guardDamage = owner == near ? 5 : 10;
                var status = BuildUp(owner == near ? StatusEffectId.Poison : StatusEffectId.Burn, 80);
                status.guardRule = StatusEffectGuardRule.Block;
                attack.statusEffects = new[] { status };
                attack.transitions = HitFollowUp(CreateAttack(AttackShape3D.Melee));
                data.GetResources(owner.Actor.Hash).currentMp = 10;
                Assert.IsTrue(GameManager.Actions.Execute3D(owner, attack, out _));
            }

            Shoot(test.nearFirst ? near : far);
            Shoot(test.nearFirst ? far : near);
            GameManager.Actions.Execution.Tick(.25f);
            GameManager.Actions.Tick();
            for (float t = 0; t < .08f; t += test.step) { GameManager.Projectiles3D.SimulationTick(test.step); }
            Assert.AreEqual(test.lethal ? 1 : 2, _hits.Count);
            Assert.AreEqual(near.Actor.Hash, _hits[0].attacker);
            Assert.AreEqual(test.lethal, _hits[0].result.isKill);
            if (!test.lethal)
            {
                Assert.AreEqual(GuardResult.Guarded, _hits[0].result.guardResult);
                Assert.AreEqual(GuardResult.GuardBreak, _hits[1].result.guardResult);
                Assert.AreEqual(93, Hp(target));
                Assert.AreEqual(0, GameManager.StatusEffects.Store.GetAccumulation(hash, StatusEffectId.Poison));
                Assert.AreEqual(80, GameManager.StatusEffects.Store.GetAccumulation(hash, StatusEffectId.Burn));
            }
            Step(.4f);
            Step(.02f);
            Assert.AreEqual(test.lethal ? 7 : 10, data.GetVitals(near.Actor.Hash).currentMp);
            Assert.AreEqual(test.lethal ? 10 : 7, data.GetVitals(far.Actor.Hash).currentMp);
        }

        [UnityTest]
        public IEnumerator ProjectileTiming_QueuedInstantShotCanChainInItsOnlyStep()
        {
            var owner = CreateActor(_room, "Archer", Vector3.up * .1f, CharacterBelong.Ally);
            var target = CreateActor(_room, "Close", new Vector3(0, .1f, 1.6f));
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo first = CreateProjectile(BulletMoveType.Straight);
            AttackInfo instant = CreateProjectile(BulletMoveType.Straight);
            instant.motion.info = default;
            instant.projectileInfo.speed = 100;
            first.transitions = HitFollowUp(instant);
            instant.transitions = HitFollowUp(CreateAttack(AttackShape3D.Melee));
            int ownerHash = owner.Actor.Hash;
            GameManager.Data.GetResources(ownerHash).currentMp = 10;
            Assert.IsTrue(GameManager.Actions.Execute3D(owner, first, target.Actor, out _));
            while (_time < 1.5f) { Step(.02f); }
            Assert.AreEqual(3, _hits.Count);
            Assert.AreEqual(4, GameManager.Data.GetVitals(ownerHash).currentMp);
        }

        private static readonly (float step, bool early)[] s_WithinStep =
        {
            (.02f, true), (.02f, false), (.001f, true), (.001f, false)
        };

        [UnityTest]
        public IEnumerator ProjectileTiming_DeathCancelsOnlyShotsStillWaiting(
            [ValueSource(nameof(s_WithinStep))] (float step, bool early) test)
        {
            var owner = CreateActor(_room, "Shooter", Vector3.up * .1f, CharacterBelong.Ally);
            var enemy = CreateActor(_room, "Delayed shooter", new Vector3(0, .1f, 2.4f));
            var target = CreateActor(_room, "Target", new Vector3(0, .1f, 3.9f), CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);
            GameManager.Data.GetResources(enemy.Actor.Hash).currentHp = 1;
            AttackInfo hit = CreateProjectile(BulletMoveType.Straight);
            AttackInfo delayed = CreateProjectile(BulletMoveType.Straight);
            hit.projectileInfo.speed = delayed.projectileInfo.speed = 100;
            delayed.projectileInfo.appearDelay = .003f;
            delayed.projectileInfo.moveStartDelay = test.early ? .002f : .016f;
            Assert.IsTrue(GameManager.Actions.Execute3D(owner, hit, out _));
            Assert.IsTrue(GameManager.Actions.Execute3D(enemy, delayed, out _));
            GameManager.Actions.Execution.Tick(.25f);
            GameManager.Actions.Tick();
            Assert.AreEqual(2, GameManager.Projectiles3D.ActiveCount);
            for (float t = 0; t < .04f; t += test.step) { GameManager.Projectiles3D.SimulationTick(test.step); }
            Assert.IsTrue(_hits.Exists(e => e.attacker == owner.Actor.Hash && e.result.isKill));
            Assert.AreEqual(test.early, Hp(target) < k_InitialHp);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ProjectileTiming_ExpiredRecoveryCannotRespondToLaterDamage(
            [ValueSource(nameof(s_WithinStep))] (float step, bool early) test)
        {
            var enemy = CreateActor(_room, "Shooter", Vector3.up * .1f);
            var ally = CreateActor(_room, "Ally", new Vector3(0, .1f, 2.4f), CharacterBelong.Ally);
            var healer = CreateActor(_room, "Healer", new Vector3(3, .1f, 2.4f), CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo hit = CreateProjectile(BulletMoveType.Straight);
            hit.projectileInfo.speed = 100;
            Assert.IsTrue(GameManager.Actions.Execute3D(enemy, hit, out _));
            GameManager.Actions.Execution.Tick(.25f);
            GameManager.Actions.Tick();
            MagicDefinition heal = VisualTestMagic(null);
            heal.magicType = MagicType.Recover;
            heal.healAmount = 100;
            heal.bulletProfile.lifeTime = test.early ? .005f : .04f;
            Assert.IsTrue(GameManager.Projectiles3D.Spawn(_room, ally.Body.bounds.center, Vector3.forward,
                hit.attack3D, heal, default, VisualTestContext(healer), ally.Actor));
            for (float t = 0; t < .06f; t += test.step) { GameManager.Projectiles3D.SimulationTick(test.step); }
            Assert.AreEqual(1, _hits.Count);
            Assert.AreEqual(test.early ? k_InitialHp - _hits[0].result.totalDamage : k_InitialHp, Hp(ally));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        private static readonly string[] s_OvertakingCases = { "overtake", "delay", "tie" };

        [UnityTest]
        public IEnumerator ProjectileTiming_PiercingShotsCompeteAgainAfterEveryHit(
            [ValueSource(nameof(s_OvertakingCases))] string mode)
        {
            var first = CreateActor(_room, "First", new Vector3(0, .1f, mode == "tie" ? 0 : .96f), CharacterBelong.Ally);
            var second = CreateActor(_room, "Second", Vector3.up * .1f, CharacterBelong.Ally);
            var front = CreateActor(_room, "Front", new Vector3(0, .1f, 2.2f));
            var back = CreateActor(_room, "Back", new Vector3(0, .1f, 3.9f));
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo leading = CreateProjectile(BulletMoveType.Straight);
            AttackInfo trailing = CreateProjectile(BulletMoveType.Straight);
            leading.projectileInfo.speed = mode == "overtake" ? 60 : 100;
            leading.projectileInfo.moveStartDelay = mode == "delay" ? .015f : 0;
            trailing.projectileInfo.speed = 100;
            leading.projectileInfo.pierceCount = 1;
            trailing.projectileInfo.pierceCount = 1;
            Assert.IsTrue(GameManager.Actions.Execute3D(first, leading, out _));
            Assert.IsTrue(GameManager.Actions.Execute3D(second, trailing, out _));
            GameManager.Actions.Execution.Tick(.25f);
            GameManager.Actions.Tick();
            GameManager.Projectiles3D.SimulationTick(.05f);

            int a = first.Actor.Hash;
            int b = second.Actor.Hash;
            int[] order = mode == "tie" ? new[] { a, b, a, b }
                : mode == "delay" ? new[] { b, a, b, a } : new[] { a, b, b, a };
            CollectionAssert.AreEqual(order, _hits.ConvertAll(hit => hit.attacker));
            CollectionAssert.AreEqual(new[] { front.Actor.Hash, front.Actor.Hash, back.Actor.Hash, back.Actor.Hash },
                _hits.ConvertAll(hit => hit.defender));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [NoAutoStaticsCleanup]
        private static readonly (float step, string guard)[] s_ShotGuardCases =
        {
            (.02f, "manual"), (.03f, "manual"), (.04f, "manual"), (.05f, "manual"),
            (.02f, "just"), (.02f, "point"), (.02f, "back")
        };

        [UnityTest]
        public IEnumerator ProjectileTiming_DirectGuardUsesIncomingHeading(
            [ValueSource(nameof(s_ShotGuardCases))] (float step, string guard) test)
        {
            var owner = CreateActor(_room, "Archer", Vector3.up * .1f, CharacterBelong.Ally);
            var target = CreateActor(_room, "Shield", new Vector3(.3f, .1f, 3.5f));
            if (test.guard != "back") { target.transform.rotation = Quaternion.LookRotation(Vector3.back); }
            yield return null;
            SynchronizeWorld(_room);
            int hash = target.Actor.Hash;
            var stats = GameManager.Data.GetCombatStats(hash);
            stats.guardStats = new GuardStats { guardDirection = GuardDirection.Front,
                horizontalGuardAngle3D = 90, slashCut = 1 };
            GameManager.Data.SetCombatStats(hash, stats);
            if (test.guard == "point")
            {
                AttackInfo counter = CreateAttack(AttackShape3D.Melee);
                counter.motion.info.preMotionDuration = 1;
                counter.actionEffects = new[] { new ActionEffect { type = ActionEffectType.GuardPoint, duration = 1 } };
                Assert.IsTrue(GameManager.Actions.Execute3D(target, counter, out _));
            }
            else if (test.guard != "just") { target.GetComponent<DamageReceiver>().SetGuarding(true); }

            var attack = CreateProjectile(BulletMoveType.Straight);
            if (test.guard != "just") { attack.feature = AttackFeature.JustGuardImmune; }
            var poison = BuildUp(StatusEffectId.Poison, 80);
            poison.guardRule = StatusEffectGuardRule.Block;
            attack.statusEffects = new[] { poison };
            Assert.IsTrue(GameManager.Actions.Execute3D(owner, attack, out _));
            GameManager.Actions.Execution.Tick(.25f);
            GameManager.Actions.Tick();
            if (test.guard == "just") { target.GetComponent<DamageReceiver>().SetGuarding(true); }
            for (float t = 0; t < .45f; t += test.step) { GameManager.Projectiles3D.SimulationTick(test.step); }
            Assert.AreEqual(1, _hits.Count);
            GuardResult expected = test.guard == "just" ? GuardResult.JustGuard
                : test.guard == "back" ? GuardResult.NoGuard : GuardResult.Guarded;
            Assert.AreEqual(expected, _hits[0].result.guardResult);
            Assert.AreEqual(test.guard == "back" ? 80 : 0,
                GameManager.StatusEffects.Store.GetAccumulation(hash, StatusEffectId.Poison));
        }

#if UNITY_EDITOR
        private static AttackInfo HeavyCrossbowBolt() => UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(
            "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionHeavyBolt3D.asset");

        private static readonly float[] s_ShieldDistances = { 3.46f, 3.48f, 3.58f, 3.60f };

        [UnityTest]
        public IEnumerator ProjectileTiming_OffsetIronShieldGuardsAtEveryDistance(
            [ValueSource(nameof(s_ShieldDistances))] float z)
        {
            var owner = CreateActor(_room, "Archer", Vector3.up * .1f, CharacterBelong.Ally);
            var target = CreateActor(_room, "Shield", new Vector3(.3f, .1f, z));
            target.transform.rotation = Quaternion.Euler(0, 128, 0);
            yield return null;
            SynchronizeWorld(_room);
            var shield = UnityEditor.AssetDatabase.LoadAssetAtPath<EquipmentDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionIronShield3D.asset");
            GameManager.Equipment.Equip(target.Actor.Hash, shield);
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(target.Actor.Hash, true, out _));
            Assert.IsTrue(GameManager.Actions.Execute3D(owner, HeavyCrossbowBolt(), out _));
            while (_time < 1f) { Step(k_PhysicsStep); }
            Assert.AreEqual(1, _hits.Count);
            Assert.AreEqual(GuardResult.Guarded, _hits[0].result.guardResult);
            Assert.Less(_hits[0].result.totalDamage, 10);
        }

        private static readonly int[] s_DodgeStarts = { -1, 39, 40, 35 };

        [UnityTest]
        public IEnumerator ProjectileTiming_PiercingBoltSkipsInvincibleDodge(
            [ValueSource(nameof(s_DodgeStarts))] int dodgeStep)
        {
            CreateAttackFloor("Hall", 0);
            var owner = CreateActor(_room, "Archer", Vector3.up * .1f, CharacterBelong.Ally);
            var front = CreateActor(_room, "Front", new Vector3(0, .1f, 4));
            var second = CreateActor(_room, "Second", new Vector3(0, .1f, 5.05f));
            var third = CreateActor(_room, "Third", new Vector3(0, .1f, 7.1f));
            front.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return null;
            Settle(owner, front, second, third);
            int hash = front.Actor.Hash;
            var data = GameManager.Data;
            data.GetMoveParams(hash).dodgeDuration = .26f;
            data.GetMoveParams(hash).dodgeStaminaCost = 16;
            data.GetMoveParams(hash).dashSpeed = 9;
            data.GetResources(hash).currentStamina = 100;
            Assert.IsTrue(GameManager.Actions.Execute3D(owner, HeavyCrossbowBolt(), out _));
            for (int i = 0; i < 100; ++i)
            {
                if (i == dodgeStep)
                {
                    Vector2 direction = dodgeStep == 35 ? Vector2.down : Vector2.right;
                    Assert.IsTrue(GameManager.Actions.TryDodge(hash, direction, out _));
                }
                if (GameManager.Actions.Execution.TryGetMovement(hash, true, out Vector2 velocity)
                    && velocity.sqrMagnitude > .001f)
                {
                    yield return new WaitForFixedUpdate();
                    front.Motor.SimulateVelocityStep(new Vector3(velocity.x, 0, velocity.y), k_PhysicsStep);
                    SynchronizeWorld(_room);
                }
                Step(k_PhysicsStep);
            }
            Assert.AreEqual(dodgeStep < 0 ? 92 : 100, Hp(front));
            Assert.AreEqual(90, Hp(second));
            Assert.AreEqual(dodgeStep < 0 ? 100 : 90, Hp(third));
            Assert.AreEqual(2, _hits.Count);
            Assert.AreEqual(dodgeStep < 0 ? hash : second.Actor.Hash, _hits[0].defender);
        }
#endif
    }
}
