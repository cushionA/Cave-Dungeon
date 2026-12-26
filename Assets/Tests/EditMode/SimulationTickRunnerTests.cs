using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class SimulationTickRunnerTests
    {
        private sealed class World : ISimulationTickWorld
        {
            public readonly List<string> stages = new List<string>();
            public Vector3 nextFeet;
            public Vector3 sampledFeet;
            public Vector3 actionFeet;
            public Action onAdvance;
            public bool actionTransformsCurrent;
            public bool projectileTransformsCurrent;

            public void CaptureSimulationActors() => stages.Add("Actors");

            public void CaptureSimulationPhysics()
            {
                stages.Add("Physics");
                sampledFeet = nextFeet;
            }

            public bool AdvanceSimulationActions(float deltaTime, float currentTime)
            {
                onAdvance?.Invoke();
                stages.Add("Actions");
                actionFeet = sampledFeet;
                return actionTransformsCurrent;
            }

            public void AdvanceSimulationProjectiles(float deltaTime, bool transformsCurrent)
            {
                stages.Add("Projectiles");
                projectileTransformsCurrent = transformsCurrent;
            }

            public void CompleteSimulationTick(float deltaTime) => stages.Add("Complete");
        }

        [Test]
        public void SimulationTick_SharesTheSuppliedCombatTimeOnlyUntilTheTickEnds()
        {
            World world = new World();
            SimulationTickRunner runner = new SimulationTickRunner();
            world.onAdvance = () =>
            {
                Assert.AreEqual(10f, runner.CurrentTime);
                Assert.Throws<InvalidOperationException>(() => runner.Run(world, 0.02f, 100f));
                Assert.AreEqual(10f, runner.CurrentTime);
                throw new InvalidOperationException("test failure");
            };
            Assert.Throws<InvalidOperationException>(() => runner.Run(world, 0.02f, 10f));
            Assert.IsNull(runner.CurrentTime);
            world.onAdvance = () => Assert.AreEqual(11f, runner.CurrentTime);
            runner.Run(world, 0.02f, 11f);
            Assert.IsNull(runner.CurrentTime);
        }

        [Test]
        public void SimulationTick_UpdatesSharedActionsWithTheCurrentPoseInOrder()
        {
            World world = new World { nextFeet = new Vector3(1f, 2f, 3f) };
            SimulationTickRunner runner = new SimulationTickRunner();

            runner.Run(world, 0.02f, 1f);

            CollectionAssert.AreEqual(new[] { "Actors", "Physics", "Actions", "Projectiles", "Complete" }, world.stages);
            Assert.AreEqual(world.nextFeet, world.actionFeet);
            Assert.AreEqual(1, runner.TickId);

            world.nextFeet = new Vector3(-2f, 1f, 0f);
            runner.Run(world, 0.02f, 1.02f);

            Assert.AreEqual(world.nextFeet, world.actionFeet);
            Assert.AreEqual(2, runner.TickId);
        }

        [Test]
        public void SimulationTick_ReentrantRun_IsRejectedBeforeCapturingAnotherTick()
        {
            World world = new World();
            SimulationTickRunner runner = new SimulationTickRunner();
            world.onAdvance = () => Assert.Throws<InvalidOperationException>(() => runner.Run(world, 0.02f, 1f));

            runner.Run(world, 0.02f, 1f);

            CollectionAssert.AreEqual(new[] { "Actors", "Physics", "Actions", "Projectiles", "Complete" }, world.stages);
            Assert.AreEqual(1, runner.TickId);
        }

        [Test]
        public void SimulationTick_FailedAdvance_LeavesTickUncommittedAndAllowsNextTick()
        {
            World world = new World();
            SimulationTickRunner runner = new SimulationTickRunner();
            world.onAdvance = () => throw new InvalidOperationException("test failure");
            Assert.Throws<InvalidOperationException>(() => runner.Run(world, 0.02f, 1f));
            Assert.AreEqual(0, runner.TickId);
            world.onAdvance = null;

            runner.Run(world, 0.02f, 1.02f);

            Assert.AreEqual(1, runner.TickId);
            Assert.AreEqual("Complete", world.stages[world.stages.Count - 1]);
        }

        [Test]
        public void SimulationTick_UsesOnlyThisTicksActionSynchronizationForProjectiles()
        {
            World world = new World { actionTransformsCurrent = true };
            var runner = new SimulationTickRunner();
            runner.Run(world, 0.02f, 1f);
            Assert.IsTrue(world.projectileTransformsCurrent);

            world.actionTransformsCurrent = false;
            runner.Run(world, 0.02f, 1.02f);
            Assert.IsFalse(world.projectileTransformsCurrent);
        }

        [TestCase(-1f, 0f)]
        [TestCase(float.NaN, 0f)]
        [TestCase(float.PositiveInfinity, 0f)]
        [TestCase(0f, float.NaN)]
        public void SimulationTick_InvalidTime_RejectsBeforeWorldMutation(float deltaTime, float time)
        {
            World world = new World();
            SimulationTickRunner runner = new SimulationTickRunner();

            Assert.Throws<ArgumentOutOfRangeException>(() => runner.Run(world, deltaTime, time));
            Assert.IsEmpty(world.stages);
            Assert.AreEqual(0, runner.TickId);
        }
    }
}
