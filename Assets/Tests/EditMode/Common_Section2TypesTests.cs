using NUnit.Framework;
using UnityEngine;
using Game.Core;

namespace Game.Tests.EditMode
{
    public class Common_Section2TypesTests
    {
        // --- Enum Definitions ---

        [Test]
        public void ActionExecType_AllValues_AreDefined()
        {
            Assert.AreEqual(0, (int)ActionExecType.Attack);
            Assert.AreEqual(1, (int)ActionExecType.Cast);
            Assert.AreEqual(2, (int)ActionExecType.Instant);
            Assert.AreEqual(3, (int)ActionExecType.Sustained);
            Assert.AreEqual(4, (int)ActionExecType.Broadcast);
        }

        [Test]
        public void BulletFeature_Flags_CombineCorrectly()
        {
            BulletFeature flags = BulletFeature.Pierce | BulletFeature.Explode | BulletFeature.Knockback;

            Assert.IsTrue(flags.HasFlag(BulletFeature.Pierce));
            Assert.IsTrue(flags.HasFlag(BulletFeature.Explode));
            Assert.IsTrue(flags.HasFlag(BulletFeature.Knockback));
            Assert.IsFalse(flags.HasFlag(BulletFeature.Gravity));
            Assert.IsFalse(flags.HasFlag(BulletFeature.Shield));
        }

        [Test]
        public void GateType_AllValues_AreDefined()
        {
            Assert.AreEqual(0, (int)GateType.Clear);
            Assert.AreEqual(1, (int)GateType.Ability);
            Assert.AreEqual(2, (int)GateType.Key);
        }

        [Test]
        public void MagicType_AllValues_AreDefined()
        {
            Assert.AreEqual(0, (int)MagicType.Attack);
            Assert.AreEqual(1, (int)MagicType.Recover);
            Assert.AreEqual(2, (int)MagicType.Support);
        }

        // --- Struct Definitions ---

        [Test]
        public void ActionSlot_Fields_StoreCorrectly()
        {
            ActionSlot slot = new ActionSlot
            {
                execType = ActionExecType.Cast,
                paramId = 10,
                paramValue = 1.5f,
                displayName = "Fireball"
            };

            Assert.AreEqual(ActionExecType.Cast, slot.execType);
            Assert.AreEqual(10, slot.paramId);
            Assert.AreEqual(1.5f, slot.paramValue, 0.001f);
            Assert.AreEqual("Fireball", slot.displayName);
        }

        [Test]
        public void AICondition_Fields_StoreCorrectly()
        {
            AICondition condition = new AICondition
            {
                conditionType = AIConditionType.HpRatio,
                compareOp = CompareOp.Less,
                operandA = 30,
                filter = default
            };

            Assert.AreEqual(AIConditionType.HpRatio, condition.conditionType);
            Assert.AreEqual(CompareOp.Less, condition.compareOp);
            Assert.AreEqual(30, condition.operandA);
        }

        [Test]
        public void TargetFilter_Fields_StoreCorrectly()
        {
            TargetFilter filter = new TargetFilter
            {
                belong = CharacterBelong.Enemy,
                distanceRange = new Vector2(0f, 10f)
            };

            Assert.AreEqual(CharacterBelong.Enemy, filter.belong);
            Assert.AreEqual(0f, filter.distanceRange.x, 0.001f);
            Assert.AreEqual(10f, filter.distanceRange.y, 0.001f);
        }
    }
}
