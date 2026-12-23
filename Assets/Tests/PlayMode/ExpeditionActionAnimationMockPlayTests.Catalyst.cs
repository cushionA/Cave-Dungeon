#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        private const int k_CatalystSword = 4204;

        [UnityTest]
        public IEnumerator Catalyst_OrdinarySwordCannotCastWithOldInputAndKeepsHeavy()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            Assert.IsTrue(_loadout.TryAssignSpell(0, k_FlameCircleId));
            Assert.IsNull(_loadout.ResolveSpellAttack());
            SendPad(new GamepadState { leftTrigger = 1f });
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(_knight.Actor.Hash, out _));
            SendPad(new GamepadState { rightTrigger = 1f });
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution heavy));
            Assert.IsTrue(heavy.holdForCharge);
            SendPad(default);
        }

        [UnityTest]
        public IEnumerator Catalyst_SwordHasIndependentArtAndCastsOnlyWithHeavy()
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CatalystSword));
            Assert.IsTrue(_loadout.TryAssignSpell(0, k_FlameCircleId));
            Assert.IsNotNull(_loadout.ResolveWeaponAttack());
            Assert.IsNotNull(_loadout.ResolveTechnique(_knight.Actor));
            SendPad(new GamepadState().WithButton(GamepadButton.RightShoulder));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution art));
            Assert.IsFalse(art.definition.gameplay.HasFlag(ActionGameplayFlags.Cast));
            SendPad(default);
            _execution.Tick(2f);
            yield return new WaitForFixedUpdate();
            SendPad(new GamepadState { rightTrigger = 1f });
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution cast));
            Assert.IsTrue(cast.definition.gameplay.HasFlag(ActionGameplayFlags.Cast));
            Assert.IsFalse(cast.holdForCharge);
            SendPad(default);
        }
    }
}
#endif
