#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using UnityEngine;
using UnityEngine.TestTools;
using NUnit.Framework;
using UnityEngine.InputSystem.LowLevel;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        private const int k_StanceHeavyBow = 4203;
        private const int k_StancePracticeShield = 4231;
        private const int k_StanceIronShield = 4232;

        [UnityTest]
        public IEnumerator Stance_SwordGrip_ReplacesIdleStrideAndGuardAndRestoresTheOriginals()
        {
            Animator animator = _presentation.GetComponent<Animator>();
            AnimationClip idle = SampleStance(animator);
            Quaternion rest = _leftArm.localRotation;
            AnimationClip walk = SampleStance(animator, moving: true);
            AnimationClip guard = SampleStance(animator, guarding: true);
            Assert.IsFalse(_leftArm.Find("Practice shield").gameObject.activeSelf);
            AssertHandsApart();
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            Assert.AreNotSame(idle, SampleStance(animator));
            Assert.That(Quaternion.Angle(rest, _leftArm.localRotation), Is.GreaterThan(30f));
            AssertHandsTogether();
            Assert.AreNotSame(walk, SampleStance(animator, moving: true));
            AssertHandsTogether();
            Assert.AreNotSame(guard, SampleStance(animator, guarding: true));
            AssertHandsTogether();
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            Assert.AreSame(guard, SampleStance(animator, guarding: true));
            AssertHandsApart();
            Assert.AreSame(walk, SampleStance(animator, moving: true));
            Assert.AreSame(idle, SampleStance(animator));
            Assert.That(Quaternion.Angle(rest, _leftArm.localRotation), Is.LessThan(k_PoseTolerance));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Stance_Shield_OnlyOverridesGuardAndReturnsWithOneHandedGripOrLoad()
        {
            Animator animator = _presentation.GetComponent<Animator>();
            GameManager.Inventory.Add(k_StancePracticeShield, ItemCategory.Shield, 1, 1);
            GameManager.Inventory.Add(k_StanceIronShield, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(k_StancePracticeShield));
            AnimationClip idle = SampleStance(animator);
            Transform shield = _leftArm.Find("Practice shield");
            Vector3 restPoint = shield.localPosition;
            Quaternion restRotation = shield.localRotation;
            AnimationClip practice = SampleStance(animator, guarding: true);
            AssertShieldFacingFront();
            Quaternion raised = _leftArm.localRotation;
            Assert.IsTrue(_loadout.TryEquipShield(k_StanceIronShield));
            Assert.AreSame(idle, SampleStance(animator));
            Assert.That(Vector3.Distance(restPoint, shield.localPosition), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(restRotation, shield.localRotation), Is.LessThan(k_PoseTolerance));
            AnimationClip iron = SampleStance(animator, guarding: true);
            AssertShieldFacingFront();
            Assert.AreNotSame(practice, iron);
            Assert.That(Quaternion.Angle(raised, _leftArm.localRotation), Is.GreaterThan(10f));
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            Assert.AreNotSame(iron, SampleStance(animator, guarding: true));
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            Assert.AreSame(iron, SampleStance(animator, guarding: true));
            Assert.IsTrue(_loadout.TryEquipShield(k_StancePracticeShield));
            Assert.AreSame(practice, SampleStance(animator, guarding: true));
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.AreEqual(k_StanceIronShield, _loadout.CurrentShieldId);
            Assert.AreSame(iron, SampleStance(animator, guarding: true));
        }

        [UnityTest]
        public IEnumerator Stance_WeaponSwap_PreservesTheStrikeAndDoesNotChangeTheSharedController()
        {
            Animator animator = _presentation.GetComponent<Animator>();
            RuntimeAnimatorController original = animator.runtimeAnimatorController;
            AnimationClip idle = SampleStance(animator);
            AnimationClip walk = SampleStance(animator, moving: true);
            AnimationClip guard = SampleStance(animator, guarding: true);
            SampleStance(animator);
            yield return Press(GamepadButton.RightShoulder);
            long strike = AnticipatingInstance();
            MotionInfo sword = _loadout.ResolveWeaponAttack().GetMotion();
            yield return PresentAt(strike, sword.preMotionDuration + k_ActiveSampleOffset, AnimationPhase.Active);
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CrossbowId));
            Assert.AreSame(original, animator.runtimeAnimatorController);
            Assert.IsTrue(_presentation.HasMotion(strike));
            yield return Finish(strike, sword);
            Assert.AreNotSame(idle, SampleStance(animator));
            Assert.AreNotSame(walk, SampleStance(animator, moving: true));
            Assert.AreSame(guard, SampleStance(animator, guarding: true));
            RuntimeAnimatorController local = animator.runtimeAnimatorController;
            Assert.AreNotSame(original, local);
            yield return null;
            Assert.AreSame(local, animator.runtimeAnimatorController);
            _loadout.enabled = false;
            Assert.AreSame(original, animator.runtimeAnimatorController);
            Assert.AreSame(idle, SampleStance(animator));
            _loadout.enabled = true;
            yield return null;
            Assert.AreNotSame(idle, SampleStance(animator));
        }

        [UnityTest]
        public IEnumerator Stance_BowAndShield_PreserveWeaponOverridesAndReuseTheSameController()
        {
            Animator animator = _presentation.GetComponent<Animator>();
            GameManager.Inventory.Add(k_StancePracticeShield, ItemCategory.Shield, 1, 1);
            GameManager.Inventory.Add(k_StanceIronShield, ItemCategory.Shield, 1, 1);
            GameManager.Inventory.Add(k_StanceHeavyBow, ItemCategory.Weapon, 1, 1);
            Assert.IsTrue(_loadout.TryEquipWeapon(k_CrossbowId));
            Assert.IsTrue(_loadout.TryEquipShield(k_StancePracticeShield));
            AnimationClip idle = SampleStance(animator);
            AnimationClip walk = SampleStance(animator, moving: true);
            Transform shield = _leftArm.Find("Practice shield");
            Vector3 restPoint = shield.localPosition;
            Quaternion restRotation = shield.localRotation;
            AnimationClip guard = SampleStance(animator, guarding: true);
            RuntimeAnimatorController local = animator.runtimeAnimatorController;
            Assert.IsTrue(_loadout.TryEquipShield(k_StanceIronShield));
            Assert.AreSame(idle, SampleStance(animator));
            Assert.AreSame(walk, SampleStance(animator, moving: true));
            Assert.That(Vector3.Distance(restPoint, shield.localPosition), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(restRotation, shield.localRotation), Is.LessThan(k_PoseTolerance));
            AnimationClip iron = SampleStance(animator, guarding: true);
            Assert.AreNotSame(guard, iron);

            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            AnimationClip braced = SampleStance(animator);
            Assert.AreNotSame(idle, braced);
            AssertHandsTogether();
            Assert.AreNotSame(walk, SampleStance(animator, moving: true));
            AssertHandsTogether();
            Assert.AreNotSame(iron, SampleStance(animator, guarding: true));
            AssertHandsTogether();
            Assert.IsTrue(_loadout.TryEquipWeapon(k_StanceHeavyBow));
            Assert.AreSame(idle, SampleStance(animator));
            Assert.AreSame(iron, SampleStance(animator, guarding: true));
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            Assert.AreSame(braced, SampleStance(animator));
            Assert.AreSame(local, animator.runtimeAnimatorController);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Stance_IronShield_GamepadGuardShowsTheHighBlockAndLocksGripUntilRelease()
        {
            GameManager.Inventory.Add(k_StanceIronShield, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(k_StanceIronShield));
            Animator animator = _presentation.GetComponent<Animator>();
            Transform shield = _leftArm.Find("Practice shield");
            Vector3 restPoint = shield.localPosition;
            Quaternion restRotation = shield.localRotation;
            SendPad(new GamepadState().WithButton(GamepadButton.LeftShoulder, true));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(_knight.Actor.Hash).isGuarding);
            Assert.IsFalse(_loadout.TrySwitchGrip(_knight.Actor));
            _presentation.TickFrame();
            WaitForPose(animator, "Guard");
            Assert.That(Quaternion.Angle(Quaternion.Euler(-95f, 28f, 6f), _leftArm.localRotation),
                Is.LessThan(k_PoseTolerance));
            AssertShieldFacingFront();
            SendPad(default);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Data.GetDefenseState(_knight.Actor.Hash).isGuarding);
            _presentation.TickFrame();
            WaitForPose(animator, "Idle");
            Assert.That(Vector3.Distance(restPoint, shield.localPosition), Is.LessThan(0.001f));
            Assert.That(Quaternion.Angle(restRotation, shield.localRotation), Is.LessThan(k_PoseTolerance));
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
        }

        private void AssertShieldFacingFront()
        {
            Transform shield = _leftArm.Find("Practice shield");
            Transform hand = _leftArm.Find("Gauntlet");
            Vector3 forward = _knight.transform.forward;
            Assert.IsTrue(shield.gameObject.activeInHierarchy);
            Assert.That(Vector3.Dot(shield.forward, forward), Is.GreaterThan(0.9f));
            Assert.That(Vector3.Dot(shield.position - hand.position, forward), Is.InRange(0.05f, 0.18f));
        }

        private static AnimationClip SampleStance(Animator animator, bool moving = false, bool guarding = false)
        {
            animator.SetBool("Grounded", true);
            animator.SetBool("Guarding", guarding);
            animator.SetFloat("Speed", moving ? 1f : 0f);
            return WaitForPose(animator, guarding ? "Guard" : moving ? "Walk" : "Idle");
        }

        private static AnimationClip WaitForPose(Animator animator, string state)
        {
            for (int step = 0; step < 12; step++)
            {
                animator.Update(0.05f);
                if (!animator.IsInTransition(0) && animator.GetCurrentAnimatorStateInfo(0).IsName(state)) { break; }
            }
            Assert.IsFalse(animator.IsInTransition(0));
            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName(state), state);
            AnimatorClipInfo[] clips = animator.GetCurrentAnimatorClipInfo(0);
            Assert.AreEqual(1, clips.Length);
            return clips[0].clip;
        }

        private void AssertHandsApart()
        {
            Transform left = _leftArm.Find("Gauntlet");
            Transform right = _rightArm.Find("Gauntlet");
            Assert.That(Vector3.Distance(left.position, right.position), Is.GreaterThan(0.4f));
        }

        private void AssertHandsTogether()
        {
            Transform left = _leftArm.Find("Gauntlet");
            Transform right = _rightArm.Find("Gauntlet");
            Assert.That(Vector3.Distance(left.position, right.position), Is.InRange(0.10f, 0.23f));
        }
    }
}
#endif
