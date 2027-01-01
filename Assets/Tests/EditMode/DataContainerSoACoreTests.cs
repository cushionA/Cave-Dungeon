using NUnit.Framework;
using Game.Core;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace Game.Tests.EditMode
{
    [TestFixture]
    public class DataContainerSoACoreTests
    {
        [Test]
        public void CharacterColumns_SizeOf_KeepsCurrentResourcesAndCombatValuesSmallerThanSnapshots()
        {
            int vitals = UnsafeUtility.SizeOf<CharacterVitals>();
            int resources = UnsafeUtility.SizeOf<CharacterResources>();
            int limits = UnsafeUtility.SizeOf<CharacterVitalLimits>();
            int recovery = UnsafeUtility.SizeOf<CharacterStaminaRecovery>();
            int combat = UnsafeUtility.SizeOf<CombatStats>();
            int values = UnsafeUtility.SizeOf<CombatValues>();
            int statusDefense = UnsafeUtility.SizeOf<StatusEffectDefenseProfile>();
            int basis = UnsafeUtility.SizeOf<CharacterBaseStats>();
            int innateCombat = UnsafeUtility.SizeOf<CharacterInnateCombatInputs>();
            TestContext.WriteLine($"Vitals {vitals} B, resources {resources} B, limits {limits} B, recovery {recovery} B");
            TestContext.WriteLine($"Combat {combat} B, combat values {values} B, status defense {statusDefense} B");
            TestContext.WriteLine($"Base stats {basis} B, innate combat inputs {innateCombat} B");

            Assert.That(resources, Is.EqualTo(16));
            Assert.That(resources + limits + recovery, Is.EqualTo(vitals));
            Assert.That(values, Is.LessThan(combat));
            Assert.That(values + statusDefense, Is.EqualTo(combat));
            Assert.That(innateCombat, Is.LessThan(basis));
        }

        [Test]
        public void CharacterColumns_WhenCompactedAndHashReused_KeepResourcesCombatAndBaseStatsWithTheirOwner()
        {
            using SoACharaDataDic data = new SoACharaDataDic(2);
            const int removed = 17;
            const int survivor = 24;
            data.Add(removed, new CharacterVitals { currentHp = 1, maxHp = 10 }, default, default, default);
            CharacterVitals survivorVitals = new CharacterVitals
            {
                currentHp = 9, maxHp = 18, currentMp = 4.5f, maxMp = 15,
                currentStamina = 5f, maxStamina = 20f, currentArmor = 2f, maxArmor = 3f,
                level = 2, staminaRecoveryRate = 0.5f, staminaRecoveryDelay = 0.25f,
            };
            CombatStats survivorCombat = new CombatStats
            {
                attack = new ElementalStatus { fire = 7 },
                statusDefense = new StatusEffectDefenseProfile { commonReduction = 0.25f },
            };
            data.Add(survivor, survivorVitals, survivorCombat, default, default);
            CharacterBaseStats winner = data.GetBaseStats(survivor);
            winner.attributes.str = 22;
            winner.combat.attack.pierce = 11;
            data.SetBaseStats(survivor, winner);

            data.Remove(removed);
            Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() => data.GetBaseStats(removed));
            Assert.That(data.TryGetValue(survivor, out int index), Is.True);
            Assert.That(index, Is.Zero);
            Assert.That(data.GetCharacterVitalsByIndex(index), Is.EqualTo(survivorVitals));
            Assert.That(data.GetCombatStats(survivor), Is.EqualTo(survivorCombat));
            Assert.That(data.GetActorCombatSummaryByIndex(index).AttackPower, Is.EqualTo(7));
            Assert.That(data.GetBaseStats(survivor), Is.EqualTo(winner));
            Assert.That(data.GetBaseAttack(survivor).pierce, Is.EqualTo(11));
            Assert.That(data.GetAttributes(survivor).str, Is.EqualTo(22));

            data.Add(removed, new CharacterVitals { currentHp = 40, maxHp = 40 }, default, default, default);
            Assert.That(data.GetBaseStats(removed).maxHp, Is.EqualTo(40));
            Assert.That(data.GetBaseAttack(removed).pierce, Is.Zero);
            Assert.That(data.GetStatusDefense(removed).commonReduction, Is.Zero);
        }

        [Test]
        public void CharacterColumns_WhenActionCommitsResources_KeepsTheLimitsAndRecoverySettings()
        {
            const int hash = 17;
            using SoACharaDataDic data = new SoACharaDataDic(1);
            data.Add(hash, new CharacterVitals { currentMp = 12, maxMp = 18, staminaRecoveryRate = 5f }, default, default, default);
            SoAExecutionWorld world = new SoAExecutionWorld(data);
            Assert.That(world.TryGetActor(hash, out ActionActorState action), Is.True);
            Assert.That(action.maxMp, Is.EqualTo(18));

            data.GetVitalLimits(hash).maxMp = 16;
            data.GetStaminaRecovery(hash).rate = 2f;
            action.resources.currentMp = 9;
            world.CommitActor(hash, action);

            Assert.That(data.GetResources(hash).currentMp, Is.EqualTo(9));
            Assert.That(data.GetVitalLimits(hash).maxMp, Is.EqualTo(16));
            Assert.That(data.GetStaminaRecovery(hash).rate, Is.EqualTo(2f));
        }

        [Test]
        public void SoACharaDataDic_Add_IncreasesCountAndStoresData()
        {
            // Arrange
            SoACharaDataDic dic = new SoACharaDataDic(4);
            int hash = 100;

            CharacterVitals vitals = new CharacterVitals
            {
                currentHp = 80,
                maxHp = 100,
                currentMp = 30,
                maxMp = 50,
                currentStamina = 60f,
                maxStamina = 100f,
                currentArmor = 10f,
                maxArmor = 20f,

                level = 5
            };

            CombatStats combat = new CombatStats
            {
                attack = new ElementalStatus { slash = 25, fire = 10 },
                defense = new ElementalStatus { slash = 15, fire = 8 },
                knockbackResistance = 0.4f
            };

            CharacterFlags flags = CharacterFlags.Pack(
                CharacterBelong.Ally,
                CharacterFeature.Player,
                AbilityFlag.DoubleJump
            );

            MoveParams move = new MoveParams
            {
                moveSpeed = 5f,
                dashSpeed = 8f,
                weightRatio = 1f
            };

            // Act
            int index = dic.Add(hash, vitals, combat, flags, move);

            // Assert
            Assert.AreEqual(1, dic.Count);
            Assert.AreEqual(0, index);

            CharacterVitals storedVitals = dic.GetVitals(hash);
            Assert.AreEqual(80, storedVitals.currentHp);
            Assert.AreEqual(100, storedVitals.maxHp);
            Assert.AreEqual(5, storedVitals.level);

            CombatStats storedCombat = dic.GetCombatStats(hash);
            Assert.AreEqual(25, storedCombat.attack.slash);
            Assert.AreEqual(10, storedCombat.attack.fire);
            Assert.AreEqual(0.4f, storedCombat.knockbackResistance, 0.001f);

            CharacterFlags storedFlags = dic.GetFlags(hash);
            Assert.AreEqual(CharacterBelong.Ally, storedFlags.Belong);
            Assert.AreEqual(CharacterFeature.Player, storedFlags.Feature);
            Assert.AreEqual(AbilityFlag.DoubleJump, storedFlags.AbilityFlags);

            MoveParams storedMove = dic.GetMoveParams(hash);
            Assert.AreEqual(5f, storedMove.moveSpeed, 0.001f);

            dic.Dispose();
        }

        [Test]
        public void SoACharaDataDic_Remove_SwapBackAndDecreasesCount()
        {
            // Arrange
            SoACharaDataDic dic = new SoACharaDataDic(4);

            int hashA = 10;
            int hashB = 20;
            int hashC = 30;

            CharacterVitals vitalsA = new CharacterVitals { currentHp = 100, level = 1 };
            CharacterVitals vitalsB = new CharacterVitals { currentHp = 200, level = 2 };
            CharacterVitals vitalsC = new CharacterVitals { currentHp = 300, level = 3 };

            CombatStats combatDefault = default;
            CharacterFlags flagsDefault = default;
            MoveParams moveDefault = default;

            dic.Add(hashA, vitalsA, combatDefault, flagsDefault, moveDefault);
            dic.Add(hashB, vitalsB, combatDefault, flagsDefault, moveDefault);
            dic.Add(hashC, vitalsC, combatDefault, flagsDefault, moveDefault);

            Assert.AreEqual(3, dic.Count);

            // Act: Remove the first element (hashA at index 0)
            // hashC (last) should be swapped into index 0
            dic.Remove(hashA);

            // Assert
            Assert.AreEqual(2, dic.Count);

            // hashA should no longer be accessible
            bool foundA = dic.TryGetValue(hashA, out int _);
            Assert.IsFalse(foundA);

            // hashB should still be at its original data
            CharacterVitals storedB = dic.GetVitals(hashB);
            Assert.AreEqual(200, storedB.currentHp);
            Assert.AreEqual(2, storedB.level);

            // hashC should have been swapped to index 0 and still accessible
            CharacterVitals storedC = dic.GetVitals(hashC);
            Assert.AreEqual(300, storedC.currentHp);
            Assert.AreEqual(3, storedC.level);

            // Verify hashC is now at index 0 (swapped from index 2)
            bool foundC = dic.TryGetValue(hashC, out int indexC);
            Assert.IsTrue(foundC);
            Assert.AreEqual(0, indexC);

            dic.Dispose();
        }

        [Test]
        public void SoACharaDataDic_GetResources_ReturnsRefToStoredData()
        {
            // Arrange
            SoACharaDataDic dic = new SoACharaDataDic(4);
            int hash = 42;

            CharacterVitals vitals = new CharacterVitals
            {
                currentHp = 100,
                maxHp = 100
            };

            dic.Add(hash, vitals, default, default, default);

            // Act: modify via ref return
            ref CharacterResources vitalsRef = ref dic.GetResources(hash);
            vitalsRef.currentHp = 50;


            // Assert: read again and confirm the mutation persisted
            CharacterVitals updated = dic.GetVitals(hash);
            Assert.AreEqual(50, updated.currentHp);

            dic.Dispose();
        }

        [Test]
        public void SoACharaDataDic_TryGetValue_ReturnsFalseForUnknownHash()
        {
            // Arrange
            SoACharaDataDic dic = new SoACharaDataDic(4);
            dic.Add(1, default, default, default, default);

            // Act
            bool found = dic.TryGetValue(9999, out int index);

            // Assert
            Assert.IsFalse(found);
            // 自動生成 TryGetIndexByHash は未登録時 index=-1 を返す
            Assert.AreEqual(-1, index);

            dic.Dispose();
        }

        [Test]
        public void SoACharaDataDic_Dispose_BlocksSubsequentAccess()
        {
            // Arrange
            SoACharaDataDic dic = new SoACharaDataDic(4);
            dic.Add(1, default, default, default, default);
            dic.Add(2, default, default, default, default);
            Assert.AreEqual(2, dic.Count);

            // Act
            Assert.DoesNotThrow(() => dic.Dispose());

            // Assert: 二重 Dispose は許容、Compat 経由のアクセスは ObjectDisposedException
            Assert.DoesNotThrow(() => dic.Dispose());
            Assert.Throws<System.ObjectDisposedException>(() =>
            {
                dic.TryGetValue(1, out int _);
            });
        }

        [Test]
        public void EquipmentStatus_NativeLayoutAndSlotReuse_PreserveTheEquipmentColumn()
        {
            Assert.That(UnsafeUtility.SizeOf<EquipmentStatus>(), Is.EqualTo(60));
            AssertOffset(nameof(EquipmentStatus.weaponId), 0);
            AssertOffset(nameof(EquipmentStatus.shieldId), 4);
            AssertOffset(nameof(EquipmentStatus.coreId), 8);
            AssertOffset(nameof(EquipmentStatus.gripMode), 12);
            AssertOffset(nameof(EquipmentStatus.attributeModifiers), 16);
            AssertOffset(nameof(EquipmentStatus.activeFlags), 40);
            AssertOffset(nameof(EquipmentStatus.weightRatio), 44);
            AssertOffset(nameof(EquipmentStatus.totalWeight), 48);
            AssertOffset(nameof(EquipmentStatus.maxWeightCapacity), 52);
            AssertOffset(nameof(EquipmentStatus.usesDerivedWeightCapacity), 56);

            using SoACharaDataDic data = new SoACharaDataDic(2);
            EquipmentStatus equipment = new EquipmentStatus
            {
                weaponId = 5, shieldId = 6, coreId = 7, gripMode = GripMode.TwoHanded,
                attributeModifiers = new StatModifier { str = 8, end = 9 },
                activeFlags = AbilityFlag.DoubleJump, weightRatio = 0.5f,
                totalWeight = 12f, maxWeightCapacity = 24f, usesDerivedWeightCapacity = true
            };
            data.Add(1, default, default, default, default);
            data.Add(2, default, default, default, default, equipment);
            data.Remove(1);
            data.Add(1, default, default, default, default);
            Assert.That(data.GetEquipmentStatus(2), Is.EqualTo(equipment));
            Assert.That(data.GetEquipmentStatus(1), Is.EqualTo(default(EquipmentStatus)));

            static void AssertOffset(string field, int expected)
            {
                int offset = UnsafeUtility.GetFieldOffset(typeof(EquipmentStatus).GetField(field));
                Assert.That(offset, Is.EqualTo(expected), field);
            }
        }

        [Test]
        public void SoACharaDataDic_EquipmentStatus_StoresAndRetrieves()
        {
            SoACharaDataDic dic = new SoACharaDataDic(4);
            int hash = 1;

            EquipmentStatus equip = new EquipmentStatus
            {
                weaponId = 5,
                gripMode = GripMode.TwoHanded,
                weightRatio = 0.8f
            };

            dic.Add(hash, default, default, default, default, equip);

            ref EquipmentStatus stored = ref dic.GetEquipmentStatus(hash);
            Assert.AreEqual(5, stored.weaponId);
            Assert.AreEqual(GripMode.TwoHanded, stored.gripMode);
            Assert.AreEqual(0.8f, stored.weightRatio, 0.001f);

            dic.Dispose();
        }

        [Test]
        public void CharacterFlags_ActState_PacksAndRetrievesCorrectly()
        {
            CharacterFlags flags = CharacterFlags.Pack(
                CharacterBelong.Enemy,
                CharacterFeature.Boss,
                ActState.Attacking,
                AbilityFlag.AirDash
            );

            Assert.AreEqual(CharacterBelong.Enemy, flags.Belong);
            Assert.AreEqual(CharacterFeature.Boss, flags.Feature);
            Assert.AreEqual(ActState.Attacking, flags.ActState);
            Assert.AreEqual(AbilityFlag.AirDash, flags.AbilityFlags);
        }

        [Test]
        public void SoACharaDataDic_BaseStats_StaysConsistentAcrossAddRemoveOverwriteAndCapacityFailure()
        {
            SoACharaDataDic dic = new SoACharaDataDic(2);
            try
            {
                dic.Add(10, new CharacterVitals { currentHp = 100, maxHp = 100, level = 1 }, default, default, default);
                dic.Add(20, new CharacterVitals { currentHp = 200, maxHp = 200, level = 2 }, default, default, default);
                Assert.IsTrue(dic.HasConsistentBaseStatsForTest());
                Assert.AreEqual(2, dic.BaseStatsCountForTest);

                // 容量上限でも既存キーの上書きは成功し、_baseStats も最新値へ同期される。
                dic.Add(20, new CharacterVitals { currentHp = 250, maxHp = 250, level = 3 }, default, default, default);
                Assert.AreEqual(2, dic.Count);
                Assert.IsTrue(dic.HasConsistentBaseStatsForTest());
                Assert.AreEqual(250, dic.GetBaseStats(20).maxHp);

                // 容量超過時に例外が出ても _baseStats 側に孤立エントリを残さない。
                Assert.Throws<System.InvalidOperationException>(() =>
                    dic.Add(30, new CharacterVitals { currentHp = 300, maxHp = 300, level = 3 }, default, default, default));
                Assert.IsTrue(dic.HasConsistentBaseStatsForTest());
                Assert.AreEqual(2, dic.BaseStatsCountForTest);

                // swap-back 削除後もキー集合と件数が完全一致する。
                dic.Remove(10);
                Assert.IsTrue(dic.HasConsistentBaseStatsForTest());
                Assert.AreEqual(1, dic.BaseStatsCountForTest);
                Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() => dic.GetBaseStats(10));

                // 削除済み行の index へのアクセスは範囲外例外で拒否される。
                Assert.Throws<System.ArgumentOutOfRangeException>(() => dic.GetCharacterResourcesByIndex(1));
                Assert.Throws<System.ArgumentOutOfRangeException>(() => dic.GetCharacterResourcesByIndex(-1));
            }
            finally
            {
                dic.Dispose();
            }
            Assert.AreEqual(0, dic.BaseStatsCountForTest);
        }
    }
}
