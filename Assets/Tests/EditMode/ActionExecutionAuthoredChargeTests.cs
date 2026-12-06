using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public sealed class ActionExecutionAuthoredChargeTests
    {
        private const int k_Owner = 10;

        private sealed class World : IExecutionWorld
        {
            private ActionActorState _state = new ActionActorState
            {
                resources = new CharacterResources { currentHp = 100, currentStamina = 100 },
            };

            public ActState ActState => _state.flags.ActState;

            public bool TryGetActor(int hash, out ActionActorState actor)
            {
                actor = _state;
                return hash == k_Owner;
            }

            public void CommitActor(int hash, in ActionActorState actor) => _state = actor;
        }

        [TestCase(0f, 1f)]
        [TestCase(0.125f, 1f)]
        [TestCase(0.25f, 1f)]
        [TestCase(0.5f, 2f)]
        [TestCase(0.75f, 3f)]
        [TestCase(2f, 3f)]
        public void HeldAction_AdvancesOnReleaseAtTheCapturedMultiplier(float held, float expected)
        {
            ActorRegistry registry = new ActorRegistry();
            ActorRef owner = registry.Register(k_Owner);
            World world = new World();
            using ActionExecutionSystem execution = new ActionExecutionSystem(world, registry);
            execution.RegisterActor(k_Owner);
            ActionDefinitionData definition = ChargeDefinition();
            int id = execution.RegisterDefinition(definition);
            Assert.IsTrue(execution.TryStart(new ActionRequest { ownerRef = owner, definitionId = id, holdForCharge = true }, out long instance));
            Assert.IsTrue(execution.TryGetInstance(instance, out ActionExecution anticipation));
            Assert.AreEqual(AnimationPhase.Anticipation, anticipation.phase);

            execution.Tick(0.125f);
            execution.Tick(held);
            Assert.IsTrue(execution.TryGetInstance(instance, out ActionExecution charging));
            Assert.AreEqual(AnimationPhase.Charging, charging.phase);
            Assert.AreEqual(0.125f, charging.elapsed);
            Assert.AreEqual(ActState.AttackPrep, world.ActState);

            definition.id = id;
            definition.chargeDamageMultiplier = 5f;
            execution.UpdateDefinition(id, definition);
            float notifiedMultiplier = 0f;
            execution.Changed += change =>
            {
                if (change.execution.instanceId == instance && change.kind == ActionSignalKind.Released)
                {
                    notifiedMultiplier = change.execution.chargeMultiplier;
                }
            };
            Assert.IsTrue(execution.ReleaseAuthoredCharge(instance, owner));
            Assert.AreEqual(expected, notifiedMultiplier);
            Assert.IsTrue(execution.TryGetInstance(instance, out ActionExecution active));
            Assert.AreEqual(AnimationPhase.Active, active.phase);
            Assert.AreEqual(expected, active.chargeMultiplier);
            Assert.IsFalse(execution.ReleaseAuthoredCharge(instance, owner));
        }

        [Test]
        public void HeldAction_EarlyReleaseSkipsChargeAndOldGenerationCannotReleaseNewAction()
        {
            ActorRegistry registry = new ActorRegistry();
            ActorRef former = registry.Register(k_Owner);
            using ActionExecutionSystem execution = new ActionExecutionSystem(new World(), registry);
            execution.RegisterActor(k_Owner);
            int id = execution.RegisterDefinition(ChargeDefinition());
            Assert.IsTrue(execution.TryStart(new ActionRequest { ownerRef = former, definitionId = id, holdForCharge = true }, out long first));
            Assert.IsTrue(execution.ReleaseAuthoredCharge(first, former));
            execution.Tick(0.125f);
            Assert.IsTrue(execution.TryGetInstance(first, out ActionExecution early));
            Assert.AreEqual(AnimationPhase.Active, early.phase);
            Assert.AreEqual(1f, early.chargeMultiplier);

            execution.RemoveActor(k_Owner);
            registry.Unregister(k_Owner);
            ActorRef current = registry.Register(k_Owner);
            execution.RegisterActor(k_Owner);
            Assert.IsTrue(execution.TryStart(new ActionRequest { ownerRef = current, definitionId = id, holdForCharge = true }, out long second));
            execution.Tick(0.25f);
            Assert.IsFalse(execution.ReleaseAuthoredCharge(second, former));
            Assert.IsFalse(execution.ReleaseAuthoredCharge(first, current));
            Assert.IsTrue(execution.TryGetInstance(second, out ActionExecution untouched));
            Assert.AreEqual(AnimationPhase.Charging, untouched.phase);
        }

        private static ActionDefinitionData ChargeDefinition() => new ActionDefinitionData
        {
            resources = ActionResources.Hands,
            actState = ActState.Attacking,
            gameplay = ActionGameplayFlags.Attack,
            anticipationDuration = 0.125f,
            activeDuration = 0.5f,
            recoveryDuration = 0.125f,
            cancelPoint = -1f,
            chargeTimeMin = 0.25f,
            chargeTimeMax = 0.75f,
            chargeDamageMultiplier = 3f,
        };
    }
}
