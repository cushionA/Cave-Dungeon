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
        [UnityTest]
        public IEnumerator SwordLight_SecondStageSweepsBackAcrossTheKnightAndReturnsToIdle()
        {
            AttackInfo[] chain = _loadout.ResolveWeaponActions().lightCombo;
            MotionInfo first = chain[0].GetMotion();
            MotionInfo second = chain[1].GetMotion();
            Transform tip = _rightArm.Find("Sword/Point");
            Assert.IsTrue(tip.gameObject.activeInHierarchy);
            Quaternion rest = _rightArm.localRotation;
            yield return Press(GamepadButton.RightShoulder);
            long opening = AnticipatingInstance();
            yield return PresentAt(opening, first.preMotionDuration + first.activeMotionDuration * 0.9f, AnimationPhase.Active);
            Assert.Less(_knight.transform.InverseTransformPoint(tip.position).x, -0.25f);

            yield return Press(GamepadButton.RightShoulder);
            _execution.Tick(first.activeMotionDuration * 0.1f + first.recoveryDuration + k_ActiveSampleOffset);
            yield return new WaitForFixedUpdate();
            long followUp = AnticipatingInstance();
            Assert.AreNotEqual(opening, followUp);
            Assert.IsTrue(_execution.TryGetInstance(followUp, out ActionExecution action));
            Assert.AreEqual(7f, action.definition.staminaCost);
            yield return PresentAt(followUp, second.preMotionDuration * 0.9f, AnimationPhase.Anticipation);
            Assert.Less(_knight.transform.InverseTransformPoint(tip.position).x, -0.25f);
            yield return PresentAt(followUp, second.preMotionDuration + second.activeMotionDuration * 0.9f, AnimationPhase.Active);
            Assert.Greater(_knight.transform.InverseTransformPoint(tip.position).x, 0.75f);
            Assert.AreNotSame(first.activeClip, second.activeClip);
            yield return PresentAt(followUp, second.preMotionDuration + second.activeMotionDuration
                + second.recoveryDuration * 0.9f, AnimationPhase.Recovery);
            Assert.Less(Quaternion.Angle(rest, _rightArm.localRotation), 20f);
            yield return Finish(followUp, second);
            Assert.Less(Quaternion.Angle(rest, _rightArm.localRotation), k_PoseTolerance);
        }

        [UnityTest]
        public IEnumerator SwordLight_FinisherLiftsTheBladeAboveTheHeadAndCutsForward()
        {
            AttackInfo finisher = _loadout.ResolveWeaponActions().lightCombo[2];
            MotionInfo motion = finisher.GetMotion();
            Transform point = _rightArm.Find("Sword/Point");
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, finisher, out long action));
            yield return PresentAt(action, motion.preMotionDuration * 0.95f, AnimationPhase.Anticipation);
            Assert.Greater(_knight.transform.InverseTransformPoint(point.position).y, 2f);
            yield return PresentAt(action, motion.preMotionDuration + motion.activeMotionDuration * 0.85f, AnimationPhase.Active);
            Vector3 end = _knight.transform.InverseTransformPoint(point.position);
            Assert.Less(end.y, 1.2f);
            Assert.Greater(end.z, 0.85f);
            yield return Finish(action, motion);
        }

        [UnityTest]
        public IEnumerator SwordHeavy_OnlyMaximumChargeChangesTheStrikeAndPower()
        {
            AttackInfo heavy = _loadout.ResolveWeaponActions().heavy;
            MotionInfo motion = heavy.GetMotion();
            Quaternion regular = default;
            foreach (float hold in new[] { 0f, heavy.chargeTimeMax - .01f, heavy.chargeTimeMax })
            {
                yield return SetTrigger(true);
                long id = AnticipatingInstance();
                if (hold > 0f) { _execution.Tick(motion.preMotionDuration + hold); }
                yield return SetTrigger(false);
                yield return PresentAt(id, motion.preMotionDuration + motion.activeMotionDuration * .5f, AnimationPhase.Active);
                Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution swing));
                if (hold == 0f) { regular = _rightArm.localRotation; }
                float angle = Quaternion.Angle(regular, _rightArm.localRotation);
                if (hold < heavy.chargeTimeMax)
                {
                    Assert.Less(angle, k_PoseTolerance);
                    Assert.AreEqual(1f, swing.chargeMultiplier);
                }
                else
                {
                    Assert.Greater(angle, 15f);
                    Assert.AreEqual(heavy.chargeDamageMultiplier, swing.chargeMultiplier);
                }
                yield return Finish(id, motion);
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator SwordHeavy_HoldsTheBladeOutsideTheRightShoulderUntilRelease()
        {
            Transform point = _rightArm.Find("Sword/Point");
            MotionInfo motion = _loadout.ResolveWeaponActions().heavy.GetMotion();
            yield return SetTrigger(true);
            long action = AnticipatingInstance();
            yield return PresentAt(action, motion.preMotionDuration + 0.1f, AnimationPhase.Charging);
            Quaternion held = _rightArm.localRotation;
            Assert.Greater(_knight.transform.InverseTransformPoint(point.position).x, 1.1f);
            yield return PresentAt(action, motion.preMotionDuration + 0.8f, AnimationPhase.Charging);
            Assert.Less(Quaternion.Angle(held, _rightArm.localRotation), k_PoseTolerance);
            yield return SetTrigger(false);
            Assert.IsTrue(_execution.TryGetInstance(action, out ActionExecution released));
            yield return PresentAt(action, released.elapsed + motion.activeMotionDuration * 0.9f, AnimationPhase.Active);
            Assert.Less(_knight.transform.InverseTransformPoint(point.position).x, -0.3f);
            yield return Finish(action, motion);
        }
    }
}
#endif
