using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class EncounterCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator Confusion3D_InterruptsWindupAndSwitchesEnemyThenRestoresPlayerTarget()
        {
            Surface("Floor", Vector3.down * 0.5f, new Vector3(18f, 1f, 18f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 1.5f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D attacker = Actor("Guard", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D partner = Actor("Patrol", new Vector3(1.5f, 0.04f, 0f), CharacterBelong.Enemy, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            attacker.gameObject.layer = partner.gameObject.layer = LayerMask.NameToLayer("Enemy");
            attacker.Definition.perception = new PerceptionProfile(12f, 360f, 0f);
            EncounterCombat3D battle = new GameObject("Changing factions").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            Set(battle, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            EncounterCombatant3D member = attacker.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attackRange", 2.2f);
            AttackInfo strike = CreateMeleeAttack();
            strike.attack3D.targetLayers = LayerMask.GetMask("Player", "Enemy");
            strike.motion.info.preMotionDuration = 0.3f;
            Set(member, "attack", strike);
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.Register(Member(partner, 1)));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(battle.ReportContact(attacker, knight));
            int owner = attacker.Actor.Hash;
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            for (int i = 0; i < 50 && !execution.GetPrimary(owner, out _); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(execution.GetPrimary(owner, out ActionExecution first));
            Assert.AreEqual(knight.Actor, first.targetRef);
            int playerHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            int partnerHp = GameManager.Data.GetVitals(partner.Actor.Hash).currentHp;
            Assert.IsTrue(GameManager.StatusEffects.Apply(owner,
                new StatusEffectInfo { effect = StatusEffectId.Confusion, duration = 4f }, knight.Actor.Hash));
            Assert.IsFalse(execution.TryGetInstance(first.instanceId, out _));
            Assert.IsFalse(battle.ReportContact(attacker, knight));
            Assert.IsTrue(battle.ReportContact(attacker, partner));
            for (int i = 0; i < 90 && GameManager.Data.GetVitals(partner.Actor.Hash).currentHp == partnerHp; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.Less(GameManager.Data.GetVitals(partner.Actor.Hash).currentHp, partnerHp);
            Assert.AreEqual(playerHp, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp);
            Assert.IsTrue(GameManager.StatusEffects.Remove(owner, StatusEffectId.Confusion));
            Assert.IsFalse(battle.ReportContact(attacker, partner));
            Assert.IsTrue(battle.ReportContact(attacker, knight));
            for (int i = 0; i < 120 && GameManager.Data.GetVitals(knight.Actor.Hash).currentHp == playerHp; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.Less(GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, playerHp);
        }
    }
}
