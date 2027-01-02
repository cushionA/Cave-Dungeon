#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        [UnityTest]
        public IEnumerator ExpeditionWind_BothForksTeachTheCurrentAndKeepTheEntranceObjective()
        {
            yield return LoadReach(1);
            _knight.GetComponent<PlayerCharacterInput3D>().enabled = true;
            _knight.GetComponent<PlayerInput>().SwitchCurrentActionMap("Player");
            CharacterActor3D sister = All<CompanionController3D>(_entrance).Single().GetComponent<CharacterActor3D>();
            VisualElement hud = Root<ExpeditionHud3D>();
            Label guide = hud.Q<Label>("hud-mine-guide");
            foreach ((float x, float z, string text, bool nearby) in new[] { (-60f, 48f, "追い風", true),
                (60f, 124f, "追い風", false), (0f, 28f, "金のレバー", true) })
            {
                PlaceAt(z, x);
                Vector3 offset = Vector3.back * (nearby ? 1.5f : 6f);
                ExpeditionSavePoint3D.PlaceKnight(sister, _knight.transform.position + offset, Quaternion.identity);
                yield return new WaitForFixedUpdate();
                yield return null;
                yield return null;
                Assert.AreEqual(DisplayStyle.Flex, guide.resolvedStyle.display);
                Assert.That(guide.text, Does.Contain(text));
                if (nearby) { Assert.That(hud.Q<Label>("hud-interaction").text, Does.Contain("シスター")); }
            }
        }

        [UnityTest]
        public IEnumerator ExpeditionWind_OnlyFollowingTheCurrentOnFootSpeedsUp()
        {
            yield return LoadReach(1);
            // 取水堰。中庭前の右へ膨らむ風を同じ歩き入力で横切って比較する。
            CharacterMotor3D motor = _knight.Motor;
            float distance = 0;
            IEnumerator Walk(float x, Vector3 direction)
            {
                PlaceAt(319, x);
                yield return new WaitForFixedUpdate();
                motor.SimulatePlayerStep(Vector3.zero, false, Time.fixedDeltaTime, _knight, GameManager.Actions);
                Assert.IsTrue(motor.IsGrounded);
                Vector3 origin = motor.FeetPosition;
                for (int tick = 0; tick < 10; ++tick)
                {
                    yield return new WaitForFixedUpdate();
                    motor.SimulatePlayerStep(direction, false, Time.fixedDeltaTime, _knight, GameManager.Actions);
                }
                distance = Vector3.Dot(motor.FeetPosition - origin, direction);
            }

            yield return Walk(-4f, Vector3.forward);
            float ordinary = distance;
            Assert.That(ordinary, Is.GreaterThan(.2f));
            yield return Walk(2.5f, Vector3.back);
            Assert.That(distance, Is.EqualTo(ordinary).Within(.02f), "逆走");
            yield return Walk(2.5f, Vector3.forward);
            Assert.That(distance, Is.GreaterThan(ordinary * 1.6f), "追い風");
            yield return Walk(-4f, Vector3.forward);
            Assert.That(distance, Is.EqualTo(ordinary).Within(.02f), "風から離れた後");
        }
    }
}
#endif
