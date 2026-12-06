using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class ActorReferenceSnapshotTests
    {
        private sealed class Writer : IStatusEffectWriter
        {
            public StatusEffectId LastEffect;
            public bool Apply(int hash, StatusEffectInfo info, int sourceHash = 0)
            { LastEffect = info.effect; return true; }
            public bool Accumulate(int hash, StatusEffectInfo info, float cut, int sourceHash = 0)
            { LastEffect = info.effect; return true; }
        }
        [Test]
        public void ActorRef_StoresUnsignedGenerationInEightBytes_ReservesZero()
        {
            Assert.That(Marshal.SizeOf<ActorRef>(), Is.EqualTo(8));
            Assert.That(new ActorRef(17, 0).IsValid, Is.False);
            Assert.That(new ActorRef(0, uint.MaxValue).IsValid, Is.False);
            Assert.That(new ActorRef(-17, uint.MaxValue).IsValid, Is.True);
        }

        [Test]
        public void ActorRegistry_WhenGenerationsAreExhausted_DoesNotReuseOrRegisterAnInvalidGeneration()
        {
            ActorRegistry actors = new ActorRegistry();
            SetLastGeneration(actors, uint.MaxValue - 1);

            ActorRef last = actors.Register(17);
            Assert.That(last.Generation, Is.EqualTo(uint.MaxValue));
            Assert.Throws<InvalidOperationException>(() => actors.Register(18));
            Assert.That(actors.TryGet(18, out _), Is.False);
            Assert.That(actors.IsCurrent(last), Is.True);

            actors.Clear();
            Assert.That(actors.IsCurrent(last), Is.False);
            Assert.Throws<InvalidOperationException>(() => actors.Register(17));
        }

        [Test]
        public void CharacterRegistration_WhenGenerationsAreExhausted_DoesNotLeaveAPartialRegistration()
        {
            const int hash = 17;
            using GameManagerCore core = new GameManagerCore();
            core.Initialize(2);
            SetLastGeneration(core.Actors, uint.MaxValue);

            Assert.Throws<InvalidOperationException>(() =>
                core.RegisterCharacter(hash, default(CharacterRegistration)));
            Assert.That(core.Data.Count, Is.Zero);
            Assert.That(core.Data.TryGetValue(hash, out _), Is.False);
            Assert.That(core.Actors.TryGet(hash, out _), Is.False);
            Assert.That(core.Spatial.Count, Is.Zero);
        }

        private static void SetLastGeneration(ActorRegistry actors, uint generation) =>
            typeof(ActorRegistry).GetField("_lastGeneration", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(actors, generation);

        [Test]
        public void ActorRegistry_ReusedHash_InvalidatesOldIndividualWithoutChangingCapturedIdentity()
        {
            ActorRegistry actors = new ActorRegistry();
            ActorRef first = actors.Register(17);
            Assert.IsTrue(actors.IsCurrent(first));
            actors.Unregister(17);
            ActorRef second = actors.Register(17);
            Assert.AreEqual(first.Hash, second.Hash);
            Assert.AreNotEqual(first, second);
            Assert.IsFalse(actors.IsCurrent(first));
            Assert.IsTrue(actors.IsCurrent(second));
            Assert.IsFalse(actors.IsCurrent(default));
        }

        [Test]
        public void AttackContext_SourceChangesOrDisappears_PreservesAttackBuffEquipmentAndOriginalOwner()
        {
            ActorRegistry actors = new ActorRegistry();
            ActorRef owner = actors.Register(17);
            ActorRef target = actors.Register(18);
            ElementalStatus stats = new ElementalStatus { fire = 50 };
            StatusEffectApplicationData[] effects = new[]
            {
                new StatusEffectApplicationData { info = new StatusEffectInfo { effect = StatusEffectId.Poison, duration = 5f } },
            };
            AttackContext context = AttackContext.Capture(owner, stats, 1.5f, CharacterBelong.Ally, effects);
            stats.fire = 999;
            effects[0] = default;
            actors.Unregister(owner.Hash);
            ActorRef replacement = actors.Register(owner.Hash);
            DamageData damage = default;
            context.ApplyTo(ref damage, target);
            Assert.AreEqual(50, damage.damage.fire);
            Assert.AreEqual(1.5f, damage.attackContext.AttackMultiplier);
            Assert.AreEqual(owner, damage.attackerRef);
            Assert.AreNotEqual(replacement, damage.attackerRef);
            Assert.AreEqual(target, damage.defenderRef);
            Assert.IsNull(damage.equipmentStatusEffects);
            damage.equipmentStatusEffects = new[] { new StatusEffectApplicationData() };
            Writer writer = new Writer();
            context.ApplyStatusEffects(0, target.Hash, GuardResult.NoGuard, 0f, writer);
            Assert.AreEqual(StatusEffectId.Poison, writer.LastEffect);
            Assert.AreEqual(0, context.GetLiveSourceHash(actors));
        }

        [Test]
        public void AttackContext_AcceptedCastMayFinish_RequiresSameOwnerGenerationAndActiveCast()
        {
            ActorRegistry actors = new ActorRegistry();
            ActorRef owner = actors.Register(17);
            ActionExecution cast = new ActionExecution
            {
                instanceId = 3, groupId = 7, ownerHash = owner.Hash, ownerRef = owner,
                phase = AnimationPhase.Active,
                definition = new ActionDefinitionData { gameplay = ActionGameplayFlags.Cast },
            };
            Assert.IsTrue(AttackContext.CanFinishAcceptedCast(owner, cast));
            cast.phase = AnimationPhase.Anticipation;
            Assert.IsFalse(AttackContext.CanFinishAcceptedCast(owner, cast));
            cast.phase = AnimationPhase.Active;
            actors.Unregister(owner.Hash);
            ActorRef replacement = actors.Register(owner.Hash);
            Assert.IsFalse(AttackContext.CanFinishAcceptedCast(replacement, cast));
            cast.ownerRef = replacement;
            cast.definition = new ActionDefinitionData { gameplay = ActionGameplayFlags.Attack };
            Assert.IsFalse(AttackContext.CanFinishAcceptedCast(replacement, cast));
        }
    }
}
