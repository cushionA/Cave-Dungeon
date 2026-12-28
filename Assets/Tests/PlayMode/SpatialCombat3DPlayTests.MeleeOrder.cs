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
        public enum Duel { Direct, Follow, Armor, ArmorWithBolt, Lethal, Stun, GuardBreak, Earlier }

        private static IEnumerable DuelCases()
        {
            foreach (Duel mode in System.Enum.GetValues(typeof(Duel)))
            {
                yield return (mode, false);
                yield return (mode, true);
            }
        }

        [UnityTest]
        public IEnumerator CombatBoundary_SimultaneousMeleeIgnoresOtherRoomReleaseOrder(
            [ValueSource(nameof(DuelCases))] (Duel mode, bool reverse) sample)
        {
            CharacterActor3D a = CreateActor(_room, "A", Vector3.up * 0.1f, CharacterBelong.Ally);
            CharacterActor3D b = CreateActor(_room, "B", new Vector3(0f, 0.1f, 1.6f), CharacterBelong.Enemy);
            b.transform.rotation = Quaternion.LookRotation(Vector3.back);
            CharacterActor3D c = CreateActor(_otherRoom, "C", Vector3.zero, CharacterBelong.Ally);
            CharacterActor3D d = CreateActor(_otherRoom, "D", Vector3.right * 3f, CharacterBelong.Ally);
            yield return null;
            SynchronizeWorld(_room);
            SynchronizeWorld(_otherRoom);
            GameActionRuntime actions = GameManager.Actions;
            Assert.IsTrue(actions.TrySetGuarding(c.Actor.Hash, true, out long first));
            Assert.IsTrue(actions.TrySetGuarding(d.Actor.Hash, true, out long second));
            Step(0.02f);
            Assert.IsTrue(actions.TrySetGuarding((sample.reverse ? d : c).Actor.Hash, false, out _));
            Assert.IsTrue(actions.TrySetGuarding((sample.reverse ? c : d).Actor.Hash, false, out _));
            Step(0.02f);
            Assert.IsFalse(actions.Execution.TryGetInstance(first, out _));
            Assert.IsFalse(actions.Execution.TryGetInstance(second, out _));
            Assert.IsEmpty(_hits);

            int hashA = a.Actor.Hash;
            int hashB = b.Actor.Hash;
            AttackInfo strikeA = CreateDuelAttack(hashA, sample.mode);
            AttackInfo strikeB = CreateDuelAttack(hashB, sample.mode);
            if (sample.mode == Duel.ArmorWithBolt)
            {
                strikeA.companionProjectile = CreateProjectile(BulletMoveType.Straight);
                strikeA.companionProjectile.projectileInfo.speed = .1f;
                strikeA.companionProjectile.projectileInfo.lifetime = 30f;
            }
            Assert.IsTrue(actions.Execute3D(a, strikeA, b.Actor, out long idA));
            if (sample.mode == Duel.Earlier) { Step(0.02f); }
            Assert.IsTrue(actions.Execute3D(b, strikeB, a.Actor, out long idB));
            Assert.Less(idA, idB);
            for (int i = 0; i < 80; i++) { Step(0.02f); }

            bool exchange = sample.mode is Duel.Armor or Duel.ArmorWithBolt;
            bool follow = sample.mode == Duel.Follow || exchange;
            Assert.AreEqual((exchange ? 2 : 1) + (follow ? 1 : 0), _hits.Count);
            Assert.AreEqual(idA, _hits[0].result.actionInstanceId);
            if (exchange) { Assert.AreEqual(idB, _hits[1].result.actionInstanceId); }
            if (follow)
            {
                Assert.AreEqual(hashA, _hits[_hits.Count - 1].attacker);
                Assert.AreEqual(7, GameManager.Data.GetVitals(hashA).currentMp);
                Assert.AreEqual(exchange ? 7 : 10, GameManager.Data.GetVitals(hashB).currentMp);
            }
            Assert.AreEqual(sample.mode == Duel.Lethal, _hits[0].result.isKill);
            if (sample.mode == Duel.Stun) { Assert.AreEqual(StatusEffectId.Stun, _hits[0].result.appliedEffect); }
            if (sample.mode == Duel.GuardBreak) { Assert.AreEqual(GuardResult.GuardBreak, _hits[0].result.guardResult); }
        }

        private AttackInfo CreateDuelAttack(int hash, Duel mode)
        {
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            GameManager.Data.GetResources(hash).currentStamina = 1f;
            GameManager.Data.GetResources(hash).currentMp = 10;
            if (mode == Duel.Lethal) { GameManager.Data.GetResources(hash).currentHp = 1; }
            AttackInfo attack = CreateAttack(AttackShape3D.Melee);
            attack.guardDamage = 10;
            if (mode is Duel.Armor or Duel.ArmorWithBolt or Duel.Lethal or Duel.Stun or Duel.GuardBreak)
            {
                ActionEffectType type = mode == Duel.GuardBreak ? ActionEffectType.GuardPoint : ActionEffectType.SuperArmor;
                attack.actionEffects = new[] { new ActionEffect { type = type, duration = 0.3f } };
            }
            if (mode == Duel.Stun)
            {
                StatusEffectApplication stun = BuildUp(StatusEffectId.Stun, 80f);
                stun.mode = StatusEffectApplicationMode.Immediate;
                attack.statusEffects = new[] { stun };
            }
            if (mode is Duel.Follow or Duel.Armor or Duel.ArmorWithBolt)
            {
                AttackInfo follow = CreateAttack(AttackShape3D.Melee);
                follow.mpCost = 3;
                attack.transitions = new[]
                {
                    new ActionTransitionDefinition
                    {
                        trigger = ActionSignalKind.HitConfirmed, requiresHit = true, onCompletion = true, next = follow,
                    },
                };
            }
            return attack;
        }
    }
}
