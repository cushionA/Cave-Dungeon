using System;
using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator NativeMeleeHit_ReportsTheExecutionAndActuallyStruckActor()
        {
            CharacterActor3D attacker = CreateActor(_room, "Attacker", new Vector3(0f, 0.1f, 0f), CharacterBelong.Ally);
            CharacterActor3D intended = CreateActor(_room, "Requested target", new Vector3(0.6f, 0.1f, 2.6f));
            CharacterActor3D struck = CreateActor(_room, "Closer target", new Vector3(-0.6f, 0.1f, 1.6f));
            var confirmations = new List<ActionExecution>();
            using IDisposable subscription = GameManager.Events.OnActionExecution.Subscribe(notification =>
            {
                if (notification.kind == ActionSignalKind.HitConfirmed) { confirmations.Add(notification.execution); }
            });
            yield return null;
            SynchronizeWorld(_room);

            AttackInfo attack = CreateAttack(AttackShape3D.Melee);
            Assert.That(GameManager.Actions.Execute3D(attacker, attack, intended.Actor, out long strike), Is.True);
            Step(0.1f);
            Assert.That(confirmations, Is.Empty);
            Assert.That(_hits, Is.Empty);

            Step(0.15f);
            AssertSingleHit(attacker, struck, strike);
            AssertHealthy(intended);
            Assert.That(confirmations, Has.Count.EqualTo(1));
            Assert.That(confirmations[0].instanceId, Is.EqualTo(_hits[0].result.actionInstanceId));
            Assert.That(confirmations[0].ownerRef, Is.EqualTo(attacker.Actor));
            Assert.That(confirmations[0].targetRef, Is.EqualTo(intended.Actor));

            Step(0.4f);
            intended.transform.position += Vector3.right * 5f;
            struck.transform.position += Vector3.left * 5f;
            SynchronizeWorld(_room);
            Assert.That(GameManager.Actions.Execute3D(attacker, attack, intended.Actor, out long miss), Is.True);
            Assert.That(miss, Is.Not.EqualTo(strike));
            Step(0.25f);
            Assert.That(confirmations, Has.Count.EqualTo(1));
            AssertSingleHit(attacker, struck, strike);
        }
    }
}
