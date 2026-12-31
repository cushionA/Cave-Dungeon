using System.Collections;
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
#if UNITY_EDITOR
        public enum ShieldContact { Open, Back, Unguardable, Break, Guard, Just, Point, Block, OpenBlock }

        private static IEnumerable ShieldContactCases()
        {
            foreach (ShieldContact contact in System.Enum.GetValues(typeof(ShieldContact)))
            {
                yield return (contact, false);
                yield return (contact, true);
            }
        }

        [UnityTest]
        public IEnumerator Buildup_SeparatedHitsFallShortAndReusedTargetStartsClean()
        {
            CharacterActor3D source = CreateActor(_room, "Source", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D enemy = CreateActor(_room, "Target", Vector3.forward * 2f);
            yield return null;
            StatusEffectInfo poison = new() { effect = StatusEffectId.Poison, accumulateValue = 50f, duration = 5f };
            bool Strike() => GameManager.StatusEffects.Accumulate(enemy.Actor.Hash, poison, 0f, source.Actor.Hash);
            Assert.IsFalse(Strike());
            Step(5f);
            Assert.IsFalse(Strike());
            Assert.AreEqual(90f, GameManager.StatusEffects.Store.GetAccumulation(enemy.Actor.Hash, poison.effect));
            ActorRef old = enemy.Actor;
            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            Assert.AreNotEqual(old, enemy.Actor);
            Assert.IsFalse(Strike());
            Step(0.2f);
            Assert.IsTrue(Strike());
        }

        [UnityTest]
        public IEnumerator CombatBoundary_ShieldOnlyReducesBuildupOnSuccessfulDefense(
            [ValueSource(nameof(ShieldContactCases))] (ShieldContact contact, bool projectile) sample)
        {
            ShieldContact contact = sample.contact;
            CharacterActor3D source = CreateActor(_room, "Striker", Vector3.up * 0.1f, CharacterBelong.Enemy);
            CharacterActor3D target = CreateActor(_room, "Guard", new Vector3(0f, 0.1f, sample.projectile ? 3f : 1.5f),
                CharacterBelong.Ally, CharacterFeature.Player);
            if (contact != ShieldContact.Back) { target.transform.rotation = Quaternion.LookRotation(Vector3.back); }
            yield return null;
            SynchronizeWorld(_room);
            int hash = target.Actor.Hash;
            GameManager.Equipment.Equip(hash, CreateEquipment(EquipSlot.Shield, new EquipmentStatModifiers
            {
                overridesGuard = true,
                guardStats = new GuardStats { guardDirection = GuardDirection.Front, statusCut = 0.5f },
            }, new[] { OnJustGuard(StatusEffectId.AttackUp, StatusEffectTarget.Source) }));
            AttackInfo attack = sample.projectile ? CreateProjectile(BulletMoveType.Straight) : CreateAttack(AttackShape3D.Melee);
            attack.equipmentSource = AttackEquipmentSource.None;
            attack.guardDamage = 15;
            attack.armorBreakValue = 4;
            attack.justGuardResistance = 50f;
            GameManager.Data.GetVitalLimits(source.Actor.Hash).maxArmor = 8f;
            GameManager.Data.GetResources(source.Actor.Hash).currentArmor = 8f;
            StatusEffectApplication poison = BuildUp(StatusEffectId.Poison, 80f);
            poison.guardRule = contact == ShieldContact.Block || contact == ShieldContact.OpenBlock
                ? StatusEffectGuardRule.Block : StatusEffectGuardRule.Ignore;
            attack.statusEffects = new[] { poison };
            if (contact != ShieldContact.Just) { attack.feature = AttackFeature.JustGuardImmune; }
            if (contact == ShieldContact.Unguardable) { attack.feature |= AttackFeature.Unguardable; }
            if (contact == ShieldContact.Break) { GameManager.Data.GetResources(hash).currentStamina = 1; }
            if (contact == ShieldContact.Point)
            {
                GameManager.Actions.SetActionEffects(hash, new[]
                {
                    new ActionEffect { type = ActionEffectType.GuardPoint, duration = 2f },
                });
            }
            else if (contact != ShieldContact.Open && contact != ShieldContact.OpenBlock && contact != ShieldContact.Just)
            {
                target.GetComponent<DamageReceiver>().SetGuarding(true);
            }
            Assert.IsTrue(GameManager.Actions.Execute3D(source, attack, target.Actor, out _));
            for (int i = 0; i < 48 && _hits.Count == 0; i++)
            {
                if (contact == ShieldContact.Just && i == (sample.projectile ? 19 : 9))
                {
                    target.GetComponent<DamageReceiver>().SetGuarding(true);
                }
                Step(0.02f);
            }
            Assert.AreEqual(1, _hits.Count);
            GuardResult expected = contact switch
            {
                ShieldContact.Guard or ShieldContact.Point or ShieldContact.Block => GuardResult.Guarded,
                ShieldContact.Just => GuardResult.JustGuard,
                ShieldContact.Break => GuardResult.GuardBreak,
                _ => GuardResult.NoGuard,
            };
            Assert.AreEqual(expected, _hits[0].result.guardResult);
            float sourceArmor = expected == GuardResult.JustGuard && !sample.projectile ? 6f : 8f;
            Assert.AreEqual(sourceArmor, GameManager.Data.GetResources(source.Actor.Hash).currentArmor);
            Assert.AreEqual(expected == GuardResult.JustGuard ? 1.25f : 1f, GameManager.Data.GetStatusEffects(hash).AttackMultiplier);
            bool guarded = expected == GuardResult.Guarded || expected == GuardResult.JustGuard;
            float amount = contact == ShieldContact.Block ? 0f : guarded ? 40f : 80f;
            Assert.AreEqual(amount, GameManager.StatusEffects.Store.GetAccumulation(hash, StatusEffectId.Poison));
        }

        private StatusEffectApplication OnJustGuard(StatusEffectId effect, StatusEffectTarget target)
        {
            StatusEffectApplication application = BuildUp(effect, 0f);
            application.definition.duration = 3f;
            application.definition.modifier = .25f;
            application.mode = StatusEffectApplicationMode.Immediate;
            application.guardRule = StatusEffectGuardRule.JustGuard;
            application.target = target;
            return application;
        }

        [UnityTest]
        public IEnumerator JustGuardCondition_UsesTheGuardingHandAndCoreAndExpires()
        {
            CharacterActor3D attacker = CreateActor(_room, "Enemy", Vector3.zero, CharacterBelong.Enemy);
            CharacterActor3D guard = CreateActor(_room, "Guard", Vector3.forward, CharacterBelong.Ally);
            yield return null;
            int owner = guard.Actor.Hash;
            EquipmentStatModifiers defense = new()
            {
                overridesGuard = true, guardStats = new GuardStats { guardDirection = GuardDirection.Both },
            };
            GameManager.Equipment.Equip(owner, CreateEquipment(EquipSlot.Shield, defense, new[]
            {
                OnJustGuard(StatusEffectId.AttackUp, StatusEffectTarget.Source),
                BuildUp(StatusEffectId.Burn, 100f),
            }));
            GameManager.Equipment.Equip(owner, CreateEquipment(EquipSlot.Weapon, defense, new[]
            {
                OnJustGuard(StatusEffectId.DefenseUp, StatusEffectTarget.Source),
            }));
            GameManager.Equipment.Equip(owner, CreateEquipment(EquipSlot.Core, onHit: new[]
            {
                OnJustGuard(StatusEffectId.Weakness, StatusEffectTarget.HitTarget),
            }));
            DamageReceiver receiver = guard.GetComponent<DamageReceiver>();
            DamageData hit = new() { motionValue = 1f, feature = AttackFeature.JustGuardImmune };
            AttackContext.Capture(attacker.Actor, new ElementalStatus { slash = 10 }, 1f, CharacterBelong.Enemy, null)
                .ApplyTo(ref hit, guard.Actor);
            receiver.SetGuarding(true);
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(hit, attacker.transform.position).guardResult);
            Assert.AreEqual(0, GameManager.Data.GetStatusEffects(owner).ActiveCount);
            Assert.AreEqual(0, GameManager.Data.GetStatusEffects(attacker.Actor.Hash).ActiveCount);

            hit.feature &= ~AttackFeature.JustGuardImmune;
            Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(hit, attacker.transform.position).guardResult);
            Assert.AreEqual(1.25f, GameManager.Data.GetStatusEffects(owner).AttackMultiplier);
            Assert.AreEqual(1f, GameManager.Data.GetStatusEffects(owner).DefenseMultiplier);
            Assert.AreEqual(1.25f, GameManager.Data.GetStatusEffects(attacker.Actor.Hash).DamageTakenMultiplier);
            Assert.IsTrue(GameManager.StatusEffects.Store.TryGetEffect(attacker.Actor.Hash, StatusEffectId.Weakness, out ActiveEffect debuff));
            Assert.AreEqual(owner, debuff.sourceHash);
            GameManager.StatusEffects.Tick(3f);
            Assert.AreEqual(0, GameManager.Data.GetStatusEffects(owner).ActiveCount);
            Assert.AreEqual(0, GameManager.Data.GetStatusEffects(attacker.Actor.Hash).ActiveCount);

            receiver.SetGuarding(false);
            Assert.IsTrue(GameManager.Equipment.Stats.SetGripMode(owner, GripMode.TwoHanded));
            receiver.SetGuarding(true);
            hit.isProjectile = true;
            Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveProjectileDamage3D(
                hit, attacker.transform.position, _room.GetPhysicsScene()).guardResult);
            Assert.AreEqual(1f, GameManager.Data.GetStatusEffects(owner).AttackMultiplier);
            Assert.AreEqual(1.25f, GameManager.Data.GetStatusEffects(owner).DefenseMultiplier);
            Assert.AreEqual(1.25f, GameManager.Data.GetStatusEffects(attacker.Actor.Hash).DamageTakenMultiplier);
        }

        [UnityTest]
        public IEnumerator JustGuardCondition_ExpiredShooterDoesNotLoseSelfBuffOrDebuffAReplacement()
        {
            CharacterActor3D shooter = CreateActor(_room, "Caster", Vector3.zero, CharacterBelong.Enemy);
            CharacterActor3D guard = CreateActor(_room, "Guard", Vector3.forward, CharacterBelong.Ally);
            yield return null;
            int owner = guard.Actor.Hash;
            GameManager.Equipment.Equip(owner, CreateEquipment(EquipSlot.Shield, new EquipmentStatModifiers
            {
                overridesGuard = true, guardStats = new GuardStats { guardDirection = GuardDirection.Both },
            }, new[]
            {
                OnJustGuard(StatusEffectId.Weakness, StatusEffectTarget.HitTarget),
                OnJustGuard(StatusEffectId.AttackUp, StatusEffectTarget.Source),
            }));
            DamageData hit = new() { motionValue = 1f, isProjectile = true };
            ActorRef firedBy = shooter.Actor;
            AttackContext.Capture(firedBy, new ElementalStatus { slash = 10 }, 1f, CharacterBelong.Enemy, null)
                .ApplyTo(ref hit, guard.Actor);
            shooter.gameObject.SetActive(false);
            shooter.gameObject.SetActive(true);
            yield return null;
            Assert.AreNotEqual(firedBy, shooter.Actor);
            DamageReceiver receiver = guard.GetComponent<DamageReceiver>();
            receiver.SetGuarding(true);
            DamageResult result = receiver.ReceiveProjectileDamage3D(hit, shooter.transform.position, _room.GetPhysicsScene());
            Assert.AreEqual(GuardResult.JustGuard, result.guardResult);
            Assert.AreEqual(1.25f, GameManager.Data.GetStatusEffects(owner).AttackMultiplier);
            Assert.AreEqual(0, GameManager.Data.GetStatusEffects(shooter.Actor.Hash).ActiveCount);
        }

        private static readonly float[] s_ShortLocks = { 0.01f, 0.02f, 0.04f };

        [UnityTest]
        public IEnumerator Status3D_ProjectileLockInterruptsOnlyActionsPresentAtImpact(
            [ValueSource(nameof(s_ShortLocks))] float duration)
        {
            CreateAttackFloor("Floor", 0f);
            CharacterActor3D knight = CreateActor(_room, "Knight", Vector3.up * 0.1f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D enemy = CreateActor(_room, "Archer", new Vector3(0f, 0.1f, 8f));
            yield return null;
            Settle(knight, enemy);
            Assert.IsTrue(knight.Motor.IsGrounded);
            AttackInfo circle = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(
                "Assets/MyAsset/Data/PLACEHOLDER_MineFlameCircle3D.asset");
            AttackInfo bow = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(
                "Assets/MyAsset/Data/PLACEHOLDER_MineCrossbow3D.asset");
            GameActionRuntime runtime = GameManager.Actions;
            int hash = knight.Actor.Hash;
            // スタン解除で上限まで回復した後の命中も、怯みによる中断を除外する。
            GameManager.Data.GetVitalLimits(hash).maxArmor = 20f;
            GameManager.Data.GetResources(hash).currentArmor = 20f;
            foreach (StatusEffectId effect in new[] { StatusEffectId.Silence, StatusEffectId.Freeze, StatusEffectId.Stun })
            {
                AttackInfo attack = effect == StatusEffectId.Silence ? circle : bow;
                Assert.IsTrue(runtime.Execute3D(knight, attack, out long windup), effect.ToString());
                Assert.IsTrue(runtime.Execution.TryGetInstance(windup, out ActionExecution action));
                Assert.AreEqual(AnimationPhase.Anticipation, action.phase);
                ApplyProjectile(effect);
                Assert.IsFalse(runtime.Execution.TryGetInstance(windup, out _));
                Assert.IsFalse(runtime.Execute3D(knight, attack, out _));
                Step(k_PhysicsStep);
                if (duration > k_PhysicsStep)
                {
                    Assert.IsTrue(GameManager.StatusEffects.Store.IsActive(hash, effect));
                    Assert.IsFalse(runtime.Execute3D(knight, attack, out _));
                    Step(k_PhysicsStep);
                }
                Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(hash, effect));
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                Assert.IsTrue(runtime.Execute3D(knight, attack, out long next));
                Assert.AreNotEqual(windup, next);
                Assert.IsTrue(runtime.Execution.Cancel(next, force: true));
            }
            Assert.IsTrue(runtime.Execute3D(knight, bow, out long shot));
            ApplyProjectile(StatusEffectId.Silence);
            Assert.IsTrue(runtime.Execution.TryGetInstance(shot, out _));
            Step(bow.GetMotion().preMotionDuration + 0.01f);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            ApplyProjectile(StatusEffectId.Stun);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);

            void ApplyProjectile(StatusEffectId effect)
            {
                StatusEffectApplicationData[] applications =
                {
                    new StatusEffectApplicationData
                    {
                        mode = StatusEffectApplicationMode.Immediate,
                        info = new StatusEffectInfo { effect = effect, duration = duration },
                    },
                };
                AttackContext context = AttackContext.Capture(enemy.Actor, default, 1f,
                    CharacterBelong.Enemy, null, applications);
                DamageData hit = new DamageData { motionValue = 1f, isProjectile = true };
                context.ApplyTo(ref hit, knight.Actor);
                DamageResult result = knight.GetComponent<DamageReceiver>().ReceiveProjectileDamage3D(
                    hit, enemy.transform.position, _room.GetPhysicsScene());
                Assert.AreEqual(effect, result.appliedEffect);
                Assert.AreEqual(HitReaction.None, result.hitReaction);
            }
        }

        [UnityTest]
        public IEnumerator Status3D_SilenceBlocksFlameCircleAndBoltUntilExpiry()
        {
            CreateAttackFloor("Floor", 0f);
            CharacterActor3D knight = CreateActor(_room, "Knight", Vector3.up * 0.1f, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D enemy = CreateActor(_room, "Enemy", new Vector3(0f, 0.1f, 6f));
            yield return null;
            Settle(knight, enemy);
            AttackInfo circle = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>("Assets/MyAsset/Data/PLACEHOLDER_MineFlameCircle3D.asset");
            AttackInfo bolt = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>("Assets/MyAsset/Data/PLACEHOLDER_Bolt3D.asset");
            Assert.AreEqual(AttackCategory.Magic, circle.category);
            Assert.AreEqual(AttackCategory.Magic, bolt.category);
            int owner = knight.Actor.Hash;
            float mana = GameManager.Data.GetVitals(owner).currentMp;
            ApplyMovementStatus(knight, StatusEffectId.Silence);
            Assert.IsFalse(GameManager.Actions.Execute3D(knight, bolt, enemy.Actor, out _));
            Assert.IsFalse(GameManager.Actions.Execute3D(knight, circle, out _));
            Assert.AreEqual(mana, GameManager.Data.GetVitals(owner).currentMp);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            Step(2f);
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(owner, StatusEffectId.Silence));
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, circle, out long id));
            Assert.AreEqual(mana - circle.mpCost, GameManager.Data.GetVitals(owner).currentMp);
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(id, out ActionExecution windup));
            Assert.AreEqual(AnimationPhase.Anticipation, windup.phase);
            ApplyMovementStatus(knight, StatusEffectId.Silence);
            Step(k_PhysicsStep);
            Assert.IsFalse(GameManager.Actions.Execution.TryGetInstance(id, out _));
            Assert.IsTrue(GameManager.StatusEffects.Remove(owner, StatusEffectId.Silence));
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, bolt, enemy.Actor, out _));
            Step(bolt.GetMotion().preMotionDuration + 0.01f);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator Status3D_SilenceAllowsCrossbowButFreezeAndStunInterruptIt()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Player);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo bow = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>("Assets/MyAsset/Data/PLACEHOLDER_MineCrossbow3D.asset");
            Assert.AreEqual(AttackCategory.Ranged, bow.category);
            ApplyMovementStatus(knight, StatusEffectId.Silence);
            foreach (StatusEffectId effect in new[] { StatusEffectId.Freeze, StatusEffectId.Stun })
            {
                Assert.IsTrue(GameManager.Actions.Execute3D(knight, bow, out long id));
                Assert.IsTrue(GameManager.Actions.Execution.IsResourceOccupied(knight.Actor.Hash, ActionResources.Hands));
                ApplyMovementStatus(knight, effect);
                Step(k_PhysicsStep);
                Assert.IsFalse(GameManager.Actions.Execution.TryGetInstance(id, out _));
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                Assert.IsFalse(GameManager.Actions.Execute3D(knight, bow, out _));
                Assert.IsTrue(GameManager.StatusEffects.Remove(knight.Actor.Hash, effect));
            }
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, bow, out _));
            Step(bow.GetMotion().preMotionDuration + 0.01f);
            Assert.IsTrue(GameManager.StatusEffects.Store.IsActive(knight.Actor.Hash, StatusEffectId.Silence));
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
        }
