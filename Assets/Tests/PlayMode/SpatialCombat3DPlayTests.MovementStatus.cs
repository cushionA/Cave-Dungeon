using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator MovementStatus3D_SlowAndSpeedUp_ScalePlanarMovementForAllActorRoles()
        {
            CharacterActor3D[] actors = CreateMovementStatusActors();
            yield return null;
            Settle(actors);

            float[] originalSpeeds = new float[actors.Length];
            for (int i = 0; i < actors.Length; i++)
            {
                SimulateMovementStatusStep(actors[i], jumpPressed: false);
                originalSpeeds[i] = actors[i].Motor.Velocity.z;
                Assert.That(originalSpeeds[i], Is.Positive, actors[i].name);
            }

            yield return new WaitForFixedUpdate();
            for (int i = 0; i < actors.Length; i++)
            {
                ApplyMovementStatus(actors[i], StatusEffectId.Slow, 0.5f);
                SimulateMovementStatusStep(actors[i], jumpPressed: false);
                Assert.That(actors[i].Motor.Velocity.z,
                    Is.EqualTo(originalSpeeds[i] * 0.5f).Within(0.01f), actors[i].name);
            }

            yield return new WaitForFixedUpdate();
            for (int i = 0; i < actors.Length; i++)
            {
                Assert.IsTrue(GameManager.StatusEffects.Remove(actors[i].Actor.Hash, StatusEffectId.Slow));
                ApplyMovementStatus(actors[i], StatusEffectId.SpeedUp, 0.5f);
                SimulateMovementStatusStep(actors[i], jumpPressed: false);
                Assert.That(actors[i].Motor.Velocity.z,
                    Is.EqualTo(originalSpeeds[i] * 1.5f).Within(0.01f), actors[i].name);
            }

            yield return new WaitForFixedUpdate();
            for (int i = 0; i < actors.Length; i++)
            {
                Assert.IsTrue(GameManager.StatusEffects.Remove(actors[i].Actor.Hash, StatusEffectId.SpeedUp));
                SimulateMovementStatusStep(actors[i], jumpPressed: false);
                Assert.That(actors[i].Motor.Velocity.z, Is.EqualTo(originalSpeeds[i]).Within(0.01f), actors[i].name);
            }
        }

        [UnityTest]
        public IEnumerator MovementStatus3D_StunAndFreeze_BlockWalkingAndJumpingUntilRemovedForAllActorRoles()
        {
            CharacterActor3D[] actors = CreateMovementStatusActors();
            yield return null;
            Settle(actors);

            StatusEffectId[] restrictions = { StatusEffectId.Stun, StatusEffectId.Freeze };
            foreach (StatusEffectId status in restrictions)
            {
                yield return new WaitForFixedUpdate();
                foreach (CharacterActor3D actor in actors)
                {
                    Assert.IsTrue(actor.Motor.IsGrounded, actor.name);
                    ApplyMovementStatus(actor, status);
                    SimulateMovementStatusStep(actor, jumpPressed: true);
                    Assert.That(actor.Motor.Velocity.z, Is.EqualTo(0f).Within(0.01f), actor.name);
                    Assert.IsTrue(actor.Motor.IsGrounded, actor.name);
                    Assert.IsTrue(GameManager.StatusEffects.Remove(actor.Actor.Hash, status));
                }
            }

            yield return new WaitForFixedUpdate();
            foreach (CharacterActor3D actor in actors)
            {
                SimulateMovementStatusStep(actor, jumpPressed: true);
                Assert.That(actor.Motor.Velocity.z, Is.Positive, actor.name);
                Assert.That(actor.Motor.Velocity.y, Is.Positive, actor.name);
                Assert.IsFalse(actor.Motor.IsGrounded, actor.name);
            }
        }

        [UnityTest]
        public IEnumerator MovementStatus3D_WhenFrozenInAir_FallsAndKeepsForcedKnockbackMotion()
        {
            CreateAttackFloor("Movement test floor", 0f);
            CharacterActor3D actor = CreateActor(_room, "Enemy", new Vector3(0f, 0.1f, 0f));
            yield return null;
            Settle(actor);

            actor.Motor.Simulate(Vector3.zero, true, k_PhysicsStep);
            float launchSpeed = actor.Motor.Velocity.y;
            Assert.That(launchSpeed, Is.Positive);
            ApplyMovementStatus(actor, StatusEffectId.Freeze);
            actor.Motor.Simulate(Vector3.forward, true, k_PhysicsStep);
            Assert.That(actor.Motor.Velocity.z, Is.EqualTo(0f).Within(0.01f));
            Assert.That(actor.Motor.Velocity.y, Is.Positive.And.LessThan(launchSpeed));

            for (int i = 0; i < 80 && !actor.Motor.IsGrounded; i++)
            {
                actor.Motor.Simulate(Vector3.forward, false, k_PhysicsStep);
                _room.GetPhysicsScene().Simulate(k_PhysicsStep);
            }
            Assert.IsTrue(actor.Motor.IsGrounded);

            ApplyMovementStatus(actor, StatusEffectId.Slow, 0.5f);
            GameManager.Actions.ReactKnockback3D(actor, actor.Actor, new Vector3(0f, 4f, 3f));
            yield return new WaitForFixedUpdate();
            Assert.That(actor.Motor.Velocity.z, Is.EqualTo(3f).Within(0.02f));
            Assert.That(actor.Motor.Velocity.y, Is.Positive);
        }

        private CharacterActor3D[] CreateMovementStatusActors()
        {
            CreateAttackFloor("Movement test floor", 0f);
            return new[]
            {
                CreateActor(_room, "Knight", new Vector3(-4.5f, 0.1f, 0f), CharacterBelong.Ally, CharacterFeature.Player),
                CreateActor(_room, "Sister", new Vector3(-1.5f, 0.1f, 0f), CharacterBelong.Ally, CharacterFeature.Companion),
                CreateActor(_room, "Enemy", new Vector3(1.5f, 0.1f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion),
                CreateActor(_room, "Summon", new Vector3(4.5f, 0.1f, 0f), CharacterBelong.Ally, CharacterFeature.Summon),
            };
        }

        private static void SimulateMovementStatusStep(CharacterActor3D actor, bool jumpPressed)
        {
            CharacterFeature feature = GameManager.Data.GetFlags(actor.Actor.Hash).Feature;
            if ((feature & (CharacterFeature.Player | CharacterFeature.Companion)) != 0)
            {
                actor.Motor.Simulate(Vector3.forward, jumpPressed, k_PhysicsStep);
            }
            else
            {
                actor.Motor.SimulateFixedStep(Vector3.forward, jumpPressed, k_PhysicsStep);
            }
        }

        private static void ApplyMovementStatus(CharacterActor3D actor, StatusEffectId status, float modifier = 0f)
        {
            Assert.IsTrue(GameManager.StatusEffects.Apply(actor.Actor.Hash,
                new StatusEffectInfo { effect = status, duration = 2f, modifier = modifier }));
        }
    }
}
