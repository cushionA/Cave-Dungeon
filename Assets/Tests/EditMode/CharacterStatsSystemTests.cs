using System;
using Game.Core;
using NUnit.Framework;
using R3;

namespace Game.Tests.EditMode
{
    public class CharacterStatsSystemTests
    {
        private sealed class World : IEquipmentWorld
        {
            public EquipmentActorState Actor;
            public bool TryGetActor(int hash, out EquipmentActorState actor) { actor = Actor; return hash == 1; }
            public void CommitActor(int hash, in EquipmentActorState actor) { Actor = actor; }
        }

        private sealed class Item : IEquippable, IEquipmentStatsProvider
        {
            private readonly int _end;

            public Item(int end = 0) => _end = end;

            public EquipSlot Slot => EquipSlot.Core;
            public int Weight => 2;
            public AbilityFlag GrantedFlags => AbilityFlag.GlideFloat;
            public StatusEffectApplicationData[] OnHitEffects => Array.Empty<StatusEffectApplicationData>();
            public EquipmentStatModifiers StatModifiers => new EquipmentStatModifiers
            {
                attributes = new StatModifier { end = _end },
                bonusHp = 100, attackBonus = new ElementalStatus { slash = 10 },
            };
            public void OnEquip(int hash) { }
            public void OnUnequip(int hash) { }
        }

        private static World CreateWorld()
        {
            return new World
            {
                Actor = new EquipmentActorState
                {
                    basis = new CharacterBaseStats
                    {
                        maxHp = 100, maxMp = 30, maxStamina = 80f,
                        combat = new CombatStats { attack = new ElementalStatus { slash = 20 } },
                    },
                    growth = new CharacterGrowth { level = 1 },
                    vitals = new CharacterVitals { currentHp = 80, maxHp = 100, currentMp = 17.5f, maxMp = 30 },
                },
            };
        }

        [Test]
        public void CharacterStats_GrowthUpdate_ReusesEquipmentInputsWithoutIntermediateClamp()
        {
            World world = CreateWorld();
            using EquipmentStore equipment = new EquipmentStore(world: world);
            equipment.Register(1);
            equipment.Equip(1, new Item());
            world.Actor.vitals.currentHp = 150;
            CharacterGrowth growth = new CharacterGrowth { level = 2, allocatedStats = new StatModifier { vit = 1 } };
            Assert.IsTrue(equipment.Stats.ApplyGrowth(1, growth));
            Assert.IsTrue(equipment.Stats.Recalculate(1));

            Assert.AreEqual(210, world.Actor.vitals.maxHp);
            Assert.AreEqual(150, world.Actor.vitals.currentHp);
            Assert.AreEqual(17.5f, world.Actor.vitals.currentMp);
            Assert.AreEqual(2, world.Actor.growth.level);
            Assert.AreEqual(30, world.Actor.combat.attack.slash);
            equipment.Unequip(1, EquipSlot.Core);
            Assert.AreEqual(110, world.Actor.vitals.maxHp);
            Assert.AreEqual(110, world.Actor.vitals.currentHp);
            Assert.AreEqual(20, world.Actor.combat.attack.slash);
        }

        [Test]
        public void CharacterStats_PermanentAbility_StaysAfterEquipmentRemovalAndNotifiesCommittedValues()
        {
            World world = CreateWorld();
            using GameEvents events = new GameEvents();
            using EquipmentStore equipment = new EquipmentStore(events, world);
            equipment.Register(1);
            equipment.Equip(1, new Item());
            int notifications = 0;
            using IDisposable subscription = events.OnCharacterStatsChanged.Subscribe(owner =>
            {
                Assert.AreEqual(1, owner);
                Assert.AreEqual(AbilityFlag.GlideFloat, world.Actor.publishedFlags);
                Assert.AreEqual(notifications == 0 ? 30 : 20, world.Actor.combat.attack.slash);
                notifications++;
            });

            Assert.IsTrue(equipment.Stats.GrantAbilityFlags(1, AbilityFlag.GlideFloat));
            equipment.Unequip(1, EquipSlot.Core);

            Assert.AreEqual(AbilityFlag.GlideFloat, world.Actor.intrinsicFlags);
            Assert.AreEqual(AbilityFlag.GlideFloat, world.Actor.publishedFlags);
            Assert.AreEqual(2, notifications);
            IReadOnlyEquipmentHolder view = equipment.GetHolder(1);
            Assert.IsFalse(view.HasCore);
            Assert.AreEqual(0, view.GetTotalWeight());
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void CharacterStats_UnusableEndCoefficients_PreserveLegacyStamina(float coefficient)
        {
            CharacterBaseStats basis = new CharacterBaseStats
            {
                maxStamina = 80f, staminaRecoveryRate = 7f, staminaRecoveryDelay = 0.75f,
                maxStaminaPerEnd = coefficient, staminaRecoveryRatePerEnd = coefficient,
                attributes = new StatModifier { end = 20 },
            };
            CharacterGrowth growth = new CharacterGrowth { allocatedStats = new StatModifier { end = 3 } };
            CharacterVitals current = new CharacterVitals { currentStamina = 35f };
            EquipmentStatModifiers core = new EquipmentStatModifiers
            {
                attributes = new StatModifier { end = -4 }, bonusStamina = 6f,
            };

            CharacterVitals registered = CharacterStatCalculator.CreateVitals(basis, growth);
            AssertStamina(registered, 80f, 7f, 80f);
            AssertStamina(CharacterStatCalculator.RecalculateVitals(basis, growth, current), 80f, 7f, 35f);
            AssertStamina(CharacterStatCalculator.CalculateDerived(basis, growth, current, default, default, core).vitals,
                86f, 7f, 35f);
        }

        [TestCase(-30, 24f)]
        [TestCase(-50, 0f)]
        public void CharacterStats_EquipmentEndPenaltyAndRemoval_ClampCurrentWithoutRefill(int penalty, float penalizedMax)
        {
            World world = CreateWorld();
            world.Actor.basis.maxStaminaPerEnd = 2f;
            world.Actor.basis.staminaRecoveryRate = 7f;
            world.Actor.basis.staminaRecoveryRatePerEnd = 3f;
            world.Actor.basis.staminaRecoveryDelay = 0.75f;
            world.Actor.vitals.currentStamina = 70f;
            using EquipmentStore equipment = new EquipmentStore(world: world);
            equipment.Register(1);
            Assert.IsTrue(equipment.Stats.ApplyGrowth(1,
                new CharacterGrowth { allocatedStats = new StatModifier { end = 2 } }));
            AssertStamina(world.Actor.vitals, 84f, 13f, 70f);

            equipment.Equip(1, new Item(penalty));
            AssertStamina(world.Actor.vitals, penalizedMax, 0f, penalizedMax);

            equipment.Equip(1, new Item(8));
            AssertStamina(world.Actor.vitals, 100f, 37f, penalizedMax);

            world.Actor.vitals.currentStamina = 98f;
            equipment.Unequip(1, EquipSlot.Core);
            AssertStamina(world.Actor.vitals, 84f, 13f, 84f);
            Assert.IsTrue(equipment.Stats.Recalculate(1));
            AssertStamina(world.Actor.vitals, 84f, 13f, 84f);
        }

        private static void AssertStamina(in CharacterVitals actual, float max, float rate, float current)
        {
            Assert.AreEqual(max, actual.maxStamina);
            Assert.AreEqual(rate, actual.staminaRecoveryRate);
            Assert.AreEqual(current, actual.currentStamina);
            Assert.AreEqual(0.75f, actual.staminaRecoveryDelay);
        }
    }
}