#endif

        [UnityTest]
        public IEnumerator Status3D_GuardBlocksOnlyTheConfiguredEffects()
        {
            CharacterActor3D target = CreateActor(_room, "Knight", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D source = CreateActor(_room, "Enemy", Vector3.forward * 2f);
            yield return null;
            SynchronizeWorld(_room);

            var applications = new[]
            {
                new StatusEffectApplicationData
                {
                    mode = StatusEffectApplicationMode.Immediate, guardRule = StatusEffectGuardRule.Block,
                    info = new StatusEffectInfo { effect = StatusEffectId.Poison, duration = 2f },
                },
                new StatusEffectApplicationData
                {
                    mode = StatusEffectApplicationMode.Immediate, guardRule = StatusEffectGuardRule.Ignore,
                    info = new StatusEffectInfo { effect = StatusEffectId.Burn, duration = 2f },
                },
            };
            AttackContext context = AttackContext.Capture(source.Actor,
                GameManager.Data.GetCombatStats(source.Actor.Hash).attack, 1f, CharacterBelong.Enemy, null, applications);
            DamageData hit = new DamageData { motionValue = 1f, feature = AttackFeature.JustGuardImmune };
            context.ApplyTo(ref hit, target.Actor);
            int hash = target.Actor.Hash;
            StatusEffectStore effects = GameManager.StatusEffects.Store;
            DamageReceiver receiver = target.GetComponent<DamageReceiver>();
            receiver.SetGuarding(true);
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(hit, source.transform.position).guardResult);
            Assert.IsFalse(effects.IsActive(hash, StatusEffectId.Poison));
            Assert.IsTrue(effects.IsActive(hash, StatusEffectId.Burn));
            Assert.IsTrue(GameManager.StatusEffects.Remove(hash, StatusEffectId.Burn));

            receiver.SetGuarding(false);
            Assert.AreEqual(GuardResult.NoGuard, receiver.ReceiveDamage3D(hit, source.transform.position).guardResult);
            Assert.IsTrue(effects.IsActive(hash, StatusEffectId.Poison));
            Assert.IsTrue(effects.IsActive(hash, StatusEffectId.Burn));
        }

        [UnityTest]
        public IEnumerator Status3D_PoisonCapsStacksExpiresAndRestartsWithoutOldTicks()
        {
            CharacterActor3D enemy = CreateActor(_room, "Enemy", Vector3.zero);
            yield return null;
            int hash = enemy.Actor.Hash;
            int hp = GameManager.Data.GetVitals(hash).currentHp;
            var poison = new StatusEffectInfo
            {
                effect = StatusEffectId.Poison, duration = 2f, tickInterval = 1f, tickDamage = 3f, maxStack = 2,
            };
            StatusEffectStore effects = GameManager.StatusEffects.Store;
            for (int i = 0; i < 3; i++) { Assert.IsTrue(GameManager.StatusEffects.Apply(hash, poison)); }
            Assert.IsTrue(effects.TryGetEffect(hash, poison.effect, out ActiveEffect first));
            Assert.AreEqual(2, first.stackCount);
            Step(0.5f);
            Assert.AreEqual(hp, GameManager.Data.GetVitals(hash).currentHp);
            Step(0.5f);
            Assert.AreEqual(hp - 6, GameManager.Data.GetVitals(hash).currentHp);
            Step(1f);
            Assert.AreEqual(hp - 12, GameManager.Data.GetVitals(hash).currentHp);
            Assert.IsFalse(effects.IsActive(hash, poison.effect));

            Assert.IsTrue(GameManager.StatusEffects.Apply(hash, poison));
            Assert.IsTrue(effects.TryGetEffect(hash, poison.effect, out ActiveEffect next));
            Assert.AreNotEqual(first.instanceId, next.instanceId);
            Assert.AreEqual(1, next.stackCount);
            Step(1f);
            Assert.AreEqual(hp - 15, GameManager.Data.GetVitals(hash).currentHp);
            Assert.IsTrue(GameManager.StatusEffects.Remove(hash, poison.effect));
            Step(1f);
            Assert.AreEqual(hp - 15, GameManager.Data.GetVitals(hash).currentHp);
        }

        private static readonly StatusEffectId[] s_PendingCombatEffects =
        {
            StatusEffectId.Paralyze, StatusEffectId.Blind, StatusEffectId.Curse, StatusEffectId.Confusion,
        };

        [UnityTest]
        public IEnumerator Status3D_PendingEffectsBecomeActiveWithoutChangingDirectMeleeThenExpire(
            [ValueSource(nameof(s_PendingCombatEffects))] StatusEffectId effect)
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D enemy = CreateActor(_room, "Enemy", Vector3.forward * 1.8f);
            yield return null;
            SynchronizeWorld(_room);
            AttackInfo melee = CreateAttack(AttackShape3D.Melee);
            int damage = StrikeWithStatus(knight, enemy, melee);
            ApplyMovementStatus(knight, effect, 0.5f);
            StatusEffectStore effects = GameManager.StatusEffects.Store;
            CharacterStatusEffects summary = effects.GetSummary(knight.Actor.Hash);
            Assert.IsTrue(summary.IsActive(effect));
            Assert.IsFalse(summary.BlocksActions);
            Assert.IsFalse(summary.BlocksCasting);
            Assert.AreEqual(1f, summary.MoveSpeedMultiplier);
            Assert.AreEqual(1f, summary.DefenseMultiplier);
            Assert.AreEqual(1f, summary.DamageTakenMultiplier);
            Assert.AreEqual(damage, StrikeWithStatus(knight, enemy, melee));
            Step(2f);
            Assert.IsFalse(effects.IsActive(knight.Actor.Hash, effect));
        }

        [UnityTest]
        public IEnumerator Melee3D_AuthoredTechniqueAndEquippedWeapon_BuildUpSeparateEffectsOnContact()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D enemy = CreateActor(_room, "Enemy", new Vector3(0f, 0.1f, 1.8f));
            yield return null;
            SynchronizeWorld(_room);

            StatusEffectApplication techniqueBurn = BuildUp(StatusEffectId.Burn, 60f);
            StatusEffectApplication weaponPoison = BuildUp(StatusEffectId.Poison, 65f);
            GameManager.Equipment.Equip(knight.Actor.Hash, CreateEquipment(EquipSlot.Weapon, onHit: new[] { weaponPoison }));
            AttackInfo independent = CreateAttack(AttackShape3D.Melee);
            independent.equipmentSource = AttackEquipmentSource.None;
            independent.statusEffects = new[] { techniqueBurn };
            AttackInfo weapon = CreateAttack(AttackShape3D.Melee);
            weapon.equipmentSource = AttackEquipmentSource.Weapon;
            weapon.statusEffects = new[] { techniqueBurn };

            StatusEffectStore effects = GameManager.StatusEffects.Store;
            int target = enemy.Actor.Hash;
            StrikeWithStatus(knight, enemy, independent);
            Assert.AreEqual(60f, effects.GetAccumulation(target, StatusEffectId.Burn));
            Assert.AreEqual(0f, effects.GetAccumulation(target, StatusEffectId.Poison));
            Assert.IsFalse(effects.IsActive(target, StatusEffectId.Burn));

            StrikeWithStatus(knight, enemy, weapon);
            Assert.IsTrue(effects.TryGetEffect(target, StatusEffectId.Burn, out ActiveEffect burn));
            Assert.AreEqual(knight.Actor, burn.sourceRef);
            Assert.AreEqual(enemy.Actor, burn.targetRef);
            Assert.AreEqual(0f, effects.GetAccumulation(target, StatusEffectId.Burn));
            Assert.AreEqual(65f, effects.GetAccumulation(target, StatusEffectId.Poison));
            Assert.IsFalse(effects.IsActive(target, StatusEffectId.Poison));

            StrikeWithStatus(knight, enemy, weapon);
            Assert.IsTrue(effects.TryGetEffect(target, StatusEffectId.Poison, out ActiveEffect poison));
            Assert.AreEqual(knight.Actor, poison.sourceRef);
            Assert.AreEqual(enemy.Actor, poison.targetRef);
            Assert.AreEqual(0f, effects.GetAccumulation(target, StatusEffectId.Poison));
        }

        [UnityTest]
        public IEnumerator Melee3D_RemovingTemporaryAttackUp_PreservesTheEquippedPassiveUntilUnequipped()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D enemy = CreateActor(_room, "Enemy", new Vector3(0f, 0.1f, 1.8f));
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateAttack(AttackShape3D.Melee);
            int knightHash = knight.Actor.Hash;
            int baseAttack = GameManager.Data.GetCombatStats(knightHash).attack.slash;
            int baseDamage = StrikeWithStatus(knight, enemy, attack);
            EquipmentDefinition passive = CreateEquipment(EquipSlot.Core, new EquipmentStatModifiers
            { attackBonus = new ElementalStatus { slash = 10 } });
            GameManager.Equipment.Equip(knightHash, passive);
            Assert.AreEqual(baseAttack + 10, GameManager.Data.GetCombatStats(knightHash).attack.slash);
            int equippedDamage = StrikeWithStatus(knight, enemy, attack);
            Assert.That(equippedDamage, Is.GreaterThan(baseDamage));

            Assert.IsTrue(GameManager.StatusEffects.Apply(knightHash,
                new StatusEffectInfo { effect = StatusEffectId.AttackUp, modifier = 0.5f, duration = 5f }, knightHash));
            Assert.That(StrikeWithStatus(knight, enemy, attack), Is.GreaterThan(equippedDamage));

            Assert.IsTrue(GameManager.StatusEffects.Remove(knightHash, StatusEffectId.AttackUp));
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(knightHash, StatusEffectId.AttackUp));
            Assert.AreSame(passive, GameManager.Equipment.GetHolder(knightHash).Core);
            Assert.AreEqual(baseAttack + 10, GameManager.Data.GetCombatStats(knightHash).attack.slash);
            Assert.AreEqual(equippedDamage, StrikeWithStatus(knight, enemy, attack));

            Assert.AreSame(passive, GameManager.Equipment.Unequip(knightHash, EquipSlot.Core));
            Assert.AreEqual(baseAttack, GameManager.Data.GetCombatStats(knightHash).attack.slash);
            Assert.AreEqual(baseDamage, StrikeWithStatus(knight, enemy, attack));
        }

        [UnityTest]
        public IEnumerator Melee3D_AuthoredMndThreshold_KeepsNativePoisonAndSlotRestoreInSync()
        {
            CharacterActor3D attacker = CreateActor(_room, "Poison attacker", new Vector3(0f, 0.1f, 0f));
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 0.1f, 1.8f),
                CharacterBelong.Ally, CharacterFeature.Player);
            knight.gameObject.SetActive(false);
            var definition = knight.Definition;
            definition.baseAttributes = new StatModifier { mnd = 5 };
            definition.statusResistance = 0.25f;
            definition.statusDefense.poison.threshold = 80f;
            typeof(Game.Core.CharacterInfo).GetField("statusThresholdBonusPerMnd")?.SetValue(definition, 0.5f);
            PlayerProgression3D growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            knight.gameObject.SetActive(true);
            yield return null;
            SynchronizeWorld(_room);

            int target = knight.Actor.Hash;
            AttackInfo attack = CreateAttack(AttackShape3D.Melee);
            attack.equipmentSource = AttackEquipmentSource.None;
            attack.statusEffects = new[] { BuildUp(StatusEffectId.Poison, 100f) };
            StatusEffectStore effects = GameManager.StatusEffects.Store;
            SaveManager saves = GameManager.Saves;
            Assert.IsNotNull(saves.Save(0));
            Assert.That(Threshold(), Is.EqualTo(100f));
            StrikeWithStatus(attacker, knight, attack);
            Assert.IsTrue(effects.IsActive(target, StatusEffectId.Poison));
            effects.ClearAll(target);

            Assert.IsTrue(growth.TryAwardExploration("mnd-poison-test", 100));
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Mnd));
            Assert.That(Threshold(), Is.EqualTo(140f));
            Assert.That(GameManager.Data.GetCombatStats(target).statusDefense.Resolve(StatusEffectId.Poison).accumulationReduction,
                Is.Zero);
            StrikeWithStatus(attacker, knight, attack);
            Assert.AreEqual(100f, effects.GetAccumulation(target, StatusEffectId.Poison));
            Assert.IsFalse(effects.IsActive(target, StatusEffectId.Poison));
            StrikeWithStatus(attacker, knight, attack);
            Assert.IsTrue(effects.IsActive(target, StatusEffectId.Poison));
            effects.ClearAll(target);

            EquipmentDefinition core = CreateEquipment(EquipSlot.Core, new EquipmentStatModifiers
            {
                attributes = new StatModifier { mnd = 1 },
                statusDefense = new StatusEffectDefenseProfile
                {
                    thresholdMultiplierBonus = 0.25f,
                    poison = new StatusEffectDefense { threshold = 10f },
                },
            });
            Assert.IsNull(GameManager.Equipment.Equip(target, core));
            Assert.That(Threshold(), Is.EqualTo(225f));
            Assert.AreSame(core, GameManager.Equipment.Unequip(target, EquipSlot.Core));
            Assert.That(Threshold(), Is.EqualTo(140f));
            Assert.IsNotNull(saves.Save(1));
            Assert.IsTrue(saves.Load(0));
            Assert.That(Threshold(), Is.EqualTo(100f));
            StrikeWithStatus(attacker, knight, attack);
            Assert.IsTrue(effects.IsActive(target, StatusEffectId.Poison));
            effects.ClearAll(target);
            Assert.IsTrue(saves.Load(1));
            Assert.That(Threshold(), Is.EqualTo(140f));
            StrikeWithStatus(attacker, knight, attack);
            Assert.That(effects.GetAccumulation(target, StatusEffectId.Poison), Is.EqualTo(100f));
            Assert.IsFalse(effects.IsActive(target, StatusEffectId.Poison));

            float Threshold() => GameManager.Data.GetCombatStats(target).statusDefense.Resolve(StatusEffectId.Poison).threshold;
        }

        private int StrikeWithStatus(CharacterActor3D source, CharacterActor3D target, AttackInfo attack)
        {
            int hitIndex = _hits.Count;
            Assert.That(GameManager.Actions.Execute3D(source, attack, out long instance), Is.True);
            Step(0.25f);
            Assert.That(_hits, Has.Count.EqualTo(hitIndex + 1));
            DamageResult hit = _hits[hitIndex].result;
            Assert.AreEqual(instance, hit.actionInstanceId);
            Assert.AreEqual(target.Actor, hit.defenderRef);
            Assert.That(hit.totalDamage, Is.Positive);
            Step(0.4f);
            return hit.totalDamage;
        }

        private StatusEffectApplication BuildUp(StatusEffectId effect, float amount)
        {
            var definition = ScriptableObject.CreateInstance<StatusEffectDefinition>();
            definition.effect = effect;
            _assets.Add(definition);
            return new StatusEffectApplication
            {
                definition = definition,
                mode = StatusEffectApplicationMode.Accumulate,
                accumulateValue = amount,
            };
        }

        private EquipmentDefinition CreateEquipment(EquipSlot slot, EquipmentStatModifiers modifiers = default,
            StatusEffectApplication[] onHit = null)
        {
            var definition = ScriptableObject.CreateInstance<EquipmentDefinition>();
            _assets.Add(definition);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(EquipmentDefinition).GetField("_slot", fields).SetValue(definition, slot);
            typeof(EquipmentDefinition).GetField("_statModifiers", fields).SetValue(definition, modifiers);
            if (onHit != null) { typeof(EquipmentDefinition).GetField("_onHitStatusEffects", fields).SetValue(definition, onHit); }
            return definition;
        }
    }
}
