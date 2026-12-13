using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class GripComboTests
    {
        [Test]
        public void GripManager_ToggleGrip_SwitchesBetweenModes()
        {
            // Arrange
            GripManager grip = new GripManager(GripMode.OneHanded);
            Assert.AreEqual(GripMode.OneHanded, grip.CurrentGrip);

            // Act & Assert: OneHanded → TwoHanded
            GripMode result1 = grip.ToggleGrip();
            Assert.AreEqual(GripMode.TwoHanded, result1);
            Assert.AreEqual(GripMode.TwoHanded, grip.CurrentGrip);

            // Act & Assert: TwoHanded → OneHanded
            GripMode result2 = grip.ToggleGrip();
            Assert.AreEqual(GripMode.OneHanded, result2);
            Assert.AreEqual(GripMode.OneHanded, grip.CurrentGrip);
        }

        [Test]
        public void GripManager_DetermineSkillSource_ThreePatterns()
        {
            // 両手持ち → 常にWeapon
            SkillSource twoHanded = GripManager.DetermineSkillSource(GripMode.TwoHanded, hasShield: true);
            Assert.AreEqual(SkillSource.Weapon, twoHanded);

            // 片手持ち + 盾あり → Shield
            SkillSource oneHandedWithShield = GripManager.DetermineSkillSource(GripMode.OneHanded, hasShield: true);
            Assert.AreEqual(SkillSource.Shield, oneHandedWithShield);

            // 片手持ち + 盾なし → Weapon
            SkillSource oneHandedNoShield = GripManager.DetermineSkillSource(GripMode.OneHanded, hasShield: false);
            Assert.AreEqual(SkillSource.Weapon, oneHandedNoShield);
        }

        [TestCase(GripMode.OneHanded, 20, 20)]
        [TestCase(GripMode.TwoHanded, 20, 30)]
        [TestCase(GripMode.TwoHanded, 15, 22)]
        [TestCase(GripMode.TwoHanded, 0, 0)]
        public void GripMode_ApplyGripToWeaponAttributes_TwoHandedScalesOnlyStrength(GripMode grip, int str, int expectedStr)
        {
            StatModifier attributes = new StatModifier { str = str, dex = 11, intel = 12, vit = 13, mnd = 14, end = 15 };

            StatModifier result = CharacterStatCalculator.ApplyGripToWeaponAttributes(attributes, grip);

            Assert.AreEqual(expectedStr, result.str, "両手持ちは STR を 1.5 倍（端数切り捨て）");
            Assert.AreEqual((11, 12, 13, 14, 15), (result.dex, result.intel, result.vit, result.mnd, result.end));
        }

        [Test]
        public void GripMode_ApplyGripToWeaponAttributes_HugeStrengthDoesNotOverflow()
        {
            StatModifier attributes = new StatModifier { str = int.MaxValue };

            Assert.AreEqual(int.MaxValue,
                CharacterStatCalculator.ApplyGripToWeaponAttributes(attributes, GripMode.TwoHanded).str);
        }
    }
}
