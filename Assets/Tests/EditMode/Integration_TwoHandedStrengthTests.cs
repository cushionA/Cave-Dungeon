using System;
using Game.Core;
using NUnit.Framework;
using R3;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// 両手持ちの間、武器の攻撃力の能力値補正だけ STR を 1.5 倍として扱うことを、
    /// 能力値の再導出と技の攻撃値の捕捉の両方で確かめる（#311）。
    /// </summary>
    public class Integration_TwoHandedStrengthTests
    {
        private sealed class TestEquipment : IEquippable, IEquipmentStatsProvider
        {
            public EquipSlot Slot { get; set; }
            public int Weight => 0;
            public AbilityFlag GrantedFlags => AbilityFlag.None;
            public EquipmentStatModifiers StatModifiers { get; set; }
            public StatusEffectApplicationData[] OnHitEffects => Array.Empty<StatusEffectApplicationData>();
            public void OnEquip(int ownerHash) { }
            public void OnUnequip(int ownerHash) { }
        }

        private const int k_Owner = 21;
        private const int k_BaseSlash = 17;
        private const int k_Strength = 20;

        // 武器: 斬撃100、STR係数1。STR20 → 120、STR30（両手持ち）→ 130。
        private static TestEquipment Weapon() => new TestEquipment
        {
            Slot = EquipSlot.Weapon,
            StatModifiers = new EquipmentStatModifiers
            {
                attackBonus = new ElementalStatus { slash = 100 },
                strengthScaling = 1f,
            },
        };

        // コア: 斬撃40、STR係数1。STR20 → 48。両手持ちでも変わらない。
        private static TestEquipment Core() => new TestEquipment
        {
            Slot = EquipSlot.Core,
            StatModifiers = new EquipmentStatModifiers
            {
                attackBonus = new ElementalStatus { slash = 40 },
                strengthScaling = 1f,
            },
        };

        private static GameManagerCore CreateCore()
        {
            GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            core.RegisterCharacter(k_Owner, new CharacterRegistration
            {
                baseStats = new CharacterBaseStats
                {
                    maxHp = 100, maxMp = 30, maxStamina = 50f,
                    attributes = new StatModifier { str = k_Strength },
                    combat = new CombatStats { attack = new ElementalStatus { slash = k_BaseSlash } },
                },
                growth = new CharacterGrowth { level = 1 },
                flags = CharacterFlags.Pack(CharacterBelong.Ally, CharacterFeature.Player, AbilityFlag.None),
            });
            return core;
        }

        [Test]
        public void TwoHandedStrength_GripSwitch_RecalculatesOnlyWeaponAttackBonus()
        {
            using GameManagerCore core = CreateCore();
            core.Equipment.Equip(k_Owner, Weapon());
            core.Equipment.Equip(k_Owner, Core());
            int oneHanded = k_BaseSlash + 120 + 48;
            Assert.AreEqual(oneHanded, core.Data.GetCombatStats(k_Owner).attack.slash);

            Assert.IsTrue(core.Equipment.Stats.SetGripMode(k_Owner, GripMode.TwoHanded));

            Assert.AreEqual(GripMode.TwoHanded, core.Data.GetEquipmentStatus(k_Owner).gripMode);
            Assert.AreEqual(k_BaseSlash + 130 + 48, core.Data.GetCombatStats(k_Owner).attack.slash);
            // 表示や他の計算に使う能力値そのものは変えない。
            Assert.AreEqual(k_Strength, core.Data.GetAttributes(k_Owner).str);
        }

        [Test]
        public void TwoHandedStrength_ToggleRepeatedly_RestoresOneHandedAttackWithoutAccumulating()
        {
            using GameManagerCore core = CreateCore();
            core.Equipment.Equip(k_Owner, Weapon());
            int oneHanded = core.Data.GetCombatStats(k_Owner).attack.slash;

            for (int i = 0; i < 3; i++)
            {
                core.Equipment.Stats.SetGripMode(k_Owner, GripMode.TwoHanded);
                Assert.AreEqual(k_BaseSlash + 130, core.Data.GetCombatStats(k_Owner).attack.slash);
                core.Equipment.Stats.SetGripMode(k_Owner, GripMode.OneHanded);
                Assert.AreEqual(oneHanded, core.Data.GetCombatStats(k_Owner).attack.slash);
            }
        }

        [Test]
        public void TwoHandedStrength_SetGripMode_NotifiesOnlyWhenGripChanges()
        {
            using GameManagerCore core = CreateCore();
            core.Equipment.Equip(k_Owner, Weapon());
            int notifications = 0;
            using IDisposable subscription = core.Events.OnCharacterStatsChanged.Subscribe(_ => notifications++);

            Assert.IsTrue(core.Equipment.Stats.SetGripMode(k_Owner, GripMode.OneHanded));
            Assert.AreEqual(0, notifications);
            Assert.IsTrue(core.Equipment.Stats.SetGripMode(k_Owner, GripMode.TwoHanded));
            Assert.AreEqual(1, notifications);
            Assert.IsTrue(core.Equipment.Stats.SetGripMode(k_Owner, GripMode.TwoHanded));
            Assert.AreEqual(1, notifications);
        }

        [Test]
        public void TwoHandedStrength_UnknownOwner_ReturnsFalse()
        {
            using GameManagerCore core = CreateCore();

            Assert.IsFalse(core.Equipment.Stats.SetGripMode(k_Owner + 1, GripMode.TwoHanded));
        }

        [Test]
        public void TwoHandedStrength_ReequipWhileTwoHanded_KeepsStrengthBonus()
        {
            using GameManagerCore core = CreateCore();
            core.Equipment.Stats.SetGripMode(k_Owner, GripMode.TwoHanded);

            core.Equipment.Equip(k_Owner, Weapon());

            Assert.AreEqual(k_BaseSlash + 130, core.Data.GetCombatStats(k_Owner).attack.slash);
        }

        [TestCase(GripMode.OneHanded, 10 + 120 + 48)]
        [TestCase(GripMode.TwoHanded, 10 + 130 + 48)]
        public void TwoHandedStrength_AuthoredWeaponAttack_UsesGripOnlyForWeaponBonus(GripMode grip, int expectedSlash)
        {
            using GameManagerCore core = CreateCore();
            core.Equipment.Equip(k_Owner, Weapon());
            core.Equipment.Equip(k_Owner, Core());
            core.Equipment.Stats.SetGripMode(k_Owner, grip);

            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(k_Owner, default(AttackMotionData),
                new ElementalStatus { slash = 10 }, core.Data, core.Actors, out AttackContext context,
                core.Equipment, AttackEquipmentSource.Weapon));

            Assert.AreEqual(expectedSlash, context.AttackStats.slash);
        }

        [Test]
        public void TwoHandedStrength_AuthoredShieldAttack_IgnoresTwoHandedStrength()
        {
            using GameManagerCore core = CreateCore();
            core.Equipment.Equip(k_Owner, new TestEquipment
            {
                Slot = EquipSlot.Shield,
                StatModifiers = new EquipmentStatModifiers
                {
                    attackBonus = new ElementalStatus { slash = 100 },
                    strengthScaling = 1f,
                },
            });
            core.Equipment.Stats.SetGripMode(k_Owner, GripMode.TwoHanded);

            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(k_Owner, default(AttackMotionData),
                new ElementalStatus { slash = 10 }, core.Data, core.Actors, out AttackContext context,
                core.Equipment, AttackEquipmentSource.Shield));

            Assert.AreEqual(10 + 120, context.AttackStats.slash);
        }
    }
}
