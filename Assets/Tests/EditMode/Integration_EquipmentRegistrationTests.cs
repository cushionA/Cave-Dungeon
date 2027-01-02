using System;
using System.Runtime.CompilerServices;
using Game.Core;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class Integration_EquipmentRegistrationTests
    {
        private sealed class TestEquipment : IEquippable, IEquipmentStatsProvider
        {
            public EquipSlot Slot { get; set; } = EquipSlot.Core;
            public int Weight { get; set; } = 6;
            public AbilityFlag GrantedFlags => AbilityFlag.GlideFloat;
            public EquipmentStatModifiers StatModifiers { get; set; }
            public StatusEffectApplicationData[] OnHitEffects => Array.Empty<StatusEffectApplicationData>();
            public Action<int> EquipCallback { get; set; }
            public Action<int> UnequipCallback { get; set; }
            public void OnEquip(int ownerHash) => EquipCallback?.Invoke(ownerHash);
            public void OnUnequip(int ownerHash) => UnequipCallback?.Invoke(ownerHash);
        }

        private const int k_Owner = 11;

        private static CharacterRegistration Registration(AbilityFlag flags)
        {
            return new CharacterRegistration
            {
                baseStats = new CharacterBaseStats
                {
                    maxHp = 100, maxMp = 30, maxStamina = 50f,
                    abilityFlags = flags,
                    combat = new CombatStats { attack = new ElementalStatus { slash = 17 } },
                },
                growth = new CharacterGrowth { level = 1 },
                flags = CharacterFlags.Pack(CharacterBelong.Ally, CharacterFeature.Player, AbilityFlag.None),
            };
        }

        [Test]
        public void Unregister_FromEquipCallback_PreservesEveryRegistrationUntilExplicitRemoval()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            core.RegisterCharacter(k_Owner, Registration(AbilityFlag.DoubleJump));
            Assert.IsTrue(core.Actors.TryGet(k_Owner, out ActorRef actor));
            long action = BeginAction(core, actor);
            core.StatusEffects.Apply(k_Owner, new StatusEffectInfo
                { effect = StatusEffectId.AttackUp, duration = 10f, modifier = 0.5f });
            int removals = 0;
            using IDisposable subscription = core.Events.OnCharacterRemoved.Subscribe(_ => removals++);
            TestEquipment item = new TestEquipment { EquipCallback = core.UnregisterCharacter };

            Assert.Throws<InvalidOperationException>(() => core.Equipment.Equip(k_Owner, item));

            Assert.IsTrue(core.Actors.IsCurrent(actor));
            Assert.IsTrue(core.Spatial.TryGetSlot(actor, out _));
            Assert.IsTrue(core.Actions.TryGetInstance(action, out _));
            Assert.IsTrue(core.StatusEffects.Store.IsActive(k_Owner, StatusEffectId.AttackUp));
            Assert.AreSame(item, core.Equipment.GetHolder(k_Owner).Core);
            Assert.AreEqual(6f, core.Data.GetEquipmentStatus(k_Owner).totalWeight);
            Assert.AreEqual(AbilityFlag.DoubleJump | AbilityFlag.GlideFloat, core.Data.GetFlags(k_Owner).AbilityFlags);
            Assert.AreEqual(0, removals);
            core.UnregisterCharacter(k_Owner);
            Assert.AreEqual(1, removals);
            core.RegisterCharacter(k_Owner, Registration(AbilityFlag.None));
            Assert.IsFalse(core.Actors.IsCurrent(actor));
            Assert.IsFalse(core.Equipment.GetHolder(k_Owner).HasCore);
        }

        [Test]
        public void Unregister_UnequipThrows_FinishesRemovalBeforeRethrowAndAllowsReuse()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            core.RegisterCharacter(k_Owner, Registration(AbilityFlag.DoubleJump));
            Assert.IsTrue(core.Actors.TryGet(k_Owner, out ActorRef actor));
            long action = BeginAction(core, actor);
            core.StatusEffects.Apply(k_Owner, new StatusEffectInfo
                { effect = StatusEffectId.AttackUp, duration = 10f, modifier = 0.5f });
            FormatException failure = new FormatException();
            core.Equipment.Equip(k_Owner, new TestEquipment { Slot = EquipSlot.Weapon, UnequipCallback = _ => throw failure });
            int remainingRemoved = 0;
            core.Equipment.Equip(k_Owner, new TestEquipment { UnequipCallback = _ => remainingRemoved++ });
            int removals = 0;
            bool rowGone = false;
            using IDisposable subscription = core.Events.OnCharacterRemoved.Subscribe(hash =>
            {
                rowGone = !core.Data.TryGetValue(hash, out _);
                removals++;
            });

            Assert.AreSame(failure, Assert.Throws<FormatException>(() => core.UnregisterCharacter(k_Owner)));
            Assert.AreEqual(1, remainingRemoved);
            Assert.AreEqual(1, removals);
            Assert.IsTrue(rowGone);
            Assert.IsFalse(core.Actors.IsCurrent(actor));
            Assert.IsFalse(core.Spatial.TryGetSlot(actor, out _));
            Assert.IsFalse(core.Actions.TryGetInstance(action, out _));
            Assert.IsFalse(core.StatusEffects.Store.IsActive(k_Owner, StatusEffectId.AttackUp));
            core.RegisterCharacter(k_Owner, Registration(AbilityFlag.None));
            Assert.IsTrue(core.Actors.TryGet(k_Owner, out ActorRef current));
            Assert.AreNotEqual(actor, current);
            Assert.AreEqual(0f, core.Data.GetEquipmentStatus(k_Owner).totalWeight);
            Assert.IsFalse(core.Equipment.GetHolder(k_Owner).HasCore);
        }

        private static long BeginAction(GameManagerCore core, ActorRef actor)
        {
            int id = core.Actions.RegisterDefinition(new ActionDefinitionData
            {
                activeDuration = 1f, cancelAfter = 0f, cancelPoint = -1f,
                endMode = ActionEndMode.Timed, actState = ActState.Attacking, resources = ActionResources.Hands,
            });
            Assert.IsTrue(core.Actions.TryStart(new ActionRequest { ownerHash = actor.Hash, ownerRef = actor, definitionId = id },
                out long instance));
            return instance;
        }

        [TestCase(5, 0, 0f, 100, 105)]
        [TestCase(5, 0, 1f, 100, 105)]
        [TestCase(3, 2, 1f, 100, 105)]
        [TestCase(3, 2, 1f, -100, -105)]
        [TestCase(3, 2, 1f, -31, -32)]
        [TestCase(3, 2, 1f, 31, 32)]
        public void AttackScaling_DerivedActivationAndAuthoredBaseUseSameTruncation(int str, int dex,
            float dexterityScaling, int bonus, int expected)
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(1);
            CharacterRegistration registration = Registration(AbilityFlag.None);
            registration.baseStats.combat.attack.slash = 200;
            registration.baseStats.attributes = new StatModifier { str = str, dex = dex };
            core.RegisterCharacter(k_Owner, registration);
            ElementalStatus channels = new ElementalStatus { slash = bonus };
            core.Equipment.Equip(k_Owner, new TestEquipment
            {
                Slot = EquipSlot.Weapon,
                StatModifiers = new EquipmentStatModifiers
                {
                    attackBonus = channels, strengthScaling = 1f, dexterityScaling = dexterityScaling,
                },
            });
            StatModifier attributes = core.Data.GetAttributes(k_Owner);
            AttackAttributeScaling skill = new AttackAttributeScaling { strength = 1f, dexterity = dexterityScaling };
            Assert.AreEqual(200 + expected, core.Data.GetCombatStats(k_Owner).attack.slash);
            core.Equipment.CaptureAttackBonuses(k_Owner, AttackEquipmentSource.Weapon, attributes, GripMode.OneHanded,
                out ElementalStatus weapon, out _);
            Assert.AreEqual(expected, weapon.slash);
            Assert.AreEqual(expected, skill.Apply(channels, attributes).slash);

            Assert.IsTrue(core.Stats.SetGripMode(k_Owner, GripMode.TwoHanded));
            int twoHanded = (int)(bonus * (100d + str * 3 / 2 + dexterityScaling * dex) / 100d);
            Assert.AreEqual(200 + twoHanded, core.Data.GetCombatStats(k_Owner).attack.slash);
            core.Equipment.CaptureAttackBonuses(k_Owner, AttackEquipmentSource.Weapon, attributes, GripMode.TwoHanded,
                out weapon, out _);
            Assert.AreEqual(twoHanded, weapon.slash);
            Assert.AreEqual(expected, skill.Apply(channels, core.Data.GetAttributes(k_Owner)).slash);
        }

        [Test]
        public void LargeStats_RegistrationGrowthAndMultipleSlots_SaturateAfterCancellation()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(1);
            CharacterRegistration registration = Registration(AbilityFlag.None);
            registration.baseStats.maxHp = int.MaxValue;
            registration.baseStats.maxMp = int.MaxValue;
            registration.baseStats.baseEquipmentWeightCapacity = 20f;
            registration.baseStats.attributes = All(int.MaxValue);
            registration.growth.allocatedStats = All(1);
            core.RegisterCharacter(k_Owner, registration);
            Assert.AreEqual(int.MaxValue, core.Data.GetVitals(k_Owner).currentHp);
            Assert.AreEqual((float)int.MaxValue, core.Data.GetVitals(k_Owner).currentMp);
            Assert.AreEqual(All(int.MaxValue), core.Data.GetAttributes(k_Owner));
            core.Data.GetResources(k_Owner).currentHp = 0;
            Equip(EquipSlot.Weapon, int.MaxValue);
            Equip(EquipSlot.Shield, 1);
            Assert.AreEqual(All(int.MaxValue), core.Data.GetEquipmentStatus(k_Owner).attributeModifiers);
            Assert.AreEqual(All(int.MaxValue), core.Data.GetAttributes(k_Owner));
            Assert.AreEqual(int.MaxValue, core.Data.GetVitals(k_Owner).maxHp);
            Assert.AreEqual(int.MaxValue, core.Data.GetVitals(k_Owner).maxMp);
            Assert.AreEqual(0, core.Data.GetVitals(k_Owner).currentHp);
            Assert.AreEqual(int.MaxValue, core.Equipment.GetHolder(k_Owner).GetTotalWeight());
            Assert.Greater(core.Data.GetEquipmentStatus(k_Owner).weightRatio, 1f);

            Equip(EquipSlot.Core, -int.MaxValue);
            Assert.AreEqual(All(1), core.Data.GetEquipmentStatus(k_Owner).attributeModifiers);
            Assert.AreEqual(1, core.Equipment.GetHolder(k_Owner).GetTotalWeight());
            Equip(EquipSlot.Shield, -2);
            Assert.AreEqual(All(int.MaxValue - 1), core.Data.GetAttributes(k_Owner));
            Assert.AreEqual(int.MaxValue - 10, core.Data.GetVitals(k_Owner).maxHp);
            Assert.AreEqual(0, core.Data.GetVitals(k_Owner).currentHp);

            static StatModifier All(int value) => new StatModifier
                { str = value, dex = value, intel = value, vit = value, mnd = value, end = value };
            void Equip(EquipSlot slot, int value) => core.Equipment.Equip(k_Owner, new TestEquipment
            {
                Slot = slot, Weight = value, StatModifiers = new EquipmentStatModifiers { attributes = All(value) },
            });
        }

        [Test]
        public void EquipmentRegistration_RegistrationNotification_SeesIntrinsicFlagsAndEmptyEquipment()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            int notifications = 0;
            using IDisposable subscription = core.Events.OnCharacterRegistered.Subscribe(owner =>
            {
                Assert.AreEqual(AbilityFlag.DoubleJump, core.Data.GetFlags(owner).AbilityFlags);
                Assert.AreEqual(AbilityFlag.None, core.Data.GetEquipmentStatus(owner).activeFlags);
                Assert.AreEqual(0f, core.Data.GetEquipmentStatus(owner).totalWeight);
                Assert.AreEqual(17, core.Data.GetCombatStats(owner).attack.slash);
                Assert.AreEqual(17, core.Data.GetActorCombatSummary(owner).AttackPower);
                Assert.AreEqual(100, core.Data.GetVitals(owner).currentHp);
                Assert.IsFalse(core.Equipment.GetHolder(owner).HasCore);
                notifications++;
            });
            core.RegisterCharacter(k_Owner, Registration(AbilityFlag.DoubleJump));
            Assert.AreEqual(1, notifications);
        }

        [Test]
        public void EquipmentRegistration_EquipAndGrantThenUnequip_PublishesSharedFlagsWithoutChangingCombatOrVitals()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            core.RegisterCharacter(k_Owner, Registration(AbilityFlag.DoubleJump));
            core.Data.GetResources(k_Owner).currentHp = 63;
            core.Equipment.Equip(k_Owner, new TestEquipment());
            Assert.AreEqual(AbilityFlag.DoubleJump | AbilityFlag.GlideFloat, core.Data.GetFlags(k_Owner).AbilityFlags);
            Assert.AreEqual(6f, core.Data.GetEquipmentStatus(k_Owner).totalWeight);
            core.Equipment.GrantAbilityFlags(k_Owner, AbilityFlag.GlideFloat);
            core.Equipment.Unequip(k_Owner, EquipSlot.Core);
            Assert.AreEqual(AbilityFlag.DoubleJump | AbilityFlag.GlideFloat, core.Data.GetBaseStats(k_Owner).abilityFlags);
            Assert.AreEqual(AbilityFlag.DoubleJump | AbilityFlag.GlideFloat, core.Data.GetFlags(k_Owner).AbilityFlags);
            Assert.AreEqual(AbilityFlag.None, core.Data.GetEquipmentStatus(k_Owner).activeFlags);
            Assert.AreEqual(0f, core.Data.GetEquipmentStatus(k_Owner).totalWeight);
            Assert.AreEqual(63, core.Data.GetVitals(k_Owner).currentHp);
            Assert.AreEqual(17, core.Data.GetCombatStats(k_Owner).attack.slash);
        }

        [Test]
        public void EquipmentRegistration_UnregisterAndReuseHash_DoesNotInheritOldEquipmentOrAcquiredFlags()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            core.RegisterCharacter(k_Owner, Registration(AbilityFlag.DoubleJump));
            core.Equipment.Equip(k_Owner, new TestEquipment());
            core.Equipment.GrantAbilityFlags(k_Owner, AbilityFlag.Swim);
            core.UnregisterCharacter(k_Owner);
            core.RegisterCharacter(k_Owner, Registration(AbilityFlag.None));
            Assert.AreEqual(AbilityFlag.None, core.Data.GetFlags(k_Owner).AbilityFlags);
            Assert.AreEqual(AbilityFlag.None, core.Data.GetBaseStats(k_Owner).abilityFlags);
            Assert.AreEqual(0f, core.Data.GetEquipmentStatus(k_Owner).totalWeight);
            Assert.IsFalse(core.Equipment.GetHolder(k_Owner).HasCore);
        }

        [Test]
        public void CombatSummary_EquipmentNotification_RefreshesNewObservationsAtTheSameFixedTime()
        {
            const float fixedTime = 1f;
            const int equippedAttack = 40017;
            const int equippedDefense = 40004;
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            CharacterRegistration registration = Registration(AbilityFlag.None);
            registration.baseStats.combat.defense.slash = 4;
            core.RegisterCharacter(k_Owner, registration);
            Assert.IsTrue(core.Actors.TryGet(k_Owner, out ActorRef actor));
            AIObservationContext held = core.CreateActorObservation();
            Capture(core, held, actor, 1, fixedTime);
            AIObservationContext refreshed = core.CreateActorObservation();
            int notifications = 0;

            using IDisposable subscription = core.Events.OnEquipmentChanged.Subscribe(change =>
            {
                notifications++;
                bool equipped = notifications == 1;
                Assert.AreEqual(k_Owner, change.ownerHash);
                ActorCombatSummary summary = core.Data.GetActorCombatSummary(change.ownerHash);
                CombatStats combat = core.Data.GetCombatStats(change.ownerHash);
                Assert.AreEqual(equipped ? equippedAttack : 17, summary.AttackPower);
                Assert.AreEqual(equipped ? equippedDefense : 4, summary.DefensePower);
                Assert.AreEqual(combat.attack.Total, summary.AttackPower);
                Assert.AreEqual(combat.defense.Total, summary.DefensePower);
                Assert.AreEqual(equipped ? Element.None : Element.Fire, summary.WeakPoints & Element.Fire);

                Capture(core, refreshed, actor, notifications + 1, fixedTime);
                Assert.IsTrue(refreshed.TryGetActor(k_Owner, out AIActorObservation latest));
                Assert.AreEqual(summary.AttackPower, latest.attackPower);
                Assert.AreEqual(summary.DefensePower, latest.defensePower);
                Assert.AreEqual(summary.WeakPoints, latest.weakPoints);
                Assert.IsTrue(held.TryGetActor(k_Owner, out AIActorObservation previous));
                Assert.AreEqual(17, previous.attackPower);
                Assert.AreEqual(4, previous.defensePower);
                Assert.AreEqual(Element.Fire, previous.weakPoints & Element.Fire);
            });

            core.Equipment.Equip(k_Owner, new TestEquipment
            {
                StatModifiers = new EquipmentStatModifiers
                {
                    attackBonus = new ElementalStatus { fire = 40000 },
                    defenseBonus = new ElementalStatus { fire = 40000 },
                },
            });
            core.Equipment.Unequip(k_Owner, EquipSlot.Core);
            Assert.AreEqual(2, notifications);
        }

        [Test]
        public void CombatSummary_IndexedReads_ExposeOnlyReadonlyReferences()
        {
            Type dataType = typeof(SoACharaDataDic);
            Assert.IsTrue(dataType.GetMethod(nameof(SoACharaDataDic.GetCombatValuesByIndex))
                .ReturnParameter.IsDefined(typeof(IsReadOnlyAttribute), false));
            Assert.IsTrue(dataType.GetMethod(nameof(SoACharaDataDic.GetStatusDefense))
                .ReturnParameter.IsDefined(typeof(IsReadOnlyAttribute), false));
            Assert.IsTrue(dataType.GetMethod(nameof(SoACharaDataDic.GetActorCombatSummaryByIndex))
                .ReturnParameter.IsDefined(typeof(IsReadOnlyAttribute), false));
        }

        [Test]
        public void CombatSummary_ReusedHashAfterCompaction_UsesTheNewActorAndPreservesHeldObservation()
        {
            const float fixedTime = 1f;
            const int otherHash = 22;
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            int firstIndex = core.RegisterCharacter(k_Owner, Registration(AbilityFlag.None));
            CharacterRegistration other = Registration(AbilityFlag.None);
            other.baseStats.combat.attack.slash = 27;
            core.RegisterCharacter(otherHash, other);
            Assert.IsTrue(core.Actors.TryGet(k_Owner, out ActorRef previous));
            AIObservationContext held = core.CreateActorObservation();
            Capture(core, held, previous, 1, fixedTime);

            core.UnregisterCharacter(k_Owner);
            Assert.IsTrue(core.Data.TryGetValue(otherHash, out int compactedIndex));
            Assert.AreEqual(firstIndex, compactedIndex);
            ref readonly CombatValues movedCombat = ref core.Data.GetCombatValuesByIndex(compactedIndex);
            ref readonly ActorCombatSummary movedSummary = ref core.Data.GetActorCombatSummaryByIndex(compactedIndex);
            Assert.AreEqual(27, movedSummary.AttackPower);
            Assert.AreEqual(movedCombat.attack.Total, movedSummary.AttackPower);
            Assert.AreEqual(movedCombat.defense.Total, movedSummary.DefensePower);
            CharacterRegistration replacement = Registration(AbilityFlag.None);
            replacement.baseStats.combat.attack.slash = 37;
            core.RegisterCharacter(k_Owner, replacement);
            Assert.IsTrue(core.Actors.TryGet(k_Owner, out ActorRef current));

            AIObservationContext refreshed = core.CreateActorObservation();
            Capture(core, refreshed, current, 2, fixedTime);
            Assert.IsFalse(refreshed.Contains(previous));
            Assert.IsTrue(refreshed.Contains(current));
            Assert.IsTrue(refreshed.TryGetActor(k_Owner, out AIActorObservation latest));
            Assert.AreEqual(37, latest.attackPower);
            Assert.IsTrue(held.Contains(previous));
            Assert.IsFalse(held.Contains(current));
            Assert.IsTrue(held.TryGetActor(k_Owner, out AIActorObservation earlier));
            Assert.AreEqual(17, earlier.attackPower);
        }

        private static void Capture(GameManagerCore core, AIObservationContext observation, ActorRef actor,
            int tick, float fixedTime)
        {
            Assert.IsTrue(core.Data.TryGetValue(actor.Hash, out int index));
            observation.BeginSnapshot(tick, fixedTime);
            observation.AddSharedActor(AIActorObservation.CaptureFromSummary(actor, default,
                core.Data.GetCharacterVitalsByIndex(index), core.Data.GetActorCombatSummaryByIndex(index),
                core.Data.GetCharacterFlagsByIndex(index)));
            observation.CompleteActorCapture();
        }

        [Test]
        public void EquipmentRegistration_EquipAndRemove_UpdatesSharedStatsWithoutResettingLiveState()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            CharacterRegistration registration = Registration(AbilityFlag.DoubleJump);
            registration.baseStats.maxArmor = 20f;
            registration.baseStats.attributes = new StatModifier { str = 10, dex = 2, intel = 3, vit = 4, mnd = 5, end = 6 };
            registration.baseStats.combat.defense = new ElementalStatus { fire = 7 };
            registration.baseStats.combat.guardStats = new GuardStats { guardStrength = 0.15f };
            core.RegisterCharacter(k_Owner, registration);
            core.Data.GetResources(k_Owner).currentHp = 63;
            core.Data.GetResources(k_Owner).currentMp = 17.5f;
            core.Data.GetResources(k_Owner).currentStamina = 21.25f;
            core.Data.GetResources(k_Owner).currentArmor = 4.5f;
            TestCharacterSpatial.Place(core, k_Owner, new Vector2(2f, 3f));
            core.Data.GetFlags(k_Owner).ActState = ActState.Guarding;
            core.Data.GetDefenseState(k_Owner).isGuarding = true;
            core.Data.GetDefenseState(k_Owner).guardElapsedTime = 0.2f;
            core.Data.GetDefenseState(k_Owner).continuousJustGuardUntil = 9f;
            core.Data.GetDefenseState(k_Owner).armorRecoveryTimer = 0.8f;
            core.StatusEffects.Apply(k_Owner, new StatusEffectInfo
            {
                effect = StatusEffectId.AttackUp, duration = 10f, modifier = 0.5f,
            });
            int notifications = 0;
            using IDisposable subscription = core.Events.OnCharacterStatsChanged.Subscribe(ownerHash =>
            {
                notifications++;
                CombatStats combat = core.Data.GetCombatStats(ownerHash);
                Assert.AreEqual(notifications == 1 ? 47 : 17, combat.attack.slash);
                Assert.AreEqual(notifications == 1 ? 10 : 7, combat.defense.fire);
                Assert.AreEqual(notifications == 1 ? 0.3f : 0.15f, combat.guardStats.guardStrength);
                Assert.AreEqual(notifications == 1 ? 24f : 20f, core.Data.GetVitals(ownerHash).maxArmor);
                Assert.AreEqual(1.5f, core.Data.GetStatusEffects(ownerHash).AttackMultiplier);
                Assert.AreEqual(ActState.Guarding, core.Data.GetFlags(ownerHash).ActState);
            });

            core.Equipment.Equip(k_Owner, new TestEquipment
            {
                Slot = EquipSlot.Shield,
                StatModifiers = new EquipmentStatModifiers
                {
                    attributes = new StatModifier { str = 40, dex = 1, intel = 2, vit = 1, mnd = 1, end = 3 },
                    attackBonus = new ElementalStatus { slash = 20 }, strengthScaling = 1f,
                    defenseBonus = new ElementalStatus { fire = 3 },
                    bonusHp = 5, bonusMp = 2, bonusStamina = 3f, bonusArmor = 4f,
                    overridesGuard = true, guardStats = new GuardStats { slashCut = 0.75f, guardStrength = 0.3f },
                },
            });

            Assert.AreEqual(47, CombatDataHelper.GetAttackStats(core.Data, k_Owner).slash);
            Assert.AreEqual(10, core.Data.GetCombatStats(k_Owner).defense.fire);
            Assert.AreEqual(0.3f, core.Data.GetCombatStats(k_Owner).guardStats.guardStrength);
            Assert.AreEqual(0.75f, core.Data.GetCombatStats(k_Owner).guardStats.slashCut);
            Assert.AreEqual(115, core.Data.GetVitals(k_Owner).maxHp);
            Assert.AreEqual(37, core.Data.GetVitals(k_Owner).maxMp);
            Assert.AreEqual(53f, core.Data.GetVitals(k_Owner).maxStamina);
            Assert.AreEqual(24f, core.Data.GetVitals(k_Owner).maxArmor);
            Assert.AreEqual(new StatModifier { str = 50, dex = 3, intel = 5, vit = 5, mnd = 6, end = 9 }, core.Data.GetAttributes(k_Owner));

            core.Equipment.Unequip(k_Owner, EquipSlot.Shield);

            Assert.AreEqual(2, notifications);
            Assert.AreEqual(17, core.Data.GetCombatStats(k_Owner).attack.slash);
            Assert.AreEqual(7, core.Data.GetCombatStats(k_Owner).defense.fire);
            Assert.AreEqual(0.15f, core.Data.GetCombatStats(k_Owner).guardStats.guardStrength);
            Assert.AreEqual(registration.baseStats.attributes, core.Data.GetAttributes(k_Owner));
            Assert.AreEqual(63, core.Data.GetVitals(k_Owner).currentHp);
            Assert.AreEqual(17.5f, core.Data.GetVitals(k_Owner).currentMp);
            Assert.AreEqual(21.25f, core.Data.GetVitals(k_Owner).currentStamina);
            Assert.AreEqual(4.5f, core.Data.GetVitals(k_Owner).currentArmor);
            Assert.AreEqual(new Vector2(2f, 3f), core.Data.GetPlanarPosition(k_Owner));
            Assert.IsTrue(core.Data.GetDefenseState(k_Owner).isGuarding);
            Assert.AreEqual(0.2f, core.Data.GetDefenseState(k_Owner).guardElapsedTime);
            Assert.AreEqual(9f, core.Data.GetDefenseState(k_Owner).continuousJustGuardUntil);
            Assert.AreEqual(0.8f, core.Data.GetDefenseState(k_Owner).armorRecoveryTimer);
            Assert.AreEqual(20f, core.Data.GetVitals(k_Owner).maxArmor);
            Assert.AreEqual(17, core.Data.GetBaseStats(k_Owner).combat.attack.slash);
            Assert.AreEqual(100, core.Data.GetBaseStats(k_Owner).maxHp);
        }

        [Test]
        public void EquipmentRegistration_GrowthWhileEquipped_PreservesResourcesWithinFinalMaxima()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            CharacterRegistration registration = Registration(AbilityFlag.None);
            registration.baseStats.physicalDefensePerVit = 2;
            core.RegisterCharacter(k_Owner, registration);
            core.Equipment.Equip(k_Owner, new TestEquipment
            {
                StatModifiers = new EquipmentStatModifiers { bonusHp = 100, bonusMp = 100 },
            });
            core.Data.GetResources(k_Owner).currentHp = 150;
            core.Data.GetResources(k_Owner).currentMp = 70.5f;
            int notifications = 0;
            using IDisposable subscription = core.Events.OnCharacterStatsChanged.Subscribe(ownerHash =>
            {
                notifications++;
                Assert.AreEqual(210, core.Data.GetVitals(ownerHash).maxHp);
                Assert.AreEqual(135, core.Data.GetVitals(ownerHash).maxMp);
                Assert.AreEqual(150, core.Data.GetVitals(ownerHash).currentHp);
                Assert.AreEqual(70.5f, core.Data.GetVitals(ownerHash).currentMp);
                Assert.AreEqual(1, core.Data.GetAttributes(ownerHash).vit);
                ActorCombatSummary summary = core.Data.GetActorCombatSummary(ownerHash);
                Assert.AreEqual(6, summary.DefensePower);
                Assert.AreEqual(Element.None, summary.WeakPoints & (Element.Slash | Element.Strike | Element.Pierce));
            });
            CharacterGrowth growth = new CharacterGrowth
            {
                level = 2, allocatedStats = new StatModifier { vit = 1, mnd = 1 },
            };

            core.ApplyCharacterGrowth(k_Owner, growth);
            core.ApplyCharacterGrowth(k_Owner, growth);

            Assert.AreEqual(2, notifications);
            Assert.AreEqual(100, core.Data.GetBaseStats(k_Owner).maxHp);
            Assert.AreEqual(30, core.Data.GetBaseStats(k_Owner).maxMp);
            Assert.AreEqual(71, core.Data.GetVitals(k_Owner).hpRatio);
            Assert.AreEqual(52, core.Data.GetVitals(k_Owner).mpRatio);
        }

        [Test]
        public void EquipmentRegistration_ExcessiveNegativeHpBonus_PreservesLifeWithoutHealingOnRemoval()
        {
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            core.RegisterCharacter(k_Owner, Registration(AbilityFlag.None));
            core.Data.GetResources(k_Owner).currentHp = 63;
            core.Data.GetFlags(k_Owner).ActState = ActState.Guarding;
            int deaths = 0;
            using IDisposable subscription = core.Events.OnCharacterDeath.Subscribe(_ => deaths++);

            core.Equipment.Equip(k_Owner, new TestEquipment
            {
                StatModifiers = new EquipmentStatModifiers { bonusHp = -1000 },
            });

            Assert.AreEqual(1, core.Data.GetVitals(k_Owner).maxHp);
            Assert.AreEqual(1, core.Data.GetVitals(k_Owner).currentHp);
            Assert.AreEqual(100, core.Data.GetVitals(k_Owner).hpRatio);
            Assert.AreEqual(ActState.Guarding, core.Data.GetFlags(k_Owner).ActState);
            Assert.AreEqual(0, deaths);

            core.Equipment.Unequip(k_Owner, EquipSlot.Core);

            Assert.AreEqual(100, core.Data.GetVitals(k_Owner).maxHp);
            Assert.AreEqual(1, core.Data.GetVitals(k_Owner).currentHp);
            Assert.AreEqual(1, core.Data.GetVitals(k_Owner).hpRatio);
            Assert.AreEqual(ActState.Guarding, core.Data.GetFlags(k_Owner).ActState);
            Assert.AreEqual(0, deaths);
        }
    }
}
