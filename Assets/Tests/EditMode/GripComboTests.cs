using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class GripComboTests
    {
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
