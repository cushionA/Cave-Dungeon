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
            public void CommitActor(int hash, in EquipmentActorState actor) { Actor = actor; }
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
                Slot = EquipSlot.Weapon, Weight = 5, GrantedFlags = AbilityFlag.WallKick,
                OnHitEffects = new[] { Effect(StatusEffectId.Poison) },
            };
            holder.Equip(weapon);

            weapon.Weight = 40;
            weapon.GrantedFlags = AbilityFlag.WallCling;
            weapon.OnHitEffects = new[] { Effect(StatusEffectId.Burn) };

            Assert.AreEqual(5, holder.GetTotalWeight());
            Assert.AreEqual(AbilityFlag.WallKick, holder.GetCombinedAbilityFlags());
            Assert.AreEqual(StatusEffectId.Poison, holder.GetOnHitEffects(AttackEquipmentSource.Weapon)[0].info.effect);

            // 付け直すと、その時点の定義を写し取る。
            Assert.AreSame(weapon, holder.Equip(weapon));
            Assert.AreEqual(40, holder.GetTotalWeight());
            Assert.AreEqual(AbilityFlag.WallCling, holder.GetCombinedAbilityFlags());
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
