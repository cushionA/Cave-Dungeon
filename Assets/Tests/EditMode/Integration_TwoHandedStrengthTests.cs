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
            public int Weight { get; set; }
            public AbilityFlag GrantedFlags { get; set; }
            public EquipmentStatModifiers StatModifiers { get; set; }
            public StatusEffectApplicationData[] OnHitEffects { get; set; } = Array.Empty<StatusEffectApplicationData>();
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
        public void GuardHand_GripChanges_NotifyOnlyEffectiveShieldStatsAndKeepCoreAndPermanentFlags()
        {
            using GameManagerCore core = CreateCore();
            TestEquipment sword = Weapon();
            EquipmentStatModifiers right = sword.StatModifiers;
            right.overridesGuard = true;
            right.guardStats = new GuardStats { guardStrength = 0.4f, slashCut = 0.25f };
            sword.StatModifiers = right;
            TestEquipment crystal = Core();
            crystal.GrantedFlags = AbilityFlag.Swim;
            crystal.Weight = 1;
            core.Equipment.Equip(k_Owner, sword);
            core.Equipment.Equip(k_Owner, crystal);
            Assert.IsTrue(core.Equipment.GrantAbilityFlags(k_Owner, AbilityFlag.DoubleJump));
            core.Equipment.Equip(k_Owner, new TestEquipment
            {
                Slot = EquipSlot.Shield, Weight = 6, GrantedFlags = AbilityFlag.GlideFloat,
                OnHitEffects = new[] { new StatusEffectApplicationData { info = new StatusEffectInfo { effect = StatusEffectId.Poison } } },
                StatModifiers = new EquipmentStatModifiers
                {
                    overridesGuard = true,
                    guardStats = new GuardStats { guardStrength = 0.9f, slashCut = 0.75f },
                    attackBonus = new ElementalStatus { slash = 50 }, strengthScaling = 1f,
                    defenseBonus = new ElementalStatus { fire = 7 },
                    statusDefense = new StatusEffectDefenseProfile { burn = new StatusEffectDefense { immune = true } },
                    attributes = new StatModifier { str = 5, dex = 1, intel = 2, vit = 3, mnd = 4, end = 5 },
                    bonusStamina = 7, bonusArmor = 8,
                },
            });
            int notifications = 0;
            using IDisposable changed = core.Events.OnCharacterStatsChanged.Subscribe(_ =>
            {
                bool isShieldActive = core.Data.GetEquipmentStatus(k_Owner).gripMode == GripMode.OneHanded;
                Assert.AreEqual(isShieldActive ? 0.9f : 0.4f, core.Data.GetCombatStats(k_Owner).guardStats.guardStrength);
                Assert.AreEqual(isShieldActive ? 7 : 1, core.Data.GetEquipmentStatus(k_Owner).totalWeight);
                notifications++;
            });
            for (int i = 0; i < 3; i++)
            {
                Check(GripMode.OneHanded);
                Check(GripMode.TwoHanded);
            }
            Check(GripMode.OneHanded);
            Assert.AreEqual(6, notifications);

            void Check(GripMode grip)
            {
                Assert.IsTrue(core.Equipment.Stats.SetGripMode(k_Owner, grip));
                bool isShieldActive = grip == GripMode.OneHanded;
                CharacterVitals vitals = core.Data.GetVitals(k_Owner);
                Assert.AreEqual(isShieldActive ? 130 : 100, vitals.maxHp);
                Assert.AreEqual(isShieldActive ? 50 : 30, vitals.maxMp);
                Assert.AreEqual(isShieldActive ? 57 : 50, vitals.maxStamina);
                Assert.AreEqual(isShieldActive ? 8 : 0, vitals.maxArmor);
                Assert.AreEqual(100, vitals.currentHp);
                Assert.AreEqual(isShieldActive ? new StatModifier { str = 25, dex = 1, intel = 2, vit = 3, mnd = 4, end = 5 }
                    : new StatModifier { str = 20 }, core.Data.GetAttributes(k_Owner));
                Assert.AreEqual(isShieldActive ? 7 : 0, core.Data.GetCombatStats(k_Owner).defense.fire);
                Assert.AreEqual(isShieldActive, core.Data.GetCombatStats(k_Owner).statusDefense.burn.immune);
                Assert.AreEqual(isShieldActive ? 1 : 0, core.Equipment.GetOnHitEffects(k_Owner, AttackEquipmentSource.Shield).Count);
                Assert.AreEqual(0, core.Equipment.GetOnHitEffects(k_Owner, AttackEquipmentSource.Weapon).Count);
                Assert.AreEqual(k_BaseSlash + (isShieldActive ? 125 + 62 + 50 : 130 + 48), core.Data.GetCombatStats(k_Owner).attack.slash);
                Assert.AreEqual(AbilityFlag.Swim | (isShieldActive ? AbilityFlag.GlideFloat : AbilityFlag.None),
                    core.Data.GetEquipmentStatus(k_Owner).activeFlags);
                Assert.AreEqual(AbilityFlag.DoubleJump | core.Data.GetEquipmentStatus(k_Owner).activeFlags,
                    core.Data.GetFlags(k_Owner).AbilityFlags);
                Assert.AreEqual(isShieldActive ? 10 + 62 + 50 : 10 + 48, Capture(AttackEquipmentSource.Shield));
                Assert.AreEqual(isShieldActive ? 10 + 125 + 50 : 10 + 130 + 48, Capture(AttackEquipmentSource.Weapon));
            }

            int Capture(AttackEquipmentSource hand)
            {
                Assert.IsTrue(CombatDataHelper.TryCaptureAttack(k_Owner, default, new ElementalStatus { slash = 10 },
                    core.Data, core.Actors, out AttackContext context, core.Equipment, hand));
                return context.AttackStats.slash;
            }
        }
    }
}
