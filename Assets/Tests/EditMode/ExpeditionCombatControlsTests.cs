#if UNITY_EDITOR
using System.Linq;
using NUnit.Framework;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Game.Tests.EditMode
{
    public sealed class ExpeditionCombatControlsTests
    {
        [Test]
        public void Catalyst_CastingUsesHeavyInsteadOfADedicatedAction()
        {
            JObject asset = JObject.Parse(File.ReadAllText("Assets/InputSystem_Actions.inputactions"));
            JToken map = asset["maps"].Single(m => (string)m["name"] == "Player");
            Assert.IsFalse(map["actions"].Any(a => (string)a["name"] == "Skill"));
            Assert.IsFalse(map["bindings"].Any(b => (string)b["action"] == "Skill"));
        }

        [TestCase("WeaponSkill", "<Keyboard>/q", "<Gamepad>/rightShoulder")]
        [TestCase("HeavyAttack", "<Keyboard>/x", "<Gamepad>/rightTrigger")]
        [TestCase("LockOn", "<Mouse>/middleButton", "<Gamepad>/rightStickPress")]
        public void CombatActionsHaveTheirOwnBindings(string action, string key, string pad)
        {
            JObject asset = JObject.Parse(File.ReadAllText("Assets/InputSystem_Actions.inputactions"));
            JToken map = asset["maps"].Single(m => (string)m["name"] == "Player");
            Assert.IsTrue(map["actions"].Any(a => (string)a["name"] == action), action);
            string[] bindings = map["bindings"].Where(b => (string)b["action"] == action)
                .Select(b => (string)b["path"]).ToArray();
            CollectionAssert.IsSubsetOf(new[] { key, pad }, bindings);
        }
    }
}
#endif
