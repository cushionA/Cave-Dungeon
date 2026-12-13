using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// 技の基礎値に掛ける能力値の係数と、基礎値から決める技の属性（#310）。
    /// </summary>
    public class AttackDamageInputTests
    {
        [Test]
        public void AttackAttributeScaling_WhenZero_ShouldReturnAuthoredBaseUnchanged()
        {
            ElementalStatus authored = new ElementalStatus { slash = 30, fire = 12 };
            StatModifier attributes = new StatModifier { str = 40, dex = 40, intel = 40 };

            ElementalStatus result = default(AttackAttributeScaling).Apply(authored, attributes);

            Assert.AreEqual(30, result.slash);
            Assert.AreEqual(12, result.fire);
        }

        [Test]
        public void AttackAttributeScaling_WhenSingleCoefficient_ShouldMatchEquipmentFormula()
        {
            ElementalStatus authored = new ElementalStatus { fire = 10, slash = 25 };
            StatModifier attributes = new StatModifier { intel = 20 };
            AttackAttributeScaling scaling = new AttackAttributeScaling { intelligence = 1.5f };

            ElementalStatus result = scaling.Apply(authored, attributes);

            Assert.AreEqual(EquipmentStatCalculator.CalculateScaledAttack(10, 1.5f, 20), result.fire);
            Assert.AreEqual(EquipmentStatCalculator.CalculateScaledAttack(25, 1.5f, 20), result.slash);
            Assert.AreEqual(13, result.fire, "10 × (1 + 1.5×20/100) = 13");
            Assert.AreEqual(0, result.dark, "基礎値0の属性は0のまま");
        }

        [Test]
        public void AttackAttributeScaling_WhenSeveralCoefficients_ShouldSumAttributeTerms()
        {
            ElementalStatus authored = new ElementalStatus { pierce = 100 };
            StatModifier attributes = new StatModifier { str = 10, dex = 20, intel = 30 };
            AttackAttributeScaling scaling = new AttackAttributeScaling
            {
                strength = 1f, dexterity = 0.5f, intelligence = 0.1f,
            };

            ElementalStatus result = scaling.Apply(authored, attributes);

            // 100 × (1 + (10 + 10 + 3) / 100) = 123
            Assert.AreEqual(123, result.pierce);
        }

        [Test]
        public void ElementsOf_WhenChannelsArePositive_ShouldReturnMatchingFlags()
        {
            ElementalStatus attack = new ElementalStatus { slash = 5, fire = 1, dark = -3 };

            Element result = CombatDataHelper.ElementsOf(attack);

            Assert.AreEqual(Element.Slash | Element.Fire, result);
        }

        [Test]
        public void ElementsOf_WhenAllZero_ShouldReturnNone()
        {
            Assert.AreEqual(Element.None, CombatDataHelper.ElementsOf(default));
        }

        [Test]
        public void AttackInfo_WhenBaseDamageIsAuthored_ShouldResolveElementFromBaseDamage()
        {
            AttackInfo info = ScriptableObject.CreateInstance<AttackInfo>();
            try
            {
                info.attackElement = Element.Thunder;
                info.baseDamage = new ElementalStatus { strike = 20, light = 5 };

                Assert.AreEqual(Element.Strike | Element.Light, info.ResolveAttackElement());
            }
            finally
            {
                Object.DestroyImmediate(info);
            }
        }

        [Test]
        public void AttackInfo_WhenBaseDamageIsAllZero_ShouldUseAttackElementField()
        {
            AttackInfo info = ScriptableObject.CreateInstance<AttackInfo>();
            try
            {
                info.attackElement = Element.Thunder;
                info.baseDamage = default;

                Assert.AreEqual(Element.Thunder, info.ResolveAttackElement());
            }
            finally
            {
                Object.DestroyImmediate(info);
            }
        }

        [Test]
        public void BuildMotionData_WhenBaseDamageIsAuthored_ShouldCarryDerivedElement()
        {
            AttackInfo info = ScriptableObject.CreateInstance<AttackInfo>();
            try
            {
                info.attackElement = Element.Slash;
                info.baseDamage = new ElementalStatus { fire = 8 };

                AttackMotionData motion = CombatDataHelper.BuildMotionData(info);

                Assert.AreEqual(Element.Fire, motion.attackElement);
            }
            finally
            {
                Object.DestroyImmediate(info);
            }
        }
    }
}
