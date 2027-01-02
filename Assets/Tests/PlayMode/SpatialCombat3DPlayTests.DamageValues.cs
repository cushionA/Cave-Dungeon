using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        private static readonly (float multiplier, int defense, int expectedDamage)[] AuthoredDamageValues =
        {
            (1.5f, 12, 18),
            (1.8f, 10, 24),
            (2f, 12, 25),
        };

        [UnityTest]
        public IEnumerator NativeAttacks_UseAuthoredDamageMultiplier(
            [ValueSource(nameof(AuthoredDamageValues))] (float multiplier, int defense, int expectedDamage) authored)
        {
            CharacterActor3D attacker = CreateActor(_room, "Attacker", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D meleeTarget = CreateActor(_room, "Melee target", new Vector3(0f, 0.1f, 1.8f));
            CharacterActor3D projectileTarget = CreateActor(_room, "Projectile target", new Vector3(0f, 0.1f, 6f));
            meleeTarget.transform.rotation = Quaternion.LookRotation(Vector3.back);
            projectileTarget.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return null;
            SynchronizeWorld(_room);

            CombatStats attackerCombat = GameManager.Data.GetCombatStats(attacker.Actor.Hash);
            attackerCombat.attack = new ElementalStatus { slash = 20 };
            GameManager.Data.SetCombatStats(attacker.Actor.Hash, attackerCombat);
            CombatStats meleeTargetCombat = GameManager.Data.GetCombatStats(meleeTarget.Actor.Hash);
            meleeTargetCombat.defense = new ElementalStatus { slash = authored.defense };
            GameManager.Data.SetCombatStats(meleeTarget.Actor.Hash, meleeTargetCombat);
            CombatStats projectileTargetCombat = GameManager.Data.GetCombatStats(projectileTarget.Actor.Hash);
            projectileTargetCombat.defense = new ElementalStatus { slash = authored.defense };
            GameManager.Data.SetCombatStats(projectileTarget.Actor.Hash, projectileTargetCombat);

            AttackInfo melee = CreateAttack(AttackShape3D.Melee);
            melee.damageMultiplier = authored.multiplier;
            Assert.That(GameManager.Actions.Execute3D(attacker, melee, out long strike), Is.True);
            Step(0.25f);
            AssertSingleHit(attacker, meleeTarget, strike);
            Assert.That(_hits[0].result.totalDamage, Is.EqualTo(authored.expectedDamage), "Melee");
            Assert.That(_hits[0].result.hpLost, Is.EqualTo(authored.expectedDamage), "Melee HP");

            Step(0.4f);
            meleeTarget.gameObject.SetActive(false);
            SynchronizeWorld(_room);
            _hits.Clear();

            AttackInfo projectile = CreateProjectile(BulletMoveType.Straight);
            projectile.damageMultiplier = authored.multiplier;
            Assert.That(GameManager.Actions.Execute3D(attacker, projectile, out long shot), Is.True);
            Step(0.22f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            Assert.That(_hits, Is.Empty);
            AdvanceProjectileFlight(40);
            AssertSingleHit(attacker, projectileTarget, shot);
            Assert.That(_hits[0].result.totalDamage, Is.EqualTo(authored.expectedDamage), "Projectile");
            Assert.That(_hits[0].result.hpLost, Is.EqualTo(authored.expectedDamage), "Projectile HP");
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator SisterBlessing_IncreasesOffensiveMagicOnly()
        {
            GameManager.SisterProgression.RecordDefeat("first");
            GameManager.SisterProgression.AdvanceAtAltar();
            CharacterActor3D caster = CreateActor(_room, "Sister", Vector3.up * 0.1f, CharacterBelong.Ally, CharacterFeature.Companion);
            var companion = caster.gameObject.AddComponent<CompanionController3D>();
            var settings = new SerializedObject(companion);
            settings.FindProperty("persistentAiId").stringValue = "expedition.sister";
            settings.ApplyModifiedPropertiesWithoutUndo();
            CharacterActor3D enemy = CreateActor(_room, "Target", new Vector3(0, 0.1f, 5f));
            enemy.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return new WaitForFixedUpdate();
            companion.enabled = false;
            SynchronizeWorld(_room);
            CombatStats target = GameManager.Data.GetCombatStats(enemy.Actor.Hash);
            target.defense = default;
            GameManager.Data.SetCombatStats(enemy.Actor.Hash, target);
            foreach (AttackCategory category in new[] { AttackCategory.Ranged, AttackCategory.Magic })
            {
                _hits.Clear();
                GameManager.Data.GetResources(enemy.Actor.Hash).currentHp = k_InitialHp;
                AttackInfo shot = CreateProjectile(BulletMoveType.Straight);
                shot.category = category;
                shot.baseDamage = new ElementalStatus { fire = 20 };
                shot.damageMultiplier = 1f;
                Assert.IsTrue(GameManager.Actions.Execute3D(caster, shot, out long id));
                Step(0.22f);
                AdvanceProjectileFlight(40);
                AssertSingleHit(caster, enemy, id);
                Assert.AreEqual(category == AttackCategory.Magic ? 22 : 20, _hits[0].result.totalDamage);
                Step(0.4f);
            }
        }

        [UnityTest]
        public IEnumerator CombatBoundary_IronShieldCutsEachPhysicalChannelBeforeLethalDamage()
        {
            CharacterActor3D attacker = CreateActor(_room, "Striker", new Vector3(0f, 0.1f, 1.6f));
            CharacterActor3D defender = CreateActor(_room, "Guard", Vector3.up * 0.1f,
                CharacterBelong.Ally, CharacterFeature.Player);
            yield return null;
            SynchronizeWorld(_room);
            int hash = defender.Actor.Hash;
            EquipmentDefinition shield = AssetDatabase.LoadAssetAtPath<EquipmentDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionIronShield3D.asset");
            GameManager.Equipment.Equip(hash, shield);
            CombatStats stats = GameManager.Data.GetCombatStats(hash);
            stats.defense = default;
            GameManager.Data.SetCombatStats(hash, stats);
            GameManager.Data.GetResources(hash).currentHp = 12;
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(hash, true, out _));
            ElementalStatus attack = new ElementalStatus { slash = 10, strike = 10, pierce = 10 };
            DamageData hit = new DamageData
            {
                motionValue = 1f, attackElement = Element.Slash, guardDamage = 4, feature = AttackFeature.JustGuardImmune,
            };
            AttackContext.Capture(attacker.Actor, attack, 1f, CharacterBelong.Enemy, null).ApplyTo(ref hit, defender.Actor);
            DamageResult result = defender.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, attacker.transform.position);
            Assert.AreEqual(GuardResult.Guarded, result.guardResult);
            Assert.AreEqual(12, result.totalDamage);
            Assert.IsTrue(result.isKill);
        }

        private static readonly (string attack, string weapon, int expectedDamage)[] AuthoredBaseDamageCases =
        {
            ("MineCrossbow3D", "ExpeditionBowEquipment", 16),
            ("MineFlameCircle3D", "ExpeditionBowEquipment", 9),
            ("KnightSword3D", "ExpeditionSwordEquipment", 23),
        };

        [UnityTest]
        public IEnumerator NativeAttacks_UseOnlyAuthoredBaseChannelsAndKeepMatchingEquipmentModifiers(
            [ValueSource(nameof(AuthoredBaseDamageCases))] (string attack, string weapon, int expectedDamage) authored)
        {
            AttackInfo attack = AssetDatabase.LoadAssetAtPath<AttackInfo>(
                $"Assets/MyAsset/Data/PLACEHOLDER_{authored.attack}.asset");
            EquipmentDefinition weapon = AssetDatabase.LoadAssetAtPath<EquipmentDefinition>(
                $"Assets/MyAsset/Data/PLACEHOLDER_{authored.weapon}.asset");
            EquipmentDefinition core = AssetDatabase.LoadAssetAtPath<EquipmentDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionEmberCore.asset");
            Assert.That(attack, Is.Not.Null);
            Assert.That(weapon, Is.Not.Null);
            Assert.That(core, Is.Not.Null);

            bool isProjectile = attack.attack3D.shape == AttackShape3D.Projectile;
            CreateAttackFloor("Shared attack floor", 0f);
            CharacterActor3D attacker = CreateActor(_room, "Attacker", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Target", new Vector3(0f, 0.1f, isProjectile ? 6f : 1.5f));
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return null;
            Settle(attacker, target);

            int owner = attacker.Actor.Hash;
            CharacterBaseStats basis = GameManager.Data.GetBaseStats(owner);
            basis.combat.attack = new ElementalStatus { slash = 20, pierce = 4, fire = 3 };
            GameManager.Data.SetBaseStats(owner, basis);
            GameManager.Equipment.Equip(owner, weapon);
            GameManager.Equipment.Equip(owner, core);
            ElementalStatus derived = GameManager.Data.GetCombatStats(owner).attack;
            Assert.That(derived.slash, Is.EqualTo(20));
            Assert.That(derived.pierce, Is.EqualTo(authored.weapon == "ExpeditionBowEquipment" ? 16 : 4));
            Assert.That(derived.fire, Is.EqualTo(9));
            CombatStats targetCombat = GameManager.Data.GetCombatStats(target.Actor.Hash);
            targetCombat.defense = new ElementalStatus { slash = 12, pierce = 4, fire = 6 };
            GameManager.Data.SetCombatStats(target.Actor.Hash, targetCombat);

            Assert.That(GameManager.Actions.Execute3D(attacker, attack, out long instanceId), Is.True);
            if (isProjectile)
            {
                for (int step = 0; step < 70 && GameManager.Projectiles3D.ActiveCount == 0; step++)
                {
                    Step(k_PhysicsStep);
                }
                Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
                Assert.That(_hits, Is.Empty);
                GameManager.Equipment.Unequip(owner, EquipSlot.Weapon);
                Assert.That(GameManager.Data.GetCombatStats(owner).attack.pierce, Is.EqualTo(4));
                AdvanceProjectileFlight(40);
            }
            else
            {
                for (int step = 0; step < 70 && _hits.Count == 0; step++) { Step(k_PhysicsStep); }
            }

            AssertSingleHit(attacker, target, instanceId);
            Assert.That(_hits[0].result.totalDamage, Is.EqualTo(authored.expectedDamage), authored.attack);
        }

        private static readonly (AttackEquipmentSource source, bool enabled, bool zeroBase, bool projectile, int damage)[] SlotDamageCases =
        {
            (AttackEquipmentSource.Weapon, true, false, false, 17),
            (AttackEquipmentSource.Shield, true, false, true, 43),
            (AttackEquipmentSource.None, true, false, true, 7),
            (AttackEquipmentSource.Shield, true, true, true, 46),
            (AttackEquipmentSource.Shield, false, false, true, 52),
        };

        [UnityTest]
        public IEnumerator NativeAttacks_UseOptedInEquipmentDamageSourceAtRelease(
            [ValueSource(nameof(SlotDamageCases))] (AttackEquipmentSource source, bool enabled, bool zeroBase, bool projectile, int damage) test)
        {
            string asset = test.projectile ? "MineCrossbow3D" : "KnightSword3D";
            AttackInfo original = AssetDatabase.LoadAssetAtPath<AttackInfo>($"Assets/MyAsset/Data/PLACEHOLDER_{asset}.asset");
            Assert.IsNotNull(original);
            AttackInfo attack = Object.Instantiate(original);
            _assets.Add(attack);
            attack.useEquipmentDamageSource = test.enabled;
            attack.equipmentSource = test.source;
            attack.baseDamage = test.zeroBase ? default : new ElementalStatus { pierce = 10 };
            attack.damageMultiplier = 1f;
            CreateAttackFloor("Attack floor", 0f);
            CharacterActor3D attacker = CreateActor(_room, "Attacker", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D target = CreateActor(_room, "Target", new Vector3(0f, 0.1f, test.projectile ? 6f : 1.5f));
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return null;
            Settle(attacker, target);

            int owner = attacker.Actor.Hash;
            int victim = target.Actor.Hash;
            CharacterBaseStats basis = GameManager.Data.GetBaseStats(owner);
            basis.combat.attack = new ElementalStatus { pierce = 3 };
            GameManager.Data.SetBaseStats(owner, basis);
            GameManager.Equipment.Equip(owner, new SlotDamageEquipment(EquipSlot.Weapon,
                new EquipmentStatModifiers { attackBonus = new ElementalStatus { pierce = 10 },
                    attributes = new StatModifier { dex = 50 } }));
            GameManager.Equipment.Equip(owner, new SlotDamageEquipment(EquipSlot.Shield,
                new EquipmentStatModifiers { attackBonus = new ElementalStatus { pierce = 20 }, dexterityScaling = 2f }));
            GameManager.Equipment.Equip(owner, new SlotDamageEquipment(EquipSlot.Core,
                new EquipmentStatModifiers { attackBonus = new ElementalStatus { pierce = 5 } }));
            Assert.That(GameManager.Data.GetCombatStats(owner).attack.pierce, Is.EqualTo(58));
            CombatStats victimCombat = GameManager.Data.GetCombatStats(victim);
            victimCombat.defense = new ElementalStatus { pierce = 10 };
            GameManager.Data.SetCombatStats(victim, victimCombat);

            Assert.IsTrue(GameManager.Actions.Execute3D(attacker, attack, out long instanceId));
            if (test.projectile)
            {
                for (int step = 0; step < 70 && GameManager.Projectiles3D.ActiveCount == 0; step++) { Step(k_PhysicsStep); }
                Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
                Assert.That(_hits, Is.Empty);
                GameManager.Equipment.Unequip(owner, EquipSlot.Shield);
                victimCombat = GameManager.Data.GetCombatStats(victim);
                victimCombat.defense.pierce = 15;
                GameManager.Data.SetCombatStats(victim, victimCombat);
                AdvanceProjectileFlight(40);
            }
            else
            {
                for (int step = 0; step < 70 && _hits.Count == 0; step++) { Step(k_PhysicsStep); }
            }
            AssertSingleHit(attacker, target, instanceId);
            Assert.That(_hits[0].result.totalDamage, Is.EqualTo(test.damage));
            Assert.That(Hp(target), Is.EqualTo(k_InitialHp - test.damage));
        }

        private sealed class SlotDamageEquipment : IEquippable, IEquipmentStatsProvider
        {
            public EquipSlot Slot { get; }
            public int Weight => 0;
            public AbilityFlag GrantedFlags => AbilityFlag.None;
            public StatusEffectApplicationData[] OnHitEffects => System.Array.Empty<StatusEffectApplicationData>();
            public EquipmentStatModifiers StatModifiers { get; }

            public SlotDamageEquipment(EquipSlot slot, EquipmentStatModifiers modifiers)
            {
                Slot = slot;
                StatModifiers = modifiers;
            }

            public void OnEquip(int ownerHash) { }
            public void OnUnequip(int ownerHash) { }
        }
#endif
    }
}
