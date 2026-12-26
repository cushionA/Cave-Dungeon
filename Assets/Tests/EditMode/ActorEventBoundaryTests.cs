using System;
using Game.Core;
using NUnit.Framework;
using R3;

namespace Game.Tests.EditMode
{
    public class ActorEventBoundaryTests
    {
        [Test]
        public void ActorEvents_UnresolvedDamageSource_IsNotReboundBySynchronousSubscriber()
        {
            ActorRegistry actors = new ActorRegistry();
            actors.Register(18);
            using GameEvents events = new GameEvents(actors);
            int observableSource = -1;
            int callbackSource = -1;
            using IDisposable subscription = events.OnDamageDealt.Subscribe(change =>
            {
                observableSource = change.attackerHash;
                actors.Register(17);
            });
            events.OnDamageDealtEvent += (result, attacker, target) => callbackSource = attacker;

            events.FireDamageDealt(default, 17, 18);

            Assert.AreEqual(0, observableSource);
            Assert.AreEqual(0, callbackSource);
        }

        [Test]
        public void ActorEvents_ObserverReregistersTarget_LaterObserversReceiveHistoryOnly()
        {
            ActorRegistry actors = new ActorRegistry();
            ActorRef target = actors.Register(18);
            using GameEvents events = new GameEvents(actors);
            int live = -1;
            DamageResult history = default;
            events.OnDamageDealtEvent += (_, _, _) => { actors.Unregister(18); actors.Register(18); };
            events.OnDamageDealtEvent += (hit, _, defender) => { live = defender; history = hit; };
            events.FireDamageDealt(new DamageResult { defenderMaxHp = 80 }, 0, 18);
            Assert.AreEqual(0, live);
            Assert.AreEqual(target, history.defenderRef);
            Assert.AreEqual(80, history.defenderMaxHp);
        }

        [Test]
        public void ActorEvents_DeathHistoryDoesNotGrantProgressionToOwnerBoundDuringDamage()
        {
            ActorRegistry actors = new ActorRegistry();
            ActorRef former = actors.Register(11);
            ActorRef successor = actors.Register(12);
            ActorRef target = actors.Register(18);
            using GameEvents events = new GameEvents(actors);
            int original = 0;
            int late = 0;
            int deaths = 0;
            int rewardsAfterDeath = 0;
            events.BindProgression(former, _ =>
            {
                original++;
                return () => rewardsAfterDeath = deaths;
            });
            events.OnDamageDealtEvent += (_, _, _) => events.BindProgression(successor, _ => { late++; return null; });
            events.OnCharacterDeathResolvedEvent += _ => deaths++;

            GameEvents.ResolvedDeath death = events.ResolveDefeat(target, former);
            Assert.AreEqual(1, original);
            Assert.Zero(rewardsAfterDeath);
            events.FireDamageDealt(new DamageResult { isKill = true }, 11, 18);
            events.FireResolvedDeath(death);

            Assert.AreEqual(1, original);
            Assert.Zero(late);
            Assert.AreEqual(1, deaths);
            Assert.AreEqual(1, rewardsAfterDeath);
            events.FireCharacterDeath(actors.Register(19), successor);
            Assert.AreEqual(1, late);
        }

        [Test]
        public void ActorEvents_UnresolvedDeathSource_IsNotReboundByTypedSubscriber()
        {
            ActorRegistry actors = new ActorRegistry();
            actors.Register(18);
            using GameEvents events = new GameEvents(actors);
            int observableKiller = -1;
            int callbackKiller = -1;
            using IDisposable typed = events.OnCharacterDeathResolved.Subscribe(_ => actors.Register(17));
            using IDisposable legacy = events.OnCharacterDeath.Subscribe(death => observableKiller = death.killerHash);
            events.OnCharacterDeathEvent += (target, killer) => callbackKiller = killer;

            events.FireCharacterDeath(18, 17);

            Assert.AreEqual(0, observableKiller);
            Assert.AreEqual(0, callbackKiller);
        }
    }
}
