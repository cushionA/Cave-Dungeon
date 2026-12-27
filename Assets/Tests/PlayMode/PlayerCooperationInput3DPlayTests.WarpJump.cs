using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class PlayerCooperationInput3DPlayTests
    {
        [UnityTest]
        public IEnumerator KnightWarp_JumpCompletionChangesDestination_DoesNotMoveOrSpendMp()
        {
            EquipKnightWarp();
            SetField(_companion, "followDistance", 10f);
            yield return null;
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
            yield return WaitForSupportToFinish();
            Vector3 departure = _knight.transform.position;
            _companion.transform.position = departure + Vector3.right * 4f;
            Physics.SyncTransforms();
            for (int i = 0; i < 25 && !_knight.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);

            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.W, Key.Space));
            InputSystem.Update();
            _devices.currentTime += .3;
            yield return new WaitForFixedUpdate();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.W, Key.Space, Key.C));
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            departure = _knight.transform.position;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            InputSystem.Update();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            Assert.That(_knight.Motor.HasPendingPlayerJump, Is.True);

            ActorRef knight = _knight.Actor;
            ActorRef caster = _companion.Caster;
            GameManager.Data.GetResources(caster.Hash).currentMp = 25f;
            float cooldown = _companion.CooperationCooldownRemaining;
            long cast = 0;
            bool changedDuringCast = false;
            using var listener = GameManager.Events.OnActionExecution.Subscribe(notification =>
            {
                if (notification.kind == ActionSignalKind.Started && notification.execution.ownerRef == caster)
                {
                    cast = notification.execution.instanceId;
                }
                if (cast != 0 && notification.kind == ActionSignalKind.Completed && notification.execution.ownerRef == knight)
                {
                    changedDuringCast = _loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy);
                }
            });

            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(changedDuringCast);
            Assert.IsFalse(GameManager.Actions.Execution.TryGetInstance(cast, out _));
            Assert.That(Vector3.ProjectOnPlane(_knight.transform.position - departure, Vector3.up).magnitude, Is.LessThan(0.05f));
            Assert.That(GameManager.Data.GetVitals(caster.Hash).currentMp, Is.GreaterThanOrEqualTo(25f));
            Assert.That(_companion.CooperationCooldownRemaining, Is.LessThanOrEqualTo(cooldown));
        }
    }
}
