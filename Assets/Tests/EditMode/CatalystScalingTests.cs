using System.Reflection;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class CatalystScalingTests
    {
        [Test]
        public void Catalyst_CurvesAreSelectedByWeaponLevelAndEvaluatedAtIntelligence()
        {
            EquipmentDefinition gear = ScriptableObject.CreateInstance<EquipmentDefinition>();
            try
            {
                Set("_slot", EquipSlot.Weapon);
                Set("_isCatalyst", true);
                Assert.IsTrue(gear.IsCatalyst);
                Assert.AreEqual(CatalystModifiers.Identity, gear.EvaluateCatalyst(10));
                Set("_catalystScaling", new[]
                {
                    new CatalystScaling { manaCost = AnimationCurve.Linear(0, 1f, 20, .5f) },
                    new CatalystScaling
                    {
                        power = AnimationCurve.Linear(0, 1f, 20, 2f),
                        castTime = AnimationCurve.Linear(0, 1f, 20, .5f),
                        effectDuration = AnimationCurve.Linear(0, 1f, 20, 3f),
                        manaCost = AnimationCurve.Linear(0, .5f, 20, 0f),
                    },
                });
                Assert.AreEqual(.75f, gear.EvaluateCatalyst(10).ManaCost);
                Assert.AreEqual(1f, gear.EvaluateCatalyst(10).Power);
                Set("_catalystLevel", 1);
                CatalystModifiers modifiers = gear.EvaluateCatalyst(10);
                Assert.AreEqual(1.5f, modifiers.Power);
                Assert.AreEqual(36, modifiers.HealAmount(24));
                Assert.AreEqual(.75f, modifiers.CastTime);
                Assert.AreEqual(2f, modifiers.EffectDuration);
                Assert.AreEqual(.25f, modifiers.ManaCost);
                Set("_catalystLevel", 100);
                Assert.AreEqual(2f, gear.EvaluateCatalyst(50).Power);
                Set("_slot", EquipSlot.Shield);
                Assert.IsFalse(gear.IsCatalyst);
                Assert.AreEqual(CatalystModifiers.Identity, gear.EvaluateCatalyst(10));
            }
            finally { Object.DestroyImmediate(gear); }

            void Set(string field, object value) =>
                typeof(EquipmentDefinition).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(gear, value);
        }

        [Test]
        public void Catalyst_SmallRecoveryKeepsAValidPositiveHeal()
        {
            CatalystScaling settings = new CatalystScaling { power = AnimationCurve.Linear(0, .5f, 1, .01f) };
            Assert.AreEqual(1, settings.Evaluate(0).HealAmount(1));
            Assert.AreEqual(1, settings.Evaluate(1).HealAmount(24));
            Assert.AreEqual(0, settings.Evaluate(0).HealAmount(0));
        }

        [Test]
        public void Catalyst_UnsetOrInvalidCurvesUseNeutralMultipliers()
        {
            CatalystScaling settings = new CatalystScaling
            {
                power = new AnimationCurve(),
                castTime = AnimationCurve.Linear(0, -1, 10, -2),
            };
            Assert.AreEqual(CatalystModifiers.Identity, settings.Evaluate(2));
        }
    }
}
