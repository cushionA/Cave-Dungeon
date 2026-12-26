using System;
using System.IO;
using Game.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class PlayerCombatLoadoutSelectionTests
    {
        [Test]
        public void FieldOrders_SwapExistingChoicesAndRoundTripAcrossLegacyAndNewSlots()
        {
            using var world = new GameManagerCore();
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            ISaveable participant = loadout;
            var legacy = JObject.FromObject(participant.Serialize());
            legacy.Remove("fieldOrders");
            Assert.IsTrue(loadout.TryAssignFieldOrder(2, BroadcastAction.DesignateTarget));
            Assert.IsTrue(loadout.TryAssignFieldOrder(0, BroadcastAction.DesignateTarget));
            Assert.IsFalse(loadout.TryAssignFieldOrder(1, BroadcastAction.Taunt));
            Assert.IsFalse(loadout.TryAssignFieldOrder(4, BroadcastAction.Rally));
            var slot = world.Saves.Save(1);
            Assert.IsTrue(loadout.TryAssignFieldOrder(0, BroadcastAction.FocusFire));
            Assert.IsTrue(world.Saves.Load(1));
            Assert.AreEqual(BroadcastAction.DesignateTarget, loadout.GetFieldOrder(0));
            Assert.AreEqual(BroadcastAction.FocusFire, loadout.GetFieldOrder(1));
            Assert.AreEqual(BroadcastAction.Rally, loadout.GetFieldOrder(2));
            var disk = JObject.FromObject(slot.entries[participant.SaveId]);
            participant.Deserialize(legacy);
            Assert.AreEqual(BroadcastAction.Rally, loadout.GetFieldOrder(0));
            Assert.AreEqual(BroadcastAction.DefendPoint, loadout.GetFieldOrder(2));
            participant.Deserialize(disk);
            Assert.AreEqual(BroadcastAction.DesignateTarget, loadout.GetFieldOrder(0));
            disk["fieldOrders"] = new JArray(0, 0, 1, 3);
            participant.Deserialize(disk);
            Assert.AreEqual(BroadcastAction.Rally, loadout.GetFieldOrder(0));
            Assert.AreEqual(BroadcastAction.ReleaseOrder, loadout.GetFieldOrder(3));
        }

        private const int k_Weapon = 7101;
        private const int k_Core = 7201;
        private const int k_Spell = 7301;
        private const int k_Cooperation = 7401;

        [Test]
        public void Selection_WrongCategoryAndInvalidSlot_DoNotChangeLoadout()
        {
            using var world = new GameManagerCore();
            InventoryManager inventory = world.Inventory;
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            inventory.Add(k_Weapon, ItemCategory.Consumable, 1, 1);
            inventory.Add(k_Core, ItemCategory.Weapon, 1, 1);
            inventory.Add(k_Spell, ItemCategory.CompanionMagic, 1, 1);
            inventory.Add(k_Cooperation, ItemCategory.PlayerMagic, 1, 1);

            Assert.IsFalse(loadout.TryEquipWeapon(k_Weapon));
            Assert.IsFalse(loadout.TryEquipCore(k_Core));
            Assert.IsFalse(loadout.TryAssignSpell(0, k_Spell));
            Assert.IsFalse(loadout.TryEquipCooperation(PlayerCombatLoadoutSelection.k_EmptyItem));
            Assert.IsFalse(loadout.TryEquipCooperation(k_Cooperation));
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.CooperationId);
            inventory.Add(k_Cooperation, ItemCategory.CompanionMagic, 1, 1);
            Assert.IsTrue(loadout.TryEquipCooperation(k_Cooperation));
            Assert.AreEqual(k_Cooperation, loadout.CooperationId);
            Assert.AreEqual(1, inventory.GetCount(k_Cooperation, ItemCategory.CompanionMagic));
            Assert.IsFalse(loadout.TryInitializeCooperation());
            Assert.IsFalse(loadout.IsInitialized);
            inventory.Add(k_Spell, ItemCategory.PlayerMagic, 1, 1);
            Assert.IsFalse(loadout.TryAssignSpell(-1, k_Spell));
            Assert.IsFalse(loadout.TryAssignSpell(PlayerCombatLoadoutSelection.k_SpellSlotCount, k_Spell));
            Assert.IsFalse(loadout.TrySelectSpellSlot(-1));
            Assert.IsFalse(loadout.TryClearSpell(3));
            Assert.AreEqual(0, loadout.ActiveSpellSlot);
            Assert.AreEqual(-1, loadout.GetSpellId(0));
            Assert.IsTrue(loadout.TryAssignSpell(0, k_Spell));
            Assert.AreEqual(1, inventory.GetCount(k_Spell, ItemCategory.PlayerMagic));
        }

        [Test]
        public void Save_ClearingCore_KeepsTheItemAndTheEmptySlotAfterLoad()
        {
            using GameManagerCore world = new GameManagerCore();
            world.Inventory.Add(k_Core, ItemCategory.Core, 1, 1);
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            Assert.IsTrue(loadout.TryEquipCore(k_Core));
            Assert.IsFalse(loadout.TryEquipCore(-2));
            Assert.AreEqual(k_Core, loadout.CoreId);
            Assert.IsTrue(loadout.TryEquipCore(PlayerCombatLoadoutSelection.k_EmptyItem));
            world.Saves.Save(0);
            Assert.IsTrue(loadout.TryEquipCore(k_Core));
            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.CoreId);
            Assert.AreEqual(1, world.Inventory.GetCount(k_Core, ItemCategory.Core));
        }

        [TestCase(k_Cooperation)]
        [TestCase(0)]
        public void Save_DiskRoundTrip_RestoresOwnedEquipmentSpellsAndCooperation(int cooperationId)
        {
            string directory = Path.Combine(Path.GetTempPath(), "PlayerLoadout_" + Guid.NewGuid().ToString("N"));
            try
            {
                using var source = new GameManagerCore();
                source.Inventory.Add(k_Weapon, ItemCategory.Weapon, 1, 1);
                source.Inventory.Add(k_Core, ItemCategory.Core, 1, 1);
                source.Inventory.Add(k_Spell, ItemCategory.PlayerMagic, 1, 1);
                Assert.AreEqual(1, source.Inventory.Add(cooperationId, ItemCategory.CompanionMagic, 1, 1));
                Assert.IsTrue(source.CombatLoadout.TryEquipWeapon(k_Weapon));
                Assert.IsTrue(source.CombatLoadout.TryEquipCore(k_Core));
                Assert.IsTrue(source.CombatLoadout.TryAssignSpell(2, k_Spell));
                Assert.IsTrue(source.CombatLoadout.TrySelectSpellSlot(2));
                Assert.IsTrue(source.CombatLoadout.TryEquipCooperation(cooperationId));
                Assert.IsTrue(source.CombatLoadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
                SaveDataStore store = new SaveDataStore(directory);
                Assert.IsTrue(store.TryWriteToDisk(source.Saves.Save(1)));

                using var restored = new GameManagerCore();
                SaveSlotData slot = store.ReadFromDisk(1);
                Assert.IsNotNull(slot);
                restored.Saves.SetSlotData(1, slot);
                Assert.IsTrue(restored.Saves.Load(1));
                Assert.IsFalse(restored.CombatLoadout.TryInitialize());
                Assert.AreEqual(k_Weapon, restored.CombatLoadout.WeaponId);
                Assert.AreEqual(k_Core, restored.CombatLoadout.CoreId);
                Assert.AreEqual(2, restored.CombatLoadout.ActiveSpellSlot);
                Assert.AreEqual(k_Spell, restored.CombatLoadout.GetSpellId(2));
                Assert.AreEqual(-1, restored.CombatLoadout.GetSpellId(0));
                Assert.AreEqual(cooperationId, restored.CombatLoadout.CooperationId);
                Assert.AreEqual(CooperationWarpDestination.BehindLockedEnemy, restored.CombatLoadout.WarpDestination);
                Assert.IsFalse(restored.CombatLoadout.TryInitializeCooperation());
            }
            finally
            {
                if (Directory.Exists(directory)) { Directory.Delete(directory, true); }
            }
        }

        [Test]
        public void CooperationTargets_RepurchasingAfterASaveRestoresTheComboWithoutGrantingTheItem()
        {
            using var world = new GameManagerCore();
            var selection = world.CombatLoadout;
            world.Inventory.Add(k_Cooperation, ItemCategory.CompanionMagic, 1, 1);
            Assert.IsTrue(selection.TryEquipCooperation(k_Cooperation));
            var step = new CooperationTargetStep { primary = CooperationTarget.LockedEnemy, backup = CooperationTarget.Sister };
            Assert.IsTrue(selection.TrySetCooperationStep(0, step));
            Assert.AreEqual(1, world.Inventory.Remove(k_Cooperation, 1));
            var slot = world.Saves.Save(0);
            slot.entries[selection.SaveId] = JObject.FromObject(slot.entries[selection.SaveId]);
            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, selection.CooperationId);
            Assert.IsFalse(selection.TryEquipCooperation(k_Cooperation));
            world.Inventory.Add(k_Cooperation, ItemCategory.CompanionMagic, 1, 1);
            Assert.IsTrue(selection.TryEquipCooperation(k_Cooperation));
            Assert.AreEqual(1, selection.CooperationStepCount);
            Assert.AreEqual(CooperationTarget.LockedEnemy, selection.GetCooperationStep(0).primary);
            Assert.AreEqual(CooperationTarget.Sister, selection.GetCooperationStep(0).backup);
        }

        [Test]
        public void CooperationTargets_SaveOwnsItsStepsAndOlderSlotsUseTheirOriginalDestination()
        {
            using var world = new GameManagerCore();
            var selection = world.CombatLoadout;
            world.Inventory.Add(k_Cooperation, ItemCategory.CompanionMagic, 1, 1);
            Assert.IsTrue(selection.TryEquipCooperation(k_Cooperation));
            world.Saves.Save(0);
            var first = new CooperationTargetStep { primary = CooperationTarget.LockedEnemy, backup = CooperationTarget.Sister };
            var second = new CooperationTargetStep { primary = CooperationTarget.LowestHealthEnemy, backup = CooperationTarget.NearestEnemy };
            Assert.IsFalse(selection.TrySetCooperationStep(1, second));
            Assert.IsTrue(selection.TrySetCooperationStep(0, first));
            Assert.IsTrue(selection.TrySetCooperationStep(1, second));
            var slot = world.Saves.Save(1);
            slot.entries[selection.SaveId] = JObject.FromObject(slot.entries[selection.SaveId]);
            Assert.IsTrue(selection.TryRemoveCooperationStep(0));
            Assert.AreEqual(CooperationTarget.LowestHealthEnemy, selection.GetCooperationStep(0).primary);
            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(0, selection.CooperationStepCount);
            Assert.IsTrue(world.Saves.Load(1));
            Assert.AreEqual(2, selection.CooperationStepCount);
            Assert.AreEqual(first.primary, selection.GetCooperationStep(0).primary);
            Assert.AreEqual(second.backup, selection.GetCooperationStep(1).backup);
            ((JObject)slot.entries[selection.SaveId])["cooperationSteps"] = "invalid";
            Assert.IsTrue(world.Saves.Load(1));
            Assert.AreEqual(k_Cooperation, selection.CooperationId);
            Assert.AreEqual(0, selection.CooperationStepCount);
        }

        [Test]
        public void Save_WarpDestinationIsPerSlotAndDefaultsForOlderSaves()
        {
            using var world = new GameManagerCore();
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            Assert.IsFalse(loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            world.Inventory.Add(k_Cooperation, ItemCategory.CompanionMagic, 1, 1);
            Assert.IsTrue(loadout.TryEquipCooperation(k_Cooperation));
            SaveSlotData legacy = world.Saves.Save(0);
            legacy.entries[loadout.SaveId] = new JObject
            {
                ["cooperationInitialized"] = true, ["cooperationId"] = k_Cooperation
            };
            Assert.IsTrue(loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            Assert.IsFalse(loadout.TrySetWarpDestination((CooperationWarpDestination)17));
            world.Saves.Save(1);
            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(k_Cooperation, loadout.CooperationId);
            Assert.AreEqual(CooperationWarpDestination.BesideSister, loadout.WarpDestination);
            Assert.IsTrue(world.Saves.Load(1));
            Assert.AreEqual(CooperationWarpDestination.BehindLockedEnemy, loadout.WarpDestination);
        }

        [TestCase(-1, 4202, 0, 0)]
        [TestCase(4201, -1, 1, 1)]
        [TestCase(-1, -1, 1, 1)]
        [TestCase(-1, 4202, 2, 1)]
        [TestCase(4201, 4201, 1, 0)]
        [TestCase(4201, 4999, 1, 0)]
        [TestCase(-2, 4202, 0, 1)]
        public void Save_OnlyAnExplicitlyEmptyActiveWeaponSlotStaysEmptyAfterLoadAndRollback(
            int first, int second, int active, int expected)
        {
            using GameManagerCore world = new GameManagerCore();
            world.Inventory.Add(4201, ItemCategory.Weapon, 1, 1);
            world.Inventory.Add(4202, ItemCategory.Weapon, 1, 1);
            PlayerCombatLoadoutSelection selection = world.CombatLoadout;
            SaveSlotData slot = world.Saves.Save(0);
            slot.entries[selection.SaveId] = new JObject
            {
                ["initialized"] = true,
                ["weaponIds"] = new JArray(first, second),
                ["activeWeaponSlot"] = active,
            };
            Assert.IsTrue(world.Saves.Load(0));
            int weapon = expected == 0 ? first : second;
            Assert.AreEqual(expected, selection.ActiveWeaponSlot);
            Assert.AreEqual(weapon, selection.WeaponId);

            ulong revision = selection.CooperationSettingsRevision;
            Assert.IsFalse(world.Saves.TryLoadSlot(1, new SaveSlotData(1), () => false));
            Assert.AreEqual(expected, selection.ActiveWeaponSlot);
            Assert.AreEqual(weapon, selection.WeaponId);
            Assert.AreEqual(revision, selection.CooperationSettingsRevision);
        }

        [Test]
        public void Save_TwoWeaponSlots_UsesTheOwnedWeaponInTheActiveSlot()
        {
            const int secondWeapon = 7102;
            using var world = new GameManagerCore();
            world.Inventory.Add(k_Weapon, ItemCategory.Weapon, 1, 1);
            world.Inventory.Add(secondWeapon, ItemCategory.Weapon, 1, 1);
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            SaveSlotData slot = world.Saves.Save(0);
            slot.entries[loadout.SaveId] = new JObject
            {
                ["initialized"] = true,
                ["weaponId"] = k_Weapon,
                ["weaponIds"] = new JArray(k_Weapon, secondWeapon),
                ["activeWeaponSlot"] = 1,
            };
            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(secondWeapon, loadout.WeaponId);
        }

        [Test]
        public void Save_WeaponSelectionAndShield_RestoresOwnedSlotsAndUsesLegacyWeaponInFirstSlot()
        {
            const int secondWeapon = 7102, shield = 7202;
            using var world = new GameManagerCore();
            world.Inventory.Add(k_Weapon, ItemCategory.Weapon, 1, 1);
            world.Inventory.Add(secondWeapon, ItemCategory.Weapon, 1, 1);
            world.Inventory.Add(shield, ItemCategory.Shield, 1, 1);
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            SaveSlotData legacy = world.Saves.Save(0);
            legacy.entries[loadout.SaveId] = new JObject { ["initialized"] = true, ["weaponId"] = k_Weapon };
            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(k_Weapon, loadout.GetWeaponId(0));
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.GetWeaponId(1));
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.ShieldId);
            Assert.IsFalse(loadout.TryEquipShield(k_Weapon));
            Assert.IsFalse(loadout.TrySelectWeaponSlot(1));
            Assert.IsTrue(loadout.TryAssignWeapon(1, secondWeapon));
            Assert.AreEqual(k_Weapon, loadout.WeaponId);
            Assert.IsTrue(loadout.TrySelectWeaponSlot(1));
            Assert.IsTrue(loadout.TryEquipShield(shield));
            Assert.IsNotNull(world.Saves.Save(1));

            Assert.IsTrue(world.Saves.Load(0));
            Assert.IsTrue(world.Saves.Load(1));
            Assert.AreEqual(1, loadout.ActiveWeaponSlot);
            Assert.AreEqual(k_Weapon, loadout.GetWeaponId(0));
            Assert.AreEqual(secondWeapon, loadout.WeaponId);
            Assert.AreEqual(shield, loadout.ShieldId);

            Assert.IsTrue(loadout.TryAssignWeapon(0, secondWeapon));
            Assert.AreEqual(secondWeapon, loadout.GetWeaponId(0));
            Assert.AreEqual(k_Weapon, loadout.WeaponId);
            Assert.IsTrue(loadout.TryClearWeaponSlot(1));
            Assert.AreEqual(0, loadout.ActiveWeaponSlot);
            Assert.AreEqual(secondWeapon, loadout.WeaponId);
        }

        [Test]
        public void Save_WeaponMovedToAnEmptySlot_KeepsItActiveUntilExplicitlyCleared()
        {
            const int empty = PlayerCombatLoadoutSelection.k_EmptyItem;
            using var world = new GameManagerCore();
            PlayerCombatLoadoutSelection selection = world.CombatLoadout;
            Assert.AreEqual(1, world.Inventory.Add(k_Weapon, ItemCategory.Weapon, 1, 1));
            Assert.IsTrue(selection.TryAssignWeapon(0, k_Weapon));

            Assert.IsTrue(selection.TryAssignWeapon(1, k_Weapon));
            Assert.AreEqual(1, selection.ActiveWeaponSlot);
            Assert.AreEqual(k_Weapon, selection.WeaponId);
            Assert.AreEqual(empty, selection.GetWeaponId(0));
            Assert.IsTrue(selection.TryAssignWeapon(0, k_Weapon));
            Assert.AreEqual(0, selection.ActiveWeaponSlot);
            Assert.AreEqual(k_Weapon, selection.WeaponId);
            Assert.AreEqual(empty, selection.GetWeaponId(1));

            Assert.IsTrue(selection.TryClearWeaponSlot(0));
            world.Saves.Save(0);
            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(empty, selection.WeaponId);
            Assert.IsFalse(selection.TryInitialize());
            Assert.AreEqual(1, world.Inventory.GetCount(k_Weapon, ItemCategory.Weapon));
        }

        [Test]
        public void Save_ShieldOnlyOnAnOldSlot_KeepsStarterInitializationAvailable()
        {
            const int shield = 7202;
            using var source = new GameManagerCore();
            Assert.AreEqual(1, source.Inventory.Add(shield, ItemCategory.Shield, 1, 1));
            PlayerCombatLoadoutSelection selection = source.CombatLoadout;
            SaveSlotData legacy = source.Saves.Save(0);
            Assert.IsTrue(legacy.entries.Remove(selection.SaveId));
            Assert.IsTrue(source.Saves.Load(0));
            Assert.IsTrue(selection.TryEquipShield(shield));

            SaveSlotData snapshot = source.Saves.Save(0);
            snapshot.entries[selection.SaveId] = JObject.FromObject(snapshot.entries[selection.SaveId]);
            using var restored = new GameManagerCore();
            restored.Saves.SetSlotData(0, snapshot);
            Assert.IsTrue(restored.Saves.Load(0));
            Assert.AreEqual(shield, restored.CombatLoadout.ShieldId);
            Assert.IsFalse(restored.CombatLoadout.IsInitialized);
            Assert.IsTrue(restored.CombatLoadout.TryInitialize());
        }

        [Test]
        public void Save_PartialStarterMigration_RestoresPendingDefaultAndPreservesSpellSlotChoice()
        {
            using var source = new GameManagerCore();
            source.Inventory.Add(k_Weapon, ItemCategory.Weapon, 1, 1);
            source.CombatLoadout.ApplyStarterSelection(k_Weapon, k_Core, k_Spell, allStartersGranted: false);
            Assert.AreEqual(k_Weapon, source.CombatLoadout.WeaponId);
            Assert.AreEqual(-1, source.CombatLoadout.CoreId);
            Assert.IsTrue(source.CombatLoadout.TrySelectSpellSlot(2));

            using var restored = new GameManagerCore();
            restored.Saves.SetSlotData(0, source.Saves.Save(0));
            Assert.IsTrue(restored.Saves.Load(0));
            Assert.IsFalse(restored.CombatLoadout.IsInitialized);
            restored.Inventory.Add(k_Core, ItemCategory.Core, 1, 1);
            restored.Inventory.Add(k_Spell, ItemCategory.PlayerMagic, 1, 1);
            restored.CombatLoadout.ApplyStarterSelection(k_Weapon, k_Core, k_Spell, allStartersGranted: true);

            Assert.IsTrue(restored.CombatLoadout.IsInitialized);
            Assert.AreEqual(k_Weapon, restored.CombatLoadout.WeaponId);
            Assert.AreEqual(k_Core, restored.CombatLoadout.CoreId);
            Assert.AreEqual(k_Spell, restored.CombatLoadout.GetSpellId(0));
            Assert.AreEqual(2, restored.CombatLoadout.ActiveSpellSlot);
        }

        [Test]
        public void Save_ExplicitEmptyAndLegacyMissing_DistinguishStarterEligibility()
        {
            using var world = new GameManagerCore();
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            Assert.IsTrue(loadout.TryInitialize());
            Assert.IsFalse(loadout.TryInitialize());
            Assert.IsTrue(loadout.TryInitializeCooperation());
            world.Saves.Save(0);
            world.Saves.SetSlotData(1, new SaveSlotData(1));

            Assert.IsTrue(world.Saves.Load(1));
            Assert.AreEqual(-1, loadout.GetSpellId(0));
            Assert.IsTrue(loadout.TryInitialize());
            Assert.IsTrue(loadout.TryInitializeCooperation());
            Assert.IsTrue(world.Saves.Load(0));
            Assert.IsFalse(loadout.TryInitialize());
            Assert.IsFalse(loadout.TryInitializeCooperation());
            Assert.AreEqual(-1, loadout.WeaponId);
            Assert.AreEqual(-1, loadout.GetSpellId(0));
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.CooperationId);
        }

        [Test]
        public void Save_LegacyLoadoutWithoutCooperation_InitializesOnlyTheNewSlotOnce()
        {
            using GameManagerCore world = new GameManagerCore();
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            world.Inventory.Add(k_Weapon, ItemCategory.Weapon, 1, 1);
            world.Inventory.Add(k_Core, ItemCategory.Core, 1, 1);
            world.Inventory.Add(k_Spell, ItemCategory.PlayerMagic, 1, 1);
            world.Inventory.Add(k_Cooperation, ItemCategory.CompanionMagic, 1, 1);
            Assert.AreEqual(1, world.Inventory.Add(0, ItemCategory.CompanionMagic, 1, 1));
            Assert.IsTrue(loadout.TryEquipCooperation(k_Cooperation));
            SaveSlotData legacy = world.Saves.Save(0);
            legacy.entries[loadout.SaveId] = new JObject
            {
                ["initialized"] = true,
                ["weaponId"] = k_Weapon,
                ["coreId"] = k_Core,
                ["activeSpellSlot"] = 1,
                ["spellIds"] = new JArray(PlayerCombatLoadoutSelection.k_EmptyItem, k_Spell),
            };

            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.CooperationId);
            Assert.IsTrue(loadout.TryInitializeCooperation());
            Assert.IsFalse(loadout.TryInitializeCooperation());
            Assert.IsTrue(loadout.TryEquipCooperation(k_Cooperation));
            Assert.IsTrue(loadout.IsInitialized);
            Assert.AreEqual(k_Weapon, loadout.WeaponId);
            Assert.AreEqual(k_Core, loadout.CoreId);
            Assert.AreEqual(1, loadout.ActiveSpellSlot);
            Assert.AreEqual(k_Spell, loadout.GetSpellId(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Save_CooperationIdZeroWithoutInitialization_DoesNotEquipOwnedItem(bool includesInitializationMarker)
        {
            using GameManagerCore world = new GameManagerCore();
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            Assert.AreEqual(1, world.Inventory.Add(0, ItemCategory.CompanionMagic, 1, 1));
            Assert.IsTrue(loadout.TryEquipCooperation(0));
            SaveSlotData slot = world.Saves.Save(0);
            JObject snapshot = new JObject { ["cooperationId"] = 0 };
            if (includesInitializationMarker) { snapshot["cooperationInitialized"] = false; }
            slot.entries[loadout.SaveId] = snapshot;

            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(1, world.Inventory.GetCount(0, ItemCategory.CompanionMagic));
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.CooperationId);
            Assert.IsFalse(loadout.IsCooperationInitialized);
            Assert.IsTrue(loadout.TryInitializeCooperation());
        }

        [Test]
        public void Save_SelectionWithoutMatchingInventory_RestoresEmptySlotsOnly()
        {
            using var world = new GameManagerCore();
            world.Inventory.Add(k_Weapon, ItemCategory.Weapon, 1, 1);
            world.Inventory.Add(k_Spell, ItemCategory.PlayerMagic, 1, 1);
            world.Inventory.Add(k_Cooperation, ItemCategory.CompanionMagic, 1, 1);
            PlayerCombatLoadoutSelection loadout = world.CombatLoadout;
            Assert.IsTrue(loadout.TryEquipWeapon(k_Weapon));
            Assert.IsTrue(loadout.TryAssignSpell(2, k_Spell));
            Assert.IsTrue(loadout.TrySelectSpellSlot(2));
            Assert.IsTrue(loadout.TryEquipCooperation(k_Cooperation));
            SaveSlotData slot = world.Saves.Save(0);
            slot.entries.Remove(world.Inventory.SaveId);

            Assert.IsTrue(world.Saves.Load(0));
            Assert.AreEqual(-1, loadout.WeaponId);
            Assert.AreEqual(-1, loadout.GetSpellId(2));
            Assert.AreEqual(2, loadout.ActiveSpellSlot);
            Assert.IsFalse(loadout.TryInitialize());
            Assert.AreEqual(PlayerCombatLoadoutSelection.k_EmptyItem, loadout.CooperationId);
            Assert.IsFalse(loadout.TryInitializeCooperation());
        }
    }
}
