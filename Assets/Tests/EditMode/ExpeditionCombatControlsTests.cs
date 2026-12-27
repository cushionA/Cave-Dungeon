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

        [Test]
        public void PlayerMap_RunUpJumpUsesStickPress()
        {
            JObject asset = JObject.Parse(File.ReadAllText("Assets/InputSystem_Actions.inputactions"));
            JToken map = asset["maps"].Single(m => (string)m["name"] == "Player");
            Assert.IsTrue(map["bindings"].Any(b => (string)b["action"] == "Jump" && (string)b["path"] == "<Gamepad>/leftStickPress"));
        }

        [TestCase("Attack", "<Mouse>/leftButton", "<Gamepad>/rightShoulder")]
        [TestCase("WeaponSkill", "<Keyboard>/leftCtrl", "<Gamepad>/leftTrigger")]
        [TestCase("Interact", "<Keyboard>/e", "<Gamepad>/buttonEast")]
        [TestCase("GripSwitch", "<Keyboard>/g", "<Gamepad>/buttonNorth")]
        [TestCase("Cooperation", "<Keyboard>/v", "<Gamepad>/dpad/right")]
        [TestCase("CooperationNext", "<Keyboard>/z", "<Gamepad>/dpad/left")]
        [TestCase("FieldOrder", "<Keyboard>/f", "<Gamepad>/dpad/up")]
        [TestCase("Next", "<Keyboard>/2", "<Gamepad>/dpad/down")]
        [TestCase("Guard", "<Mouse>/rightButton", "<Gamepad>/leftShoulder")]
        [TestCase("ItemUse", "<Keyboard>/r", "<Gamepad>/buttonWest")]
        [TestCase("Sprint", "<Keyboard>/space", "<Gamepad>/buttonSouth")]
        [TestCase("LockOn", "<Keyboard>/q", "<Gamepad>/rightStickPress")]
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
