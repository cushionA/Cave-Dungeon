using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using R3;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// 装着時の定義の写し取りと、着脱通知中の再入の扱い（#316）。
    /// </summary>
    public class EquipmentSnapshotTests
    {
        private const int k_Owner = 1;

        private sealed class World : IEquipmentWorld
        {
            public EquipmentActorState Actor;
            public bool TryGetActor(int hash, out EquipmentActorState actor) { actor = Actor; return hash == k_Owner; }
            public int Commits;
            public void CommitActor(int hash, in EquipmentActorState actor) { Actor = actor; Commits++; }
        }

        private sealed class MutableItem : IEquippable, IEquipmentStatsProvider
        {
            public EquipSlot Slot { get; set; }
            public int Weight { get; set; }
            public AbilityFlag GrantedFlags { get; set; }
            public StatusEffectApplicationData[] OnHitEffects { get; set; } = Array.Empty<StatusEffectApplicationData>();
            public EquipmentStatModifiers StatModifiers { get; set; }
            public Action<int> EquipCallback { get; set; }
            public Action<int> UnequipCallback { get; set; }
            public int EquipCount { get; private set; }
            public int UnequipCount { get; private set; }

            public void OnEquip(int ownerHash)
            {
                EquipCount++;
                EquipCallback?.Invoke(ownerHash);
            }

            public void OnUnequip(int ownerHash)
            {
                UnequipCount++;
                UnequipCallback?.Invoke(ownerHash);
            }
        }

        private static World CreateWorld()
        {
            return new World
            {
                Actor = new EquipmentActorState
                {
                    basis = new CharacterBaseStats
                    {
                        maxHp = 100, maxMp = 30, maxStamina = 50f,
                        combat = new CombatStats { attack = new ElementalStatus { slash = 20 } },
                    },
                    growth = new CharacterGrowth { level = 1 },
                    vitals = new CharacterVitals { currentHp = 100, maxHp = 100, currentMp = 30, maxMp = 30 },
                },
            };
        }

        private static StatusEffectApplicationData Effect(StatusEffectId id)
        {
            return new StatusEffectApplicationData
            {
                info = new StatusEffectInfo { effect = id, duration = 5f },
                mode = StatusEffectApplicationMode.Immediate,
            };
        }

        [Test]
        public void EquipmentSnapshot_DefinitionChangedAfterEquip_KeepsEquippedValuesUntilReequip()
        {
            EquipmentHolder holder = new EquipmentHolder(k_Owner);
            MutableItem weapon = new MutableItem
            {
                Slot = EquipSlot.Weapon, Weight = 5, GrantedFlags = AbilityFlag.GlideFloat,
                OnHitEffects = new[] { Effect(StatusEffectId.Poison) },
            };
            holder.Equip(weapon);

            weapon.Weight = 40;
            weapon.GrantedFlags = AbilityFlag.Swim;
            weapon.OnHitEffects = new[] { Effect(StatusEffectId.Burn) };

            Assert.AreEqual(5, holder.GetTotalWeight());
            Assert.AreEqual(AbilityFlag.GlideFloat, holder.GetCombinedAbilityFlags());
            Assert.AreEqual(StatusEffectId.Poison, holder.GetOnHitEffects(AttackEquipmentSource.Weapon)[0].info.effect);

            // 付け直すと、その時点の定義を写し取る。
            Assert.AreSame(weapon, holder.Equip(weapon));
            Assert.AreEqual(40, holder.GetTotalWeight());
            Assert.AreEqual(AbilityFlag.Swim, holder.GetCombinedAbilityFlags());
            Assert.AreEqual(StatusEffectId.Burn, holder.GetOnHitEffects(AttackEquipmentSource.Weapon)[0].info.effect);
            Assert.AreEqual(2, weapon.EquipCount);
            Assert.AreEqual(1, weapon.UnequipCount);
        }

        [Test]
        public void EquipmentSnapshot_ModifiersChangedAfterEquip_RecalculateAndAttackUseEquippedValues()
        {
            World world = CreateWorld();
            using EquipmentStore equipment = new EquipmentStore(world: world);
            equipment.Register(k_Owner);
            MutableItem weapon = new MutableItem
            {
                Slot = EquipSlot.Weapon, Weight = 4,
                StatModifiers = new EquipmentStatModifiers { attackBonus = new ElementalStatus { slash = 10 }, bonusHp = 20 },
            };
            equipment.Equip(k_Owner, weapon);

            weapon.StatModifiers = new EquipmentStatModifiers { attackBonus = new ElementalStatus { slash = 99 }, bonusHp = 500 };
            weapon.Weight = 60;
            Assert.IsTrue(equipment.Stats.Recalculate(k_Owner));

            Assert.AreEqual(30, world.Actor.combat.attack.slash);
            Assert.AreEqual(120, world.Actor.vitals.maxHp);
            Assert.AreEqual(4, world.Actor.equipment.totalWeight);

            equipment.Unequip(k_Owner, EquipSlot.Weapon);
            equipment.Equip(k_Owner, weapon);

            Assert.AreEqual(119, world.Actor.combat.attack.slash);
            Assert.AreEqual(600, world.Actor.vitals.maxHp);
            Assert.AreEqual(60, world.Actor.equipment.totalWeight);
        }

        [Test]
        public void EquipmentSnapshot_CallbacksObserveCommittedSlots()
        {
            EquipmentHolder holder = new EquipmentHolder(k_Owner);
            MutableItem first = new MutableItem { Slot = EquipSlot.Shield, Weight = 3 };
            MutableItem second = new MutableItem { Slot = EquipSlot.Shield, Weight = 7 };
            IEquippable seenOnUnequip = null;
            int weightOnUnequip = -1;
            bool notifyingOnEquip = false;
            first.UnequipCallback = _ =>
            {
                seenOnUnequip = holder.Shield;
                weightOnUnequip = holder.GetTotalWeight();
            };
            second.EquipCallback = _ => notifyingOnEquip = holder.IsNotifying;
            holder.Equip(first);

            holder.Equip(second);

            Assert.AreSame(second, seenOnUnequip);
            Assert.AreEqual(7, weightOnUnequip);
            Assert.IsTrue(notifyingOnEquip);
            Assert.IsFalse(holder.IsNotifying);
        }

        [Test]
        public void EquipmentSnapshot_EquipFromCallback_IsRejectedAndLaterChangesStillWork()
        {
            EquipmentHolder holder = new EquipmentHolder(k_Owner);
            MutableItem weapon = new MutableItem { Slot = EquipSlot.Weapon, Weight = 2 };
            MutableItem replacement = new MutableItem { Slot = EquipSlot.Weapon, Weight = 6 };
            MutableItem core = new MutableItem { Slot = EquipSlot.Core, Weight = 1 };
            weapon.UnequipCallback = _ => holder.Equip(core);
            holder.Equip(weapon);

            Assert.Throws<InvalidOperationException>(() => holder.Equip(replacement));

            // 外側の変更は確定済みで、入れ子の装着は起きていない。
            Assert.AreSame(replacement, holder.Weapon);
            Assert.IsFalse(holder.HasCore);
            Assert.AreEqual(0, core.EquipCount);
            Assert.AreEqual(1, replacement.EquipCount, "前の装備の通知が例外で抜けても、新しい装備の OnEquip は呼ぶ");
            Assert.IsFalse(holder.IsNotifying);

            weapon.UnequipCallback = null;
            holder.Equip(core);
            Assert.AreSame(replacement, holder.Unequip(EquipSlot.Weapon));
            Assert.AreEqual(1, holder.GetTotalWeight());
            Assert.AreEqual(1, replacement.UnequipCount);
        }

        [Test]
        [TestCase(100, 30, 100)]
        [TestCase(60, 30, 60)]
        [TestCase(100, 10, 80)]
        [TestCase(0, 30, 0)]
        public void Loadout_ChangesAllSlotsAndGrip_ClampsOnceBeforeCallbacks(int hp, int shieldHp, int expected)
        {
            World world = CreateWorld();
            world.Actor.basis.maxArmor = 50f;
            world.Actor.vitals.currentArmor = 45f;
            using GameEvents events = new GameEvents();
            using EquipmentStore equipment = new EquipmentStore(events, world);
            equipment.Register(k_Owner);
            MutableItem old = new MutableItem { Slot = EquipSlot.Weapon };
            equipment.Equip(k_Owner, old);
            equipment.Stats.SetGripMode(k_Owner, GripMode.TwoHanded);
            world.Actor.vitals.currentHp = hp;
            int before = world.Commits;
            MutableItem weapon = new MutableItem { Slot = EquipSlot.Weapon, Weight = 4,
                StatModifiers = new EquipmentStatModifiers { bonusHp = -40, bonusArmor = -20f } };
            MutableItem core = new MutableItem { Slot = EquipSlot.Core, Weight = 1,
                StatModifiers = new EquipmentStatModifiers { bonusHp = 10, bonusArmor = 20f } };
            MutableItem shield = new MutableItem { Slot = EquipSlot.Shield, Weight = 3,
                StatModifiers = new EquipmentStatModifiers { bonusHp = shieldHp } };
            List<string> order = new List<string>();
            old.UnequipCallback = owner =>
            {
                Assert.AreEqual(expected, world.Actor.vitals.currentHp);
                Assert.AreEqual(70 + shieldHp, world.Actor.vitals.maxHp);
                Assert.AreEqual(45f, world.Actor.vitals.currentArmor);
                Assert.AreSame(shield, equipment.GetHolder(owner).Shield);
                Assert.AreEqual(8f, world.Actor.equipment.totalWeight);
                Assert.Throws<InvalidOperationException>(() => equipment.Unregister(owner));
                Assert.Throws<InvalidOperationException>(() => equipment.Stats.SetGripMode(owner, GripMode.TwoHanded));
                order.Add("old");
            };
            weapon.EquipCallback = _ => order.Add("new");
            using IDisposable changes = events.OnEquipmentChanged.Subscribe(change => order.Add(change.slot.ToString()));
            using IDisposable stats = events.OnCharacterStatsChanged.Subscribe(_ => order.Add("stats"));

            equipment.ApplyLoadout(k_Owner, weapon, shield, core, GripMode.OneHanded);
            equipment.ApplyLoadout(k_Owner, weapon, shield, core, GripMode.OneHanded);

            Assert.AreEqual(before + 1, world.Commits);
            Assert.AreEqual(expected, world.Actor.vitals.currentHp);
            CollectionAssert.AreEqual(new[] { "old", "new", "Weapon", "Core", "Shield", "stats" }, order);
        }

        [Test]
        public void Loadout_ExchangingOpposingBonuses_KeepsUnchangedShieldSnapshot()
        {
            World world = CreateWorld();
            using EquipmentStore equipment = new EquipmentStore(world: world);
            equipment.Register(k_Owner);
            MutableItem shield = new MutableItem { Slot = EquipSlot.Shield, Weight = 2,
                OnHitEffects = new[] { Effect(StatusEffectId.Burn) } };
            equipment.ApplyLoadout(k_Owner, Bonus(EquipSlot.Weapon, 40), shield,
                Bonus(EquipSlot.Core, -40), GripMode.OneHanded);
            shield.Weight = 30;
            shield.OnHitEffects = new[] { Effect(StatusEffectId.Poison) };
            int before = world.Commits;
            equipment.ApplyLoadout(k_Owner, Bonus(EquipSlot.Weapon, -40), shield,
                Bonus(EquipSlot.Core, 40), GripMode.OneHanded);
            Assert.AreEqual(before + 1, world.Commits);
            Assert.AreEqual(100, world.Actor.vitals.currentHp);
            Assert.AreEqual(2f, world.Actor.equipment.totalWeight);
            Assert.AreEqual(1, shield.EquipCount);
            Assert.AreEqual(0, shield.UnequipCount);
            Assert.AreEqual(StatusEffectId.Burn, equipment.GetOnHitEffects(k_Owner, AttackEquipmentSource.Shield)[0].info.effect);

            static MutableItem Bonus(EquipSlot slot, int hp) => new MutableItem
                { Slot = slot, StatModifiers = new EquipmentStatModifiers { bonusHp = hp } };
        }

        [Test]
        public void Loadout_ChangingCoreDuringWeaponNotice_DoesNotPublishTheReplacedCoreAgain()
        {
            World world = CreateWorld();
            using GameEvents events = new GameEvents();
            using EquipmentStore equipment = new EquipmentStore(events, world);
            equipment.Register(k_Owner);
            MutableItem weapon = new MutableItem { Slot = EquipSlot.Weapon, Weight = 4 };
            MutableItem shield = new MutableItem { Slot = EquipSlot.Shield, Weight = 3 };
            MutableItem core = new MutableItem { Slot = EquipSlot.Core, Weight = 1 };
            MutableItem replacement = new MutableItem { Slot = EquipSlot.Core, Weight = 2 };
            List<EquipSlot> order = new List<EquipSlot>();
            using IDisposable changes = events.OnEquipmentChanged.Subscribe(change =>
            {
                order.Add(change.slot);
                if (change.slot == EquipSlot.Weapon) { equipment.Equip(k_Owner, replacement); }
            });
            equipment.ApplyLoadout(k_Owner, weapon, shield, core, GripMode.OneHanded);
            CollectionAssert.AreEqual(new[] { EquipSlot.Weapon, EquipSlot.Core, EquipSlot.Shield }, order);
            Assert.AreSame(replacement, equipment.GetHolder(k_Owner).Core);
            Assert.AreEqual(9f, world.Actor.equipment.totalWeight);
        }

        [Test]
        public void Loadout_RegistrationReplacedDuringFirstNotice_DoesNotPublishOldSlotsOrStats()
        {
            World world = CreateWorld();
            using GameEvents events = new GameEvents();
            using EquipmentStore equipment = new EquipmentStore(events, world);
            equipment.Register(k_Owner);
            MutableItem weapon = new MutableItem { Slot = EquipSlot.Weapon, GrantedFlags = AbilityFlag.Swim };
            MutableItem shield = new MutableItem { Slot = EquipSlot.Shield };
            MutableItem core = new MutableItem { Slot = EquipSlot.Core };
            List<string> order = new List<string>();
            using IDisposable changes = events.OnEquipmentChanged.Subscribe(change =>
            {
                order.Add(change.slot.ToString());
                equipment.Unregister(change.ownerHash);
                equipment.Register(change.ownerHash);
            });
            using IDisposable stats = events.OnCharacterStatsChanged.Subscribe(_ => order.Add("stats"));
            using IDisposable flags = events.OnAbilityFlagsChanged.Subscribe(_ => order.Add("flags"));
            equipment.ApplyLoadout(k_Owner, weapon, shield, core, GripMode.OneHanded);
            CollectionAssert.AreEqual(new[] { "Weapon" }, order);
            Assert.IsFalse(equipment.GetHolder(k_Owner).HasCore);
            Assert.AreEqual(AbilityFlag.None, world.Actor.equipment.activeFlags);
        }

        [Test]
        public void Loadout_InvalidSlotLeavesSnapshotUntouchedAndHookFailureStillFinalizesAllSlots()
        {
            World world = CreateWorld();
            using EquipmentStore equipment = new EquipmentStore(world: world);
            equipment.Register(k_Owner);
            MutableItem weapon = new MutableItem { Slot = EquipSlot.Weapon, Weight = 5 };
            MutableItem core = new MutableItem { Slot = EquipSlot.Core, Weight = 3 };
            Assert.Throws<ArgumentException>(() => equipment.ApplyLoadout(k_Owner, weapon, core, null, GripMode.TwoHanded));
            Assert.IsFalse(equipment.GetHolder(k_Owner).HasWeapon);
            Assert.AreEqual(GripMode.OneHanded, world.Actor.equipment.gripMode);
            Assert.AreEqual(0, weapon.EquipCount);
            weapon.EquipCallback = _ => throw new FormatException();
            Assert.Throws<FormatException>(() => equipment.ApplyLoadout(k_Owner, weapon, null, core, GripMode.TwoHanded));
            Assert.AreEqual(1, core.EquipCount);
            Assert.AreSame(core, equipment.GetHolder(k_Owner).Core);
            Assert.AreEqual(8f, world.Actor.equipment.totalWeight);
            Assert.AreEqual(GripMode.TwoHanded, world.Actor.equipment.gripMode);
        }

        [Test]
        public void EquipmentSnapshot_StoreChangeOrUnregisterFromCallback_IsRejectedWithStatsMatchingSlots()
        {
            World world = CreateWorld();
            using EquipmentStore equipment = new EquipmentStore(world: world);
            equipment.Register(k_Owner);
            MutableItem core = new MutableItem { Slot = EquipSlot.Core, Weight = 1 };
            MutableItem weapon = new MutableItem
            {
                Slot = EquipSlot.Weapon, Weight = 8,
                StatModifiers = new EquipmentStatModifiers { attackBonus = new ElementalStatus { slash = 5 } },
            };
            weapon.EquipCallback = owner => equipment.Equip(owner, core);

            Assert.Throws<InvalidOperationException>(() => equipment.Equip(k_Owner, weapon));
            Assert.AreSame(weapon, equipment.GetHolder(k_Owner).Weapon);
            Assert.AreEqual(25, world.Actor.combat.attack.slash);
            Assert.AreEqual(8, world.Actor.equipment.totalWeight);

            weapon.EquipCallback = null;
            weapon.UnequipCallback = owner => equipment.Unregister(owner);
            Assert.Throws<InvalidOperationException>(() => equipment.Unequip(k_Owner, EquipSlot.Weapon));

            // 登録は残り、外す操作は確定している。
            Assert.IsFalse(equipment.GetHolder(k_Owner).HasWeapon);
            Assert.AreEqual(20, world.Actor.combat.attack.slash);
            Assert.AreEqual(0, world.Actor.equipment.totalWeight);
            weapon.UnequipCallback = null;
            equipment.Equip(k_Owner, core);
            Assert.AreEqual(1, world.Actor.equipment.totalWeight);
        }

        [Test]
        public void EquipmentSnapshot_PreviousOnUnequipThrows_CallsOnEquipAndPublishesChange()
        {
            World world = CreateWorld();
            using GameEvents events = new GameEvents();
            using EquipmentStore equipment = new EquipmentStore(events, world);
            equipment.Register(k_Owner);
            MutableItem first = new MutableItem { Slot = EquipSlot.Weapon, Weight = 2 };
            MutableItem second = new MutableItem { Slot = EquipSlot.Weapon, Weight = 5 };
            equipment.Equip(k_Owner, first);
            first.UnequipCallback = _ => throw new FormatException("broken unequip");
            List<(int ownerHash, EquipSlot slot)> changes = new List<(int ownerHash, EquipSlot slot)>();
            using IDisposable subscription = events.OnEquipmentChanged.Subscribe(change => changes.Add(change));

            Assert.Throws<FormatException>(() => equipment.Equip(k_Owner, second));

            Assert.AreSame(second, equipment.GetHolder(k_Owner).Weapon);
            Assert.AreEqual(1, second.EquipCount);
            Assert.AreEqual(5, world.Actor.equipment.totalWeight);
            CollectionAssert.AreEqual(new[] { (k_Owner, EquipSlot.Weapon) }, changes,
                "スロットが変わったので、例外でも変更通知を出す");
        }

        [Test]
        public void EquipmentSnapshot_RejectedEquip_DoesNotPublishChange()
        {
            World world = CreateWorld();
            using GameEvents events = new GameEvents();
            using EquipmentStore equipment = new EquipmentStore(events, world);
            equipment.Register(k_Owner);
            List<(int ownerHash, EquipSlot slot)> changes = new List<(int ownerHash, EquipSlot slot)>();
            using IDisposable subscription = events.OnEquipmentChanged.Subscribe(change => changes.Add(change));

            Assert.Throws<ArgumentNullException>(() => equipment.Equip(k_Owner, null));

            Assert.IsEmpty(changes, "スロットが変わっていなければ変更通知は出さない");
        }

        [Test]
        public void Unregister_ReentryFromFinalUnequipCannotReplaceHolderMidRemoval()
        {
            World world = CreateWorld();
            using EquipmentStore equipment = new EquipmentStore(world: world);
            equipment.Register(k_Owner);
            MutableItem weapon = new MutableItem { Slot = EquipSlot.Weapon, Weight = 2 };
            MutableItem core = new MutableItem { Slot = EquipSlot.Core, Weight = 3 };
            equipment.Equip(k_Owner, weapon);
            equipment.Equip(k_Owner, core);
            weapon.UnequipCallback = owner =>
            {
                Assert.IsFalse(equipment.GetHolder(owner).HasCore);
                Assert.AreEqual(0f, world.Actor.equipment.totalWeight);
                equipment.Unregister(owner);
            };
            Assert.Throws<InvalidOperationException>(() => equipment.Unregister(k_Owner));
            Assert.AreEqual(1, core.UnequipCount);
            Assert.Throws<KeyNotFoundException>(() => equipment.GetHolder(k_Owner));
            equipment.Register(k_Owner);
            Assert.IsFalse(equipment.GetHolder(k_Owner).HasWeapon);
        }

        [Test]
        public void EquipmentSnapshot_UnregisterWhenOnUnequipThrows_RemovesEverySlotThenRethrows()
        {
            World world = CreateWorld();
            using EquipmentStore equipment = new EquipmentStore(world: world);
            equipment.Register(k_Owner);
            MutableItem weapon = new MutableItem { Slot = EquipSlot.Weapon, Weight = 2 };
            MutableItem shield = new MutableItem { Slot = EquipSlot.Shield, Weight = 3 };
            MutableItem core = new MutableItem { Slot = EquipSlot.Core, Weight = 1 };
            equipment.Equip(k_Owner, weapon);
            equipment.Equip(k_Owner, shield);
            equipment.Equip(k_Owner, core);
            weapon.UnequipCallback = _ => throw new FormatException("broken unequip");

            Assert.Throws<FormatException>(() => equipment.Unregister(k_Owner));

            Assert.AreEqual(1, weapon.UnequipCount);
            Assert.AreEqual(1, shield.UnequipCount, "武器の通知が失敗しても盾を外す");
            Assert.AreEqual(1, core.UnequipCount, "武器の通知が失敗してもコアを外す");
            Assert.Throws<KeyNotFoundException>(() => equipment.GetHolder(k_Owner));
        }
    }
}
