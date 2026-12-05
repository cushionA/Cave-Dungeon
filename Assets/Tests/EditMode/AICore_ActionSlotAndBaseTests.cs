using NUnit.Framework;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// 行動枠の値の保持を確かめる。旧2Dの行動ハンドラ（ActionBase）の試験は #271 で撤去した。
    /// 実行の受け渡しは AICore_ActionExecutorTests が扱う。
    /// </summary>
    public class AICore_ActionSlotAndBaseTests
    {
        [Test]
        public void ActionSlot_Create_SetsExecTypeCorrectly()
        {
            ActionSlot slot = new ActionSlot
            {
                execType = ActionExecType.Cast,
                paramId = 5,
                paramValue = 2.0f,
                displayName = "Fireball"
            };

            Assert.AreEqual(ActionExecType.Cast, slot.execType);
            Assert.AreEqual(5, slot.paramId);
            Assert.AreEqual(2.0f, slot.paramValue, 0.001f);
            Assert.AreEqual("Fireball", slot.displayName);
        }
    }
}
